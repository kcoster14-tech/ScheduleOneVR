using System;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.SubsystemsImplementation;

namespace ScheduleOneVR
{
    // A registered descriptor is distinct from a created, running subsystem.
    internal sealed class XRProviders
    {
        XRDisplaySubsystem display;
        XRInputSubsystem input;

        // The generated GetSubsystems<T> and GetSubsystemDescriptors<T> filters
        // can try to instantiate TryCast with an open TQueryType. Read the
        // concrete integrated registries without passing through either filter.
        sealed class Snapshot
        {
            internal int displayCount, inputCount;
            internal bool hasInstances;
            internal IntegratedSubsystemDescriptor displayDescriptor, inputDescriptor;

            internal Snapshot(ManualLogSource log)
            {
                var descriptors = SubsystemDescriptorStore.s_IntegratedDescriptors
                    ?? throw new InvalidOperationException("Integrated descriptor registry unavailable.");
                for (int i = 0; i < descriptors.Count; ++i)
                {
                    var d = descriptors[i];
                    if (d == null) continue;
                    switch (VRLoop.NativeTypeName(d))
                    {
                        case nameof(XRDisplaySubsystemDescriptor):
                            displayCount++;
                            displayDescriptor = d;
                            log.LogInfo("XR display: " + d.id);
                            break;
                        case nameof(XRInputSubsystemDescriptor):
                            inputCount++;
                            inputDescriptor = d;
                            log.LogInfo("XR input: " + d.id);
                            break;
                    }
                }
                log.LogInfo($"XR descriptors: displays={displayCount}, inputs={inputCount}");
                var instances = SubsystemManager.s_IntegratedSubsystems
                    ?? throw new InvalidOperationException("Integrated instance registry unavailable.");
                for (int i = 0; i < instances.Count; ++i)
                {
                    var instance = instances[i];
                    if (instance == null) continue;
                    string kind = VRLoop.NativeTypeName(instance);
                    if (kind != nameof(XRDisplaySubsystem) && kind != nameof(XRInputSubsystem)) continue;
                    hasInstances = true;
                    log.LogInfo($"XR instance {kind} running={instance.running}");
                }
            }
        }

        internal bool Owns => display != null || input != null;

        internal static bool HasInstances()
        {
            var instances = SubsystemManager.s_IntegratedSubsystems;
            if (instances == null) return false;
            for (int i = 0; i < instances.Count; ++i)
            {
                string kind = VRLoop.NativeTypeName(instances[i]);
                if (kind == nameof(XRDisplaySubsystem) || kind == nameof(XRInputSubsystem)) return true;
            }
            return false;
        }

        XRDisplaySubsystem RunningDisplay()
        {
            if (display != null && display.running) return display;
            var instances = SubsystemManager.s_IntegratedSubsystems;
            if (instances == null) return null;
            for (int i = 0; i < instances.Count; ++i)
            {
                var item = instances[i];
                if (VRLoop.NativeTypeName(item) == nameof(XRDisplaySubsystem) && item.running)
                    return new XRDisplaySubsystem(item.Pointer);
            }
            return null;
        }

        internal void Diagnostics(ManualLogSource log, bool pose)
        {
            try
            {
                var active = RunningDisplay();
                if (active == null) { log.LogInfo("XR frame: no running display."); return; }
                string passes, views = "unavailable", presents = "unsupported", compositor = "not OpenVR";
                int count = 0;
                try { count = active.GetRenderPassCount(); passes = count.ToString(); }
                catch (Exception e) { passes = e.GetBaseException().Message; }
                if (count > 0 && count <= 4)
                {
                    try
                    {
                        var perPass = new int[count];
                        for (int i = 0; i < count; ++i)
                        {
                            active.GetRenderPass(i, out var pass);
                            perPass[i] = pass.GetRenderParameterCount();
                            try
                            {
                                var cam = Game.Camera;
                                if (!cam || !cam.isActiveAndEnabled || cam.targetTexture) continue;
                                for (int j = 0; j < perPass[i] && j < 2; ++j)
                                {
                                    pass.GetRenderParameter(cam, j, out var param);
                                    var v = param.viewport;
                                    var projection = param.projection;
                                    log.LogInfo($"XR gameplay pass={i} view={j} viewport=({v.x:F3},{v.y:F3},{v.width:F3},{v.height:F3}) slice={param.textureArraySlice} projection=({projection[0,0]:F3},{projection[1,1]:F3},{projection[0,2]:F3})");
                                }
                            }
                            catch (Exception e) { log.LogWarning($"XR pass {i} detail unavailable " + e.GetBaseException().Message); }
                        }
                        views = "[" + string.Join(",", perPass) + "]";
                    }
                    catch (Exception e) { views = "unavailable (" + e.GetBaseException().Message + ")"; }
                }
                try { if (active.TryGetFramePresentCount(out int n)) presents = n.ToString(); }
                catch (Exception e) { presents = e.GetBaseException().Message; }
                if (display != null || (XRSettings.loadedDeviceName ?? "").Contains("OpenVR"))
                {
                    try { compositor = OpenVRStatus.Compositor(); }
                    catch (Exception e) { compositor = e.GetBaseException().Message; }
                }
                string reportedMode;
                try { reportedMode = XRSettings.stereoRenderingMode.ToString(); }
                catch (Exception) { reportedMode = "unavailable"; }
                log.LogInfo($"XR frame: unityStereo={reportedMode}, renderPasses={passes}, viewsPerPass={views}, presentsThisFrame={presents}, pose={pose}, {compositor}.");
            }
            catch (Exception e) { log.LogWarning("XR frame diagnostics unavailable: " + e.Message); }
        }

        internal void Report(ManualLogSource log)
        {
            try
            {
                log.LogInfo($"XR enabled={XRSettings.enabled}, active={XRSettings.isDeviceActive}, device='{XRSettings.loadedDeviceName}'");
                _ = new Snapshot(log);
            }
            catch (Exception e) { log.LogWarning("XR discovery unavailable: " + e); }
        }

        internal void TryStartRegisteredPair(ManualLogSource log)
        {
            try
            {
                var state = new Snapshot(log);
                if (state.hasInstances)
                {
                    log.LogInfo("Leaving existing XR subsystem instances under external control.");
                    return;
                }
                if (state.displayCount != 1 || state.inputCount != 1 ||
                    state.displayDescriptor.id != "OpenVR Display" || state.inputDescriptor.id != "OpenVR Input")
                {
                    log.LogInfo("No unambiguous registered OpenVR pair. Waiting for an external loader.");
                    return;
                }
                // Wrap IL2CPP object pointers (not the native subsystem handles).
                // Only wrap the two class-checked, exact-ID descriptors above.
                var view = new XRDisplaySubsystemDescriptor(state.displayDescriptor.Pointer);
                var tracker = new XRInputSubsystemDescriptor(state.inputDescriptor.Pointer);
                // Creating the display can initialize the native provider.
                // Configure only this plugin's direct pair, never an external loader.
                OpenVRStatus.ConfigureScene(log);
                display = view.Create();
                if (display == null) throw new InvalidOperationException("OpenVR display creation failed.");
                int result = OpenVRStatus.GetInitializationResult();
                log.LogInfo($"XRSDKOpenVR GetInitializationResult={result}.");
                if (result != 0) throw new InvalidOperationException("Valve provider initialization failed: " + result);
                input = tracker.Create();
                if (input == null) throw new InvalidOperationException("OpenVR input creation failed.");
                display.Start();
                input.Start();
                if (!display.running || !input.running) throw new InvalidOperationException("XR startup incomplete.");
                log.LogInfo("Started registered OpenVR display and input.");
            }
            catch (Exception e)
            {
                log.LogWarning("Direct OpenVR startup unavailable: " + e);
                Shutdown(log);
            }
        }

        internal void Shutdown(ManualLogSource log)
        {
            Release(input, log);
            Release(display, log);
            input = null;
            display = null;
        }

        static void Release(IntegratedSubsystem subsystem, ManualLogSource log)
        {
            if (subsystem == null) return;
            try { if (subsystem.running) subsystem.Stop(); }
            catch (Exception e) { log.LogWarning(e.Message); }
            try { subsystem.Destroy(); }
            catch (Exception e) { log.LogWarning(e.Message); }
        }
    }
}
