using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.EventSystems;
using ScheduleOne.UI.Phone.Map;
using Phone = ScheduleOne.UI.Phone.Phone;
using HitList = Il2CppSystem.Collections.Generic.List<UnityEngine.EventSystems.RaycastResult>;

namespace ScheduleOneVR
{
    internal sealed class PhonePointer
    {
        EventSystem system;
        PointerEventData data;
        HitList results;
        GameObject hover;
        LineRenderer line;
        Material lineMaterial;
        bool touching, touchReady, previousPosition, previousInside;
        float lastZ, nextClick;
        Vector2 lastPoint;

        // Bounded parent search prevents forwarding events outside the phone subtree.
        static GameObject Handler(GameObject start, Transform root, Il2CppSystem.Type type)
        {
            if (!start || !start.transform.IsChildOf(root)) return null;
            for (var node = start.transform; node; node = node.parent)
            {
                var component = node.GetComponent(type);
                if (component)
                {
                    var behaviour = component.TryCast<Behaviour>();
                    if (!behaviour || behaviour.isActiveAndEnabled) return node.gameObject;
                }
                if (node == root) break;
            }
            return null;
        }

        void Hover(GameObject target)
        {
            if (hover == target) return;
            var old = hover;
            hover = null;
            if (old && data != null)
                old.GetComponent(Il2CppType.Of<IPointerExitHandler>())?.TryCast<IPointerExitHandler>()?.OnPointerExit(data);
            hover = target;
            if (data != null) data.pointerEnter = target;
            if (target)
                target.GetComponent(Il2CppType.Of<IPointerEnterHandler>())?.TryCast<IPointerEnterHandler>()?.OnPointerEnter(data);
        }

        void Click(GameObject raw, Transform root)
        {
            var click = Handler(raw,root,Il2CppType.Of<IPointerClickHandler>());
            var press = Handler(raw,root,Il2CppType.Of<IPointerDownHandler>()) ?? click;
            if (!press && !click) return;
            data.eligibleForClick = true;
            data.pressPosition = data.position;
            data.pointerPressRaycast = data.pointerCurrentRaycast;
            data.pointerPress = press;
            data.rawPointerPress = raw;
            data.pointerClick = click;
            data.clickTime = Time.unscaledTime;
            data.clickCount = 1;
            try
            {
                if (press)
                    press.GetComponent(Il2CppType.Of<IPointerDownHandler>())?.TryCast<IPointerDownHandler>()?.OnPointerDown(data);
                if (press)
                    press.GetComponent(Il2CppType.Of<IPointerUpHandler>())?.TryCast<IPointerUpHandler>()?.OnPointerUp(data);
                if (click && click.activeInHierarchy && click.transform.IsChildOf(root) && data.eligibleForClick)
                    click.GetComponent(Il2CppType.Of<IPointerClickHandler>())?.TryCast<IPointerClickHandler>()?.OnPointerClick(data);
            }
            finally
            {
                data.eligibleForClick = false;
                data.rawPointerPress = data.pointerPress = data.pointerClick = null;
            }
        }

        static float Axis(float a) => Mathf.Sign(a)*Mathf.InverseLerp(.23f,1,Mathf.Abs(a));

        void Scroll(GameObject hit, Transform root, Vector2 stick)
        {
            var axis = new Vector2(Axis(stick.x),Axis(stick.y));
            if (axis.sqrMagnitude < .001f) return;
            float dt = Mathf.Min(.05f,Time.unscaledDeltaTime);
            var map = hit.GetComponentInParent<MapApp>();
            if (!map && Phone.ActiveApp && Phone.ActiveApp.transform.IsChildOf(root))
                map = Phone.ActiveApp.GetComponentInChildren<MapApp>();
            if (map && map.opened && map.isActiveAndEnabled)
            {
                var x = map.HorizontalScrollbar;
                var y = map.VerticalScrollbar;
                if (x && x.isActiveAndEnabled) x.value = Mathf.Clamp01(x.value + axis.x*dt*.55f);
                if (y && y.isActiveAndEnabled) y.value = Mathf.Clamp01(y.value + axis.y*dt*.55f);
                if ((x && x.isActiveAndEnabled) || (y && y.isActiveAndEnabled)) return;
            }
            var scroller = Handler(hit,root,Il2CppType.Of<IScrollHandler>());
            if (!scroller) return;
            data.scrollDelta = axis * (dt*26f);
            scroller.GetComponent(Il2CppType.Of<IScrollHandler>())?.TryCast<IScrollHandler>()?.OnScroll(data);
        }

        internal void Process(Phone phone, RectTransform rect, Camera camera, Hand hand)
        {
            if (!hand.CanPoint) { Cancel(); return; }
            var events = phone.eventSystem ? phone.eventSystem : EventSystem.current;
            if (!events || !events.isActiveAndEnabled) { Cancel(); return; }
            if (!system || system != events)
            {
                Cancel();
                system = events;
                data = new PointerEventData(system) { pointerId = -731, button = PointerEventData.InputButton.Left };
                results = new HitList();
            }

            // The readable face of a Unity canvas points along its negative Z axis.
            var tip = hand.PhoneTip;
            float z = Vector3.Dot(tip - rect.position,rect.forward);
            bool inside = rect.rect.Contains(rect.InverseTransformPoint(tip));
            bool near = inside && z >= -.022f && z <= .024f;
            if (z < -.018f || !inside) { touching = false; touchReady = true; }
            // Also catch a fast fingertip that crossed the surface between frames.
            bool crossed = previousInside && lastZ < -.006f && z >= -.006f && z < .07f;
            bool tap = inside && touchReady && !touching && crossed;
            previousInside = inside;
            if (tap) { touching = true; touchReady = false; }
            lastZ = z;
            Vector3 point;
            if (near || tap)
            {
                point = tip - rect.forward*z;
                if (line) line.enabled = false;
            }
            else
            {
                var ray = new Ray(hand.T.position,hand.T.forward);
                if (Vector3.Dot(rect.forward,ray.direction) <= .05f ||
                    !new Plane(rect.forward,rect.position).Raycast(ray,out float distance) || distance > 1.75f ||
                    !rect.rect.Contains(rect.InverseTransformPoint(ray.GetPoint(distance))))
                {
                    Miss();
                    return;
                }
                point = ray.GetPoint(distance);
                Laser(ray.GetPoint(Mathf.Min(.065f,distance*.5f)),point-rect.forward*.001f,hand);
            }
            var projection = camera.WorldToScreenPoint(point);
            if (projection.z <= 0) { Miss(); return; }
            var pos = new Vector2(projection.x,projection.y);
            data.Reset();
            data.delta = previousPosition ? pos-lastPoint : Vector2.zero;
            data.position = lastPoint = pos;
            data.scrollDelta = Vector2.zero;
            previousPosition = true;
            results.Clear();
            system.RaycastAll(data,results);
            // A phone-specific raycaster may not be registered with the active
            // input module until the next frame after reparenting.
            if (results.Count == 0 && phone.raycaster && phone.raycaster.isActiveAndEnabled)
                phone.raycaster.Raycast(data,results);
            GameObject hit = null;
            for (int i=0; i<results.Count; ++i)
            {
                var result = results[i];
                var go = result.gameObject;
                if (!go || !go.transform.IsChildOf(rect)) continue;
                data.pointerCurrentRaycast = result;
                hit = go;
                break;
            }
            if (!hit) { Hover(null); return; }
            Hover(Handler(hit,rect,Il2CppType.Of<IPointerEnterHandler>()));
            if ((tap || hand.Click) && Time.unscaledTime >= nextClick)
            {
                nextClick = Time.unscaledTime+.16f;
                Click(hit,rect);
            }
            else if (hit && phone && phone.IsOpen) Scroll(hit,rect,hand.Stick);
        }

        void Laser(Vector3 start, Vector3 end, Hand hand)
        {
            if (!hand.CanPoint) { Miss(); return; }
            if (!line)
            {
                var shader = Shader.Find("Sprites/Default") ?? Shader.Find("UI/Default");
                if (!shader) return;
                var go = new GameObject("Phone laser");
                go.transform.SetParent(hand.T,false);
                line = go.AddComponent<LineRenderer>();
                line.enabled = false;
                hand.Beam = line;
                if (lineMaterial) Object.Destroy(lineMaterial);
                lineMaterial = new Material(shader);
                line.sharedMaterial = lineMaterial;
                line.useWorldSpace = false;
                line.positionCount = 2;
                line.startWidth = .00085f;
                line.endWidth = .0017f;
                line.startColor = new Color(.27f,.88f,1,.22f);
                line.endColor = new Color(.55f,.96f,1,.92f);
                line.receiveShadows = false;
                line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            if (line.transform.parent != hand.T) line.transform.SetParent(hand.T, false);
            hand.Beam = line;
            line.SetPosition(0,line.transform.InverseTransformPoint(start));
            line.SetPosition(1,line.transform.InverseTransformPoint(end));
            line.enabled = true;
        }

        void Miss()
        {
            previousPosition = false;
            if (line) line.enabled = false;
            Hover(null);
        }

        internal void Cancel()
        {
            Miss();
            touching = touchReady = previousInside = false;
            lastZ = 0;
            results?.Clear();
            data = null;
            system = null;
        }

        internal void Dispose()
        {
            if (line) Object.Destroy(line.gameObject);
            if (lineMaterial) Object.Destroy(lineMaterial);
        }
    }
}
