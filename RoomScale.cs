using ScheduleOne.PlayerScripts;
using UnityEngine;

namespace ScheduleOneVR
{
    internal sealed class RoomScale
    {
        Vector3 previousHead, previousBody;
        float trackingYaw, lastHeadYaw;
        bool initialized;
        int lastFrame = -1;

        internal void Reset()
        {
            initialized = false;
            LookSync.Clear();
        }

        internal static PlayerMovement Allowed(Player p, PlayerCamera view)
        {
            if (!LocalPlayerScope.PermitMotion(p) || !view || !Application.isFocused ||
                Time.timeScale <= 0 || !view.CanLook || view.ActiveUIElementCount > 0 ||
                view.FreeCamEnabled || view.ViewingAvatar || view.transformOverriden ||
                p.IsInVehicle || p.CurrentVehicle || p.IsSkating || p.IsSleeping || p.IsRagdolled ||
                p.IsArrested || p.IsTased || p.IsUnconscious || !PlayerMovement.InstanceExists) return null;
            var m = PlayerMovement.Instance;
            if (!m || !m.isActiveAndEnabled || m.Player != p || !m.CanMove ||
                m.IsOnLadder || m.IsRagdolled || m.CurrentVehicle || m.teleport || m.playerRotCoroutine != null)
                return null;
            var cc = m.Controller;
            if (!cc || !cc.enabled || !cc.gameObject.activeInHierarchy || cc != p.CharacterController ||
                !LocalPlayerScope.Belongs(cc, p)) return null;
            return m;
        }

        // Tracking-space yaw stays independent of the body that we rotate.
        // A blocked motion is consumed once, so walls do not store a future jump.
        internal Quaternion Step(Player p, PlayerMovement movement, Vector3 head,
                                 Quaternion rotation, float turn, float initialYaw)
        {
            var controller = movement.Controller;
            var forward = rotation * Vector3.forward;
            bool horizontal = forward.x * forward.x + forward.z * forward.z > .0025f;
            float headYaw = horizontal ? Mathf.Atan2(forward.x,forward.z) * Mathf.Rad2Deg : lastHeadYaw;
            float dt = Time.unscaledDeltaTime;
            var step = head - previousHead;
            step.y = 0;
            bool discontinuity = !initialized || dt <= 0 || dt > .12f ||
                (controller.transform.position - previousBody).sqrMagnitude > 1f ||
                step.sqrMagnitude > .09f || Time.frameCount != lastFrame + 1;
            if (discontinuity)
            {
                trackingYaw = initialYaw - headYaw;
                step = Vector3.zero;
                initialized = true;
            }
            previousHead = head;
            lastHeadYaw = headYaw;
            lastFrame = Time.frameCount;
            var worldStep = Quaternion.Euler(0, trackingYaw, 0) * Vector3.ClampMagnitude(step, 3f * dt);
            trackingYaw = Mathf.DeltaAngle(0, trackingYaw + turn);
            var basis = Quaternion.Euler(0, trackingYaw, 0);
            float target = trackingYaw + headYaw;
            if (horizontal && Mathf.Abs(Mathf.DeltaAngle(p.transform.eulerAngles.y, target)) > .15f)
                movement.SetRotation(Quaternion.Euler(0, target, 0));
            if (worldStep.sqrMagnitude > .00000001f && LocalPlayerScope.Matches(p) && controller.enabled)
                controller.Move(worldStep);
            previousBody = controller.transform.position;
            if (horizontal) LookSync.Record(basis * rotation);
            else LookSync.Clear();
            return basis;
        }
    }
}
