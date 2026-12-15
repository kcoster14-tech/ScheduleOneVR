using Il2CppInterop.Runtime.Attributes;
using System;
using System.Collections.Generic;
using ScheduleOne.PlayerScripts;
using HarmonyLib;
using UnityEngine;

namespace ScheduleOneVR
{
    internal enum Held { Empty, Seed, Water, Other }

    // Implement with the local player's normal validated gameplay actions.
    // The adapter owns held-item visuals, slot identity, costs and task completion.
    internal interface IFarmActions
    {
        Held ReadHeld(Transform hand);
        Component Soil(Collider hit);
        Component RipeCrop(Collider hit);
        bool Plant(Component soil);
        void Pour(Component soil,float normalizedFlowSeconds);
        bool Harvest(Component crop);
    }

    public sealed class HandContact : MonoBehaviour
    {
        public HandContact(IntPtr ptr) : base(ptr) { }
        internal readonly HashSet<Collider> Contacts = new HashSet<Collider>();
        void OnTriggerEnter(Collider c) => Contacts.Add(c);
        void OnTriggerStay(Collider c) => Contacts.Add(c);
        void OnTriggerExit(Collider c) => Contacts.Remove(c);
        void OnDisable() => Contacts.Clear();
    }

    public sealed class FarmingInteractions : MonoBehaviour
    {
        public FarmingInteractions(System.IntPtr ptr) : base(ptr) { }

        internal static IFarmActions Actions;
        static FarmingInteractions active;
        [HideFromIl2Cpp]
        internal static void Release() => active = null;
        readonly Touch left = new Touch(), right = new Touch();
        sealed class Touch
        {
            internal HandContact sensor;
            internal bool grabbed;
            internal float duration;
            internal Component target;
            internal void Clear() { grabbed = false; duration = 0; target = null; }
        }
        Vector3 previous, velocity;
        Held held;
        bool gripping, planted, sampled;
        float water, elapsed;
        Component watering;

        [HideFromIl2Cpp]
        internal void Install(Harmony harmony)
        {
            active = this;
            if (Actions == null)
            {
                Game.Log("Farming inactive pending game action bindings.");
                return;
            }
            var method = AccessTools.Method(typeof(PlayerInventory),
                nameof(PlayerInventory.EquippedSlotChanged), Type.EmptyTypes);
            if (method != null && !method.IsStatic)
                harmony.Patch(method, postfix:new HarmonyMethod(typeof(FarmingInteractions), nameof(Changed)));
        }
        [HideFromIl2Cpp]
        static void Changed(PlayerInventory __instance)
        {
            if (__instance && __instance == Game.Bag) active?.ClearState();
        }
        [HideFromIl2Cpp]
        internal void Attach(VRHands hands)
        {
            left.sensor = hands.Left.Sensor;
            right.sensor = hands.Right.Sensor;
        }
        [HideFromIl2Cpp]
        internal void ClearState()
        {
            left.Clear();
            right.Clear();
            gripping = planted = sampled = false;
            held = Held.Empty;
            watering = null;
            water = elapsed = 0;
            velocity = Vector3.zero;
        }

        [HideFromIl2Cpp]
        static Component Below(Vector3 p,Vector3 v,bool toss)
        {
            int n = toss ? 12 : 1;
            for (int i=0;i<n;i++)
            {
                var step = toss ? v*.05f + Physics.gravity*.00125f : Vector3.down*.45f;
                if (Physics.Raycast(p,step.normalized,out var hit,step.magnitude,
                    Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))
                    return step.y < 0 && hit.normal.y>.45f ? Actions.Soil(hit.collider) : null;
                p += step;
                v += Physics.gravity*.05f;
            }
            return null;
        }

        [HideFromIl2Cpp]
        static void Grab(Hand h, Touch state)
        {
            if (!h.Valid || h.Grip<.45f) { state.Clear(); return; }
            if (state.grabbed || h.Grip<.7f) return;
            Component nearest = null;
            float best = float.MaxValue;
            state.sensor.Contacts.RemoveWhere(c=>!c || !c.enabled || !c.gameObject.activeInHierarchy);
            foreach (var c in state.sensor.Contacts)
            {
                var crop = Actions.RipeCrop(c);
                if (!crop) continue;
                float distance = (c.bounds.center-h.T.position).sqrMagnitude;
                if (distance<best) { best = distance; nearest = crop; }
            }
            if (!nearest || nearest != state.target) state.duration = 0;
            state.target = nearest;
            if (nearest && (state.duration += Time.deltaTime) >= .22f)
            {
                state.grabbed = true;
                Actions.Harvest(nearest);
            }
        }

        [HideFromIl2Cpp]
        internal void Tick(VRHands hands,bool busy)
        {
            if (!LocalPlayerScope.Solo || Actions == null || busy || Time.deltaTime<=0) { ClearState(); return; }
            var h = hands.Right;
            if (!h.Valid) { Grab(hands.Left,left); right.Clear(); gripping = sampled = false; water = elapsed = 0; return; }
            var item = Actions.ReadHeld(h.T);
            if (item != held) { ClearState(); held = item; }
            if (item == Held.Empty)
            {
                Grab(hands.Left,left);
                if (!left.grabbed) Grab(h,right);
                return;
            }
            float dt = Mathf.Min(Time.deltaTime,.05f);
            var p = h.Tip;
            if (sampled) velocity = Vector3.Lerp(velocity, Vector3.ClampMagnitude((p-previous)/Time.deltaTime,4),.5f);
            previous = p;
            sampled = true;
            bool release = gripping && h.Grip < .35f;
            if (h.Grip>.7f && !gripping) { gripping = true; planted = false; }
            if (release) gripping = false;
            float tilt = Vector3.Dot(h.T.forward,Vector3.down);
            if (item == Held.Seed && !planted && (release || gripping && tilt>.65f))
            {
                bool toss = release && velocity.magnitude>.4f;
                var soil = Below(p,velocity,toss);
                if (soil)
                {
                    planted = true;
                    Actions.Plant(soil);
                }
            }
            if (item != Held.Water || !gripping || tilt<=.2f)
            {
                water = elapsed = 0;
                watering = null;
                return;
            }
            var pot = Below(p,default,false);
            if (!pot || pot != watering) { water = elapsed = 0; watering = pot; }
            if (!pot) return;
            water += Mathf.InverseLerp(.2f,1,tilt)*dt;
            elapsed += dt;
            if (elapsed>=.1f)
            {
                Actions.Pour(pot,water);
                water = elapsed = 0;
            }
        }
    }
}
