using System;
using System.Collections.Generic;

namespace RatSpeak
{
    internal enum Role { Unknown, Rat, Chef, Ghost }
    internal readonly struct Actor
    {
        internal readonly ulong Client, Object;
        internal readonly Role Role;
        internal Actor(ulong client, ulong obj, Role role) { Client = client; Object = obj; Role = role; }
        internal bool Same(Actor other) => Client == other.Client && Object == other.Object && Role == other.Role;
    }
    internal sealed class RoleHistory
    {
        private readonly Dictionary<ulong, (Actor Actor, double Since)> states = new Dictionary<ulong, (Actor, double)>();
        internal const double Grace = 2;
        internal void Observe(Actor actor, double now)
        {
            if (!states.TryGetValue(actor.Client, out var old) || !old.Actor.Same(actor)) states[actor.Client] = (actor, now);
        }
        internal bool Stable(Actor actor, double now) => actor.Role != Role.Unknown && states.TryGetValue(actor.Client, out var old) && old.Actor.Same(actor) && now - old.Since >= Grace;
        internal void Remove(ulong client) { states.Remove(client); }
        internal void Clear() { states.Clear(); }
    }
    internal static class VoicePolicy
    {
        internal static bool Applies(bool enabled, bool host, bool versus, bool bot, bool lobby) => enabled && host && versus && !bot && lobby;
        internal static bool ReadVoiceHeader(ArraySegment<byte> packet, out ushort sender)
        {
            sender = ushort.MaxValue;
            if (packet.Array == null || packet.Count < 3) return false;
            int p = packet.Offset;
            if (packet.Array[p] != 0x8B || packet.Array[p + 1] != 0xC7 || packet.Array[p + 2] != 2) return false;
            if (packet.Count >= 14) sender = (ushort)(packet.Array[p + 7] << 8 | packet.Array[p + 8]);
            return true;
        }
        internal static bool Allow(bool enabled, bool freeze, Role source, Role destination, bool sourceStable, bool destinationStable)
        {
            if (!enabled) return true;
            if (freeze || destination == Role.Unknown) return false;
            if (destination == Role.Rat || destination == Role.Ghost) return true;
            return destinationStable && sourceStable && (source == Role.Chef || source == Role.Ghost);
        }
        internal static ulong[] ChefTargets(IEnumerable<Actor> actors, RoleHistory history, double now, bool freeze)
        {
            if (freeze) return Array.Empty<ulong>();
            var ids = new HashSet<ulong>();
            foreach (var actor in actors) if (actor.Role == Role.Chef && history.Stable(actor, now)) ids.Add(actor.Client);
            var result = new ulong[ids.Count]; ids.CopyTo(result); return result;
        }
    }
    internal readonly struct VoiceIdentity
    {
        internal readonly ushort Id;
        internal readonly ulong Client;
        internal readonly string Name;
        internal VoiceIdentity(ushort id, ulong client, string name) { Id = id; Client = client; Name = name; }
        internal static bool Resolve(VoiceIdentity[] peers, ushort id, out VoiceIdentity identity)
        {
            identity = default; int count = 0;
            foreach (var peer in peers) if (peer.Id == id) { identity = peer; count++; }
            if (count != 1 || string.IsNullOrEmpty(identity.Name)) return false;
            count = 0;
            foreach (var peer in peers) if (peer.Name == identity.Name) count++;
            return count == 1;
        }
    }
    internal sealed class ActivityMeter
    {
        private readonly object sync = new object();
        private double since = double.NegativeInfinity, last = double.NegativeInfinity, observed = double.NegativeInfinity;
        private bool voice, qualified;
        internal void Observe(float mean, double now)
        {
            lock (sync)
            {
                if (float.IsNaN(mean) || float.IsInfinity(mean) || mean < 0) return;
                if (now - observed > 0.18) { since = now; voice = qualified = false; }
                observed = now;
                bool high = mean >= (voice ? 0.00125f : 0.0025f);
                if (high)
                {
                    if (!voice) since = now;
                    voice = true; last = now; if (now - since >= 0.06) qualified = true;
                }
                else if (!qualified || now - last > 0.20) { voice = qualified = false; since = double.NegativeInfinity; }
            }
        }
        internal bool Active(double now)
        {
            lock (sync) return voice && qualified && now - last <= 0.20 && now - observed <= 0.20;
        }
        internal void Reset() { lock (sync) { voice = qualified = false; since = last = observed = double.NegativeInfinity; } }
        internal static float Mean(ArraySegment<float> samples)
        {
            if (samples.Array == null || samples.Count == 0) return 0;
            double sum = 0;
            for (int i = samples.Offset; i < samples.Offset + samples.Count; i++) sum += Math.Abs(samples.Array[i]);
            return (float)(sum / samples.Count);
        }
    }
    internal sealed class CueCadence
    {
        internal double Next;
        internal bool Due(bool active, bool stable, double now) => active && stable && now >= Next;
        internal void Played(double now, double random) { Next = now + 0.9 + Math.Max(0, Math.Min(1, random)) * 0.7; }
        internal void Taunt(double now) { Next = Math.Max(Next, now + 1); }
    }
    internal sealed class RoundStartGate
    {
        internal bool Pending { get; private set; }
        internal double Due { get; private set; }
        private double permitUntil = double.NegativeInfinity;
        internal void Request(double now) { if (!Pending) { Pending = true; Due = now + RoleHistory.Grace; } }
        internal bool Replay(double now)
        {
            if (!Pending || now < Due) return false;
            Pending = false; permitUntil = now + 1; return true;
        }
        internal bool ConsumePermit(double now)
        {
            if (now > permitUntil) return false;
            permitUntil = double.NegativeInfinity; return true;
        }
        internal void Cancel() { Pending = false; permitUntil = double.NegativeInfinity; }
    }
}
