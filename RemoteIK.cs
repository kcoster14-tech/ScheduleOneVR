using System;
using System.Collections.Generic;
using HarmonyLib;
using RootMotion.FinalIK;
using ScheduleOne.AvatarFramework.Animation;
using UnityEngine;

namespace ScheduleOneVR
{
    // Only the visual solver of a verified peer is eligible. Never update
    // Player transforms, controller state, rig components or gameplay objects here.
    internal static class RemoteIK
    {
        sealed class Binding
        {
            internal ulong Steam;
            internal PeerLink.Peer Peer;
            internal BipedIK Solver;
        }

        static readonly Dictionary<IntPtr,Binding> targets = new Dictionary<IntPtr,Binding>();
        static bool faulted, first;

        internal static void Install(Harmony harmony)
        {
            var method = AccessTools.Method(typeof(BipedIK),nameof(BipedIK.UpdateSolver), Type.EmptyTypes);
            if (method == null || method.DeclaringType != typeof(BipedIK))
                throw new MissingMethodException("BipedIK.UpdateSolver");
            harmony.Patch(method, prefix:new HarmonyMethod(typeof(RemoteIK),nameof(Before)),
                finalizer:new HarmonyMethod(typeof(RemoteIK),nameof(After)));
        }

        internal static void Clear() => targets.Clear();

        internal static void Refresh(Dictionary<ulong,PeerLink.Peer> peers)
        {
            Clear();
            if (faulted) return;
            foreach (var pair in peers)
            {
                var peer = pair.Value;
                if (!peer.Current(pair.Key)) continue;
                var avatar = peer.AvatarOwner.Avatar;
                if (!avatar) continue;
                var ik = avatar.GetComponentInChildren<AvatarIKController>(true);
                var body = ik ? ik.BodyIK : null;
                if (!body || !body.transform.IsChildOf(avatar.transform)) continue;
                targets[body.Pointer] = new Binding { Steam=pair.Key, Peer=peer, Solver=body };
            }
        }

        struct Limb
        {
            IKSolverLimb solver;
            Vector3 pos;
            Quaternion rot;
            float positionWeight, rotationWeight;
            internal void Apply(IKSolverLimb arm, Vector3 value, Quaternion orientation, float weight)
            {
                if (arm == null || !arm.initiated || arm.target) return;
                pos = arm.IKPosition;
                rot = arm.IKRotation;
                positionWeight = arm.IKPositionWeight;
                rotationWeight = arm.IKRotationWeight;
                solver = arm;
                arm.IKPosition = value;
                arm.IKRotation = orientation;
                arm.IKPositionWeight = weight;
                arm.IKRotationWeight = weight * .65f;
            }
            internal void Restore()
            {
                if (solver == null) return;
                solver.IKPosition = pos;
                solver.IKRotation = rot;
                solver.IKPositionWeight = positionWeight;
                solver.IKRotationWeight = rotationWeight;
            }
        }

        sealed class Frame
        {
            internal Limb left, right;
            internal IKSolverLookAt gaze;
            internal Vector3 point;
            internal float weight, headWeight, bodyWeight;
            internal void Restore()
            {
                try { left.Restore(); }
                finally
                {
                    try { right.Restore(); }
                    finally
                    {
                        if (gaze != null)
                        {
                            gaze.IKPosition = point;
                            gaze.IKPositionWeight = weight;
                            gaze.headWeight = headWeight;
                            gaze.bodyWeight = bodyWeight;
                        }
                    }
                }
            }
        }

        static void Before(BipedIK __instance, out Frame __state)
        {
            __state = null;
            if (faulted || targets.Count == 0) return;
            try
            {
                if (!__instance || !targets.TryGetValue(__instance.Pointer,out var binding) ||
                    binding.Solver != __instance || !binding.Peer.Received ||
                    !binding.Peer.Current(binding.Steam) || !LocalPlayerScope.Current) return;
                var peer = binding.Peer;
                var p = peer.AvatarOwner;
                if (!p.Avatar || !__instance.transform.IsChildOf(p.Avatar.transform) ||
                    p.IsInVehicle || p.IsSleeping || p.IsRagdolled || p.IsUnconscious || p.IsSkating) return;
                var pose = peer.Pose;
                float age = Time.unscaledTime - pose.Arrived;
                if (age < 0 || age >= .35f) return;
                var solvers = __instance.solvers;
                if (solvers == null) return;
                float w = Mathf.Clamp01((.35f-age)/.15f);
                var root = p.transform;
                var f = __state = new Frame();
                f.left.Apply(solvers.leftHand,root.TransformPoint(pose.Left),root.rotation*pose.LeftRot,w);
                f.right.Apply(solvers.rightHand,root.TransformPoint(pose.Right),root.rotation*pose.RightRot,w);
                var gaze = solvers.lookAt;
                if (gaze != null && gaze.initiated && !gaze.target)
                {
                    f.point = gaze.IKPosition;
                    f.weight = gaze.IKPositionWeight;
                    f.headWeight = gaze.headWeight;
                    f.bodyWeight = gaze.bodyWeight;
                    f.gaze = gaze;
                    gaze.IKPosition = root.TransformPoint(pose.Head) + root.rotation * pose.Forward * 3f;
                    gaze.bodyWeight = 0;
                    gaze.headWeight = 1;
                    gaze.IKPositionWeight = w;
                }
                if (!first) { Game.Info("Remote VR pose reached the avatar solver."); first = true; }
            }
            catch (Exception e) { Disable(e); }
        }

        static void After(Frame __state)
        {
            try { __state?.Restore(); }
            catch (Exception e) { Disable(e); }
        }

        static void Disable(Exception error)
        {
            faulted = true;
            Clear();
            Game.Log?.Invoke("Remote visual IK disabled: " + error.Message);
        }
    }
}
