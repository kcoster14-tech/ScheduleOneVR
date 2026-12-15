using BepInEx.Logging;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Attributes;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.XR;

namespace ScheduleOneVR
{
    public sealed class VRHands : MonoBehaviour
    {
        public VRHands(System.IntPtr ptr) : base(ptr) { }

        internal Hand Left, Right;
        AssetBundle bundle;
        [HideFromIl2Cpp]
        internal void Initialize(ManualLogSource logger, Transform root, string folder)
        {
            var path = Path.Combine(folder, "hands.bundle");
            if (File.Exists(path)) bundle = AssetBundle.LoadFromFile(path);
            Left = new Hand(logger, root, XRNode.LeftHand, bundle);
            Right = new Hand(logger, root, XRNode.RightHand, bundle);
        }
        [HideFromIl2Cpp]
        internal void Read(Vector3 head, Quaternion rotation, bool preview, ManualLogSource log)
        {
            OpenVRButtons.SamplePoses(head, rotation, log);
            ulong hmd = InputTracking.GetDeviceIdAtXRNode(XRNode.Head);
            ulong left = InputTracking.GetDeviceIdAtXRNode(XRNode.LeftHand);
            ulong right = InputTracking.GetDeviceIdAtXRNode(XRNode.RightHand);
            Left.Read(head, left, left != hmd && left != right);
            Right.Read(head, right, right != hmd && right != left);
            if (preview && !Left.Valid && !Right.Valid && OpenVRButtons.NoControllers)
                Right.Preview(head, rotation);
        }
        [HideFromIl2Cpp]
        internal void SetContacts(bool allow)
        {
            Left?.AllowContacts(allow);
            Right?.AllowContacts(allow);
        }
        [HideFromIl2Cpp]
        internal void ClearState() { Left?.Reset(); Right?.Reset(); chord = false; }
        bool chord;
        [HideFromIl2Cpp]
        internal bool MenuEdge()
        {
            bool both = Left.Valid && Right.Valid && Left.StickClick && Right.StickClick;
            bool edge = both && !chord;
            chord = both;
            return Left.MenuDown || Right.MenuDown || edge;
        }
        [HideFromIl2Cpp]
        internal void ReleaseBundle() { Left?.ReleaseMaterial(); Right?.ReleaseMaterial(); if (bundle) bundle.Unload(false); bundle = null; }
    }

    internal sealed class Hand
    {
        readonly XRNode node;
        readonly ManualLogSource log;
        internal readonly HandContact Sensor;
        internal static float LeftRoll, RightRoll;
        readonly Quaternion palmOffset;
        CharacterController ignored;
        readonly SphereCollider zone;
        internal bool StickClick;
        ulong lastDevice;
        int observed, previousFeatures = -1;
        bool missing, previewing, wasNative, warnedUnity;
        uint lastRole;
        internal LineRenderer Beam;
        internal bool CanPoint => node == XRNode.RightHand && Valid &&
            VRCameraRig.Alive(T) && T.localPosition.sqrMagnitude > .000001f && T.gameObject.activeInHierarchy;
        readonly List<Transform> joints = new List<Transform>();
        readonly Animator animator;
        internal readonly Transform T;
        internal bool Valid, Click, MenuDown;
        internal float Grip, Trigger;
        internal Vector2 Stick;
        // End of the procedural index finger, or the hand prefab's optional marker.
        Transform indexTip;
        internal Vector3 PhoneTip => indexTip ? indexTip.position : Tip;
        internal Vector3 Tip => T.TransformPoint(new Vector3(0, 0, .15f));
        bool menu, pressed;
        internal Hand(ManualLogSource logger, Transform root, XRNode id, AssetBundle bundle)
        {
            node = id;
            float roll = id == XRNode.LeftHand ? LeftRoll : RightRoll;
            palmOffset = Quaternion.Euler(0, 0, float.IsFinite(roll) ? roll : 0f);
            log = logger;
            T = new GameObject(id.ToString()).transform;
            T.gameObject.SetActive(false);
            T.SetParent(root, false);
            var prefab = bundle ? bundle.LoadAsset(id.ToString(), Il2CppType.Of<GameObject>())?.TryCast<GameObject>() : null;
            if (prefab)
            {
                var model = Object.Instantiate(prefab, T, false);
                animator = model.GetComponentInChildren<Animator>(true);
                indexTip = model.transform.Find("IndexTip");
                var bodies = model.GetComponentsInChildren(Il2CppType.Of<Rigidbody>(), true);
                for (int i = 0; i < bodies.Length; i++)
                {
                    var rb = bodies[i]?.TryCast<Rigidbody>();
                    if (rb) { rb.isKinematic = true; rb.useGravity = false; typeof(Rigidbody).GetProperty("detectCollisions")?.SetValue(rb, false); }
                }
                // Imported hands are visual only, including during ownership changes.
                var colliders = model.GetComponentsInChildren(Il2CppType.Of<Collider>(), true);
                for (int i=0; i<colliders.Length; i++)
                {
                    var c = colliders[i]?.TryCast<Collider>();
                    if (!c) continue;
                    c.enabled = false;
                    // Non-convex mesh colliders cannot become triggers. Remove all imported shapes.
                    Object.Destroy(c);
                }
            }
            else Build(id == XRNode.LeftHand ? 1 : -1);
            var body = T.gameObject.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;
            zone = T.gameObject.AddComponent<SphereCollider>();
            zone.enabled = false;
            zone.radius = .065f;
            zone.center = Vector3.forward * .055f;
            zone.isTrigger = true;
            T.gameObject.layer = 2;
            var visuals = T.gameObject.GetComponentsInChildren(Il2CppType.Of<Renderer>(), true);
            for (int i = 0; i < visuals.Length; ++i)
                if (visuals[i]) visuals[i].gameObject.layer = 0;
            Sensor = T.gameObject.AddComponent<HandContact>();
        }

        Material finish;
        int lastCamera;
        internal void ReleaseMaterial()
        {
            if (finish) Object.Destroy(finish);
            finish = null;
        }

        internal void Report(Camera camera)
        {
            if (!Valid || !T || !camera || !T.gameObject.activeInHierarchy || lastCamera == camera.GetInstanceID()) return;
            lastCamera = camera.GetInstanceID();
            var a = T.position;
            var b = camera.transform.position;
            var v = camera.WorldToViewportPoint(a);
            log.LogInfo($"VR hand {node} world=({a.x:F2},{a.y:F2},{a.z:F2}) camera=({b.x:F2},{b.y:F2},{b.z:F2}) viewport=({v.x:F2},{v.y:F2}) depth={v.z:F2}m near={camera.nearClipPlane:F3} defaultLayer={(camera.cullingMask & 1) != 0}");
        }

        void Part(Transform parent, Vector3 p, Vector3 size)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            g.layer = 0;
            var renderer = g.GetComponent<Renderer>();
            if (renderer && finish) renderer.sharedMaterial = finish;
            var c = g.GetComponent<Collider>();
            c.isTrigger = true;
            c.enabled = false;
            Object.Destroy(c);
            g.transform.SetParent(parent, false);
            g.transform.localPosition = p;
            g.transform.localScale = size;
        }

        void Build(int sign)
        {
            foreach (string name in new[] { "Universal Render Pipeline/Lit", "Sprites/Default", "Universal Render Pipeline/Unlit", "UI/Default" })
            {
                try
                {
                    var shader = Shader.Find(name);
                    if (!shader || !shader.isSupported) continue;
                    finish = new Material(shader);
                    var tint = new Color(.94f, .68f, .48f, 1f);
                    if (finish.HasProperty("_BaseColor")) finish.SetColor("_BaseColor", tint);
                    if (finish.HasProperty("_Color")) finish.SetColor("_Color", tint);
                    log.LogInfo($"VR hand {node} shader={name}");
                    break;
                }
                catch (System.Exception e) { ReleaseMaterial(); log.LogWarning(e.Message); }
            }
            if (!finish) log.LogWarning("No supported hand shader found. Using the primitive's existing material.");
            Part(T, Vector3.zero, new Vector3(.084f,.029f,.092f));
            for (int i = 0; i < 5; i++)
            {
                var parent = T;
                float length = new[]{.031f,.034f,.031f,.025f,.023f}[i];
                for (int j = 0; j < 3; j++)
                {
                    var joint = new GameObject("Joint").transform;
                    joint.SetParent(parent, false);
                    joint.localPosition = j > 0 ? Vector3.forward * length :
                        i == 4 ? new Vector3(sign*.038f,-.006f,-.02f) :
                        new Vector3(sign*(.03f-i*.02f),0,.044f);
                    if (i == 4 && j == 0) joint.localRotation = Quaternion.Euler(0,sign*42,0);
                    joints.Add(joint);
                    Part(joint, Vector3.forward * length/2, new Vector3(.017f,.018f,length));
                    if (i == 0 && j == 2)
                    {
                        indexTip = new GameObject("IndexTip").transform;
                        indexTip.SetParent(joint, false);
                        indexTip.localPosition = Vector3.forward * length;
                    }
                    parent = joint;
                }
            }
        }

        internal static bool Pose(XRNode id, out Vector3 pos, out Quaternion rot)
        {
            return PoseFor(InputTracking.GetDeviceIdAtXRNode(id), out pos, out rot);
        }

        static bool PoseFor(ulong device, out Vector3 pos, out Quaternion rot)
        {
            pos = default;
            rot = Quaternion.identity;
            if (!InputDevices.IsDeviceValid(device)) return false;
            if (InputDevices.TryGetFeatureValue_bool(device, "IsTracked", out bool tracked) && !tracked)
                return false;
            if (!InputDevices.TryGetFeatureValue_Vector3f(device, "DevicePosition", out pos) ||
                !InputDevices.TryGetFeatureValue_Quaternionf(device, "DeviceRotation", out rot))
                return false;
            float norm = Quaternion.Dot(rot, rot);
            return float.IsFinite(pos.sqrMagnitude) && norm > .95f && norm < 1.05f;
        }

        static float Analog(ulong device, string axis, string button, out int source)
        {
            if (InputDevices.TryGetFeatureValue_float(device, axis, out float value) && float.IsFinite(value))
            {
                source = 1;
                return Mathf.Clamp01(value);
            }
            bool available = InputDevices.TryGetFeatureValue_bool(device, button, out bool held);
            source = available ? 2 : 0;
            return available && held ? 1f : 0f;
        }

        static string Source(int code) => code == 1 ? "analog" : code == 2 ? "button" : code == 3 ? "OpenVR" : "missing";

        void Observe(int bit, bool active, string control)
        {
            if (!active || (observed & bit) != 0) return;
            observed |= bit;
            log.LogInfo($"XR input {node} observed {control}");
        }

        bool contactWarning;
        internal void AllowContacts(bool allow)
        {
            if (!VRCameraRig.Alive(zone)) return;
            var local = allow && Valid ? LocalPlayerScope.Current : null;
            var controller = local ? local.CharacterController : null;
            bool enabled = controller && controller.enabled && T.gameObject.activeInHierarchy;
            if (!enabled) ignored = null;
            if (zone.enabled != enabled) zone.enabled = enabled;
            if (enabled && ignored != controller)
            {
                try
                {
                    Physics.IgnoreCollision(zone, controller, true);
                    ignored = controller;
                    log.LogInfo($"VR hand {node} trigger={zone.isTrigger} layer={zone.gameObject.layer} playerIgnored=True");
                }
                catch (System.Exception e)
                {
                    zone.enabled = enabled = false;
                    if (!contactWarning) log.LogWarning("Hand contacts disabled " + e.Message);
                    contactWarning = true;
                }
            }
            if (!enabled && VRCameraRig.Alive(Sensor)) Sensor.Contacts.Clear();
        }

        internal void Reset()
        {
            if (VRCameraRig.Alive(Beam)) Beam.enabled = false;
            Valid = Click = MenuDown = menu = pressed = StickClick = false;
            Grip = Trigger = 0;
            Stick = default;
            AllowContacts(false);
            if (VRCameraRig.Alive(T)) T.gameObject.SetActive(false);
        }
        internal void Preview(Vector3 head, Quaternion rotation)
        {
            // Remain invalid for interactions, network poses, contacts and pointing.
            var yaw = Quaternion.Euler(0, rotation.eulerAngles.y, 0);
            var p = head + yaw * new Vector3(.28f, -.62f, .18f);
            if (!(p.sqrMagnitude > .000001f)) return;
            T.localPosition = p;
            T.localRotation = yaw * Quaternion.Euler(27, -12, 8);
            T.gameObject.SetActive(true);
            if (!previewing) log.LogInfo("RightHand waist preview active (visual only).");
            previewing = true;
        }

        static bool Usable(Vector3 p, Quaternion q, Vector3 head)
        {
            float norm = Quaternion.Dot(q,q);
            return float.IsFinite(p.sqrMagnitude) && p.sqrMagnitude > .000001f &&
                (p - head).sqrMagnitude > .0025f && norm > .95f && norm < 1.05f;
        }

        bool UnityController(ulong device)
        {
            if (!InputDevices.IsDeviceValid(device)) return false;
            var flags = InputDevices.GetDeviceCharacteristics(device);
            var opposite = node == XRNode.LeftHand ? InputDeviceCharacteristics.Right : InputDeviceCharacteristics.Left;
            if ((flags & (opposite | InputDeviceCharacteristics.HeadMounted)) != 0) return false;
            if (InputDevices.TryGetFeatureValue_UInt32(device, "TrackingState", out uint state))
                return (state & 3u) == 3u;
            return InputDevices.TryGetFeatureValue_bool(device, "IsTracked", out bool tracked) && tracked;
        }

        internal void Read(Vector3 head, ulong device, bool distinct)
        {
            bool unity = false;
            try { unity = distinct && UnityController(device); }
            catch (System.Exception e)
            {
                if (!warnedUnity) log.LogWarning($"Unity {node} tracking metadata unavailable: " + e.Message);
                warnedUnity = true;
            }
            bool steam = OpenVRButtons.TryPose(node, out var p, out var q, out var role) &&
                         Usable(p, q, head);
            if (!steam && !(unity && PoseFor(device, out p, out q) && Usable(p, q, head)))
            {
                if (!missing) log.LogInfo($"XR input {node} hidden: no valid 6DOF pose (Unity={device}, OpenVR={role}).");
                missing = true;
                Reset();
                return;
            }
            if (missing || lastDevice != device || previousFeatures < 0 || steam != wasNative || role != lastRole)
            {
                missing = previewing = false;
                lastDevice = device;
                lastRole = role;
                wasNative = steam;
                previousFeatures = -1;
                observed = 0;
                log.LogInfo($"XR input {node} pose={(steam ? "OpenVR" : "Unity")}, Unity={device}, role={role}, local=({p.x:F3},{p.y:F3},{p.z:F3}), headDistance={(p-head).magnitude:F3}m");
            }
            T.localPosition = p;
            T.localRotation = q * palmOffset;
            int gripSource = 0, triggerSource = 0;
            Grip = unity ? Analog(device, "Grip", "GripButton", out gripSource) : 0;
            Trigger = unity ? Analog(device, "Trigger", "TriggerButton", out triggerSource) : 0;
            bool hasAxis = unity && InputDevices.TryGetFeatureValue_Vector2f(device, "Primary2DAxis", out Stick)
                && float.IsFinite(Stick.sqrMagnitude);
            if (!hasAxis) Stick = default;
            bool menuValue = false, stickPressed = false;
            bool hasMenu = unity && InputDevices.TryGetFeatureValue_bool(device, "MenuButton", out menuValue);
            bool down = hasMenu && menuValue;
            bool hasClick = unity && InputDevices.TryGetFeatureValue_bool(device, "Primary2DAxisClick", out stickPressed);
            StickClick = hasClick && stickPressed;
            int native = 0;
            if ((gripSource == 0 || triggerSource == 0 || !hasAxis || !hasMenu || !hasClick)
                && OpenVRButtons.TryRead(node, log, out var sample))
            {
                if (gripSource == 0) { Grip = sample.Grip; gripSource = 3; }
                if (triggerSource == 0) { Trigger = sample.Trigger; triggerSource = 3; }
                if (!hasAxis) { Stick = sample.Stick; native |= 128; }
                if (!hasMenu) { down = sample.Menu; native |= 256; }
                if (!hasClick) { StickClick = sample.Click; native |= 512; }
            }
            int features = gripSource | triggerSource << 2 | (hasAxis ? 16 : 0) |
                           (hasMenu ? 32 : 0) | (hasClick ? 64 : 0) | native;
            if (previousFeatures != features)
            {
                string axis = hasAxis ? "Unity" : (native & 128) != 0 ? "OpenVR" : "missing";
                string menuSource = hasMenu ? "Unity" : (native & 256) != 0 ? "OpenVR" : "missing";
                string clickSource = hasClick ? "Unity" : (native & 512) != 0 ? "OpenVR" : "missing";
                log.LogInfo($"XR input {node} grip={Source(gripSource)}, trigger={Source(triggerSource)}, stick={axis}, menu={menuSource}, stickClick={clickSource}");
                previousFeatures = features;
            }
            Observe(1, Grip >= .7f, "Grip");
            Observe(2, Trigger > .7f, "Trigger");
            Observe(4, Mathf.Abs(Stick.x) > .7f, "stick X");
            Observe(8, Mathf.Abs(Stick.y) > .7f, "stick Y");
            Observe(16, down, "MenuButton");
            Observe(32, StickClick, "stick click");
            MenuDown = Valid && down && !menu;
            menu = down;
            Click = Valid && !pressed && Trigger > .7f;
            pressed = Trigger > (pressed ? .3f : .7f);
            Valid = true;
            T.gameObject.SetActive(true);
            if (animator)
            {
                animator.SetFloat("Grip", Grip);
                animator.SetFloat("Trigger", Trigger);
            }
            for (int i = 0; i < joints.Count; i++)
            {
                float curl = i < 3 ? Trigger : Grip;
                float spread = i == 12 ? (node == XRNode.LeftHand ? 42 : -42) : 0;
                joints[i].localRotation = Quaternion.Euler(curl*(i >= 12 ? 28 : 64), spread, 0);
            }
        }
    }
}
