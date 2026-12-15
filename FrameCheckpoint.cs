using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;

namespace ScheduleOneVR
{
    // Observe the exact camera when the IL2CPP wrapper supports the SRP event.
    // Never issue a GPU readback, force Camera.Render or wait for the compositor.
    internal sealed class FrameCheckpoint
    {
        Camera target;
        object callback;
        MethodInfo remove;
        int rendered, submitted;
        bool done, counterUnavailable;

        internal void Arm(Camera camera)
        {
            if (done || target) return;
            target = camera;
            try { rendered = Time.renderedFrameCount; }
            catch (Exception e)
            {
                counterUnavailable = true;
                Game.Log("Render counter unavailable: " + e.GetBaseException().Message);
            }
            submitted = Time.frameCount;
            try
            {
                var type = typeof(RenderPipelineManager);
                var add = type.GetMethod("add_endCameraRendering", BindingFlags.Static | BindingFlags.Public);
                remove = type.GetMethod("remove_endCameraRendering", BindingFlags.Static | BindingFlags.Public);
                if (add == null || remove == null) return;
                Action<ScriptableRenderContext,Camera> handler = OnRendered;
                var expected = add.GetParameters()[0].ParameterType;
                object value = handler;
                if (!expected.IsInstanceOfType(handler))
                {
                    var convert = expected.GetMethod("op_Implicit", BindingFlags.Static | BindingFlags.Public,
                        null, new[]{ handler.GetType() }, null);
                    if (convert == null) return;
                    value = convert.Invoke(null, new object[]{handler});
                }
                if (value == null) return;
                add.Invoke(null, new[]{value});
                callback = value;
            }
            catch (Exception e) { Game.Log("Camera callback unavailable: " + e.GetBaseException().Message); }
        }

        void OnRendered(ScriptableRenderContext context, Camera camera)
        {
            if (done || !VRCameraRig.Alive(target) || camera != target) return;
            done = true;
            TransitionLog.Mark("First gameplay frame rendered (PlayerCamera endCameraRendering)");
        }

        internal void Poll(Camera camera)
        {
            if (done) { Detach(); return; }
            if (!VRCameraRig.Alive(target) || camera != target || !camera.isActiveAndEnabled) return;
            if (counterUnavailable || Time.frameCount == submitted) return;
            try { if (Time.renderedFrameCount == rendered) return; }
            catch (Exception) { counterUnavailable = true; return; }
            if (callback != null && Time.frameCount - submitted < 3) return;
            done = true;
            Detach();
            TransitionLog.Mark("First gameplay frame rendered (inferred from Unity renderedFrameCount, camera callback unavailable)");
        }

        void Detach()
        {
            if (callback == null) return;
            try { remove.Invoke(null, new[]{ callback }); }
            catch (Exception e) { Game.Log?.Invoke("Frame observer removal: " + e.Message); }
            callback = null;
        }

        internal void Reset()
        {
            target = null;
            Detach();
            done = false;
        }
    }
}
