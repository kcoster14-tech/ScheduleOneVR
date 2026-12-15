using System;
using System.Collections.Generic;
using System.Reflection;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.XR;
using static ScheduleOneVR.VRCameraRig;

namespace ScheduleOneVR
{
    internal sealed class CameraBudget
    {
        readonly List<Behaviour> disabled = new List<Behaviour>();
        Component urp;
        PropertyInfo post;
        float previous;
        bool changed;
        internal float Scale = .75f;

        internal void ApplyScale(string phase)
        {
            try
            {
                float target = float.IsFinite(Scale) ? Mathf.Clamp(Scale, .5f, 1f) : .75f;
                float current = XRSettings.eyeTextureResolutionScale;
                if (Mathf.Abs(current - target) > .0001f)
                {
                    if (!changed) previous = current;
                    XRSettings.eyeTextureResolutionScale = target;
                    changed = true;
                }
                TransitionLog.Mark($"Eye scale {phase} requested={target:F2}, actual={XRSettings.eyeTextureResolutionScale:F2}");
            }
            catch (Exception e) { TransitionLog.Mark("Eye scale unavailable: " + e.GetBaseException().Message); }
        }

        internal void Reduce(Camera camera)
        {
            // The caller has already verified Game.Camera against the current local owner.
            try
            {
                var components = camera.GetComponents(Il2CppType.Of<Behaviour>());
                for (int i = 0; i < components.Length; ++i)
                {
                    var item = components[i];
                    if (!Alive(item)) continue;
                    string name = VRLoop.NativeTypeName(item);
                    try
                    {
                        if (name == "UniversalAdditionalCameraData")
                        {
                            // Never disable the URP camera data component or edit shared volume assets.
                            var type = Type.GetType("UnityEngine.Rendering.Universal.UniversalAdditionalCameraData, Unity.RenderPipelines.Universal.Runtime", false);
                            if (type == null) throw new TypeLoadException("URP interop wrapper missing");
                            var data = (Component)Activator.CreateInstance(type, new object[] { item.Pointer });
                            var prop = type.GetProperty("renderPostProcessing");
                            if (prop == null || !prop.CanWrite) throw new MissingMemberException("renderPostProcessing");
                            if (prop.GetValue(data) is true)
                            {
                                prop.SetValue(data, false);
                                urp = data;
                                post = prop;
                            }
                            Game.Info("PlayerCamera URP renderPostProcessing=" + prop.GetValue(data));
                        }
                        else if (name == "Beautify" || name == "PostProcessLayer" ||
                            name == "PostProcessingBehaviour" || name == "Bloom" ||
                            name == "BloomAndFlares" || name == "BloomOptimized")
                        {
                            var effect = item.TryCast<Behaviour>();
                            if (!Alive(effect) || !effect.enabled) continue;
                            disabled.Add(effect);
                            effect.enabled = false;
                            Game.Info("PlayerCamera disabled " + name);
                        }
                    }
                    catch (Exception e) { Game.Log("Cannot adjust " + name + ": " + e.GetBaseException().Message); }
                }
            }
            catch (Exception e) { Game.Log("PlayerCamera effect scan failed: " + e.GetBaseException().Message); }
            TransitionLog.Mark($"Camera effects inspected, disabled={disabled.Count}, URP changed={Alive(urp)}");
        }

        internal void RestoreCamera()
        {
            foreach (var effect in disabled)
            {
                try { if (Alive(effect)) effect.enabled = true; }
                catch (Exception e) { Game.Log?.Invoke(e.Message); }
            }
            disabled.Clear();
            try { if (Alive(urp)) post.SetValue(urp, true); }
            catch (Exception e) { Game.Log?.Invoke(e.GetBaseException().Message); }
            urp = null;
            post = null;
        }

        internal void RestoreScale()
        {
            try { if (changed && previous > 0 && float.IsFinite(previous)) XRSettings.eyeTextureResolutionScale = previous; }
            catch (Exception e) { Game.Log?.Invoke(e.Message); }
            changed = false;
        }
    }
}
