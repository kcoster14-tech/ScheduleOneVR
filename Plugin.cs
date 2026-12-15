using ScheduleOne.PlayerScripts;
using ScheduleOne.Vehicles;
using System;
using BepInEx.Unity.IL2CPP;
using BepInEx.Logging;
using Il2CppInterop.Runtime.Attributes;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes;
using System.Reflection;
using System.Runtime.InteropServices;
using NativeApi = Il2CppInterop.Runtime.IL2CPP;
using BepInEx;
using HarmonyLib;
using UnityEngine;
using UnityEngine.XR;

namespace ScheduleOneVR
{
    [BepInPlugin(Id, "Schedule One VR", "0.9.5")]
    public sealed class Plugin : BasePlugin
    {
        internal const string Id = "local.scheduleone.vr";
        VRLoop loop;
        public override void Load()
        {
            ClassInjector.RegisterTypeInIl2Cpp<VRCameraRig>();
            ClassInjector.RegisterTypeInIl2Cpp<VRHands>();
            ClassInjector.RegisterTypeInIl2Cpp<WristUI>();
            ClassInjector.RegisterTypeInIl2Cpp<VRPhone>();
            ClassInjector.RegisterTypeInIl2Cpp<DrivingVR>();
            ClassInjector.RegisterTypeInIl2Cpp<VROptionsMenu>();
            ClassInjector.RegisterTypeInIl2Cpp<FarmingInteractions>();
            ClassInjector.RegisterTypeInIl2Cpp<HandContact>();
            ClassInjector.RegisterTypeInIl2Cpp<VRLoop>();
            loop = AddComponent<VRLoop>();
            try
            {
                bool share = Config.Bind("Multiplayer", "ShareVisualPoses", false,
                    "Opt in to head and hand poses with other opted-in VR users in the same Steam lobby.").Value;
                loop.WaistPreview = Config.Bind("Testing", "RightHandWaistPreview", false,
                    "Visual right hand only when SteamVR reports no controllers. No laser or actions.").Value;
                var mode = Config.Bind("Rendering", "StereoRenderingMode", 0,
                    "This build uses MultiPass (0). A previous value of 1 is reset at startup.");
                if (mode.Value != 0)
                {
                    mode.Value = 0;
                    Log.LogInfo("Reset saved stereo mode to MultiPass (0).");
                }
                loop.Budget.Scale = Config.Bind("Rendering", "EyeTextureResolutionScale", .75f,
                    "Per-eye width and height scale. Range 0.5 to 1.0. Restart to apply.").Value;
                Hand.LeftRoll = Config.Bind("Hands", "LeftRollDegrees", 85f, "Left palm roll around controller forward. Restart to apply.").Value;
                Hand.RightRoll = Config.Bind("Hands", "RightRollDegrees", -85f, "Right palm roll around controller forward. Restart to apply.").Value;
                StereoCameras.BaseOnly = Config.Bind("Rendering", "BaseCameraOnly", true,
                    "Temporarily disable local display overlays during VR gameplay. Restart to compare.").Value;
                loop.Initialize(Log, share);
                loop.StartProvider();
            }
            catch { Unload(); throw; }
        }

        public override bool Unload()
        {
            if (loop)
            {
                loop.Stop();
                UnityEngine.Object.Destroy(loop);
            }
            return true;
        }
    }

    public sealed class VRLoop : MonoBehaviour
    {
        public VRLoop(IntPtr ptr) : base(ptr) { }
        readonly Harmony patches = new Harmony(Plugin.Id);
        ManualLogSource logger;
        bool ready, providerChecked;
        internal readonly CameraBudget Budget = new CameraBudget();
        readonly FrameCheckpoint checkpoint = new FrameCheckpoint();
        Camera prepared;
        bool releasedTitle, spawning, createdHands;
        int preparedAt;
        readonly VRMenuBridge title = new VRMenuBridge();
        VRCameraRig rig;
        VRHands hands;
        internal bool WaistPreview;
        readonly PropHands props = new PropHands();
        WristUI wrist;
        VRPhone phone;
        DrivingVR driving;
        VROptionsMenu options;
        FarmingInteractions farming;
        bool stopped;
        PeerLink peerLink;

        [HideFromIl2Cpp]
        internal void Initialize(ManualLogSource log, bool share)
        {
            logger = log;
            Game.Log = s => logger.LogWarning(s);
            Game.Info = s => logger.LogInfo(s);
            rig = gameObject.AddComponent<VRCameraRig>();
            driving = gameObject.AddComponent<DrivingVR>();
            farming = gameObject.AddComponent<FarmingInteractions>();
            TransitionLog.Install(log, patches);
            ready = true;
            LookSync.Install(patches);
            StickMovement.Install(patches);
            stereo.Install(patches);
            if (share)
            {
                try
                {
                    RemoteIK.Install(patches);
                    peerLink = new PeerLink();
                    logger.LogInfo("Opt-in Steam visual pose channel enabled.");
                }
                catch (Exception e) { logger.LogWarning("Optional peer IK unavailable: " + e); }
            }
            farming.Install(patches);

        }

        // A loader list can wrap a concrete native loader as its XRLoader base.
        // Resolve the object's actual IL2CPP class before starting the manager.
        [HideFromIl2Cpp]
        internal static bool IsOpenVRLoader(object candidate)
        {
            return candidate is Il2CppObjectBase loader &&
                NativeTypeName(loader) == "OpenVRLoader";
        }

        [HideFromIl2Cpp]
        internal static string NativeTypeName(Il2CppObjectBase obj)
        {
            if (obj == null) return null;
            var pointer = obj.Pointer;
            if (pointer == IntPtr.Zero) return null;
            var klass = NativeApi.il2cpp_object_get_class(pointer);
            if (klass == IntPtr.Zero) return null;
            var name = NativeApi.il2cpp_class_get_name(klass);
            return name == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(name);
        }

        readonly XRBootstrap bootstrap = new XRBootstrap();
        readonly XRProviders providers = new XRProviders();
        readonly StereoCameras stereo = new StereoCameras();
        bool retried;
        float nextReport;
        int reports;

        [HideFromIl2Cpp]
        internal void StartProvider()
        {
            logger.LogInfo("Starting XR inside Plugin.Load().");
            Budget.ApplyScale("startup");
            providerChecked = true;
            TryStartup();
            Budget.ApplyScale("provider ready");
        }

        [HideFromIl2Cpp]
        void TryStartup()
        {
            try
            {
                try { logger.LogInfo("Unity graphics device: " + SystemInfo.graphicsDeviceType); }
                catch (Exception e) { logger.LogWarning("Graphics query unavailable: " + e.Message); }
                providers.Report(logger);
                bootstrap.Start(providers, logger);
                if (bootstrap.Owns || providers.Owns || XRSettings.isDeviceActive)
                    SetRendering(true, true);
                providers.Report(logger);
            }
            catch (Exception e) { logger.LogWarning("XR startup unavailable: " + e); }
        }

        [HideFromIl2Cpp]
        void MonitorXR()
        {
            float now = Time.unscaledTime;
            if (!retried && !bootstrap.Owns && !providers.Owns && !XRSettings.isDeviceActive)
            {
                retried = true;
                logger.LogInfo("Retrying XR discovery once after Plugin.Load().");
                TryStartup();
            }
            // Diagnostics never control XR lifetime. Continue sampling on long title waits.
            if (now < nextReport) return;
            nextReport = now + (reports < 6 ? 1f : reports < 12 ? 5f : 30f);
            if (reports < 12) ++reports;
            try
            {
                bool pose = XRSettings.isDeviceActive && Hand.Pose(XRNode.Head, out _, out _);
                providers.Diagnostics(logger, pose);
            }
            catch (Exception e) { logger.LogWarning("XR sample unavailable: " + e.Message); }
        }

        [HideFromIl2Cpp]
        void CheckLocal()
        {
            var next = LocalPlayerScope.Resolve();
            if (!LocalPlayerScope.Changed(next)) return;
            Suspend();
            checkpoint.Reset();
            stereo.Restore();
            Budget.RestoreCamera();
            prepared = null;
            if (!next) releasedTitle = false;
            LocalPlayerScope.Bind(next);
            reportedCamera = reportedStereo = false;
            logger.LogInfo(next ? "Bound owned local VR session." : "Local owner lost. VR session suspended.");
        }

        void Update()
        {
            if (!ready || stopped) return;
            try
            {
                CheckLocal();
                rig.RestoreFrame();
                var camera = Game.Camera;
                if (!VRCameraRig.Alive(camera) || !camera.isActiveAndEnabled)
                {
                    stereo.Restore();
                    if (!releasedTitle && providerChecked && !LocalPlayerScope.Current &&
                        (bootstrap.Owns || providers.Owns)) SetRendering(true);
                    if (!releasedTitle && providerChecked && XRSettings.isDeviceActive)
                        title.Tick(!LocalPlayerScope.Current);
                    else if (title.Mounted) title.Close();
                    return;
                }
                if (!releasedTitle)
                {
                    releasedTitle = true;
                    TransitionLog.Mark("Releasing title menu");
                    title.Close();
                    TransitionLog.Mark("Title menu released");
                }
                if (!VRCameraRig.Alive(prepared) || prepared != camera)
                {
                    preparedAt = Time.frameCount;
                    prepared = camera;
                    checkpoint.Reset();
                    Budget.RestoreCamera();
                    TransitionLog.Mark("Binding PlayerCamera");
                    Budget.ApplyScale("camera bind");
                    Budget.Reduce(camera);
                    stereo.Apply(camera);
                    return;
                }
                checkpoint.Poll(camera);
                if (Time.frameCount == preparedAt || spawning || (!XRSettings.isDeviceActive && !camera.stereoEnabled)) return;
                if (createdHands && rig.HasRoot()) return;
                if (!Hand.Pose(XRNode.Head, out _, out _)) return;
                spawning = true;
                TransitionLog.Mark("Spawning VRHands");
                SpawnHands();
                createdHands = true;
                spawning = false;
                TransitionLog.Mark("VRHands ready");
            }
            catch (Exception ex)
            {
                logger.LogError(ex);
                TransitionLog.Mark("Setup failed: " + ex.Message);
                Stop();
            }
        }

        [HideFromIl2Cpp]
        void SpawnHands()
        {
            bool rebuild = !rig.HasRoot() && hands != null;
            if (rebuild)
            {
                logger.LogWarning("Lost VR root. Rebuilding hand and UI hierarchy.");
                Suspend();
                hands.ReleaseBundle();
                rig.DisposeRoot();
            }
            rig.Initialize();
            if (!rig.HasRoot()) throw new InvalidOperationException("VR root unavailable after creation.");
            if (hands == null || rebuild)
            {
                if (!hands) hands = gameObject.AddComponent<VRHands>();
                hands.Initialize(logger, rig.Root, System.IO.Path.GetDirectoryName(typeof(Plugin).Assembly.Location));
                if (!wrist) wrist = gameObject.AddComponent<WristUI>();
                wrist.Initialize(hands.Left);
                if (!phone) phone = gameObject.AddComponent<VRPhone>();
                if (!options) options = gameObject.AddComponent<VROptionsMenu>();
                options.Initialize(rig.Root);
                farming.Attach(hands);
            }
        }

        bool warnedSetting;
        [HideFromIl2Cpp]
        void SetRendering(bool enabled, bool force = false)
        {
            if (warnedSetting) return;
            try
            {
                if (force || XRSettings.enabled != enabled) XRSettings.enabled = enabled;
            }
            catch (Exception e)
            {
                // Some IL2CPP builds expose a setter without the matching native call.
                logger.LogWarning("XR rendering switch unavailable: " + e.Message);
                warnedSetting = true;
            }
        }

        [HideFromIl2Cpp]
        void EndSession()
        {
            OpenVRButtons.Reset();
            providerChecked = false;
            reportedCamera = reportedStereo = false;
            bootstrap.Stop(logger);
            providers.Shutdown(logger);
            SetRendering(false);
            logger.LogInfo("VR session ended. Returning to desktop rendering.");
        }

        // Real elapsed time, independent of game pause and Unity's capped frame delta.
        Camera poseCamera;
        Vector3 lastHead;
        Quaternion lastRotation;
        long sampledAt;

        [HideFromIl2Cpp]
        bool ReadHead(Camera camera, out Vector3 position, out Quaternion rotation)
        {
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            if (Hand.Pose(XRNode.Head, out position, out rotation))
            {
                poseCamera = camera;
                sampledAt = now;
                lastHead = position;
                lastRotation = rotation;
                return true;
            }
            if (!VRCameraRig.Alive(poseCamera) || poseCamera != camera ||
                now - sampledAt > System.Diagnostics.Stopwatch.Frequency / 4)
                return false;
            position = lastHead;
            rotation = lastRotation;
            return true;
        }

        string lastStatus;
        bool reportedCamera, reportedStereo;
        [HideFromIl2Cpp]
        void WaitForXR(string reason)
        {
            if (lastStatus != reason) logger.LogInfo(reason);
            lastStatus = reason;
            Suspend();
        }

        void FixedUpdate()
        {
            if (!ready || stopped) return;
            try
            {
                if (LocalPlayerScope.Solo) props.FixedStep();
                else { hands?.SetContacts(false); props.Clear(); }
            }
            catch (Exception ex) { logger.LogError(ex); Stop(); }
        }

        void LateUpdate()
        {
            if (!ready || stopped) return;
            try
            {
                MonitorXR();
                CheckLocal();
                var camera = Game.Camera;
                if (!VRCameraRig.Alive(camera) || !camera.isActiveAndEnabled)
                {
                    if (lastStatus != "Waiting for the local player camera.")
                        WaitForXR("Waiting for the local player camera.");
                    return;
                }
                if (releasedTitle && VRCameraRig.Alive(prepared) && camera == prepared)
                    stereo.Apply(camera);
                // A camera appearing after Update waits until the next guarded setup pass.
                if (!releasedTitle || !VRCameraRig.Alive(prepared) || camera != prepared ||
                    Time.frameCount == preparedAt || !createdHands || !rig.HasRoot()) return;
                if (!reportedCamera)
                {
                    reportedCamera = true;
                    reports = 0; nextReport = 0;
                    providers.Report(logger);
                }
                if (!XRSettings.isDeviceActive && !camera.stereoEnabled)
                {
                    WaitForXR("No active XR stereo display reported. Check the native provider and camera.");
                    return;
                }
                if (!ReadHead(camera, out var pos, out var rot))
                {
                    WaitForXR("Stereo detected. Waiting for a valid tracked head pose.");
                    return;
                }
                if (lastStatus != null)
                {
                    logger.LogInfo("XR display and head pose available.");
                    lastStatus = null;
                }
                bool solo = LocalPlayerScope.Solo;
                hands.Read(pos, rot, WaistPreview, logger);
                if (!hands.Right.CanPoint) phone.CancelPointer();
                bool phoneOpen = phone.Poll();
                if (phoneOpen) wrist.ClearState();
                hands.SetContacts(solo && !phoneOpen);
                driving.Read();
                options.Toggle(hands.MenuEdge());
                bool busy = options.Open || driving.Active || phoneOpen;
                float turn = options.Turn(hands.Right.Stick.x, busy || wrist.Focused);
                if (!rig.Apply(camera, pos, rot, turn, driving, options.Open || phoneOpen))
                {
                    Suspend();
                    return;
                }
                wrist.SyncHud(hands.Left.Valid);
                hands.Left.Report(camera);
                hands.Right.Report(camera);
                checkpoint.Arm(camera);
                peerLink?.Tick(camera, hands, options.Open || driving.Active || !Application.isFocused);
                if (!reportedStereo)
                {
                    reportedStereo = true;
                    logger.LogInfo($"XR camera stereo={camera.stereoEnabled}, left={hands.Left.Valid}, right={hands.Right.Valid}");
                }
                if (options.Draw(camera.transform, hands.Right))
                {
                    Stop();
                    Application.Quit();
                    return;
                }
                if (phoneOpen)
                    phone.Draw(camera, hands, options.Open || !Application.isFocused);
                else
                    wrist.Draw(camera.transform, hands, busy);
                StickMovement.Sample(hands.Left, busy || wrist.Focused);
                driving.Input(hands, options.Open || phoneOpen);
                if (solo && LocalPlayerScope.Solo)
                {
                    props.Tick(hands, camera.transform, busy || wrist.Focused);
                    farming.Tick(hands, busy || wrist.Focused);
                }
                else { props.Clear(); farming.ClearState(); }
            }
            catch (Exception e)
            {
                logger.LogError(e);
                TransitionLog.Mark("Gameplay update failed: " + e.Message);
                Stop();
            }
        }

        [HideFromIl2Cpp]
        void Suspend()
        {
            StickMovement.Clear();
            poseCamera = null;
            phone?.Close();
            peerLink?.Reset();
            props.Clear();
            if (VRCameraRig.Alive(rig)) rig.Suspend();
            driving?.ClearState();
            farming?.ClearState();
            wrist?.RestoreHud();
            wrist?.ClearState();
            hands?.ClearState();
            options?.Close();
        }

        void OnDestroy() => Stop();
        [HideFromIl2Cpp]
        internal void Stop()
        {
            if (stopped) return;
            stopped = true;
            checkpoint.Reset();
            title.Close();
            stereo.Restore();
            Budget.RestoreCamera();
            Suspend();
            LocalPlayerScope.Bind(null);
            patches.UnpatchSelf();
            EndSession();
            Budget.RestoreScale();
            phone?.DisposeVisuals();
            hands?.ReleaseBundle();
            if (VRCameraRig.Alive(rig)) rig.DisposeRoot();
            foreach (var c in new MonoBehaviour[] { farming, driving, options, phone, wrist, hands, rig })
                if (c) Destroy(c);
            FarmingInteractions.Release();
            Game.Log = Game.Info = null;
        }
    }

    // Generated List<T> and Il2CppReferenceArray<T> expose Count/Length and
    // get_Item, but need not implement the CLR IList interface.
    internal sealed class NativeSequence
    {
        readonly object source;
        readonly MethodInfo item;
        NativeSequence(object value, MethodInfo getter) { source = value; item = getter; }
        internal static NativeSequence Wrap(object value)
        {
            var getter = value?.GetType().GetMethod("get_Item", new[] { typeof(int) });
            return getter == null ? null : new NativeSequence(value, getter);
        }
        internal int Count => Convert.ToInt32(Game.Get(source,"Count") ?? Game.Get(source,"Length") ?? 0);
        internal object this[int i] => item.Invoke(source,new object[] { i });
    }

    internal static class Game
    {
        internal static Action<string> Log, Info;
        const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic |
                                   BindingFlags.Static | BindingFlags.Instance | BindingFlags.FlattenHierarchy;
        internal static object Get(object obj, string key)
        {
            if (obj == null || (obj is UnityEngine.Object u && !u)) return null;
            var t = obj as Type ?? obj.GetType();
            var target = obj is Type ? null : obj;
            var p = t.GetProperty(key, Flags);
            if (p != null && p.GetGetMethod(true)?.IsStatic == (target == null))
                return p.GetValue(target);
            var f = t.GetField(key, Flags);
            return f != null && f.IsStatic == (target == null) ? f.GetValue(target) : null;
        }
        internal static PlayerCamera View
        {
            get
            {
                var local = LocalPlayerScope.Current;
                if (!local || !PlayerCamera.InstanceExists) return null;
                var view = PlayerCamera.Instance;
                return LocalPlayerScope.Belongs(view, local) && view.isActiveAndEnabled ? view : null;
            }
        }

        internal static Camera Camera
        {
            get
            {
                var view = View;
                var camera = view ? view.Camera : null;
                return LocalPlayerScope.Belongs(camera, LocalPlayerScope.Current) ? camera : null;
            }
        }

        internal static LandVehicle Vehicle
        {
            get
            {
                var local = LocalPlayerScope.Current;
                var networkObject = local ? local.CurrentVehicle : null;
                return networkObject ? networkObject.GetComponent<LandVehicle>() : null;
            }
        }

        internal static PlayerInventory Bag
        {
            get
            {
                var local = LocalPlayerScope.Current;
                if (!local || !PlayerInventory.InstanceExists) return null;
                var bag = PlayerInventory.Instance;
                return LocalPlayerScope.Belongs(bag, local) ? bag : null;
            }
        }
        internal static Il2CppSystem.Collections.Generic.List<HotbarSlot> Slots
        {
            get
            {
                var bag = Bag;
                return bag && bag.HotbarEnabled ? bag.hotbarSlots : null;
            }
        }

        internal static int Selected
        {
            get
            {
                var bag = Bag;
                var selected = bag ? bag.equippedSlot : null;
                var slots = bag ? bag.hotbarSlots : null;
                if (selected == null || slots == null) return -1;
                // The full equipment list may include special slots outside the wrist hotbar.
                for (int i = 0; i < slots.Count; i++)
                    if (slots[i]?.Pointer == selected.Pointer) return i;
                return -1;
            }
        }

        internal static string Name(HotbarSlot slot)
        {
            var item = slot?.ItemInstance;
            if (item == null) return "—";
            var label = item.Name;
            if (string.IsNullOrWhiteSpace(label)) label = item.Definition?.Name;
            if (string.IsNullOrWhiteSpace(label)) label = item.ID;
            return string.IsNullOrWhiteSpace(label) ? "Item" : label;
        }

        internal static void Equip(int index)
        {
            var bag = Bag;
            if (!bag || !bag.HotbarEnabled || !bag.EquippingEnabled) return;
            var slots = bag.hotbarSlots;
            if (slots == null || index < 0 || index >= slots.Count) return;
            var slot = slots[index];
            if (slot == null || slot.IsLocked || slot.Pointer == bag.equippedSlot?.Pointer) return;
            bag.Equip(slot);
        }
    }
}
