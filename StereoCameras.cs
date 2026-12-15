using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Reflection;
using Il2CppInterop.Runtime;
using ScheduleOne.PlayerScripts;
using UnityEngine;
using static ScheduleOneVR.VRCameraRig;

namespace ScheduleOneVR
{
    // Only follow the owned PlayerCamera and its explicit display-camera references.
    internal sealed class StereoCameras
    {
        internal static bool BaseOnly;
        sealed class Entry
        {
            internal Camera Cam;
            internal bool Suppressed, Dynamic;
            internal Rect Viewport;
            internal StereoTargetEyeMask Eyes;
            internal bool Base, HadDefault, Occlusion, Seen, OldXR, HDR;
            internal Component Data;
            internal PropertyInfo AllowXR;

            internal void Enforce()
            {
                if (Suppressed)
                {
                    if (Cam.enabled) Cam.enabled = false;
                    return;
                }
                if (Base)
                {
                    var v = Cam.rect;
                    if (v.x != 0 || v.y != 0 || v.width != 1 || v.height != 1)
                        Cam.rect = new Rect(0, 0, 1, 1);
                    if (Cam.allowDynamicResolution) Cam.allowDynamicResolution = false;
                }
                if (Cam.stereoTargetEye != StereoTargetEyeMask.Both) Cam.stereoTargetEye = StereoTargetEyeMask.Both;
                if (Base && (Cam.cullingMask & 1) == 0) Cam.cullingMask |= 1;
                if (Cam.allowHDR) Cam.allowHDR = false;
                if (Cam.useOcclusionCulling) Cam.useOcclusionCulling = false;
            }

            internal void RefreshXR()
            {
                if (Suppressed) return;
                if (!Alive(Data))
                {
                    Data = AdditionalData(Cam);
                    AllowXR = null;
                    if (!Alive(Data)) return;
                    var prop = Data.GetType().GetProperty("allowXRRendering");
                    if (prop == null || !prop.CanRead || !prop.CanWrite) return;
                    OldXR = (bool)prop.GetValue(Data);
                    AllowXR = prop;
                }
                if (AllowXR != null && AllowXR.GetValue(Data) is false)
                    AllowXR.SetValue(Data, true);
            }

            internal void Restore()
            {
                if (!Alive(Cam)) return;
                if (Suppressed)
                {
                    try { Cam.enabled = true; }
                    catch (Exception e) { Game.Log?.Invoke("Overlay restore " + e.Message); }
                    return;
                }
                if (Base)
                {
                    try { Cam.rect = Viewport; Cam.allowDynamicResolution = Dynamic; }
                    catch (Exception e) { Game.Log?.Invoke("Viewport restore " + e.Message); }
                }
                try { Cam.stereoTargetEye = Eyes; }
                catch (Exception e) { Game.Log?.Invoke("Eye mask restore: " + e.Message); }
                try { if (Base && !HadDefault) Cam.cullingMask &= ~1; }
                catch (Exception e) { Game.Log?.Invoke("Default layer restore failed " + e.Message); }
                try { Cam.allowHDR = HDR; }
                catch (Exception e) { Game.Log?.Invoke("HDR restore: " + e.Message); }
                try { Cam.useOcclusionCulling = Occlusion; }
                catch (Exception e) { Game.Log?.Invoke("Occlusion restore: " + e.Message); }
                try { if (Alive(Data) && AllowXR != null) AllowXR.SetValue(Data, OldXR); }
                catch (Exception e) { Game.Log?.Invoke("URP XR restore: " + e.GetBaseException().Message); }
            }
        }

        readonly List<Entry> entries = new List<Entry>();
        Camera primary;
        static StereoCameras current;
        internal void Install(Harmony harmony)
        {
            try
            {
                harmony.Patch(AccessTools.Method(typeof(PlayerCamera), "LateUpdate", Type.EmptyTypes),
                    postfix: new HarmonyMethod(typeof(StereoCameras), nameof(AfterCamera)));
                Game.Info("Stereo PlayerCamera.LateUpdate guard installed.");
            }
            catch (Exception e) { Game.Log("Using VRLoop stereo guard only. " + e.Message); }
        }

        static void AfterCamera(PlayerCamera __instance)
        {
            var owner = current;
            if (owner == null) return;
            try
            {
                if (!Alive(__instance) || __instance != Game.View || !Alive(owner.primary) ||
                    __instance.Camera != owner.primary || !LocalPlayerScope.Current) return;
                foreach (var entry in owner.entries)
                {
                    if (!Alive(entry.Cam) || !entry.Cam.isActiveAndEnabled || entry.Cam.targetTexture) continue;
                    entry.Enforce();
                    if (Alive(entry.Data) && entry.AllowXR != null) entry.RefreshXR();
                }
            }
            catch (Exception e) { owner.Warn(e.GetBaseException().Message); }
        }

        float nextScan;
        bool warned;
        internal const string UrpType = "UnityEngine.Rendering.Universal.UniversalAdditionalCameraData, Unity.RenderPipelines.Universal.Runtime";

        static Component AdditionalData(Camera cam)
        {
            var type = Type.GetType(UrpType, false);
            if (type == null) return null;
            var components = cam.GetComponents(Il2CppType.Of<Behaviour>());
            for (int i = 0; i < components.Length; ++i)
            {
                var c = components[i];
                if (Alive(c) && VRLoop.NativeTypeName(c) == "UniversalAdditionalCameraData")
                    return (Component)Activator.CreateInstance(type, new object[]{ c.Pointer });
            }
            return null;
        }

        void Warn(string message)
        {
            if (warned) return;
            warned = true;
            Game.Log?.Invoke("Stereo camera stack: " + message);
        }

        Entry Include(Camera cam, string role)
        {
            if (!Alive(cam) || cam.targetTexture) return null;
            if (cam != primary)
            {
                if (cam.targetDisplay != primary.targetDisplay) return null;
                var owner = cam.GetComponentInParent<Player>();
                if (Alive(owner) && owner != LocalPlayerScope.Current) return null;
            }
            foreach (var previous in entries)
            {
                if (!Alive(previous.Cam) || previous.Cam != cam) continue;
                previous.Seen = true;
                return previous;
            }
            if (!cam.isActiveAndEnabled) return null;
            var entry = new Entry { Cam = cam, Suppressed = BaseOnly && cam != primary,
                Dynamic = cam.allowDynamicResolution, Viewport = cam.rect, Base = cam == primary, HadDefault = (cam.cullingMask & 1) != 0, Eyes = cam.stereoTargetEye,
                Occlusion = cam.useOcclusionCulling, HDR = cam.allowHDR, Seen = true };
            entries.Add(entry);
            entry.Enforce();
            if (entry.Suppressed)
            {
                Game.Info($"Stereo isolated {role} '{cam.name}' for local VR.");
                return entry;
            }
            try
            {
                cam.ResetCullingMatrix();
                cam.ResetStereoProjectionMatrices();
                cam.ResetStereoViewMatrices();
            }
            catch (Exception e) { Warn(e.Message); }
            try { entry.RefreshXR(); }
            catch (Exception e) { Warn(e.GetBaseException().Message); }
            if (entry.Base)
            {
                try { Game.Info($"VR base only={BaseOnly}, viewport={cam.rect.width}x{cam.rect.height}, URP type={Game.Get(entry.Data, "renderType")}, renderer={Game.Get(entry.Data, "m_RendererIndex")}, MSAA={cam.allowMSAA}"); }
                catch (Exception e) { Warn(e.Message); }
            }
            Game.Info($"Stereo {role} '{cam.name}': eyes={cam.stereoTargetEye}, occlusion={cam.useOcclusionCulling}, URP XR property={entry.AllowXR != null}.");
            return entry;
        }

        void Discover()
        {
            var view = Game.View;
            if (!Alive(view) || view.Camera != primary) return;
            foreach (var entry in entries) entry.Seen = false;
            var root = Include(primary, "base");
            try
            {
                var overlay = view.OverlayCamera;
                if (Alive(overlay)) Include(overlay, "player overlay");
            }
            catch (Exception e) { Warn(e.GetBaseException().Message); }
            if (root == null || !Alive(root.Data))
            {
                Warn("No URP wrapper on the base camera. Using PlayerCamera.OverlayCamera directly.");
                return;
            }
            var stack = NativeSequence.Wrap(Game.Get(root.Data, "cameraStack") ?? Game.Get(root.Data, "m_Cameras"));
            if (stack == null)
            {
                Warn("URP stack unavailable. Using the explicit player overlay.");
                return;
            }
            int count = stack.Count;
            for (int i = 0; i < count; ++i)
            {
                var cam = stack[i] as Camera;
                if (Alive(cam)) Include(cam, "URP overlay");
            }
        }

        internal void Apply(Camera camera)
        {
            if (!Alive(camera) || !camera.isActiveAndEnabled || camera.targetTexture)
            {
                Restore();
                return;
            }
            if (!Alive(primary) || primary != camera)
            {
                Restore();
                primary = camera;
                current = this;
            }
            bool scan = Time.unscaledTime >= nextScan;
            if (scan)
            {
                nextScan = Time.unscaledTime + .25f;
                try { Discover(); }
                catch (Exception e) { Warn(e.GetBaseException().Message); }
            }
            for (int i = entries.Count - 1; i >= 0; --i)
            {
                var entry = entries[i];
                var cam = entry.Cam;
                if (!entry.Seen || !Alive(cam) || (!entry.Suppressed && !cam.isActiveAndEnabled) || cam.targetTexture)
                {
                    entry.Restore();
                    entries.RemoveAt(i);
                    continue;
                }
                try
                {
                    entry.Enforce();
                    if (scan) entry.RefreshXR();
                }
                catch (Exception e) { Warn(e.GetBaseException().Message); }
            }
        }

        internal void Restore()
        {
            if (current == this) current = null;
            foreach (var entry in entries) entry.Restore();
            entries.Clear();
            primary = null;
            nextScan = 0;
            warned = false;
        }
    }
}
