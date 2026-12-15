using System;
using HarmonyLib;
using ScheduleOne;
using ScheduleOne.PlayerScripts;
using UnityEngine;

namespace ScheduleOneVR
{
    // One LateUpdate sample feeds the next movement tick, including any fixed steps.
    internal static class StickMovement
    {
        static int frame = -1;
        static float sampled;
        static Vector2 axis;
        static bool sprint, reported, sprintReported, warned;
        static IntPtr owner;

        internal static void Install(Harmony patches)
        {
            foreach (var name in new[] { "Update", "FixedUpdate", "Move", "UpdateHorizontalAxis", "UpdateVerticalAxis" })
            {
                try
                {
                    var method = AccessTools.Method(typeof(PlayerMovement), name, Type.EmptyTypes);
                    if (method == null) throw new MissingMethodException(name);
                    if (name.EndsWith("Axis"))
                        patches.Patch(method, postfix: new HarmonyMethod(typeof(StickMovement),
                            name == "UpdateHorizontalAxis" ? nameof(Horizontal) : nameof(Vertical)));
                    else
                        patches.Patch(method, prefix: new HarmonyMethod(typeof(StickMovement), nameof(Begin)),
                            postfix: new HarmonyMethod(typeof(StickMovement), nameof(End)));
                    Game.Info("VR movement hook installed on PlayerMovement." + name);
                }
                catch (Exception e) { Game.Log("Movement hook unavailable " + name + " " + e.Message); }
            }
        }

        internal static void Clear() { frame = -1; owner = IntPtr.Zero; sprint = false; axis = default; }

        internal static void Sample(Hand left, bool busy)
        {
            Clear();
            if (busy || left == null || !left.Valid || !float.IsFinite(left.Stick.sqrMagnitude)) return;
            float magnitude = left.Stick.magnitude;
            const float dead = .16f;
            if (magnitude <= dead) return;
            var p = LocalPlayerScope.Current;
            if (!p) return;
            axis = left.Stick * (Mathf.Clamp01((magnitude - dead) / (1f - dead)) / magnitude);
            sprint = left.StickClick;
            owner = p.Pointer;
            sampled = Time.unscaledTime;
            frame = Time.frameCount;
        }

        static bool Active(PlayerMovement m)
        {
            if (frame < 0 || Time.frameCount - frame > 1 || Time.unscaledTime - sampled > .15f ||
                !Application.isFocused || Time.timeScale <= 0 || !m || !m.isActiveAndEnabled) return false;
            var p = LocalPlayerScope.Current;
            if (!p || p.Pointer != owner || m.Player != p || !m.CanMove || m.IsOnLadder ||
                m.IsRagdolled || m.CurrentVehicle || m.teleport || p.IsInVehicle || p.IsSkating ||
                p.IsSleeping || p.IsArrested || p.IsTased || p.IsUnconscious || p.IsRagdolled) return false;
            var view = Game.View;
            return view && view.ActiveUIElementCount == 0 && !view.FreeCamEnabled &&
                !view.ViewingAvatar && !view.transformOverriden;
        }

        // Only lend the stick to the local movement call. Nested Move calls save
        // and restore the outer sample. Desktop input remains available at rest.
        struct Saved
        {
            internal Vector2 Motion;
            internal bool Applied, AddedSprint;
        }

        static void Begin(PlayerMovement __instance, out Saved __state)
        {
            __state = default;
            try
            {
                if (!Active(__instance)) return;
                __state.Motion = GameInput.MotionAxis;
                __state.Applied = true;
                GameInput.MotionAxis = axis;
                if (sprint && !__instance.ForceSprint)
                {
                    __state.AddedSprint = true;
                    __instance.ForceSprint = true;
                    if (!sprintReported) Game.Info("VR sprint request applied.");
                    sprintReported = true;
                }
                if (!reported) Game.Info($"VR movement applied X={axis.x:F2} Y={axis.y:F2}");
                reported = true;
            }
            catch (Exception e) { Warn(e); }
        }

        static void End(PlayerMovement __instance, Saved __state)
        {
            if (!__state.Applied) return;
            try { GameInput.MotionAxis = __state.Motion; }
            catch (Exception e) { Warn(e); }
            try { if (__state.AddedSprint && __instance) __instance.ForceSprint = false; }
            catch (Exception e) { Warn(e); }
        }

        static void Horizontal(PlayerMovement __instance)
        {
            try { if (Active(__instance)) __instance.horizontalAxis = axis.x; }
            catch (Exception e) { Warn(e); }
        }

        static void Vertical(PlayerMovement __instance)
        {
            try { if (Active(__instance)) __instance.verticalAxis = axis.y; }
            catch (Exception e) { Warn(e); }
        }

        static void Warn(Exception e)
        {
            Clear();
            if (!warned) Game.Log?.Invoke("VR movement input unavailable " + e.Message);
            warned = true;
        }
    }
}
