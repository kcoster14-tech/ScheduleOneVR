using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Attributes;
using UnityEngine;
using UnityEngine.UI;
using Phone = ScheduleOne.UI.Phone.Phone;
using Object = UnityEngine.Object;

namespace ScheduleOneVR
{
    public sealed class VRPhone : MonoBehaviour
    {
        public VRPhone(IntPtr ptr) : base(ptr) { }

        Phone owner;
        PhoneCanvas saved;
        readonly PhonePointer pointer = new PhonePointer();
        Transform dock;
        GameObject shell;
        Material finish;
        bool failed, waiting;

        [HideFromIl2Cpp]
        internal void CancelPointer() => pointer.Cancel();

        // Read the same local singleton the desktop UI uses. Do not scan scene canvases.
        [HideFromIl2Cpp]
        internal bool Poll()
        {
            try
            {
                var local = LocalPlayerScope.Current;
                var next = local && Phone.InstanceExists ? Phone.Instance : null;
                if (!next || !next.IsOpen) { Close(); return false; }
                var parentPlayer = next.GetComponentInParent<ScheduleOne.PlayerScripts.Player>();
                if (parentPlayer && parentPlayer != local) { Close(); return false; }
                if (next != owner)
                {
                    Close();
                    owner = next;
                }
                return true;
            }
            catch (Exception e)
            {
                Fail(e);
                return false;
            }
        }

        [HideFromIl2Cpp]
        internal void Draw(Camera camera, VRHands hands, bool blocked)
        {
            if (failed || !owner) return;
            try
            {
                if (!hands.Left.Valid)
                {
                    Unmount();
                    return;
                }
                var ray = owner.raycaster;
                var canvas = ray ? ray.GetComponent<Canvas>() : null;
                if (!canvas || !canvas.gameObject.activeInHierarchy)
                {
                    Unmount();
                    if (!waiting) Game.Info("Phone open. Waiting for its active GraphicRaycaster canvas.");
                    waiting = true;
                    return;
                }
                if (saved != null && saved.Canvas != canvas) Unmount();
                EnsureDock(hands.Left.T);
                if (saved == null)
                {
                    var rect = canvas.transform.TryCast<RectTransform>();
                    if (!rect || rect.rect.width < 1 || rect.rect.height < 1) return;
                    // Never move the camera, avatar or an ancestor that contains them.
                    if (camera.transform.IsChildOf(rect) || LocalPlayerScope.Current.transform.IsChildOf(rect))
                        throw new InvalidOperationException("Phone canvas contains player or camera.");
                    saved = new PhoneCanvas(canvas, rect, ray);
                    saved.Mount(owner, camera, dock);
                    waiting = false;
                    Game.Info($"Phone mounted: {canvas.name}, {saved.Size.x:0} x {saved.Size.y:0} layout units.");
                }
                var head = camera.transform;
                var palm = hands.Left.T;
                // -Y is the palm side of the built-in hand. Keep the panel upright.
                var point = palm.TransformPoint(new Vector3(0,-.060f,.055f)) + Vector3.up*.068f;
                var direction = point - head.position;
                if (direction.sqrMagnitude < .0001f) direction = head.forward;
                direction.Normalize();
                float minimum = Mathf.Max(camera.nearClipPlane + .025f, .15f);
                if (Vector3.Distance(point,head.position) < minimum) point = head.position + direction * minimum;
                var up = Mathf.Abs(direction.y) > .98f ? head.up : Vector3.up;
                var facing = Quaternion.LookRotation(direction,up);
                bool rotate = owner.isHorizontal != (saved.Size.x > saved.Size.y);
                dock.SetPositionAndRotation(point, facing * Quaternion.Euler(0,0,rotate ? -90f : 0f));
                saved.Place(camera);
                if (shell)
                {
                    shell.SetActive(true);
                    shell.transform.localScale = new Vector3(saved.Size.x*saved.Scale+.007f,
                        saved.Size.y*saved.Scale+.007f,.009f);
                }
                if (blocked || !hands.Right.CanPoint) pointer.Cancel();
                else pointer.Process(owner, saved.Rect, camera, hands.Right);
                if (!owner || !owner.IsOpen) Close();
            }
            catch (Exception e) { Fail(e); }
        }

        [HideFromIl2Cpp]
        void EnsureDock(Transform left)
        {
            if (dock) return;
            dock = new GameObject("VR phone dock").transform;
            dock.SetParent(left,false);
            shell = GameObject.CreatePrimitive(PrimitiveType.Cube);
            shell.name = "Phone casing";
            shell.transform.SetParent(dock,false);
            shell.transform.localPosition = Vector3.forward*.0055f;
            shell.SetActive(false);
            var c = shell.GetComponent<Collider>();
            if (c) { c.enabled = false; Object.Destroy(c); }
            var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color") ??
                         Shader.Find("Sprites/Default");
            if (shader)
            {
                finish = new Material(shader);
                finish.color = new Color(.038f,.047f,.059f,1);
                shell.GetComponent<Renderer>().sharedMaterial = finish;
            }
        }

        [HideFromIl2Cpp]
        void Fail(Exception error)
        {
            if (!failed) Game.Log?.Invoke("VR phone unavailable for this opening: " + error);
            failed = true;
            Unmount();
        }

        [HideFromIl2Cpp]
        void Unmount()
        {
            try { pointer.Cancel(); }
            catch (Exception e) { Game.Log?.Invoke("Phone pointer cleanup: " + e.Message); }
            if (shell && shell.activeSelf) shell.SetActive(false);
            var previous = saved;
            saved = null;
            try { previous?.Restore(); }
            catch (Exception e) { Game.Log?.Invoke("Phone canvas restoration: " + e); }
        }

        [HideFromIl2Cpp]
        internal void Close()
        {
            Unmount();
            owner = null;
            failed = waiting = false;
        }

        void OnDisable() => Close();

        [HideFromIl2Cpp]
        internal void DisposeVisuals()
        {
            Close();
            pointer.Dispose();
            if (finish) Object.Destroy(finish);
            if (dock) Object.Destroy(dock.gameObject);
        }
    }

    // One snapshot per actual opening, before changing any Unity state.
    internal sealed class PhoneCanvas
    {
        internal readonly Canvas Canvas;
        internal readonly RectTransform Rect;
        internal readonly Vector2 Size;
        internal readonly float Scale;
        readonly Transform parent;
        readonly int index;
        readonly Vector2 anchorsMin, anchorsMax, sizeDelta, pivot;
        readonly Vector3 localScale, anchored;
        readonly Quaternion rotation;
        readonly Camera eventCamera;
        readonly RenderMode mode;
        readonly float plane, factor, pixels;
        readonly bool pixelPerfect, overrideSort, scalerEnabled;
        readonly int sortOrder, sortLayer;
        readonly CanvasScaler scaler;
        readonly GraphicRaycaster ray;
        readonly GraphicRaycaster.BlockingObjects blocking;
        readonly List<Renderer> hidden = new List<Renderer>();
        readonly List<(GameObject go,int layer)> layers = new List<(GameObject,int)>();

        internal PhoneCanvas(Canvas canvas, RectTransform r, GraphicRaycaster caster)
        {
            Canvas = canvas; Rect = r; ray = caster; blocking = ray.blockingObjects;
            Size = r.rect.size;
            Scale = .18f / Mathf.Max(Size.x,Size.y);
            parent = r.parent; index = r.GetSiblingIndex();
            anchorsMin = r.anchorMin; anchorsMax = r.anchorMax;
            pivot = r.pivot; sizeDelta = r.sizeDelta; anchored = r.anchoredPosition3D;
            rotation = r.localRotation; localScale = r.localScale;
            eventCamera = canvas.worldCamera; mode = canvas.renderMode;
            plane = canvas.planeDistance; factor = canvas.scaleFactor;
            pixels = canvas.referencePixelsPerUnit; pixelPerfect = canvas.pixelPerfect;
            sortLayer = canvas.sortingLayerID; sortOrder = canvas.sortingOrder;
            overrideSort = canvas.overrideSorting;
            scaler = canvas.GetComponent<CanvasScaler>();
            scalerEnabled = scaler && scaler.enabled;
        }

        internal void Mount(Phone phone, Camera camera, Transform dock)
        {
            if (scalerEnabled) scaler.enabled = false;
            ray.blockingObjects = GraphicRaycaster.BlockingObjects.None;
            Rect.SetParent(dock,false);
            Canvas.renderMode = RenderMode.WorldSpace;
            Canvas.pixelPerfect = false;
            Rect.anchorMin = Rect.anchorMax = new Vector2(.5f,.5f);
            Rect.sizeDelta = Size;
            // Keep the original pivot so all children retain the original layout.
            Place(camera);
            var model = phone.phoneModel;
            if (model && model != phone.gameObject && !camera.transform.IsChildOf(model.transform) &&
                !LocalPlayerScope.Current.transform.IsChildOf(model.transform))
            {
                var meshes = model.GetComponentsInChildren(Il2CppType.Of<MeshRenderer>(), true);
                for (int i=0; i<meshes.Length; ++i)
                {
                    var renderer = meshes[i]?.TryCast<Renderer>();
                    if (!renderer || !renderer.enabled || renderer.transform.IsChildOf(Rect)) continue;
                    hidden.Add(renderer);
                    renderer.enabled = false;
                }
            }
            // Only remap phone objects that the XR camera cannot see.
            if ((camera.cullingMask & 1) != 0)
            {
                var nodes = Rect.GetComponentsInChildren(Il2CppType.Of<Transform>(),true);
                for (int i=0; i<nodes.Length; ++i)
                {
                    var go = nodes[i].gameObject;
                    if ((camera.cullingMask & (1 << go.layer)) != 0) continue;
                    layers.Add((go,go.layer));
                    go.layer = 0;
                }
            }
            UnityEngine.Canvas.ForceUpdateCanvases();
        }

        internal void Place(Camera camera)
        {
            if (Canvas.worldCamera != camera) Canvas.worldCamera = camera;
            Rect.localRotation = Quaternion.identity;
            Rect.localScale = Vector3.one * Scale;
            var center = Rect.rect.center;
            Rect.localPosition = new Vector3(-center.x*Scale,-center.y*Scale,0);
        }

        internal void Restore()
        {
            try
            {
                if (!Rect) return;
                Rect.SetParent(parent ? parent : null,false);
                if (parent) Rect.SetSiblingIndex(index);
                if (Canvas)
                {
                    Canvas.renderMode = mode;
                    Canvas.worldCamera = eventCamera ? eventCamera : null;
                    Canvas.planeDistance = plane;
                    Canvas.pixelPerfect = pixelPerfect;
                    Canvas.referencePixelsPerUnit = pixels;
                    Canvas.scaleFactor = factor;
                    Canvas.overrideSorting = overrideSort;
                    Canvas.sortingLayerID = sortLayer;
                    Canvas.sortingOrder = sortOrder;
                }
                Rect.anchorMin = anchorsMin; Rect.anchorMax = anchorsMax;
                Rect.pivot = pivot; Rect.sizeDelta = sizeDelta;
                Rect.localScale = localScale; Rect.localRotation = rotation;
                Rect.anchoredPosition3D = anchored;
            }
            finally
            {
                if (ray) ray.blockingObjects = blocking;
                foreach (var entry in layers) if (entry.go) entry.go.layer = entry.layer;
                foreach (var mesh in hidden) if (mesh) mesh.enabled = true;
                if (scaler) scaler.enabled = scalerEnabled;
            }
        }
    }
}
