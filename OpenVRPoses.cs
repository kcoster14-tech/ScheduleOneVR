using System;
using System.Runtime.InteropServices;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.XR;

namespace ScheduleOneVR
{
    internal static partial class OpenVRButtons
    {
        // TrackedDevicePose_t in Valve's Windows x64 IVRSystem_022.
        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        struct DevicePose
        {
            public float m0,m1,m2,m3,m4,m5,m6,m7,m8,m9,m10,m11;
            public float vx,vy,vz,wx,wy,wz;
            public int result;
            public byte valid, connected;
            public ushort padding;

            internal bool Decode(out Vector3 position, out Quaternion rotation)
            {
                position = new Vector3(m3, m7, -m11);
                rotation = Quaternion.identity;
                if (connected == 0 || valid == 0 || result != 200 || !float.IsFinite(position.sqrMagnitude))
                    return false;
                // Reflect Z on both sides of the rotation matrix for Unity's handedness.
                var right = new Vector3(m0,m4,-m8);
                var up = new Vector3(m1,m5,-m9);
                var forward = new Vector3(-m2,-m6,m10);
                if (!(Mathf.Abs(right.sqrMagnitude - 1) < .02f &&
                      Mathf.Abs(up.sqrMagnitude - 1) < .02f &&
                      Mathf.Abs(forward.sqrMagnitude - 1) < .02f &&
                      Vector3.Dot(Vector3.Cross(right,up),forward) > .98f)) return false;
                rotation = Quaternion.LookRotation(forward,up);
                return true;
            }
        }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate void ReadPoses(int space, float predictedSeconds,
            [In, Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 3)] DevicePose[] buffer, uint count);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate int DeviceClass(uint id);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate int TrackingSpace();
        static ReadPoses poses;
        static DeviceClass deviceClass;
        static TrackingSpace space;
        static readonly DevicePose[] frame = new DevicePose[64];
        static uint leftId, rightId;
        static bool aligned, warnedPose;
        static Quaternion toUnity;
        static Vector3 nativeHead, unityHead;
        static float retryPose;
        internal static bool NoControllers { get; private set; }

        static void ResetPoses()
        {
            aligned = warnedPose = NoControllers = false;
            poses = null;
            deviceClass = null;
            space = null;
            retryPose = 0;
        }

        // Sample both hands and the HMD at the same time. No WaitGetPoses or second VR_Init.
        internal static void SamplePoses(Vector3 head, Quaternion rotation, ManualLogSource log)
        {
            aligned = NoControllers = false;
            leftId = rightId = uint.MaxValue;
            float now = Time.unscaledTime;
            if (now < retryPose) return;
            try
            {
                if (!Connect(now)) return;
                if (space == null)
                {
                    if (Marshal.SizeOf<DevicePose>() != 80 ||
                        Marshal.OffsetOf<DevicePose>(nameof(DevicePose.valid)).ToInt32() != 76)
                        throw new InvalidOperationException("Invalid TrackedDevicePose_t layout.");
                    int error = 0;
                    var table = VR_GetGenericInterface("FnTable:IVRCompositor_026", ref error);
                    if (error != 0 || table == IntPtr.Zero)
                        throw new InvalidOperationException($"No OpenVR tracking space ({error}).");
                    space = Slot<TrackingSpace>(table, 1);
                }
                leftId = index(1);
                rightId = index(2);
                Array.Clear(frame, 0, frame.Length);
                poses(space(), 0f, frame, (uint)frame.Length);
                NoControllers = leftId == uint.MaxValue && rightId == uint.MaxValue;
                if (NoControllers)
                    for (uint i = 1; i < frame.Length; ++i)
                        if (frame[i].connected != 0 && deviceClass(i) == 2) { NoControllers = false; break; }
                if (!frame[0].Decode(out nativeHead, out var nativeRotation)) return;
                unityHead = head;
                toUnity = rotation * Quaternion.Inverse(nativeRotation);
                aligned = true;
            }
            catch (Exception e)
            {
                NoControllers = false;
                retryPose = now + 2f;
                if (!warnedPose) log.LogWarning("OpenVR controller poses unavailable: " + e.Message);
                warnedPose = true;
            }
        }

        internal static bool TryPose(XRNode node, out Vector3 p, out Quaternion q, out uint id)
        {
            p = default;
            q = Quaternion.identity;
            id = node == XRNode.LeftHand ? leftId : rightId;
            if (!aligned || id == 0 || id >= frame.Length || leftId == rightId ||
                deviceClass(id) != 2 || !frame[id].Decode(out var raw, out var rot) ||
                raw.sqrMagnitude < .000001f) return false;
            p = unityHead + toUnity * (raw - nativeHead);
            q = toUnity * rot;
            return true;
        }
    }
}
