using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;

namespace RatSpeak
{
    internal enum Metric
    {
        RoutingHook, RoutingNoInstance, RoutingDisabled, NonVoice, VoicePacket, MalformedVoice, PacketBadHeader, PacketBytes,
        ScopeBypass, HostObserverPass, RolePass, SuppressedFreeze, SuppressedUnknownRecipient,
        SuppressedUnstable, SuppressedRole, IdentityNoAdmin, IdentityMissingId, IdentityDuplicateId,
        IdentityDuplicateName, IdentityMissingName, IdentityMissingActor, IdentityResolved,
        DecoderPrepareHook, DecoderPrepared, DecoderReadHook, DecoderMonitoringOff, DecoderUnbound,
        DecodedSamples, ActivityOn, ActivityOff, ActivityReset, LocalMicObserved, LocalMicNotTransmitting, LocalSpeechActive,
        OutputHook, OutputNullBuffer, OutputUnprotected, OutputAllowed, OutputSuppressed, SuppressedSamples,
        CueTick, CueFreeze, CueWrongState, CueNoAdmin, CueNoChef, CueIdentityUnavailable, CueNotRat,
        CueUnstable, CueNoSpeech, CueCooldown, CueNoObservers, RpcAttempt, RpcTargets, RpcHostTarget,
        RpcReturned, RpcError, NativeTauntReceive, GenuineFTaunt, StartSendStage, StartScopeBypass,
        StartRequested, StartRepeated, StartWithheld, StartReplay, StartPermit, StartCancelled,
        PmPrepared, PmAbsent, PmAllowed, PmDeferred, Disconnected, EventsDropped, Count
    }

    // No audio/payload retention. Audio callbacks only touch fixed counters and a
    // fixed ring of numeric decoder/name-alias metadata; they never call a logger.
    internal static class RuntimeDiagnostics
    {
        private const int MaxEvents = 32, MaxStates = 64, MaxActors = 32, MaxBindings = 32, MaxLines = 24;
        private static readonly long[] counters = new long[(int)Metric.Count];
        private static readonly long[] packetKinds = new long[256];
        private static readonly string[] labels = Enum.GetNames(typeof(Metric));
        private static readonly Queue<string> events = new Queue<string>();
        private static readonly Dictionary<string, string> states = new Dictionary<string, string>(StringComparer.Ordinal);
        private static readonly Dictionary<ulong, ActorStatus> actors = new Dictionary<ulong, ActorStatus>();
        private static readonly DecoderStatus?[] bindings = new DecoderStatus?[MaxBindings];
        private static readonly ulong aliasSalt = unchecked((ulong)Guid.NewGuid().GetHashCode()) | 1;
        private static bool enabled;
        private static double interval = 5, next;
        private static int bindingCursor, peakMean, peakLocal, actorReportCursor, bindingReportCursor;
        internal sealed class DecoderStatus
        {
            internal readonly int Decoder;
            internal readonly ulong Voice;
            internal long Reads, Samples, LastTicks;
            internal int Peak, Active;
            internal DecoderStatus(int decoder, ulong voice) { Decoder = decoder; Voice = voice; }
        }
        private sealed class ActorStatus
        {
            internal Actor Actor;
            internal int Matches;
            internal bool Stable;
            internal double Since;
            internal string Controller = "none";
        }
        internal static bool Enabled => Volatile.Read(ref enabled);
        internal static void Configure(bool value, double seconds)
        {
            interval = double.IsNaN(seconds) || double.IsInfinity(seconds) ? 5 : Math.Max(2, Math.Min(30, seconds));
            if (Enabled == value) return;
            Volatile.Write(ref enabled, value);
            next = 0;
            if (!value) { events.Clear(); states.Clear(); actors.Clear(); for (int i = 0; i < bindings.Length; i++) Volatile.Write(ref bindings[i], null); }
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void Count(Metric metric, long amount = 1)
        { if (Enabled) Interlocked.Add(ref counters[(int)metric], amount); }
        internal static ulong VoiceAlias(string name)
        {
            ulong hash = 1469598103934665603UL ^ aliasSalt;
            for (int i = 0; i < Math.Min(256, name.Length); i++) hash = unchecked((hash ^ name[i]) * 1099511628211UL);
            return hash;
        }
        internal static string Alias(string name) => "v" + VoiceAlias(name).ToString("x16", CultureInfo.InvariantCulture);
        internal static DecoderStatus? DecoderPrepared(object decoder, string name)
        {
            if (!Enabled) return null;
            Count(Metric.DecoderPrepared);
            int slot = Interlocked.Increment(ref bindingCursor) & (MaxBindings - 1);
            var status = new DecoderStatus(RuntimeHelpers.GetHashCode(decoder), VoiceAlias(name));
            Volatile.Write(ref bindings[slot], status);
            return status;
        }
        internal static void DecoderActivity(DecoderStatus? status, float mean, int samples, bool active)
        {
            if (!Enabled || status == null) return;
            Interlocked.Increment(ref status.Reads); Interlocked.Add(ref status.Samples, samples);
            Interlocked.Exchange(ref status.LastTicks, System.Diagnostics.Stopwatch.GetTimestamp());
            Volatile.Write(ref status.Active, active ? 1 : 0);
            if (float.IsNaN(mean) || float.IsInfinity(mean) || mean < 0) return;
            int scaled = (int)(Math.Min(1, mean) * 1000000), prior = Volatile.Read(ref status.Peak);
            while (scaled > prior)
            {
                int actual = Interlocked.CompareExchange(ref status.Peak, scaled, prior);
                if (actual == prior) break;
                prior = actual;
            }
        }
        internal static void PacketHeader(int kind, int length)
        {
            if (!Enabled) return;
            Count(Metric.PacketBytes, length);
            if (kind < 0) Count(Metric.PacketBadHeader);
            else Interlocked.Increment(ref packetKinds[kind & 255]);
        }
        internal static void LocalActivity(float amplitude, bool speaking)
        {
            if (!Enabled) return;
            if (speaking) Count(Metric.LocalSpeechActive);
            if (float.IsNaN(amplitude) || float.IsInfinity(amplitude) || amplitude < 0) return;
            int scaled = (int)(Math.Min(1, amplitude) * 1000000), prior = Volatile.Read(ref peakLocal);
            while (scaled > prior)
            {
                int actual = Interlocked.CompareExchange(ref peakLocal, scaled, prior);
                if (actual == prior) break;
                prior = actual;
            }
        }
        internal static void DecodeObserved(float mean, int samples)
        {
            if (!Enabled) return;
            Count(Metric.DecodedSamples, samples);
            if (float.IsNaN(mean) || float.IsInfinity(mean) || mean < 0) return;
            int scaled = (int)(Math.Min(1, mean) * 1000000);
            int prior = Volatile.Read(ref peakMean);
            while (scaled > prior)
            {
                int actual = Interlocked.CompareExchange(ref peakMean, scaled, prior);
                if (actual == prior) break;
                prior = actual;
            }
        }
        // Main-thread-only metadata below. State/event cardinality and log volume
        // are fixed limits even if identities or connections churn maliciously.
        internal static void Event(string message)
        {
            if (!Enabled) return;
            if (events.Count >= MaxEvents) { Count(Metric.EventsDropped); return; }
            events.Enqueue(message.Length <= 600 ? message : message.Substring(0, 600));
        }
        internal static void State(string key, string value)
        {
            if (!Enabled) return;
            if (states.TryGetValue(key, out var previous) && previous == value) return;
            if (!states.ContainsKey(key) && states.Count >= MaxStates) { Count(Metric.EventsDropped); return; }
            states[key] = value;
            Event(key + ": " + value);
        }
        internal static void Actor(Actor actor, int matches, bool stable, double now, string controller)
        {
            if (!Enabled) return;
            if (!actors.TryGetValue(actor.Client, out var status))
            {
                if (actors.Count >= MaxActors) return;
                actors[actor.Client] = status = new ActorStatus { Actor = actor, Since = now };
            }
            if (!status.Actor.Same(actor)) { status.Actor = actor; status.Since = now; }
            status.Matches = matches; status.Stable = stable; status.Controller = controller;
        }
        internal static void ResetActors() { if (Enabled) actors.Clear(); }
        internal static void RemoveActor(ulong client) { if (Enabled) actors.Remove(client); }
        internal static void Report(double now, Func<string> scope, Action<string> log)
        {
            if (!Enabled || now < next) return;
            next = now + interval;
            int lines = 0;
            Action<string> emit = value => { if (lines++ < MaxLines) log("[RatSpeak diag] " + value); };
            emit("scope " + scope());
            var text = new StringBuilder("window");
            for (int i = 0; i < counters.Length; i++)
            {
                text.Append(' ').Append(labels[i]).Append('=').Append(Interlocked.Exchange(ref counters[i], 0));
                if ((i + 1) % 12 == 0) { emit(text.ToString()); text.Clear().Append("window"); }
            }
            if (text.Length > 6) emit(text.ToString());
            emit("decodedMeanPeak=" + (Interlocked.Exchange(ref peakMean, 0) / 1000000.0).ToString("F6", CultureInfo.InvariantCulture) +
                "; localAmplitudePeak=" + (Interlocked.Exchange(ref peakLocal, 0) / 1000000.0).ToString("F6", CultureInfo.InvariantCulture) + "; periodSeconds=" + interval.ToString(CultureInfo.InvariantCulture));
            text.Clear().Append("packetMessageTypes");
            for (int i = 0, shown = 0; i < packetKinds.Length; i++)
            {
                long count = Interlocked.Exchange(ref packetKinds[i], 0);
                if (count != 0 && shown++ < 16) text.Append(' ').Append(i).Append('=').Append(count);
            }
            emit(text.ToString());
            var actorWindow = new List<KeyValuePair<ulong, ActorStatus>>(actors);
            for (int i = 0; i < actorWindow.Count && lines < 16; i++)
            {
                actorReportCursor %= actorWindow.Count;
                var pair = actorWindow[actorReportCursor]; actorReportCursor = (actorReportCursor + 1) % actorWindow.Count;
                var a = pair.Value;
                emit("actor client=" + pair.Key + "; object=" + a.Actor.Object + "; controller=" + a.Controller + "; role=" + a.Actor.Role + "; controllerMatches=" + a.Matches +
                    "; stable=" + a.Stable + "; observedAge=" + Math.Max(0, now - a.Since).ToString("F2", CultureInfo.InvariantCulture));
            }
            for (int i = 0, shown = 0; i < bindings.Length && shown < 3 && lines < 19; i++)
            {
                int slot = bindingReportCursor++ & (MaxBindings - 1);
                var binding = Volatile.Read(ref bindings[slot]);
                if (binding == null) continue;
                long ticks = Interlocked.Read(ref binding.LastTicks);
                emit("decoder=" + binding.Decoder + "; voiceAlias=v" + binding.Voice.ToString("x16", CultureInfo.InvariantCulture) +
                    "; reads=" + Interlocked.Exchange(ref binding.Reads, 0) + "; samples=" + Interlocked.Exchange(ref binding.Samples, 0) +
                    "; meanPeak=" + (Interlocked.Exchange(ref binding.Peak, 0) / 1000000.0).ToString("F6", CultureInfo.InvariantCulture) +
                    "; lastActive=" + (Volatile.Read(ref binding.Active) == 1) + "; age=" + (ticks == 0 ? "never" :
                        Math.Max(0, now - ticks / (double)System.Diagnostics.Stopwatch.Frequency).ToString("F2", CultureInfo.InvariantCulture))); shown++;
            }
            while (events.Count > 0 && lines < MaxLines) emit("event " + events.Dequeue());
        }
        internal static long CounterForTest(Metric metric) => Interlocked.Read(ref counters[(int)metric]);
        internal static int EventCapacity => MaxEvents;
        internal static int StateCapacity => MaxStates;
        internal static int ActorCapacity => MaxActors;
        internal static int BindingCapacity => MaxBindings;
    }
}
