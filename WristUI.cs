using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Attributes;
using UnityEngine;
using UnityEngine.UI;

namespace ScheduleOneVR
{
    // Flat rectangular rows share local coordinates with pointer and touch tests.
    internal sealed class Panel
    {
        internal readonly RectTransform Rect;
        readonly Text[] labels;
        readonly Image[] tiles;
        internal Panel(Transform parent, string name, int count, float scale)
        {
            var go = new GameObject(name, new Il2CppSystem.Type[] { Il2CppType.Of<RectTransform>(), Il2CppType.Of<Canvas>() });
            Rect = go.transform.Cast<RectTransform>();
            Rect.SetParent(parent, false);
            Rect.localScale = Vector3.one * scale;
            Rect.sizeDelta = new Vector2(360, count*52);
            go.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            labels = new Text[count];
            tiles = new Image[count];
            var font = Resources.GetBuiltinResource(Il2CppType.Of<Font>(), "LegacyRuntime.ttf")?.TryCast<Font>();
            for (int i=0; i<count; i++)
            {
                var tile = new GameObject("Row", new Il2CppSystem.Type[] { Il2CppType.Of<RectTransform>(), Il2CppType.Of<Image>() }).GetComponent<Image>();
                tiles[i] = tile;
                tile.rectTransform.SetParent(Rect,false);
                tile.rectTransform.sizeDelta = new Vector2(360,49);
                tile.rectTransform.anchoredPosition = new Vector2(0, (count-1-2*i)*26);
                var label = new GameObject("Label", new Il2CppSystem.Type[] { Il2CppType.Of<RectTransform>(), Il2CppType.Of<Text>() }).GetComponent<Text>();
                labels[i] = label;
                label.rectTransform.SetParent(tile.transform,false);
                label.rectTransform.sizeDelta = new Vector2(350,47);
                label.font = font;
                label.fontSize = 26;
                label.resizeTextForBestFit = true;
                label.resizeTextMaxSize = 26;
                label.alignment = TextAnchor.MiddleCenter;
                label.supportRichText = false;
            }
        }
        internal void Row(int i,string title,bool highlight)
        {
            tiles[i].gameObject.SetActive(title != null);
            labels[i].text = title ?? "";
            tiles[i].color = highlight ? new Color(.02f,.42f,.43f) : new Color(.035f,.06f,.11f,.97f);
        }
        internal int Hit(Hand h, out bool touching)
        {
            touching = false;
            if (!h.Valid) return -1;
            var local = Rect.InverseTransformPoint(h.Tip);
            touching = Mathf.Abs(local.z * Rect.localScale.z) < .018f && Rect.rect.Contains(local);
            if (!touching)
            {
                var ray = new Ray(h.T.position,h.T.forward);
                if (!new Plane(Rect.forward,Rect.position).Raycast(ray,out float distance) || distance>2) return -1;
                local = Rect.InverseTransformPoint(ray.GetPoint(distance));
            }
            return Rect.rect.Contains(local) ? Mathf.Clamp(Mathf.FloorToInt((Rect.rect.yMax-local.y)/52),0,labels.Length-1) : -1;
        }
    }

    public sealed class WristUI : MonoBehaviour
    {
        public WristUI(System.IntPtr ptr) : base(ptr) { }

        const int Rows = 8;
        RectTransform hudBar;
        Vector3 originalScale;
        float nextLookup;
        bool warnedHud;

        [HideFromIl2Cpp]
        internal void RestoreHud()
        {
            try { if (VRCameraRig.Alive(hudBar)) hudBar.localScale = originalScale; }
            catch (System.Exception e) { Game.Log?.Invoke("Hotbar restore " + e.Message); }
            hudBar = null;
            nextLookup = 0;
        }

        [HideFromIl2Cpp]
        internal void SyncHud(bool tracked)
        {
            try
            {
                if (!tracked || !VRCameraRig.Alive(panel?.Rect) || !LocalPlayerScope.Current)
                {
                    RestoreHud();
                    return;
                }
                if (!VRCameraRig.Alive(hudBar) || Time.unscaledTime >= nextLookup)
                {
                    if (Time.unscaledTime < nextLookup) return;
                    var hud = Object.FindObjectOfType(Il2CppType.Of<ScheduleOne.UI.HUD>())?.TryCast<ScheduleOne.UI.HUD>();
                    var bar = hud ? hud.HotbarContainer : null;
                    if (bar != hudBar)
                    {
                        RestoreHud();
                        if (bar)
                        {
                            hudBar = bar;
                            originalScale = bar.localScale;
                            Game.Info("VR hiding HUD.HotbarContainer");
                        }
                    }
                    nextLookup = Time.unscaledTime + 2f;
                }
                if (hudBar && hudBar.localScale.sqrMagnitude > 0f) hudBar.localScale = Vector3.zero;
            }
            catch (System.Exception e)
            {
                RestoreHud();
                nextLookup = Time.unscaledTime + 5f;
                if (!warnedHud) Game.Log("HUD hotbar unavailable " + e.Message);
                warnedHud = true;
            }
        }
        Panel panel;
        bool touched, latched, stickMode;
        int previousHit = -1;
        int cursor;
        internal bool Focused {get; private set;}
        [HideFromIl2Cpp]
        internal void Initialize(Hand left)
        {
            panel = new Panel(left.T,"Hotbar",Rows,.00041f);
            panel.Rect.localPosition = new Vector3(0,-.05f,-.14f);
            panel.Rect.localRotation = Quaternion.Euler(-90,0,0);
        }
        [HideFromIl2Cpp]
        internal void ClearState()
        {
            Focused = touched = latched = stickMode = false;
            previousHit = -1;
            cursor = 0;
            if (VRCameraRig.Alive(panel?.Rect)) panel.Rect.gameObject.SetActive(false);
        }

        [HideFromIl2Cpp]
        internal void Draw(Transform head, VRHands hands, bool busy)
        {
            var r = hands.Right;
            var slots = Game.Slots;
            var toPanel = panel.Rect.position - head.position;
            var direction = toPanel.normalized;
            float facing = Vector3.Dot(direction, hands.Left.T.up);
            float gaze = Vector3.Dot(head.forward, direction);
            bool visible = !busy && hands.Left.Valid && slots != null && slots.Count > 0 &&
                facing > .12f && gaze > .48f && toPanel.sqrMagnitude > .012f;
            panel.Rect.gameObject.SetActive(visible);
            if (!visible)
            {
                Focused = touched = latched = stickMode = false;
                previousHit = -1;
                cursor = Mathf.Max(0,Game.Selected);
                return;
            }
            panel.Rect.rotation = Quaternion.LookRotation(direction, head.up);
            int hit = panel.Hit(r,out bool tap);
            Focused = r.Valid && (hit >= 0 || (facing > .35f && gaze > .82f));
            if (!Focused)
            {
                touched = latched = stickMode = false;
                previousHit = -1;
                cursor = Mathf.Max(0,Game.Selected);
                hit = -1;
                tap = false;
            }
            cursor = Mathf.Clamp(cursor,0,slots.Count-1);
            float axis = Focused ? r.Stick.y : 0f;
            if (Mathf.Abs(axis)<.3f) latched = false;
            if (!latched && Mathf.Abs(axis)>.7f)
            {
                cursor = (cursor + slots.Count - (int)Mathf.Sign(axis)) % slots.Count;
                latched = stickMode = true;
            }
            int start = cursor / Rows * Rows;
            if (tap || (!latched && hit != previousHit && hit >= 0)) stickMode = false;
            previousHit = hit;
            bool validHit = hit >= 0 && start+hit < slots.Count;
            if (validHit && !stickMode) cursor = start+hit;
            int equipped = Game.Selected;
            for (int i=0; i<Rows; i++)
            {
                int k = start+i;
                panel.Row(i,k<slots.Count ? (k==equipped ? "• " : "")+(k+1)+"   "+Game.Name(slots[k]) : null,k==cursor);
            }
            if ((r.Click && (stickMode || validHit)) || (tap && !touched && validHit)) Game.Equip(cursor);
            touched = tap;
        }
    }
}
