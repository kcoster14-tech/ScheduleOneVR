using Il2CppInterop.Runtime.Attributes;
using UnityEngine;
using UnityEngine.XR;

namespace ScheduleOneVR
{
    public sealed class VRCameraRig : MonoBehaviour
    {
        public VRCameraRig(System.IntPtr ptr) : base(ptr) { }

        internal Transform Root;
        readonly RoomScale room = new RoomScale();
        Camera current;
        Transform parent;
        Vector3 flatLocal, center;
        Quaternion flatRotation, basis;
        bool applied, calibrated, manual, vehicle, walking;
        GameObject rootObject;

        [HideFromIl2Cpp]
        internal static bool Alive(Object value)
        {
            if (ReferenceEquals(value, null)) return false;
            try { return value.Pointer != System.IntPtr.Zero && (bool)value; }
            // A collected IL2CPP wrapper can throw while resolving its pointer.
            catch (System.Exception) { return false; }
        }

        [HideFromIl2Cpp]
        internal bool HasRoot() => Alive(rootObject) && Alive(Root);

        [HideFromIl2Cpp]
        internal void Initialize()
        {
            if (HasRoot()) return;
            if (!Alive(rootObject))
            {
                rootObject = new GameObject("ScheduleOneVR");
                Object.DontDestroyOnLoad(rootObject);
                rootObject.SetActive(false);
            }
            Root = rootObject.transform;
        }

        [HideFromIl2Cpp]
        internal void DisposeRoot()
        {
            Suspend();
            if (Alive(rootObject)) Object.Destroy(rootObject);
            Root = null;
            rootObject = null;
        }

        [HideFromIl2Cpp]
        internal bool Apply(Camera cam, Vector3 head, Quaternion rotation, float delta, DrivingVR car, bool menu)
        {
            var p = LocalPlayerScope.Current;
            var view = Game.View;
            if (!HasRoot() || !Alive(p) || !Alive(view) || !Alive(cam) || !cam.isActiveAndEnabled)
                return false;
            var owned = view.Camera;
            if (!Alive(owned) || owned != cam) return false;
            var t = cam.transform;
            if (!Alive(t)) return false;

            if (!Alive(current) || current != cam)
            {
                // First bind has nothing to restore. Camera swaps keep the hand hierarchy live.
                if (!ReferenceEquals(current, null)) ReleaseCamera();
                current = cam;
                XRDevice.DisableAutoXRCameraTracking(cam, true);
                manual = true;
                // StereoCameras owns eye masks and culling for the complete local stack.
                Game.Info("Bound local VR camera.");
            }
            if (!rootObject.activeSelf) rootObject.SetActive(true);
            if (!HasRoot() || !Alive(cam) || !Alive(t)) return false;
            if (!calibrated || vehicle != car.Active)
            {
                room.Reset();
                center = head;
                basis = Quaternion.Euler(0, t.eulerAngles.y - rotation.eulerAngles.y, 0);
                calibrated = true;
                vehicle = car.Active;
            }

            var movement = (menu || vehicle) ? null : RoomScale.Allowed(p, view);
            if (walking != (bool)movement)
            {
                walking = movement;
                Game.Info(walking ? "Room-scale local controller active." : "Room-scale local controller paused.");
            }
            if (movement)
            {
                basis = room.Step(p, movement, head, rotation, delta, t.eulerAngles.y);
            }
            else
            {
                room.Reset();
                if (!vehicle && !menu) basis = Quaternion.Euler(0,delta,0) * basis;
            }

            // Read the flat pose AFTER the controller and player rotation have run.
            // Keep the full head height but never add physical X/Z a second time.
            if (!Alive(t)) return false;
            var anchor = t.position;
            if (vehicle) car.Follow(ref anchor, ref basis);
            else { center.x = head.x; center.z = head.z; }
            if (!HasRoot() || !Alive(cam) || !Alive(t)) return false;
            parent = t.parent;
            flatLocal = t.localPosition;
            flatRotation = t.localRotation;
            Root.SetPositionAndRotation(anchor - basis * center, basis);
            applied = true;
            t.SetPositionAndRotation(Root.TransformPoint(head), basis * rotation);
            return true;
        }

        [HideFromIl2Cpp]
        internal void RestoreFrame()
        {
            if (!applied) return;
            applied = false;
            if (!Alive(current)) return;
            var t = current.transform;
            if (!Alive(t)) return;
            var now = t.parent;
            if (ReferenceEquals(parent, null))
            {
                if (!ReferenceEquals(now, null)) return;
            }
            else if (!Alive(parent) || !Alive(now) || now != parent) return;
            t.localPosition = flatLocal;
            t.localRotation = flatRotation;
        }

        [HideFromIl2Cpp]
        void ReleaseCamera()
        {
            room.Reset();
            RestoreFrame();
            var old = current;
            bool restoreTracking = manual;
            current = null;
            parent = null;
            manual = calibrated = walking = vehicle = false;
            if (!Alive(old)) return;
            if (restoreTracking && Alive(old)) XRDevice.DisableAutoXRCameraTracking(old, false);
        }

        [HideFromIl2Cpp]
        internal void Suspend()
        {
            ReleaseCamera();
            if (Alive(rootObject) && rootObject.activeSelf) rootObject.SetActive(false);
        }
    }
}
