using System;
using System.Reflection;
using Dissonance;
using Dissonance.Integrations.FMOD_Playback;
using Dissonance.Integrations.Unity_NFGO;
using Unity.Netcode;

namespace RatSpeak
{
    internal static class NativeTargets
    {
        private const BindingFlags InstanceMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        internal static MethodInfo RequireMethod(Type type, string name, Type result, params Type[] parameters)
        {
            var method = type.GetMethod(name, InstanceMembers, null, parameters, null);
            if (method == null || method.IsStatic || method.IsGenericMethodDefinition || method.ReturnType != result)
                throw new MissingMethodException(type.FullName, name + " (exact instance signature)");
            var actual = method.GetParameters();
            if (actual.Length != parameters.Length) throw new MissingMethodException(type.FullName, name + " (parameter count)");
            for (int i = 0; i < actual.Length; i++)
                if (actual[i].ParameterType != parameters[i]) throw new MissingMethodException(type.FullName, name + " (exact parameter type)");
            return method;
        }
        internal static MethodBase Routing() => RequireMethod(typeof(NfgoCommsNetwork), "SendToClient", typeof(void),
            typeof(ArraySegment<byte>), typeof(NfgoConn), typeof(bool), typeof(NetworkManager));
        internal static MethodBase Tick() => RequireMethod(typeof(GameManager), "Update", typeof(void));
        internal static MethodBase Start() => RequireMethod(typeof(GameManager), "StartGameServerRpc", typeof(void));
        internal static MethodBase Taunt() => RequireMethod(typeof(RatController), "TauntClientRpc", typeof(void));
        internal static MethodBase Output()
        {
            var generator = typeof(FMODVoicePlayback).GetNestedType("AudioGenerator", BindingFlags.Public | BindingFlags.NonPublic)
                ?? throw new TypeLoadException("FMODVoicePlayback.AudioGenerator was not found (public/nonpublic).");
            var parent = generator.GetField("_parent", InstanceMembers);
            if (parent == null || parent.FieldType != typeof(FMODVoicePlayback))
                throw new MissingFieldException(generator.FullName, "_parent: FMODVoicePlayback");
            return RequireMethod(generator, "GetAudio", typeof(FMOD.RESULT), typeof(IntPtr), typeof(uint), typeof(uint));
        }
        internal static Type Decoder => typeof(DissonanceComms).Assembly.GetType("Dissonance.Audio.Playback.BufferedDecoder", true)!;
        internal static Type Session => typeof(DissonanceComms).Assembly.GetType("Dissonance.Audio.Playback.SessionContext", true)!;
        internal static FieldInfo SessionName()
        {
            var name = Session.GetField("PlayerName", InstanceMembers);
            if (name == null || name.FieldType != typeof(string)) throw new MissingFieldException(Session.FullName, "PlayerName: String");
            return name;
        }
        internal static MethodBase PrepareDecoder()
        {
            SessionName();
            return RequireMethod(Decoder, "Prepare", typeof(void), Session);
        }
        internal static MethodBase ReadDecoder() => RequireMethod(Decoder, "Read", typeof(bool), typeof(ArraySegment<float>));
    }
}
