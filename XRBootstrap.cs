using System;
using System.Reflection;
using System.Runtime.InteropServices;
using BepInEx.Logging;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.XR;
using Object = UnityEngine.Object;

namespace ScheduleOneVR
{
    // Resolve optional generated interop assemblies only if this player contains them.
    internal sealed class XRBootstrap
    {
        object owner;
        ScriptableObject manager, loader;
        bool viaManager;
        internal bool Owns => owner != null;

        static Type Resolve(string fullName, string assembly)
        {
            try { return Type.GetType(fullName + ", " + assembly, false); }
            catch (Exception) { return null; }
        }

        static ScriptableObject Create<T>() where T : ScriptableObject
        {
            var raw = ScriptableObject.CreateInstance(Il2CppType.Of<T>());
            if (!raw) throw new InvalidOperationException("Cannot create " + typeof(T).Name);
            return raw.Cast<T>();
        }

        static ScriptableObject Make(Type type)
        {
            var method = typeof(XRBootstrap).GetMethod(nameof(Create), BindingFlags.Static | BindingFlags.NonPublic);
            return (ScriptableObject)method.MakeGenericMethod(type).Invoke(null, null);
        }

        static void Call(object instance, string name)
        {
            var method = instance.GetType().GetMethod(name, Type.EmptyTypes)
                ?? throw new MissingMethodException(instance.GetType().FullName, name);
            if (method.Invoke(instance, null) is false) throw new InvalidOperationException(name + " returned false");
        }

        void StartManager(object value, ManualLogSource log)
        {
            viaManager = true;
            owner = value;
            Call(value, "InitializeLoaderSync");
            if (!VRLoop.IsOpenVRLoader(Game.Get(value, "activeLoader")))
                throw new InvalidOperationException("Manager did not activate OpenVRLoader.");
            Call(value, "StartSubsystems");
            log.LogInfo("OpenVRLoader initialized and started through XRManagerSettings.");
        }

        internal void Start(XRProviders providers, ManualLogSource log)
        {
            if (XRSettings.isDeviceActive || XRProviders.HasInstances())
            {
                log.LogInfo("XR already present. Leaving existing subsystem ownership unchanged.");
                return;
            }
            var general = Resolve("UnityEngine.XR.Management.XRGeneralSettings", "Unity.XR.Management");
            var mt = Resolve("UnityEngine.XR.Management.XRManagerSettings", "Unity.XR.Management");
            var lt = Resolve("Unity.XR.OpenVR.OpenVRLoader", "Unity.XR.OpenVR");
            log.LogInfo($"XR types general={general != null}, manager={mt != null}, OpenVRLoader={lt != null}.");
            try
            {
                var existing = Game.Get(Game.Get(general, "Instance"), "Manager");
                if (existing != null)
                {
                    if (Game.Get(existing, "activeLoader") != null || Game.Get(existing, "automaticLoading") is true)
                    {
                        log.LogInfo("Game-managed XR startup detected.");
                        return;
                    }
                    var list = NativeSequence.Wrap(Game.Get(existing,"activeLoaders") ?? Game.Get(existing,"loaders"));
                    if (list != null && list.Count > 0)
                    {
                        if (list.Count != 1 || !VRLoop.IsOpenVRLoader(list[0]))
                        {
                            log.LogWarning("External XR loader configuration left unchanged.");
                            return;
                        }
                        StartManager(existing, log);
                        return;
                    }
                }
                if (lt != null)
                {
                    loader = Make(lt);
                    if (mt != null)
                    {
                        try
                        {
                            manager = Make(mt);
                            var add = mt.GetMethod("TryAddLoader");
                            if (add != null)
                            {
                                object[] args = add.GetParameters().Length == 1
                                    ? new object[] { loader } : new object[] { loader, -1 };
                                if (add.Invoke(manager, args) is true)
                                {
                                    StartManager(manager, log);
                                    return;
                                }
                            }
                        }
                        catch (Exception e)
                        {
                            log.LogWarning("Temporary manager unavailable: " + e.GetBaseException().Message);
                            if (owner != null)
                            {
                                Stop(log);
                                if (XRProviders.HasInstances()) return;
                                loader = Make(lt);
                            }
                        }
                    }
                    viaManager = false;
                    owner = loader;
                    Call(loader, "Initialize");
                    Call(loader, "Start");
                    log.LogInfo("OpenVRLoader.Initialize and Start succeeded.");
                    return;
                }
            }
            catch (Exception e)
            {
                log.LogWarning("Managed loader startup failed: " + e.GetBaseException().Message);
                Stop(log);
            }
            log.LogWarning("Using registered descriptor fallback. No second VR_Init will be issued.");
            providers.TryStartRegisteredPair(log);
        }

        internal void Stop(ManualLogSource log)
        {
            if (owner != null)
            {
                foreach (var method in viaManager ? new[]{"StopSubsystems", "DeinitializeLoader"} :
                                                     new[]{"Stop", "Deinitialize"})
                {
                    try { Call(owner, method); }
                    catch (Exception e) { log.LogWarning(method + ": " + e.GetBaseException().Message); }
                }
                owner = null;
            }
            if (manager) Object.Destroy(manager);
            if (loader) Object.Destroy(loader);
            manager = loader = null;
        }
    }

    internal static class OpenVRStatus
    {
        // Valve 1.1.4 Runtime/OpenVRLoader.cs. Passed by value, not by ref.
        // Win64 offsets 0, 2, 4, then LPStr pointers at 8, 16 and 24.
        [StructLayout(LayoutKind.Sequential, Pack = 8, CharSet = CharSet.Auto)]
        struct UserDefinedSettings
        {
            public ushort stereoRenderingMode;
            public ushort initializationType;
            public ushort mirrorViewMode;
            [MarshalAs(UnmanagedType.LPStr)] public string editorAppKey;
            [MarshalAs(UnmanagedType.LPStr)] public string actionManifestPath;
            [MarshalAs(UnmanagedType.LPStr)] public string applicationName;
        }

        [DllImport("XRSDKOpenVR", ExactSpelling = true, CallingConvention = CallingConvention.Winapi)]
        static extern void SetUserDefinedSettings(UserDefinedSettings settings);

        internal static void ConfigureScene(ManualLogSource log)
        {
            if (IntPtr.Size != 8 || Marshal.SizeOf<UserDefinedSettings>() != 32 ||
                Marshal.OffsetOf<UserDefinedSettings>(nameof(UserDefinedSettings.editorAppKey)).ToInt32() != 8 ||
                Marshal.OffsetOf<UserDefinedSettings>(nameof(UserDefinedSettings.actionManifestPath)).ToInt32() != 16 ||
                Marshal.OffsetOf<UserDefinedSettings>(nameof(UserDefinedSettings.applicationName)).ToInt32() != 24)
                throw new PlatformNotSupportedException("Unexpected XRSDKOpenVR Win64 settings layout.");
            var settings = new UserDefinedSettings
            {
                stereoRenderingMode = 0, // MultiPass
                initializationType = 1,  // Scene
                mirrorViewMode = 1,      // Left
                editorAppKey = null,
                actionManifestPath = null,
                applicationName = "ScheduleOneVR"
            };
            SetUserDefinedSettings(settings);
            log.LogInfo("XRSDKOpenVR SetUserDefinedSettings returned: Scene=1, MultiPass=0, Left=1.");
        }

        [DllImport("XRSDKOpenVR", ExactSpelling = true)]
        internal static extern int GetInitializationResult();
        [DllImport("openvr_api.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        static extern IntPtr VR_GetGenericInterface([MarshalAs(UnmanagedType.LPStr)] string name, ref int error);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate uint ProcessId();
        static uint Process(IntPtr table, int slot) =>
            Marshal.GetDelegateForFunctionPointer<ProcessId>(Marshal.ReadIntPtr(table, slot * IntPtr.Size))();

        internal static string Compositor()
        {
            // Read-only slots from the exact IVRCompositor_026 table in Valve 1.1.4.
            int error = 0;
            var table = VR_GetGenericInterface("FnTable:IVRCompositor_026", ref error);
            if (error != 0 || table == IntPtr.Zero) return $"compositor unavailable ({error})";
            return $"gamePid={System.Environment.ProcessId}, focusPid={Process(table,22)}, lastRendererPid={Process(table,23)}";
        }
    }
}
