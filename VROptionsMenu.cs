using Il2CppInterop.Runtime.Attributes;
using UnityEngine;

namespace ScheduleOneVR
{
    public sealed class VROptionsMenu : MonoBehaviour
    {
        public VROptionsMenu(System.IntPtr ptr) : base(ptr) { }

        Panel panel;
        bool snap = true, latched, place;
        float angle = 45, speed = 90;
        internal bool Open {get; private set;}
        [HideFromIl2Cpp]
        internal void Initialize(Transform parent)
        {
            panel = new Panel(parent,"VR Options",2,.00135f);
            Close();
        }
        [HideFromIl2Cpp]
        internal void Close()
        {
            Open = false;
            if (VRCameraRig.Alive(panel?.Rect)) panel.Rect.gameObject.SetActive(false);
        }
        [HideFromIl2Cpp]
        internal void Toggle(bool edge)
        {
            if (!edge) return;
            if (Open) Close();
            else { Open = place = true; panel.Rect.gameObject.SetActive(true); }
        }
        [HideFromIl2Cpp]
        internal float Turn(float x, bool blocked)
        {
            if (Mathf.Abs(x)<.25f) latched = false;
            if (blocked) { latched = true; return 0; }
            if (latched) return 0;
            if (!snap) return Mathf.Sign(x)*Mathf.InverseLerp(.2f,1,Mathf.Abs(x))*speed*Time.unscaledDeltaTime;
            if (Mathf.Abs(x)<.75f) return 0;
            latched = true;
            return Mathf.Sign(x)*angle;
        }
        [HideFromIl2Cpp]
        internal bool Draw(Transform head, Hand hand)
        {
            if (!Open) return false;
            if (place)
            {
                panel.Rect.SetPositionAndRotation(head.position+head.forward*.8f,head.rotation);
                place = false;
            }
            int hit = panel.Hit(hand,out _);
            if (hit==0 && hand.Click) snap = !snap;
            if (hand.Valid)
            {
                float x = hand.Stick.x;
                if (Mathf.Abs(x)<.3f) adjust = false;
                if (!adjust && Mathf.Abs(x)>.7f)
                {
                    if (snap) angle = Mathf.Clamp(angle+Mathf.Sign(x)*15,15,90);
                    else speed = Mathf.Clamp(speed+Mathf.Sign(x)*15,30,180);
                    adjust = true;
                }
            }
            panel.Row(0,"Stick turn   "+(snap ? $"Snap   ‹ {angle}° ›" : $"Smooth   ‹ {speed}°/s ›"), hit==0);
            panel.Row(1,"Exit VR  (quit game)",hit==1);
            return hit==1 && hand.Click;
        }
        bool adjust;
    }
}
