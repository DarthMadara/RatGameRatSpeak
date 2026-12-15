using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using BepInEx;
using BepInEx.Configuration;
using Dissonance;
using Dissonance.Integrations.FMOD_Playback;
using Dissonance.Integrations.Unity_NFGO;
using Dissonance.Networking.Server.Admin;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;

namespace RatSpeak
{
    [BepInPlugin(Id, "Rat Speak", "0.1.0")]
    [BepInDependency("local.ratgame.publicmatchmaking", BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class Plugin : BaseUnityPlugin
    {
        internal const string Id = "madara.ratspeak";
        internal static Plugin? Instance;
        internal static volatile bool Monitoring;
        internal readonly DecodedActivity Decoded = new DecodedActivity();
        private readonly ActivityMeter localMeter = new ActivityMeter();
        private readonly RoleHistory history = new RoleHistory();
        private readonly Dictionary<ulong, Actor> actors = new Dictionary<ulong, Actor>();
        private readonly Dictionary<ulong, PlayerController> controllers = new Dictionary<ulong, PlayerController>();
        private readonly Dictionary<ulong, CueCadence> cues = new Dictionary<ulong, CueCadence>();
        private readonly System.Random random = new System.Random();
        private readonly RoundStartGate start = new RoundStartGate();
        private ConfigEntry<bool> option = null!;
        private ConfigEntry<bool> detailedDiagnostics = null!;
        private ConfigEntry<double> diagnosticPeriod = null!;
        private bool diagnosticErrorReported;
        private Harmony harmony = null!;
        private NetworkManager? network;
        private bool active, initialized, rpcErrorReported;
        private double holdUntil;
        private int gateFrame = -1;
        private GameState state;
        private long withheld, dispatched;
        internal static AudioGate Gate = AudioGate.Open();

        internal sealed class ReferenceComparer : IEqualityComparer<FMODVoicePlayback>
        {
            internal static readonly ReferenceComparer Instance = new ReferenceComparer();
            public bool Equals(FMODVoicePlayback? a, FMODVoicePlayback? b) => ReferenceEquals(a, b);
            public int GetHashCode(FMODVoicePlayback a) => RuntimeHelpers.GetHashCode(a);
        }
        internal sealed class AudioGate
        {
            internal readonly bool Protected, All, Chef;
            internal readonly HashSet<FMODVoicePlayback> Allowed;
            internal AudioGate(bool protect, bool all, bool chef, HashSet<FMODVoicePlayback> allowed)
            { Protected = protect; All = all; Chef = chef; Allowed = allowed; }
            internal bool Blocks(FMODVoicePlayback playback) => Protected && (All || (Chef && !Allowed.Contains(playback)));
            internal static AudioGate Open() => new AudioGate(false, false, false, new HashSet<FMODVoicePlayback>(ReferenceComparer.Instance));
        }

        private void Awake()
        {
            option = Config.Bind("HostOnly", "Enabled", false,
                "Host only. Withhold rat speech from human Chefs and deliver native squeaks. Versus only; two-second voice-drain pause before round start. Unmodified clients need no mod.");
            detailedDiagnostics = Config.Bind("Diagnostics", "Detailed", false,
                "Bounded five-second counters and identity/role metadata. Never records audio, voice content or packet payloads.");
            diagnosticPeriod = Config.Bind("Diagnostics", "PeriodSeconds", 5.0, "Diagnostic reporting period, clamped to 2-30 seconds.");
            RuntimeDiagnostics.Configure(detailedDiagnostics.Value, diagnosticPeriod.Value);
            if (detailedDiagnostics.Value) Logger.LogInfo("[RatSpeak startup] config=" + Config.ConfigFilePath + "; Enabled=" + option.Value +
                "; Detailed=" + detailedDiagnostics.Value + "; SteamTarget=27255890; game=" + typeof(GameManager).Module.ModuleVersionId +
                "; Dissonance=" + typeof(DissonanceComms).Module.ModuleVersionId + "; playback=" + typeof(FMODVoicePlayback).Module.ModuleVersionId +
                "; NGO=" + typeof(NetworkBehaviour).Module.ModuleVersionId);
            if (typeof(GameManager).Module.ModuleVersionId != new Guid("41e0c20f-6116-45da-907e-4980b1e8bd12") ||
                typeof(DissonanceComms).Module.ModuleVersionId != new Guid("e4bc5aca-d3c4-4144-a59c-77915d5ae2f6") ||
                typeof(FMODVoicePlayback).Module.ModuleVersionId != new Guid("ff909990-a290-4b77-9dad-250642c3e73d") ||
                typeof(NetworkBehaviour).Module.ModuleVersionId != new Guid("d7e509b5-e04b-4113-8bc2-a4e185a13053"))
            { Logger.LogError("Rat Speak 0.1.0 Public Beta supports build 27255890 only; inactive."); enabled = false; return; }
            Instance = this;
            harmony = new Harmony(Id);
            try
            {
                NativeTaunt.Initialize();
                int hooks = ProductionHooks.Install(harmony, message => { if (detailedDiagnostics.Value) Logger.LogInfo("[RatSpeak startup] " + message); });
                initialized = true;
                Logger.LogInfo("Rat Speak 0.1.0 Public Beta by Madara initialized; requiredHooks=" + hooks +
                    "; owner=" + Id + "; Enabled=" + option.Value + "; Detailed=" + detailedDiagnostics.Value + "; host-only native RPC; no client handshake.");
            }
            catch (Exception e)
            {
                initialized = false; Instance = null; Monitoring = false;
                Volatile.Write(ref Gate, AudioGate.Open());
                try { ProductionHooks.Cleanup(harmony); }
                catch (Exception cleanup) { Logger.LogError("Rat Speak cleanup failed (callbacks are inactive): " + cleanup); }
                finally { enabled = false; }
                Logger.LogError("Rat Speak initialization failed; inactive: " + e); return;
            }
        }

        private static Role Kind(PlayerController? p) => p == null ? Role.Unknown : p is ChefController c ?
            (c.IsBotControlled() ? Role.Unknown : Role.Chef) : p is RatController r ?
            (r.RatStateVar.Value == RatController.RatState.Dead ? Role.Unknown : Role.Rat) : p is GhostController ? Role.Ghost : Role.Unknown;
        private bool Eligible(GameManager? gm) => initialized && gm != null && network != null && VoicePolicy.Applies(option.Value,
            network.IsServer && network.IsListening, gm.GameModeVar.Value == GameMode.Versus,
            gm.ChefClientIdVar.Value == GameManager.CHEF_BOT || gm.ChefControllers.Any(c => c != null && c.IsSpawned && c.IsBotControlled()),
            gm.IsSpawned && gm.CurrentGameState.Value != GameState.MainMenu);
        private bool Freeze(double now) => start.Pending || now < holdUntil || state == GameState.InitializingGame;
        private Actor ActorFor(ulong client) => actors.TryGetValue(client, out var actor) ? actor : new Actor(client, 0, Role.Unknown);

        private bool Refresh(double now)
        {
            var nm = NetworkManager.Singleton;
            if (!ReferenceEquals(nm, network) || (network != null && !network.IsListening))
            {
                Detach();
                if (nm != null && nm.IsServer && nm.IsListening)
                {
                    network = nm; network.OnClientDisconnectCallback += Disconnected;
                }
            }
            var gm = GameManager.instance;
            bool wasActive = active;
            active = Eligible(gm);
            if (!active)
            {
                if (wasActive) Logger.LogInfo($"Rat Speak inactive. Withheld packets: {withheld}; native cue deliveries: {dispatched}.");
                Monitoring = false;
                if (start.Pending) { RuntimeDiagnostics.Count(Metric.StartCancelled); RuntimeDiagnostics.Event("start cancelled: scope inactive"); }
                start.Cancel(); history.Clear(); actors.Clear(); controllers.Clear(); cues.Clear(); RuntimeDiagnostics.ResetActors();
                localMeter.Reset(); Decoded.Reset(); Volatile.Write(ref Gate, AudioGate.Open()); return false;
            }
            bool changed = !wasActive || state != gm!.CurrentGameState.Value;
            if (changed)
            {
                state = gm.CurrentGameState.Value; holdUntil = now + RoleHistory.Grace;
                if (state != GameState.InLobby) start.Cancel();
                history.Clear(); cues.Clear(); Decoded.Reset(); localMeter.Reset();
                RuntimeDiagnostics.ResetActors();
                RuntimeDiagnostics.Event("native state=" + state + "; active=" + active + "; warmupSeconds=" + RoleHistory.Grace);
                if (!wasActive) Logger.LogInfo("Rat Speak ON. Remote Chef voice is filtered; tell the lobby that modified voice rules are enabled.");
            }
            var previous = new Dictionary<ulong, Actor>(actors);
            actors.Clear(); controllers.Clear();
            foreach (ulong client in network!.ConnectedClientsIds)
            {
                var matches = gm!.AllPlayerControllers.Where(p => p != null && p.IsSpawned && p.ControllingClientIdVar.Value == client).ToArray();
                PlayerController? controller = matches.Length == 1 ? matches[0] : null;
                var actor = new Actor(client, controller != null ? controller.NetworkObjectId : 0, Kind(controller));
                actors[client] = actor; if (controller != null) controllers[client] = controller;
                history.Observe(actor, now);
                RuntimeDiagnostics.Actor(actor, matches.Length, history.Stable(actor, now), now, controller?.GetType().Name ?? "none");
                if (!previous.TryGetValue(client, out var old) || !old.Same(actor)) changed = true;
            }
            if (changed) { cues.Clear(); Decoded.Reset(); localMeter.Reset(); }
            Monitoring = true;
            if (changed || gateFrame != Time.frameCount) { PublishGate(now); gateFrame = Time.frameCount; }
            return true;
        }

        private IServerAdmin? Admin()
        {
            var comms = GameManager.instance.DissonanceComms;
            var integration = comms != null ? comms.GetComponent<NfgoCommsNetwork>() : null;
            return integration != null ? integration.ServerAdmin : null;
        }
        private bool Identity(ushort id, out ulong clientId, out string name)
        {
            clientId = 0; name = "";
            var admin = Admin();
            if (admin == null) { RuntimeDiagnostics.Count(Metric.IdentityNoAdmin); return false; }
            var peers = new List<VoiceIdentity>();
            foreach (var entry in admin.Clients)
                if (entry.IsConnected && entry is IServerClientState<NfgoConn> typed)
                    peers.Add(new VoiceIdentity(typed.Peer.PlayerId, typed.Peer.Connection.ClientId, typed.Peer.PlayerName));
            if (!VoiceIdentity.Resolve(peers.ToArray(), id, out var identity))
            {
                if (RuntimeDiagnostics.Enabled)
                {
                    var matches = peers.Where(p => p.Id == id).ToArray();
                    var reason = matches.Length == 0 ? Metric.IdentityMissingId : matches.Length > 1 ? Metric.IdentityDuplicateId :
                        string.IsNullOrEmpty(matches[0].Name) ? Metric.IdentityMissingName : Metric.IdentityDuplicateName;
                    RuntimeDiagnostics.Count(reason);
                    RuntimeDiagnostics.State("identity/" + id, "failure=" + reason + "; connectedTypedPeers=" + peers.Count);
                }
                return false;
            }
            if (!actors.ContainsKey(identity.Client)) { RuntimeDiagnostics.Count(Metric.IdentityMissingActor); return false; }
            RuntimeDiagnostics.Count(Metric.IdentityResolved);
            if (RuntimeDiagnostics.Enabled)
            {
                var actor = actors[identity.Client];
                RuntimeDiagnostics.State("identity/" + id, "voiceAlias=" + RuntimeDiagnostics.Alias(identity.Name) +
                    "; client=" + identity.Client + "; object=" + actor.Object + "; role=" + actor.Role + "; stable=" + history.Stable(actor, DecodedActivity.Now));
            }
            clientId = identity.Client; name = identity.Name; return true;
        }

        internal bool Route(ArraySegment<byte> packet, ulong destination)
        {
            // No audio or control changes at all outside the host's enabled human-Versus rule.
            if (!option.Value) { RuntimeDiagnostics.Count(Metric.RoutingDisabled); return true; }
            if (!VoicePolicy.ReadVoiceHeader(packet, out var sender)) { RuntimeDiagnostics.Count(Metric.NonVoice); return true; }
            RuntimeDiagnostics.Count(Metric.VoicePacket);
            if (sender == ushort.MaxValue) RuntimeDiagnostics.Count(Metric.MalformedVoice);
            double now = DecodedActivity.Now;
            if (!Refresh(now)) { RuntimeDiagnostics.Count(Metric.ScopeBypass); return true; }
            // The trusted host keeps its existing native decoder as an observer. Its Chef output is scrubbed separately.
            if (destination == network!.LocalClientId) { RuntimeDiagnostics.Count(Metric.HostObserverPass); return true; }
            var listener = ActorFor(destination);
            var source = Identity(sender, out var client, out _) ? ActorFor(client) : new Actor(0, 0, Role.Unknown);
            bool freeze = Freeze(now), sourceStable = history.Stable(source, now), listenerStable = history.Stable(listener, now);
            bool allow = VoicePolicy.Allow(true, freeze, source.Role, listener.Role, sourceStable, listenerStable);
            RuntimeDiagnostics.Count(allow ? Metric.RolePass : freeze ? Metric.SuppressedFreeze : listener.Role == Role.Unknown ? Metric.SuppressedUnknownRecipient :
                !sourceStable || !listenerStable ? Metric.SuppressedUnstable : Metric.SuppressedRole);
            if (RuntimeDiagnostics.Enabled) RuntimeDiagnostics.State("route/" + destination + "/" + source.Client,
                "voiceId=" + sender + "; sourceRole=" + source.Role + "; recipient=" + destination + "; recipientRole=" + listener.Role +
                "; sourceStable=" + sourceStable + "; recipientStable=" + listenerStable + "; freeze=" + freeze + "; allow=" + allow);
            if (!allow) withheld++;
            return allow;
        }

        private void PublishGate(double now)
        {
            var local = ActorFor(network!.LocalClientId);
            bool freeze = Freeze(now);
            var allowed = new HashSet<FMODVoicePlayback>(ReferenceComparer.Instance);
            bool chef = local.Role == Role.Chef || local.Role == Role.Unknown;
            if (chef && !freeze)
            {
                var gm = GameManager.instance;
                foreach (var pb in UnityEngine.Object.FindObjectsByType<FMODVoicePlayback>(FindObjectsSortMode.None))
                {
                    var admin = Admin(); if (admin == null) continue;
                    var entries = admin.Clients.Where(e => e.IsConnected && e.Name == pb.PlayerName).ToArray();
                    if (entries.Length != 1 || !(entries[0] is IServerClientState<NfgoConn> typed))
                    {
                        RuntimeDiagnostics.State("playback/" + RuntimeHelpers.GetHashCode(pb), "voiceAlias=" + RuntimeDiagnostics.Alias(pb.PlayerName ?? "") + "; identityMatches=" + entries.Length + "; allowed=False");
                        continue;
                    }
                    var source = ActorFor(typed.Peer.Connection.ClientId);
                    bool permit = VoicePolicy.Allow(true, false, source.Role, local.Role, history.Stable(source, now), history.Stable(local, now));
                    if (permit) allowed.Add(pb);
                    if (RuntimeDiagnostics.Enabled) RuntimeDiagnostics.State("playback/" + RuntimeHelpers.GetHashCode(pb), "voiceAlias=" + RuntimeDiagnostics.Alias(pb.PlayerName ?? "") +
                        "; sourceClient=" + source.Client + "; sourceRole=" + source.Role + "; hostRole=" + local.Role + "; allowed=" + permit);
                }
            }
            Volatile.Write(ref Gate, new AudioGate(true, freeze, chef, allowed));
            RuntimeDiagnostics.State("playback-gate", "protected=True; all=" + freeze + "; hostChefOrUnknown=" + chef + "; allowedStreams=" + allowed.Count);
        }

        private void Update()
        {
            RuntimeDiagnostics.Configure(detailedDiagnostics.Value, diagnosticPeriod.Value);
            try { RuntimeDiagnostics.Report(DecodedActivity.Now, DiagnosticScope, value => Logger.LogInfo(value)); }
            catch (Exception e) { if (!diagnosticErrorReported) { diagnosticErrorReported = true; Logger.LogWarning("Rat Speak diagnostics failed: " + e); } }
        }
        private string DiagnosticScope()
        {
            var gm = GameManager.instance;
            bool manager = gm != null, net = network != null;
            bool bot = manager && (gm!.ChefClientIdVar.Value == GameManager.CHEF_BOT || gm.ChefControllers.Any(c => c != null && c.IsSpawned && c.IsBotControlled()));
            string reason = !initialized ? "not-initialized" : !option.Value ? "disabled" : !net ? "network-missing" :
                !network!.IsServer || !network.IsListening ? "not-listening-server" : !manager || !gm!.IsSpawned ? "game-not-spawned" :
                gm.GameModeVar.Value != GameMode.Versus ? "excluded-mode" : bot ? "bot-chef" : gm.CurrentGameState.Value == GameState.MainMenu ? "main-menu" : active ? "active" : "scope-inactive";
            return "Enabled=" + option.Value + "; initialized=" + initialized + "; active=" + active + "; monitoring=" + Monitoring +
                "; network=" + net + "; server=" + (net && network!.IsServer) + "; listening=" + (net && network!.IsListening) +
                "; gmSpawned=" + (manager && gm!.IsSpawned) + "; mode=" + (manager ? gm!.GameModeVar.Value.ToString() : "none") +
                "; nativeState=" + (manager ? gm!.CurrentGameState.Value.ToString() : "none") + "; botChef=" + bot + "; reason=" + reason +
                "; clients=" + (net ? network!.ConnectedClientsIds.Count : 0) + "; pendingStart=" + start.Pending +
                "; freeze=" + Freeze(DecodedActivity.Now) + "; PM=" + PublicMatchmakingCompatibility.Snapshot();
        }
        internal void Tick()
        {
            RuntimeDiagnostics.Count(Metric.CueTick);
            double now = DecodedActivity.Now;
            if (!Refresh(now)) return;
            var gm = GameManager.instance;
            if (state == GameState.InLobby && start.Replay(now))
            {
                RuntimeDiagnostics.Count(Metric.StartReplay); RuntimeDiagnostics.Event("delayed native start replay; permit granted");
                gm.StartGameServerRpc(); // Replay the user's native start request, never a taunt request.
            }
            if (Freeze(now)) { RuntimeDiagnostics.Count(Metric.CueFreeze); return; }
            if (state != GameState.InGame) { RuntimeDiagnostics.Count(Metric.CueWrongState); return; }
            var admin = Admin(); if (admin == null) { RuntimeDiagnostics.Count(Metric.CueNoAdmin); return; }
            var targets = VoicePolicy.ChefTargets(actors.Values, history, now, false);
            if (targets.Length == 0) { RuntimeDiagnostics.Count(Metric.CueNoChef); return; }
            foreach (var entry in admin.Clients)
            {
                if (!(entry is IServerClientState<NfgoConn> typed) || !Identity(typed.Peer.PlayerId, out var client, out var name)) { RuntimeDiagnostics.Count(Metric.CueIdentityUnavailable); continue; }
                var actor = ActorFor(client);
                if (actor.Role != Role.Rat || !history.Stable(actor, now) || !controllers.TryGetValue(client, out var pc) || !(pc is RatController rat)) { RuntimeDiagnostics.Count(actor.Role != Role.Rat ? Metric.CueNotRat : Metric.CueUnstable); continue; }
                bool speaking;
                if (client == network!.LocalClientId)
                {
                    float amplitude = gm.VoiceBroadcastTrigger.IsTransmitting ? (gm.DissonanceComms.FindPlayer(gm.DissonanceComms.LocalPlayerName)?.Amplitude ?? 0) : 0;
                    localMeter.Observe(amplitude, now); speaking = localMeter.Active(now);
                    RuntimeDiagnostics.LocalActivity(amplitude, speaking);
                    RuntimeDiagnostics.Count(Metric.LocalMicObserved);
                    if (!gm.VoiceBroadcastTrigger.IsTransmitting) RuntimeDiagnostics.Count(Metric.LocalMicNotTransmitting);
                }
                else speaking = Decoded.Active(name, now);
                if (!cues.TryGetValue(actor.Object, out var cadence)) cues.Add(actor.Object, cadence = new CueCadence());
                if (!cadence.Due(speaking, true, now)) { RuntimeDiagnostics.Count(speaking ? Metric.CueCooldown : Metric.CueNoSpeech); continue; }
                // At most one dispatch per speaking rat; the receiver already has this native object/handler.
                var visibleTargets = targets.Where(id => rat.NetworkObject.IsNetworkVisibleTo(id)).ToArray();
                if (visibleTargets.Length == 0) { RuntimeDiagnostics.Count(Metric.CueNoObservers); continue; }
                cadence.Played(now, random.NextDouble());
                try
                {
                    RuntimeDiagnostics.Count(Metric.RpcAttempt);
                    if (!string.Equals(rat.TauntSound.Guid.ToString(), "{d641b5f3-4910-47bc-b8ac-762036efb1f1}", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Unexpected native rat taunt event; refusing cue delivery.");
                    RuntimeDiagnostics.Count(Metric.RpcTargets, visibleTargets.Length);
                    if (visibleTargets.Contains(network!.LocalClientId)) RuntimeDiagnostics.Count(Metric.RpcHostTarget);
                    RuntimeDiagnostics.Event("cue attempt rpc=267742150; reliable; ratObject=" + actor.Object + "; targets=" + string.Join(",", visibleTargets));
                    NativeTaunt.Send(rat, visibleTargets); dispatched += visibleTargets.Length;
                    RuntimeDiagnostics.Count(Metric.RpcReturned);
                }
                catch (Exception e)
                {
                    RuntimeDiagnostics.Count(Metric.RpcError);
                    RuntimeDiagnostics.Event("cue dispatch error=" + e.GetType().Name);
                    if (!rpcErrorReported) { rpcErrorReported = true; Logger.LogError("Native squeak delivery failed; privacy filtering stays active: " + e); }
                }
            }
        }

        internal bool StartRequested(GameManager gm)
        {
            if (Convert.ToInt32(NativeTaunt.Stage.GetValue(gm)) != 1) { RuntimeDiagnostics.Count(Metric.StartSendStage); return true; }
            double now = DecodedActivity.Now;
            if (!Refresh(now) || state != GameState.InLobby) { RuntimeDiagnostics.Count(Metric.StartScopeBypass); return true; }
            if (start.ConsumePermit(now)) { RuntimeDiagnostics.Count(Metric.StartPermit); RuntimeDiagnostics.Event("native start allowed: delayed permit consumed"); return true; }
            if (!start.Pending)
            {
                start.Request(now); holdUntil = start.Due;
                RuntimeDiagnostics.Count(Metric.StartRequested); RuntimeDiagnostics.Event("native start deferred; drainSeconds=" + RoleHistory.Grace);
                Decoded.Reset(); localMeter.Reset(); cues.Clear(); PublishGate(now);
            }
            else RuntimeDiagnostics.Count(Metric.StartRepeated);
            RuntimeDiagnostics.Count(Metric.StartWithheld);
            return false;
        }
        internal void GenuineTaunt(RatController rat)
        {
            int stage = Convert.ToInt32(NativeTaunt.Stage.GetValue(rat));
            if (stage == 1) RuntimeDiagnostics.Count(Metric.NativeTauntReceive);
            // Ordinary native server send stage only. Targeted speech cues enter the local receiver at stage 1.
            if (!active || stage != 0) return;
            RuntimeDiagnostics.Count(Metric.GenuineFTaunt);
            if (!cues.TryGetValue(rat.NetworkObjectId, out var cue)) cues.Add(rat.NetworkObjectId, cue = new CueCadence());
            cue.Taunt(DecodedActivity.Now);
        }
        private void Disconnected(ulong client)
        {
            RuntimeDiagnostics.Count(Metric.Disconnected); RuntimeDiagnostics.RemoveActor(client); RuntimeDiagnostics.Event("client disconnected=" + client);
            history.Remove(client); actors.Remove(client); controllers.Remove(client); cues.Clear(); Decoded.Reset(); localMeter.Reset();
        }
        private void Detach()
        {
            if (start.Pending) RuntimeDiagnostics.Count(Metric.StartCancelled);
            RuntimeDiagnostics.ResetActors();
            if (network != null) network.OnClientDisconnectCallback -= Disconnected;
            network = null; active = false; start.Cancel(); Monitoring = false;
            history.Clear(); actors.Clear(); controllers.Clear(); cues.Clear(); Decoded.Reset(); localMeter.Reset();
            Volatile.Write(ref Gate, AudioGate.Open());
        }
        private void OnDestroy() { Detach(); harmony?.UnpatchSelf(); Instance = null; }
        private void OnGUI()
        {
            if (network == null || !network.IsServer || !network.IsConnectedClient) return;
            bool lobby = GameManager.instance != null && GameManager.instance.CurrentGameState.Value == GameState.InLobby;
            if (!lobby && !active) return;
            GUILayout.BeginArea(new Rect(Math.Max(10, Screen.width - 420), 12, 405, 142), GUI.skin.box);
            if (lobby)
            {
                bool chosen = GUILayout.Toggle(option.Value, "Rat Speak 0.1.0 Public Beta (Madara) — host only");
                if (chosen != option.Value) { option.Value = chosen; Tick(); }
            }
            if (option.Value) GUILayout.Label("ON for human Versus: rats hear speech; Chefs hear squeaks.");
            GUILayout.Label("Tell participants before starting. Native lobby voice stays available.");
            if (start.Pending) GUILayout.Label("Starting after a short voice-buffer drain…");
            GUILayout.EndArea();
        }
        internal static bool AllowPublicMatchStart => ReferenceEquals(Instance, null) || !Instance.start.Pending;
    }
    [HarmonyPatch]
    internal static class HostRouting
    {
        internal static MethodBase TargetMethod() => NativeTargets.Routing();
        private static bool Prefix(ArraySegment<byte> __0, NfgoConn __1)
        {
            RuntimeDiagnostics.Count(Metric.RoutingHook);
            if (RuntimeDiagnostics.Enabled)
            {
                bool header = __0.Array != null && __0.Count >= 3 && __0.Array[__0.Offset] == 0x8B && __0.Array[__0.Offset + 1] == 0xC7;
                RuntimeDiagnostics.PacketHeader(header ? __0.Array![__0.Offset + 2] : -1, __0.Count);
            }
            var plugin = Plugin.Instance;
            if (ReferenceEquals(plugin, null)) { RuntimeDiagnostics.Count(Metric.RoutingNoInstance); return true; }
            return plugin.Route(__0, __1.ClientId);
        }
    }
    [HarmonyPatch]
    internal static class HostTick { internal static MethodBase TargetMethod() => NativeTargets.Tick(); private static void Postfix() { Plugin.Instance?.Tick(); } }
    [HarmonyPatch]
    [HarmonyBefore("local.ratgame.publicmatchmaking")]
    internal static class StartDrain { internal static MethodBase TargetMethod() => NativeTargets.Start(); private static bool Prefix(GameManager __instance) => Plugin.Instance?.StartRequested(__instance) ?? true; }
    [HarmonyPatch]
    internal static class TauntCooldown { internal static MethodBase TargetMethod() => NativeTargets.Taunt(); private static void Prefix(RatController __instance) { Plugin.Instance?.GenuineTaunt(__instance); } }
    [HarmonyPatch]
    internal static class OutputGuard
    {
        internal static MethodBase TargetMethod() => NativeTargets.Output();
        private static unsafe void Postfix(FMODVoicePlayback ____parent, IntPtr __0, uint __1)
        {
            RuntimeDiagnostics.Count(Metric.OutputHook);
            if (__0 == IntPtr.Zero) { RuntimeDiagnostics.Count(Metric.OutputNullBuffer); return; }
            var gate = Volatile.Read(ref Plugin.Gate);
            if (gate.Blocks(____parent))
            {
                new Span<float>(__0.ToPointer(), checked((int)__1)).Clear();
                RuntimeDiagnostics.Count(Metric.OutputSuppressed); RuntimeDiagnostics.Count(Metric.SuppressedSamples, __1);
            }
            else RuntimeDiagnostics.Count(gate.Protected ? Metric.OutputAllowed : Metric.OutputUnprotected);
        }
    }
}
