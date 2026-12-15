using System;
using System.Runtime.InteropServices;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.XR;

namespace ScheduleOneVR
{
    // Borrow the provider's active IVRSystem. Never initialize or shut down SteamVR here.
    internal static partial class OpenVRButtons
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern IntPtr GetModuleHandleW(string name);
        [DllImport("openvr_api.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        static extern uint VR_GetInitToken();
        [DllImport("openvr_api.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        static extern IntPtr VR_GetGenericInterface([MarshalAs(UnmanagedType.LPStr)] string name, ref int error);

        [StructLayout(LayoutKind.Sequential)]
        internal struct Axis { internal float X, Y; }
        // Windows x64 layout. Packet at 0, pressed at 8, touched at 16, axes at 24.
        [StructLayout(LayoutKind.Sequential, Pack = 8)]
        internal struct State
        {
            internal uint Packet;
            internal ulong Pressed, Touched;
            internal Axis A0, A1, A2, A3, A4;
            internal Axis At(int i) => i switch
            {
                0 => A0, 1 => A1, 2 => A2, 3 => A3, 4 => A4, _ => default
            };
            internal bool Button(int bit) => (Pressed & (1UL << bit)) != 0;
        }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate uint RoleIndex(int role);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate int Property(uint device, int property, ref int error);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        [return: MarshalAs(UnmanagedType.I1)]
        delegate bool ReadState(uint device, ref State state, uint size);
        static RoleIndex index;
        static Property property;
        static ReadState read;
        static uint token;
        static float retry;
        static bool warned;

        static T Slot<T>(IntPtr table, int slot) where T : Delegate =>
            Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(table, slot * IntPtr.Size));

        internal static void Reset()
        {
            ResetPoses();
            read = null;
            property = null;
            index = null;
            retry = 0;
            warned = false;
            left.Clear();
            right.Clear();
        }

        static bool Connect(float now)
        {
            if (now < retry) return false;
            if (IntPtr.Size != 8 || Marshal.SizeOf<State>() != 64 ||
                GetModuleHandleW("openvr_api.dll") == IntPtr.Zero)
                throw new InvalidOperationException("Expected the active Windows x64 OpenVR provider.");
            uint current = VR_GetInitToken();
            if (read != null && current == token) return true;
            read = null;
            left.Clear();
            right.Clear();
            int error = 0;
            var table = VR_GetGenericInterface("FnTable:IVRSystem_022", ref error);
            if (table == IntPtr.Zero || error != 0)
                throw new InvalidOperationException($"IVRSystem_022 unavailable ({error}).");
            // Slot numbers belong exclusively to Valve 1.1.4's IVRSystem_022 table.
            ResetPoses();
            poses = Slot<ReadPoses>(table, 11);
            deviceClass = Slot<DeviceClass>(table, 19);
            index = Slot<RoleIndex>(table, 17);
            property = Slot<Property>(table, 23);
            read = Slot<ReadState>(table, 33);
            warned = false;
            token = current;
            return true;
        }

        internal struct Sample
        {
            internal float Grip, Trigger;
            internal Vector2 Stick;
            internal bool Menu, Click;
        }

        sealed class Layout
        {
            uint device = uint.MaxValue;
            int stick, trigger, squeeze;
            float refresh;
            bool waiting;
            internal void Clear() { device = uint.MaxValue; waiting = false; }

            internal bool TryRead(XRNode node, uint id, float now, ManualLogSource log, out Sample sample)
            {
                sample = default;
                State state = default;
                if (id == 0 || id >= 64 || !read(id, ref state, 64))
                {
                    if (!waiting) log.LogInfo($"OpenVR {node} waiting for role or legacy controller state.");
                    waiting = true;
                    device = uint.MaxValue;
                    return false;
                }
                waiting = false;
                if (device != id || now >= refresh)
                {
                    int joystick = -1, pad = -1, firstTrigger = -1;
                    bool standardTrigger = false, analogGrip = false;
                    for (int i = 0; i < 5; ++i)
                    {
                        int error = 0;
                        int type = property(id, 3002 + i, ref error);
                        if (error != 0) continue;
                        if (type == 2 && joystick < 0) joystick = i;
                        if (type == 1 && pad < 0) pad = i;
                        if (type == 3)
                        {
                            if (firstTrigger < 0) firstTrigger = i;
                            if (i == 1) standardTrigger = true;
                            if (i == 2) analogGrip = true;
                        }
                    }
                    int axis = joystick >= 0 ? joystick : pad >= 0 ? pad : 0;
                    int fire = standardTrigger || firstTrigger < 0 || firstTrigger == 2 ? 1 : firstTrigger;
                    int grip = analogGrip ? 2 : -1;
                    if (id != device || axis != stick || fire != trigger || grip != squeeze)
                        log.LogInfo($"OpenVR {node} role device={id}, stick axis={axis}, trigger axis={fire}, grip={(grip < 0 ? "button" : "axis 2")}. Verify with observed inputs.");
                    device = id;
                    refresh = now + 2f;
                    stick = axis;
                    trigger = fire;
                    squeeze = grip;
                }
                Axis xy = state.At(stick);
                sample.Stick = new Vector2(Signed(xy.X), Signed(xy.Y));
                sample.Click = state.Button(32 + stick);
                sample.Menu = state.Button(1); // ApplicationMenu, never System
                sample.Trigger = Positive(state.At(trigger).X);
                if (sample.Trigger == 0 && state.Button(32 + trigger)) sample.Trigger = 1;
                sample.Grip = Positive(state.At(squeeze).X);
                if (sample.Grip == 0 && (state.Button(2) || (squeeze == 2 && state.Button(34))))
                    sample.Grip = 1;
                return true;
            }

            static float Signed(float n) => float.IsFinite(n) ? Mathf.Clamp(n, -1f, 1f) : 0;
            static float Positive(float n) => float.IsFinite(n) ? Mathf.Clamp01(n) : 0;
        }

        static readonly Layout left = new Layout(), right = new Layout();

        internal static bool TryRead(XRNode node, ManualLogSource log, out Sample sample)
        {
            sample = default;
            if (node != XRNode.LeftHand && node != XRNode.RightHand) return false;
            float now = Time.unscaledTime;
            try
            {
                if (!Connect(now)) return false;
                bool isLeft = node == XRNode.LeftHand;
                return (isLeft ? left : right).TryRead(node, index(isLeft ? 1 : 2), now, log, out sample);
            }
            catch (Exception ex)
            {
                read = null;
                retry = now + 2f;
                if (!warned) log.LogWarning("OpenVR legacy input unavailable: " + ex.Message);
                warned = true;
                return false;
            }
        }
    }
}
