using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Dissonance;
using HarmonyLib;

namespace RatSpeak
{
    // Stores scalar activity metadata only. Native PCM is inspected in place, never retained.
    internal sealed class DecodedActivity
    {
        private sealed class Binding { internal ActivityMeter Meter = null!; internal int Active; internal RuntimeDiagnostics.DecoderStatus? Diagnostic; }
        private readonly ConditionalWeakTable<object, Binding> bindings = new ConditionalWeakTable<object, Binding>();
        private readonly ConcurrentDictionary<string, ActivityMeter> meters = new ConcurrentDictionary<string, ActivityMeter>(StringComparer.Ordinal);
        internal static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        internal void Prepare(object decoder, string name)
        {
            var meter = meters.GetOrAdd(name, _ => new ActivityMeter());
            meter.Reset();
            var binding = bindings.GetValue(decoder, _ => new Binding());
            binding.Meter = meter;
            System.Threading.Interlocked.Exchange(ref binding.Active, 0);
            binding.Diagnostic = RuntimeDiagnostics.DecoderPrepared(decoder, name);
        }
        internal void Read(object decoder, ArraySegment<float> samples)
        {
            if (bindings.TryGetValue(decoder, out var binding))
            {
                float mean = ActivityMeter.Mean(samples); double now = Now;
                binding.Meter.Observe(mean, now);
                RuntimeDiagnostics.DecodeObserved(mean, samples.Count);
                int active = binding.Meter.Active(now) ? 1 : 0;
                RuntimeDiagnostics.DecoderActivity(binding.Diagnostic, mean, samples.Count, active == 1);
                int prior = System.Threading.Interlocked.Exchange(ref binding.Active, active);
                if (active != prior) RuntimeDiagnostics.Count(active == 1 ? Metric.ActivityOn : Metric.ActivityOff);
            }
            else RuntimeDiagnostics.Count(Metric.DecoderUnbound);
        }
        internal bool Active(string name, double now) => meters.TryGetValue(name, out var meter) && meter.Active(now);
        internal void Reset() { foreach (var meter in meters.Values) meter.Reset(); RuntimeDiagnostics.Count(Metric.ActivityReset); }
    }
    [HarmonyPatch]
    internal static class DecoderPrepare
    {
        private static readonly FieldInfo Name = NativeTargets.SessionName();
        internal static MethodBase TargetMethod() => NativeTargets.PrepareDecoder();
        private static void Postfix(object __instance, object[] __args)
        {
            RuntimeDiagnostics.Count(Metric.DecoderPrepareHook);
            if (Name.GetValue(__args[0]) is string name) Plugin.Instance?.Decoded.Prepare(__instance, name);
        }
    }
    [HarmonyPatch]
    internal static class DecoderRead
    {
        internal static MethodBase TargetMethod() => NativeTargets.ReadDecoder();
        private static void Postfix(object __instance, ArraySegment<float> __0)
        {
            RuntimeDiagnostics.Count(Metric.DecoderReadHook);
            if (Plugin.Monitoring) Plugin.Instance?.Decoded.Read(__instance, __0);
            else RuntimeDiagnostics.Count(Metric.DecoderMonitoringOff);
        }
    }
}
