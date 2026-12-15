using System;
using FishNet.Component.Transforming;
using ScheduleOne.Networking;
using HarmonyLib;
using ScheduleOne.PlayerScripts;
using UnityEngine;

namespace ScheduleOneVR
{
    // Re-read Local before using a singleton and invalidate cached components on rebind.
    internal static class LocalPlayerScope
    {
        static IntPtr owner;
        internal static Player Resolve()
        {
            var p = Player.Local;
            return p && p.isActiveAndEnabled && p.IsSpawned && p.IsClientInitialized &&
                p.IsLocalPlayer && p.IsOwner ? p : null;
        }

        static NetworkTransform network;
        internal static bool PermitMotion(Player p)
        {
            if (!Matches(p)) return false;
            if (network)
                return network.IsSpawned && Belongs(network,p) && network.isActiveAndEnabled && network.IsOwner &&
                    (network._clientAuthoritative || p.IsServerInitialized) &&
                    network._synchronizePosition && network._synchronizeRotation;
            // Some prefabs use a different replication strategy. Do not guess
            // authority in a shared session when the expected component is absent.
            return Solo;
        }

        internal static bool Matches(Player p) =>
            p && owner != IntPtr.Zero && owner == p.Pointer && Resolve() == p;

        internal static Player Current
        {
            get
            {
                var p = Resolve();
                return p && p.Pointer == owner ? p : null;
            }
        }

        internal static bool Changed(Player next) =>
            owner != (next ? next.Pointer : IntPtr.Zero);

        internal static void Bind(Player p)
        {
            owner = p ? p.Pointer : IntPtr.Zero;
            network = p ? p.GetComponent<NetworkTransform>() : null;
            if (p && !network && p.CharacterController)
                network = p.CharacterController.GetComponent<NetworkTransform>();
            if (p && network)
                Game.Info($"Local NetworkTransform clientAuthority={network._clientAuthoritative} position={network._synchronizePosition} rotation={network._synchronizeRotation}");
            else if (p) Game.Log("No NetworkTransform on player/controller. Shared-session VR body motion disabled.");
            LookSync.Clear();
        }

        internal static bool Belongs(Component value, Player p)
        {
            if (!p || !value) return false;
            return value.GetComponentInParent<Player>() == p;
        }

        internal static bool Solo
        {
            get
            {
                var p = Current;
                if (!p) return false;
                if (Lobby.InstanceExists)
                {
                    var lobby = Lobby.Instance;
                    if (lobby && lobby.IsInLobby && lobby.PlayerCount != 1) return false;
                }
                var players = Player.PlayerList;
                return players != null && players.Count == 1 && players[0] == p;
            }
        }
    }

    // Substitute at the original game's send cadence. Never call the setter,
    // generated writers, RPC handlers or sync-variable backing fields ourselves.
    internal static class LookSync
    {
        static int frame = -1;
        static Quaternion look;
        static float sampled;
        static bool warned, confirmed;

        internal static void Install(Harmony harmony)
        {
            try
            {
                var setter = AccessTools.PropertySetter(typeof(Player), nameof(Player.CameraRotation));
                if (setter == null || setter.IsStatic || setter.GetParameters().Length != 1 ||
                    setter.GetParameters()[0].ParameterType != typeof(Quaternion))
                    throw new MissingMethodException("Player.CameraRotation setter");
                harmony.Patch(setter, prefix: new HarmonyMethod(typeof(LookSync), nameof(BeforeSend)));
            }
            catch (Exception ex) { Game.Log("VR look hook unavailable. Keeping normal look updates. " + ex); }
        }

        internal static void Clear() => frame = -1;

        internal static void Record(Quaternion rotation)
        {
            var forward = rotation * Vector3.forward;
            if (!float.IsFinite(forward.sqrMagnitude) || forward.sqrMagnitude < .9f) { Clear(); return; }
            // Send gaze without applying a physical head roll to the desktop avatar.
            look = Quaternion.LookRotation(forward, Vector3.up);
            sampled = Time.unscaledTime;
            frame = Time.frameCount;
        }

        static void BeforeSend(Player __instance, ref Quaternion __0)
        {
            try
            {
                if (frame < 0 || Time.frameCount - frame > 1 || Time.unscaledTime - sampled > .1f ||
                    !Application.isFocused || Time.timeScale <= 0 || !LocalPlayerScope.Matches(__instance) ||
                    __instance.IsInVehicle || __instance.IsRagdolled || __instance.IsSleeping) return;
                __0 = look;
                if (!confirmed)
                {
                    confirmed = true;
                    Game.Info?.Invoke("Observed a local CameraRotation update with the tracked gaze.");
                }
            }
            catch (Exception error)
            {
                Clear();
                if (!warned) Game.Log?.Invoke("Leaving the original camera update intact. " + error.Message);
                warned = true;
            }
        }
    }
}
