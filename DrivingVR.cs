using Il2CppInterop.Runtime.Attributes;
using ScheduleOne.Vehicles;
using UnityEngine;

namespace ScheduleOneVR
{
    public sealed class DrivingVR : MonoBehaviour
    {
        public DrivingVR(System.IntPtr ptr) : base(ptr) { }

        LandVehicle car;
        Vector3 position;
        Quaternion heading;
        bool ownsControls, oldBrake;
        float oldSteer, oldThrottle;
        internal bool Active => car;

        [HideFromIl2Cpp]
        void ReleaseControls()
        {
            if (ownsControls && car && car.overrideControls)
            {
                car.overrideControls = false;
                car.steerOverride = oldSteer;
                car.throttleOverride = oldThrottle;
                car.handbrakeOverride = oldBrake;
            }
            ownsControls = false;
        }

        [HideFromIl2Cpp]
        internal void ClearState()
        {
            ReleaseControls();
            car = null;
        }

        [HideFromIl2Cpp]
        internal void Input(VRHands hands, bool menu)
        {
            if (!car || car != Game.Vehicle || !car.LocalPlayerIsDriver || !hands.Left.Valid || !hands.Right.Valid ||
                menu || !Application.isFocused || Time.timeScale <= 0)
            {
                ReleaseControls();
                return;
            }
            if (!ownsControls)
            {
                if (car.overrideControls) return;
                oldSteer = car.steerOverride;
                oldThrottle = car.throttleOverride;
                oldBrake = car.handbrakeOverride;
                ownsControls = true;
            }
            float y = Axis(hands.Right.Stick.y);
            car.steerOverride = Axis(hands.Left.Stick.x);
            car.throttleOverride = Mathf.Max(0, y);
            car.handbrakeOverride = y < -.2f;
            car.overrideControls = true;
        }
        [HideFromIl2Cpp]
        static float Axis(float x) => Mathf.Sign(x)*Mathf.InverseLerp(.15f,1,Mathf.Abs(x));
        [HideFromIl2Cpp]
        internal void Read()
        {
            var next = Game.Vehicle;
            if (!next) { ClearState(); return; }
            bool first = car != next;
            if (first) ReleaseControls();
            car = next;
            var flat = Vector3.ProjectOnPlane(car.transform.forward,Vector3.up);
            var target = flat.sqrMagnitude>.001f ? Quaternion.LookRotation(flat) :
                (first ? Quaternion.identity : heading);
            float t = first ? 1 : 1-Mathf.Exp(-8*Time.unscaledDeltaTime);
            heading = first ? target : Quaternion.Slerp(heading,target,t);
            var p = car.transform.position + heading * new Vector3(0,2.35f,-5);
            position = first || (position-p).sqrMagnitude>100 ? p : Vector3.Lerp(position,p,t);
        }
        [HideFromIl2Cpp]
        internal void Follow(ref Vector3 p,ref Quaternion q)
        {
            p = position;
            q = heading;
        }
    }
}
