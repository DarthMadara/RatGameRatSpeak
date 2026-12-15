using System;
using System.Reflection;
using HarmonyLib;
using Unity.Netcode;

namespace RatSpeak
{
    internal static class NativeTaunt
    {
        internal const uint RpcId = 267742150;
        private delegate FastBufferWriter Begin(NetworkBehaviour behaviour, uint id, ClientRpcParams parameters, RpcDelivery delivery);
        private delegate void End(NetworkBehaviour behaviour, ref FastBufferWriter writer, uint id, ClientRpcParams parameters, RpcDelivery delivery);
        private static Begin begin = null!;
        private static End end = null!;
        internal static readonly FieldInfo Stage = typeof(NetworkBehaviour).GetField("__rpc_exec_stage", BindingFlags.Instance | BindingFlags.NonPublic)!;
        internal static void Initialize()
        {
            begin = (Begin)Delegate.CreateDelegate(typeof(Begin), typeof(NetworkBehaviour).GetMethod("__beginSendClientRpc", BindingFlags.Instance | BindingFlags.NonPublic)!);
            end = (End)Delegate.CreateDelegate(typeof(End), typeof(NetworkBehaviour).GetMethod("__endSendClientRpc", BindingFlags.Instance | BindingFlags.NonPublic)!);
        }
        internal static void Send(RatController rat, ulong[] chefs)
        {
            if (chefs.Length == 0) return;
            // The existing receiver handler needs no parameters. NGO supplies this rat's object/behaviour IDs.
            var parameters = new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = chefs } };
            var writer = begin(rat, RpcId, parameters, RpcDelivery.Reliable);
            // Native __endSendClientRpc owns/disposes the writer and handles host-local targeted delivery.
            end(rat, ref writer, RpcId, parameters, RpcDelivery.Reliable);
        }
    }
}
