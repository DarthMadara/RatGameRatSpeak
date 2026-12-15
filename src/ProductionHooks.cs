using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace RatSpeak
{
    internal sealed class RequiredHook
    {
        internal readonly MethodBase Target;
        internal readonly MethodInfo Patch;
        internal readonly bool Prefix;
        internal RequiredHook(MethodBase target, Type patch, bool prefix)
        {
            Target = target;
            Prefix = prefix;
            Patch = patch.GetMethod(prefix ? "Prefix" : "Postfix", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly)
                ?? throw new MissingMethodException(patch.FullName, prefix ? "Prefix" : "Postfix");
        }
    }
    internal static class ProductionHooks
    {
        // These are the actual selectors consumed by Harmony, not equivalent test lookups.
        internal static RequiredHook[] Resolve()
        {
            var hooks = new List<RequiredHook>
            {
                new RequiredHook(HostRouting.TargetMethod(), typeof(HostRouting), true),
                new RequiredHook(HostTick.TargetMethod(), typeof(HostTick), false),
                new RequiredHook(StartDrain.TargetMethod(), typeof(StartDrain), true),
                new RequiredHook(TauntCooldown.TargetMethod(), typeof(TauntCooldown), true),
                new RequiredHook(OutputGuard.TargetMethod(), typeof(OutputGuard), false),
                new RequiredHook(DecoderPrepare.TargetMethod(), typeof(DecoderPrepare), false),
                new RequiredHook(DecoderRead.TargetMethod(), typeof(DecoderRead), false)
            };
            if (PublicMatchmakingCompatibility.Prepare())
                hooks.Add(new RequiredHook(PublicMatchmakingCompatibility.TargetMethod(), typeof(PublicMatchmakingCompatibility), true));
            return hooks.ToArray();
        }
        internal static int Install(Harmony harmony, Action<string> trace)
        {
            try
            {
                foreach (var hook in Resolve()) trace("selector=" + hook.Patch.DeclaringType!.Name + "; target=" + hook.Target);
                harmony.PatchAll(typeof(Plugin).Assembly);
                return Verify(harmony.Id, trace);
            }
            catch (Exception original)
            {
                try { Cleanup(harmony); }
                catch (Exception cleanup) { throw new AggregateException("Rat Speak initialization and cleanup failed.", original, cleanup); }
                throw;
            }
        }
        internal static void Cleanup(Harmony harmony)
        {
            harmony.UnpatchSelf();
            if (OwnedCount(harmony.Id) != 0) throw new InvalidOperationException("Rat Speak hooks remain after cleanup.");
        }
        internal static int Verify(string owner, Action<string> trace)
        {
            var hooks = Resolve();
            foreach (var hook in hooks)
            {
                var info = Harmony.GetPatchInfo(hook.Target);
                var patches = hook.Prefix ? info?.Prefixes : info?.Postfixes;
                if (patches == null || !patches.Any(p => p.owner == owner && p.PatchMethod == hook.Patch))
                    throw new InvalidOperationException("Required hook was not registered under " + owner + ": " + hook.Patch.DeclaringType!.Name);
                trace("registered=" + hook.Patch.DeclaringType!.Name + "; owner=" + owner + "; target=" + hook.Target);
            }
            return hooks.Length;
        }
        internal static int OwnedCount(string owner) => Harmony.GetAllPatchedMethods().Count(m =>
        {
            var p = Harmony.GetPatchInfo(m);
            return p != null && p.Prefixes.Concat(p.Postfixes).Concat(p.Transpilers).Concat(p.Finalizers).Any(x => x.owner == owner);
        });
    }
}
