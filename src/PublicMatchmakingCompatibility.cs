using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace RatSpeak
{
    // HarmonyX runs every prefix even after another prefix withholds the original.
    // PM must not commit its Starting phase for a round that our drain postponed.
    // This optional bridge targets only the audited dev.5/release helper, not its settings
    // or native admission guards. It is absent when PM is not installed.
    [HarmonyPatch]
    internal static class PublicMatchmakingCompatibility
    {
        private static MethodBase target = null!;

        internal static bool Prepare()
        {
            var assembly = AppDomain.CurrentDomain.GetAssemblies()
                .SingleOrDefault(a => a.GetName().Name == "RatGamePublicMatchmaking");
            if (assembly == null) { RuntimeDiagnostics.Count(Metric.PmAbsent); return false; }
            if (assembly.ManifestModule.ModuleVersionId != new Guid("2dc2e9eb-b3fb-440e-9665-a8f7dc133bce") &&
                assembly.ManifestModule.ModuleVersionId != new Guid("8c316533-959f-4a40-9ef2-b73cd97bd556"))
                throw new NotSupportedException("Rat Speak 0.1.0 requires audited Public Matchmaking 0.3.0 or dev.5 when co-loaded.");
            target = NativeTargets.RequireMethod(assembly.GetType("RatGamePublicMatchmaking.Plugin", true)!, "BeforeMatchStart", typeof(void), typeof(GameManager));
            RuntimeDiagnostics.Count(Metric.PmPrepared);
            return true;
        }

        internal static MethodBase TargetMethod() => target;
        private static bool Prefix()
        {
            bool allow = Plugin.AllowPublicMatchStart;
            RuntimeDiagnostics.Count(allow ? Metric.PmAllowed : Metric.PmDeferred);
            return allow;
        }
        internal static string Snapshot()
        {
            if (target == null) return "absent";
            try
            {
                var type = target.DeclaringType!;
                var flags = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                var instance = type.GetField("Instance", flags)!.GetValue(null);
                return instance == null ? "inactive" : "phase=" + type.GetField("hostPhase", flags)!.GetValue(instance) +
                    ",lobbyLoadConfirmed=" + type.GetField("lobbyLoadConfirmed", flags)!.GetValue(instance);
            }
            catch (Exception e) { return "snapshot-unavailable:" + e.GetType().Name; }
        }
    }
}
