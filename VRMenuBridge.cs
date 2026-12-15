using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using ScheduleOne.UI.MainMenu;
using ScheduleOne.PlayerScripts;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.XR;
using Object = UnityEngine.Object;
using static ScheduleOneVR.VRCameraRig;

namespace ScheduleOneVR
{
    // Keep the original title camera and the game's actual canvas hierarchies.
    internal sealed class VRMenuBridge
    {
        internal bool Mounted => mounted;
        Camera source;
        StereoTargetEyeMask eyes;
        Rect viewport;
        int mask;
        float near, far, depth;
        Color background;
        CameraClearFlags clear;
        readonly TitleReference reference = new TitleReference();
        bool orthographic;
        int lastDisplay = -1;
        float nextDisplay;
        readonly HashSet<int> skipped = new HashSet<int>();
        Vector3 origin, localPosition, firstHead, head;
        Quaternion localRotation, basis, orientation, rotation;
        bool tracking, mounted, cursorFailed, warned;
        float nextScan, retry, opened;
        GameObject cursor;
        readonly List<MenuCanvas> panels = new List<MenuCanvas>();

        static Camera FindSource()
        {
            var screen = MenuScreen.Current;
            Component marker = Alive(screen) ? (Component)screen :
                Object.FindObjectOfType(Il2CppType.Of<MainMenuController>())?.TryCast<MainMenuController>();
            if (!Alive(marker))
                marker = Object.FindObjectOfType(Il2CppType.Of<MainMenuRig>())?.TryCast<MainMenuRig>();
            if (!Alive(marker)) return null;
            int scene = marker.gameObject.scene.handle;
            bool Suitable(Camera c) => Alive(c) && c.isActiveAndEnabled &&
                c.cameraType == CameraType.Game && c.targetDisplay == 0 && !c.targetTexture &&
                c.gameObject.scene.handle == scene && !c.GetComponentInParent<Player>();
            var main = Camera.main;
            if (Suitable(main)) return main;
            Camera best = null;
            var cameras = Camera.allCameras;
            for (int i = 0; i < cameras.Length; ++i)
            {
                var c = cameras[i];
                if (Suitable(c) && (!best || c.depth < best.depth)) best = c;
            }
            return best;
        }

        internal void Tick(bool allowDiscovery)
        {
            float now = Time.unscaledTime;
            if (now < retry) return;
            try
            {
                if (mounted && (!Alive(source) || !source.isActiveAndEnabled ||
                    !Alive(source.transform) || source.targetTexture)) Close();
                if (!mounted)
                {
                    if (!allowDiscovery || now < nextScan) return;
                    nextScan = now + .2f;
                    var camera = FindSource();
                    if (!Alive(camera)) return;
                    Open(camera, now);
                }
                if (source.stereoTargetEye != StereoTargetEyeMask.Both)
                    source.stereoTargetEye = StereoTargetEyeMask.Both;
                if (source.orthographic) source.orthographic = false;
                ConfigureTitle();
                PositionCamera();
                if (tracking) reference.Report(source);
                if (allowDiscovery && now >= nextScan)
                {
                    nextScan = now + .25f;
                    Scan();
                    if (panels.Count == 0 && !warned && now - opened > 3f)
                    {
                        warned = true;
                        Game.Log("No active title screen canvases found. Keeping the original menu camera visible.");
                    }
                }
                bool main = panels.Exists(b => b.Main && Alive(b.Canvas) && b.Canvas.isActiveAndEnabled);
                int primary = main ? panels.FindIndex(b => b.Main && Alive(b.Canvas) && b.Canvas.isActiveAndEnabled) : 0;
                MenuCanvas front = null;
                for (int i = 0; i < panels.Count; ++i)
                {
                    var panel = panels[i];
                    if (!Alive(panel.Canvas) || !panel.Canvas.isActiveAndEnabled || !Alive(panel.Rect)) continue;
                    // The disclaimer keeps its own animation and input, off the main sightline.
                    bool side = main && panel.Disclaimer;
                    Quaternion facing = side ? orientation * Quaternion.Euler(0, -55f, 0) : orientation;
                    float distance = side ? 2.5f : 2.5f + (primary - i) * .012f;
                    panel.Place(source, origin + facing * new Vector3(0, 0, distance), facing, side);
                    if (!side) front = panel;
                }
                DrawCursor(front);
                if (now >= nextDisplay)
                {
                    nextDisplay = now + 1f;
                    bool stereo = source.stereoEnabled;
                    bool active = XRSettings.isDeviceActive;
                    bool enabled = XRSettings.enabled;
                    int state = (stereo ? 1 : 0) | (active ? 2 : 0) | (enabled ? 4 : 0) |
                        (tracking ? 8 : 0) | (panels.Count << 4);
                    if (state != lastDisplay)
                    {
                        Game.Info($"Title XR enabled={enabled}, active={active}, eyes={source.stereoTargetEye}, stereo={stereo}, poseAcquired={tracking}, panels={panels.Count}.");
                        lastDisplay = state;
                    }
                }
            }
            catch (Exception e)
            {
                Game.Log("World-space menu failed. Restoring original menu. " + e);
                Close();
                retry = now + 3f;
            }
        }

        void ConfigureTitle()
        {
            source.nearClipPlane = .05f;
            source.farClipPlane = Mathf.Max(100f, far);
            source.clearFlags = CameraClearFlags.SolidColor;
            source.backgroundColor = new Color(.16f, .25f, .37f, 1f);
            source.cullingMask = TitleReference.Mask;
            source.depth = Mathf.Max(depth, 100f);
        }

        void Open(Camera camera, float now)
        {
            var t = camera.transform;
            origin = t.position;
            orientation = t.rotation;
            localPosition = t.localPosition;
            localRotation = t.localRotation;
            eyes = camera.stereoTargetEye;
            orthographic = camera.orthographic;
            near = camera.nearClipPlane;
            far = camera.farClipPlane;
            clear = camera.clearFlags;
            background = camera.backgroundColor;
            depth = camera.depth;
            mask = camera.cullingMask;
            viewport = camera.rect;
            source = camera;
            mounted = true;
            opened = now;
            nextScan = 0;
            camera.rect = new Rect(0, 0, 1, 1);
            camera.stereoTargetEye = StereoTargetEyeMask.Both;
            XRDevice.DisableAutoXRCameraTracking(camera, false);
            ConfigureTitle();
            reference.Open(origin, orientation);
            Game.Info($"Direct VR title camera active ({camera.name}), clips={camera.nearClipPlane:F2}..{camera.farClipPlane:F1}m, blue-gray clear, depth={camera.depth}.");
        }

        void PositionCamera()
        {
            if (Hand.Pose(XRNode.Head, out var p, out var q))
            {
                if (!tracking)
                {
                    firstHead = p;
                    basis = orientation * Quaternion.Inverse(q);
                    XRDevice.DisableAutoXRCameraTracking(source, true);
                    tracking = true;
                }
                head = p;
                rotation = q;
            }
            if (tracking)
                source.transform.SetPositionAndRotation(origin + basis * (head - firstHead), basis * rotation);
        }

        static bool Transparent(Canvas c)
        {
            var group = c.GetComponent<CanvasGroup>();
            return Alive(group) && group.alpha <= 0f;
        }

        static bool Fade(Canvas c, RectTransform rect, int menuOrder)
        {
            string name = c.name.Replace(" ", "").Replace("_", "").Replace("-", "");
            if (name.Equals("MainMenu", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("DisclaimerCanvas", StringComparison.OrdinalIgnoreCase)) return false;
            if (name.IndexOf("fade", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("blackoverlay", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("blackout", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            // A high order alone can also mean a dialog or the disclaimer.
            // Only classify anonymous overlays with a single full-size black graphic.
            if (c.sortingOrder <= menuOrder) return false;
            var graphics = rect.GetComponentsInChildren(Il2CppType.Of<Graphic>(), false);
            if (graphics.Length != 1) return false;
            var graphic = graphics[0]?.TryCast<Graphic>();
            if (!Alive(graphic) || !graphic.isActiveAndEnabled) return false;
            var color = graphic.color;
            if (color.r > .05f || color.g > .05f || color.b > .05f) return false;
            var fill = graphic.rectTransform.rect;
            return fill.width >= rect.rect.width * .98f && fill.height >= rect.rect.height * .98f;
        }

        void Scan()
        {
            for (int i = panels.Count - 1; i >= 0; --i)
            {
                if (Alive(panels[i].Canvas) && Alive(panels[i].Rect)) continue;
                Cleanup(panels[i].Restore);
                panels.RemoveAt(i);
            }
            // A temporarily invisible root can become visible again after an animation.
            for (int i = panels.Count - 1; i >= 0; --i)
            {
                if (!Transparent(panels[i].Canvas))
                {
                    panels[i].IncludeNewChildren();
                    continue;
                }
                Cleanup(panels[i].Restore);
                panels.RemoveAt(i);
            }
            var current = MenuScreen.Current;
            var active = Alive(current) ? current.GetComponentInParent<Canvas>() : null;
            var menuRoot = Alive(active) ? active.rootCanvas : null;
            int scene = source.gameObject.scene.handle;
            if (panels.Count == 0) Canvas.ForceUpdateCanvases();
            var all = Object.FindObjectsOfType(Il2CppType.Of<Canvas>());
            int menuOrder = Alive(menuRoot) ? menuRoot.sortingOrder : 0;
            for (int j = 0; j < all.Length; ++j)
            {
                var candidate = all[j]?.TryCast<Canvas>();
                if (Alive(candidate) && candidate.name == "MainMenu")
                {
                    menuOrder = candidate.sortingOrder;
                    break;
                }
            }
            for (int i = 0; i < all.Length; ++i)
            {
                var c = all[i]?.TryCast<Canvas>();
                if (!Alive(c) || !c.isActiveAndEnabled || !c.isRootCanvas ||
                    (c.renderMode != RenderMode.ScreenSpaceOverlay && c.renderMode != RenderMode.ScreenSpaceCamera) ||
                    c.targetDisplay != source.targetDisplay || source.transform.IsChildOf(c.transform) ||
                    c.GetComponentInParent<Player>() || panels.Exists(b => b.Canvas == c)) continue;
                // Include persistent title UI explicitly associated with this menu.
                var owner = c.gameObject.scene;
                if (owner.handle != scene && c != menuRoot && c.worldCamera != source &&
                    owner.name != "DontDestroyOnLoad") continue;
                var rect = c.transform.TryCast<RectTransform>();
                if (!Alive(rect) || !(rect.rect.width > 1 && rect.rect.height > 1)) continue;
                bool hidden = Transparent(c);
                if (hidden || Fade(c, rect, menuOrder))
                {
                    if (skipped.Add(c.GetInstanceID()))
                        Game.Info($"VR menu skipped '{c.name}' ({(hidden ? "alpha zero" : "fade overlay")}, order={c.sortingOrder}).");
                    continue;
                }
                skipped.Remove(c.GetInstanceID());
                var panel = new MenuCanvas(c, rect);
                panels.Add(panel);
                panel.Mount(source);
                Game.Info($"VR menu canvas '{c.name}' {panel.Mode} -> WorldSpace, size={panel.Size.x}x{panel.Size.y}.");
            }
            panels.Sort((a,b) =>
            {
                int order = a.Order.CompareTo(b.Order);
                return order != 0 ? order : a.SortOrder.CompareTo(b.SortOrder);
            });
        }

        void DrawCursor(MenuCanvas front)
        {
            if (cursorFailed) return;
            try
            {
                var events = EventSystem.current;
                var module = events ? events.currentInputModule : null;
                var input = module ? module.input : null;
                if (Alive(cursor)) cursor.SetActive(false);
                if (front == null || !input || !Cursor.visible || Cursor.lockState == CursorLockMode.Locked) return;
                var mouse = input.mousePosition;
                var ray = source.ScreenPointToRay(new Vector3(mouse.x, mouse.y, 0));
                var rect = front.Rect;
                float dot = Vector3.Dot(ray.direction, rect.forward);
                if (dot <= .001f) return;
                float d = Vector3.Dot(rect.position - ray.origin, rect.forward) / dot;
                if (d <= 0) return;
                var hit = ray.GetPoint(d);
                var local = rect.InverseTransformPoint(hit);
                if (!rect.rect.Contains(new Vector2(local.x, local.y))) return;
                if (!Alive(cursor))
                {
                    cursor = new GameObject("Title mouse", new Il2CppSystem.Type[] {
                        Il2CppType.Of<RectTransform>(), Il2CppType.Of<Image>() });
                    var dotImage = cursor.GetComponent<Image>();
                    dotImage.raycastTarget = false;
                    dotImage.color = new Color(.08f, .9f, 1f, 1f);
                }
                cursor.layer = rect.gameObject.layer;
                var marker = cursor.transform.Cast<RectTransform>();
                if (marker.parent != rect) marker.SetParent(rect, false);
                marker.localScale = Vector3.one;
                marker.localRotation = Quaternion.identity;
                marker.sizeDelta = Vector2.one * Mathf.Max(7f, front.Size.y / 130f);
                marker.position = hit - rect.forward * .002f;
                cursor.SetActive(true);
            }
            catch (Exception e)
            {
                cursorFailed = true;
                Game.Log("Menu mouse indicator unavailable. " + e.Message);
            }
        }

        static void Cleanup(Action action)
        {
            try { action(); }
            catch (Exception e) { Game.Log?.Invoke("Menu cleanup: " + e.Message); }
        }

        internal void Close()
        {
            if (!mounted) return;
            mounted = false; // Block re-entry before any Unity callbacks can fire.
            Cleanup(() => { if (Alive(cursor)) { cursor.SetActive(false); Object.Destroy(cursor); } });
            cursor = null;
            Cleanup(reference.Close);
            foreach (var panel in panels) Cleanup(panel.Restore);
            panels.Clear();
            if (Alive(source))
            {
                Cleanup(() => source.rect = viewport);
                Cleanup(() => source.nearClipPlane = near);
                Cleanup(() => source.farClipPlane = far);
                Cleanup(() => source.clearFlags = clear);
                Cleanup(() => source.backgroundColor = background);
                Cleanup(() => source.depth = depth);
                Cleanup(() => source.cullingMask = mask);
                Cleanup(() => source.stereoTargetEye = eyes);
                Cleanup(() => source.orthographic = orthographic);
                if (tracking)
                {
                    Cleanup(() => XRDevice.DisableAutoXRCameraTracking(source, false));
                    Cleanup(() =>
                    {
                        var t = source.transform;
                        if (!Alive(t)) return;
                        t.localPosition = localPosition;
                        t.localRotation = localRotation;
                    });
                }
            }
            skipped.Clear();
            lastDisplay = -1;
            nextDisplay = 0;
            source = null;
            mounted = tracking = cursorFailed = warned = false;
            nextScan = 0;
            Game.Info?.Invoke("VR menu canvases released.");
        }

        sealed class MenuCanvas
        {
            internal readonly Canvas Canvas;
            internal readonly RectTransform Rect;
            internal readonly RenderMode Mode;
            internal readonly Vector2 Size;
            internal readonly int Order;
            internal readonly bool Main, Disclaimer;
            readonly List<(GameObject go, int layer)> layers = new List<(GameObject, int)>();
            int placement = -1;
            readonly Camera camera;
            readonly CanvasScaler scaler;
            readonly GraphicRaycaster raycaster;
            readonly GraphicRaycaster.BlockingObjects blocking;
            readonly bool enabled, pixelPerfect, overrideSort;
            internal readonly int SortOrder;
            readonly int sortLayer;
            readonly Vector2 min, max, pivot, delta;
            readonly Vector3 anchored, scale;
            readonly Quaternion rotation;
            readonly float distance, factor, pixels, metres;

            internal MenuCanvas(Canvas c, RectTransform r)
            {
                Canvas = c;
                Rect = r;
                Mode = c.renderMode;
                camera = c.worldCamera;
                Order = c.renderOrder;
                Main = c.name.Equals("MainMenu", StringComparison.OrdinalIgnoreCase);
                Disclaimer = c.name.Equals("DisclaimerCanvas", StringComparison.OrdinalIgnoreCase);
                pixelPerfect = c.pixelPerfect;
                overrideSort = c.overrideSorting;
                SortOrder = c.sortingOrder;
                sortLayer = c.sortingLayerID;
                distance = c.planeDistance;
                factor = c.scaleFactor;
                pixels = c.referencePixelsPerUnit;
                scaler = c.GetComponent<CanvasScaler>();
                enabled = Alive(scaler) && scaler.enabled;
                raycaster = c.GetComponent<GraphicRaycaster>();
                if (Alive(raycaster)) blocking = raycaster.blockingObjects;
                min = r.anchorMin;
                max = r.anchorMax;
                pivot = r.pivot;
                delta = r.sizeDelta;
                anchored = r.anchoredPosition3D;
                scale = r.localScale;
                rotation = r.localRotation;
                Size = r.rect.size;
                metres = Mathf.Min(2.9f / Size.x, 1.75f / Size.y);
            }

            internal void Mount(Camera eye)
            {
                if (enabled) scaler.enabled = false;
                if (Alive(raycaster)) raycaster.blockingObjects = GraphicRaycaster.BlockingObjects.None;
                IncludeNewChildren();
                Canvas.renderMode = RenderMode.WorldSpace;
                Canvas.worldCamera = eye;
                Canvas.pixelPerfect = false;
                Canvas.scaleFactor = factor;
                Canvas.referencePixelsPerUnit = pixels;
                Rect.anchorMin = Rect.anchorMax = new Vector2(.5f, .5f);
                Rect.pivot = pivot;
                Rect.sizeDelta = Size;
            }

            internal void IncludeNewChildren()
            {
                // Isolate the diagnostic view from scenery in front of the title camera.
                var nodes = Rect.GetComponentsInChildren(Il2CppType.Of<RectTransform>(), true);
                for (int i = 0; i < nodes.Length; ++i)
                {
                    if (!Alive(nodes[i])) continue;
                    var go = nodes[i].gameObject;
                    if (go.layer == TitleReference.Layer) continue;
                    layers.Add((go, go.layer));
                    go.layer = TitleReference.Layer;
                }
            }

            internal void Place(Camera eye, Vector3 center, Quaternion facing, bool side)
            {
                if (Canvas.renderMode != RenderMode.WorldSpace) Mount(eye);
                if (Canvas.worldCamera != eye) Canvas.worldCamera = eye;
                // Keep the menu in its original scene and hierarchy, including disabled parents.
                var parent = Rect.parent;
                var s = Alive(parent) ? parent.lossyScale : Vector3.one;
                if (Mathf.Abs(s.x) < .00001f || Mathf.Abs(s.y) < .00001f || Mathf.Abs(s.z) < .00001f) return;
                float unit = side ? metres * .55f : metres;
                Rect.localScale = new Vector3(unit / s.x, unit / s.y, unit / s.z);
                var offset = Rect.rect.center;
                Rect.SetPositionAndRotation(center - facing * new Vector3(offset.x * unit, offset.y * unit, 0), facing);
                int key = side ? 1 : 0;
                if (placement != key)
                {
                    placement = key;
                    var size = Rect.rect.size;
                    var world = Rect.lossyScale;
                    var actual = Rect.TransformPoint(new Vector3(offset.x, offset.y, 0));
                    float z = Vector3.Dot(eye.transform.forward, actual - eye.transform.position);
                    Game.Info($"Title layout '{Canvas.name}' scale={world.x:F6}, size={size.x*world.x:F2}x{size.y*world.y:F2}m, cameraZ={z:F2}m, side={side}.");
                }
            }

            internal void Restore()
            {
                try
                {
                    if (!Alive(Canvas) || !Alive(Rect)) return;
                    Canvas.renderMode = Mode;
                    Canvas.worldCamera = Alive(camera) ? camera : null;
                    Canvas.planeDistance = distance;
                    Canvas.pixelPerfect = pixelPerfect;
                    Canvas.overrideSorting = overrideSort;
                    Canvas.sortingLayerID = sortLayer;
                    Canvas.sortingOrder = SortOrder;
                    Canvas.referencePixelsPerUnit = pixels;
                    Canvas.scaleFactor = factor;
                    Rect.anchorMin = min;
                    Rect.anchorMax = max;
                    Rect.pivot = pivot;
                    Rect.sizeDelta = delta;
                    Rect.localScale = scale;
                    Rect.localRotation = rotation;
                    Rect.anchoredPosition3D = anchored;
                }
                finally
                {
                    for (int i = layers.Count - 1; i >= 0; --i)
                    {
                        var item = layers[i];
                        if (Alive(item.go) && item.go.layer == TitleReference.Layer) item.go.layer = item.layer;
                    }
                    layers.Clear();
                    if (Alive(raycaster)) raycaster.blockingObjects = blocking;
                    if (Alive(scaler)) scaler.enabled = enabled;
                }
            }
        }
    }
}
