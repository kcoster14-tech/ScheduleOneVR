using Il2CppInterop.Runtime;
using ScheduleOne.Equipping;
using ScheduleOne.Interaction;
using ScheduleOne.ObjectScripts;
using ScheduleOne.PlayerScripts;
using ScheduleOne.Trash;
using ScheduleOne.TV;
using UnityEngine;

namespace ScheduleOneVR
{
    // Managed per-hand state. Native trigger callbacks live on HandContact.
    internal sealed class PropHands
    {
        readonly GripState left = new GripState(), right = new GripState();
        bool failed;

        internal void Clear()
        {
            left.Reset();
            right.Reset();
        }

        internal void FixedStep()
        {
            if (failed) return;
            try { left.Follow(); right.Follow(); }
            catch (System.Exception ex)
            {
                failed = true;
                Game.Log("Prop movement suspended for this session: " + ex);
                Clear();
            }
        }

        internal void Tick(VRHands hands, Transform head, bool busy)
        {
            if (failed) return;
            try
            {
                if (busy || Time.timeScale <= 0 || !Application.isFocused || !LocalPlayerScope.Solo)
                {
                    Clear();
                    return;
                }
                var bag = Game.Bag;
                if (!bag || !bag.HotbarEnabled) { Clear(); return; }
                var tool = bag.Equippable;
                bool empty = !tool && bag.EquippedItem == null;
                left.Step(hands.Left, right, head, empty, null);
                right.Step(hands.Right, left, head, empty, tool?.TryCast<Equippable_TrashGrabber>());
            }
            catch (System.Exception ex)
            {
                failed = true;
                Game.Log("Hand interactions suspended for this session: " + ex);
                Clear();
            }
        }

        sealed class GripState
        {
            Rigidbody body;
            readonly System.Collections.Generic.List<Collider> excluded = new System.Collections.Generic.List<Collider>();
            CharacterController playerBody;

            // Some generated physics wrappers omit the optional pair query.
            static readonly System.Reflection.MethodInfo getIgnored = typeof(Physics).GetMethod(
                "GetIgnoreCollision", new[] { typeof(Collider), typeof(Collider) });

            void ExcludePlayer()
            {
                var player = LocalPlayerScope.Current;
                playerBody = player ? player.CharacterController : null;
                if (!playerBody) return;
                var parts = body.GetComponentsInChildren(Il2CppType.Of<Collider>(), true);
                for (int i = 0; i < parts.Length; i++)
                {
                    var c = parts[i]?.TryCast<Collider>();
                    if (!c || !c.enabled || c.isTrigger || !c.gameObject.activeInHierarchy ||
                        c.attachedRigidbody != body || getIgnored?.Invoke(null, new object[] { c, playerBody }) is true) continue;
                    Physics.IgnoreCollision(c, playerBody, true);
                    excluded.Add(c);
                }
            }

            void RestorePairs()
            {
                foreach (var c in excluded)
                {
                    try { if (c && playerBody) Physics.IgnoreCollision(c, playerBody, false); }
                    catch (System.Exception e) { Game.Log?.Invoke("Prop collision restore " + e.Message); }
                }
                excluded.Clear();
                playerBody = null;
            }
            InteractableObject action;
            Transform palm;
            Vector3 offset, lastLocal, velocity;
            Quaternion relative;
            bool armed, down, sampled, used;
            Equippable_TrashGrabber heldTool;

            internal void Reset()
            {
                armed = sampled = down = used = false;
                velocity = Vector3.zero;
                heldTool = null;
                Release(false);
            }

            void Release(bool toss)
            {
                RestorePairs();
                var old = action;
                var prop = body;
                body = null;
                action = null;
                if (prop)
                {
                    prop.isKinematic = false;
                    prop.velocity = toss && velocity.sqrMagnitude > .36f
                        ? Vector3.ClampMagnitude(velocity, 3f) : Vector3.zero;
                }
                if (old) old.EndInteract();
            }

            internal void Follow()
            {
                if (!body || !palm) return;
                var target = palm.TransformPoint(offset);
                if ((target - body.position).sqrMagnitude > .36f) { Reset(); return; }
                body.MovePosition(target);
                body.MoveRotation(palm.rotation * relative);
            }

            internal void Step(Hand hand, GripState other, Transform head, bool empty, Equippable_TrashGrabber tool)
            {
                if (!hand.Valid) { Reset(); return; }
                palm = hand.T;
                var local = palm.localPosition;
                float dt = Time.unscaledDeltaTime;
                if (sampled && dt > .001f && dt < .1f)
                {
                    var v = palm.parent.TransformDirection((local - lastLocal) / dt);
                    velocity = Vector3.Lerp(velocity, Vector3.ClampMagnitude(v, 4f), .55f);
                }
                else velocity = Vector3.zero;
                sampled = true;
                lastLocal = local;

                if ((down && heldTool != tool) || (!empty && !tool)) { Reset(); return; }
                if (!armed)
                {
                    armed = hand.Grip <= .35f;
                    return;
                }
                bool start = !down && hand.Grip >= .7f;
                if (start) { down = true; used = false; heldTool = tool; }
                if (!down) return;
                bool release = hand.Grip <= .35f;
                var contacts = hand.Sensor.Contacts;
                contacts.RemoveWhere(c => !c || !c.enabled || !c.gameObject.activeInHierarchy);
                if (tool && !used)
                {
                    bool tilted = Vector3.Dot(palm.forward, Vector3.down) >= .72f;
                    if ((tilted && !release) || (release && velocity.sqrMagnitude > .64f))
                        TryEmptyGrabber(tool, hand.Sensor);
                }
                if (release)
                {
                    down = false;
                    heldTool = null;
                    Release(true);
                    return;
                }
                if (!empty) return;
                if (action)
                {
                    if (!action.isActiveAndEnabled || !StillTouching(hand.Sensor, action)) Release(false);
                    return;
                }
                if (body || used || contacts.Count == 0) return;
                // Allow reaching into a trigger with Grip already held.
                Collider nearest = null;
                InteractableObject chosen = null;
                float best = float.PositiveInfinity;
                var center = palm.TransformPoint(Vector3.forward * .055f);
                foreach (var hit in contacts)
                {
                    float distance = (hit.bounds.ClosestPoint(center) - center).sqrMagnitude;
                    if (distance >= best || distance > .01f) continue;
                    var target = Fixture(hit);
                    if (target)
                    {
                        if (other.action == target || !target.isActiveAndEnabled ||
                            target.interactionState != InteractableObject.EInteractableState.Default ||
                            (target.LimitInteractionAngle && !target.CheckAngleLimit(head.position)) ||
                            (target.MaxInteractionRange > 0 &&
                             Vector3.Distance(head.position, center) > target.MaxInteractionRange)) continue;
                    }
                    else if (!LooseProp(hit, other.body)) continue;
                    nearest = hit;
                    chosen = target;
                    best = distance;
                }
                if (!nearest) return;
                used = true;
                if (chosen)
                {
                    action = chosen;
                    chosen.StartInteract();
                    return;
                }
                body = nearest.attachedRigidbody;
                offset = palm.InverseTransformPoint(body.position);
                relative = Quaternion.Inverse(palm.rotation) * body.rotation;
                ExcludePlayer();
                body.isKinematic = true;
            }

            static bool LooseProp(Collider hit, Rigidbody reserved)
            {
                var rb = hit.attachedRigidbody;
                if (hit.isTrigger || !rb || rb == reserved || rb.isKinematic || !rb.useGravity ||
                    rb.mass > 3f || rb.constraints != RigidbodyConstraints.None ||
                    hit.bounds.size.sqrMagnitude > .75f || rb.transform.parent) return false;
                // Exclude character rigs, scripted pickups and objects with game/network ownership.
                return rb.GetComponentsInChildren(Il2CppType.Of<MonoBehaviour>(), true).Length == 0 &&
                       rb.GetComponentsInChildren(Il2CppType.Of<Joint>(), true).Length == 0;
            }

            static InteractableObject Fixture(Collider hit)
            {
                var tv = hit.GetComponentInParent<TVInteractable>();
                if (tv && tv.isActiveAndEnabled) return tv.IntObj;
                var bed = hit.GetComponentInParent<Bed>();
                if (bed && bed.isActiveAndEnabled) return bed.intObj;
                var toilet = hit.GetComponentInParent<Toilet>();
                return toilet && toilet.isActiveAndEnabled ? toilet.IntObj : null;
            }

            static bool StillTouching(HandContact sensor, InteractableObject target)
            {
                foreach (var c in sensor.Contacts)
                    if (Fixture(c) == target) return true;
                return false;
            }

            void TryEmptyGrabber(Equippable_TrashGrabber tool, HandContact sensor)
            {
                if (!tool.isActiveAndEnabled || tool.trashGrabberInstance == null ||
                    tool.trashGrabberInstance.GetTotalSize() <= 0) return;
                foreach (var hit in sensor.Contacts)
                {
                    var zone = hit.GetComponentInParent<TrashContainerCollider>();
                    if (!hit.isTrigger || !zone || !zone.isActiveAndEnabled || !zone.Container ||
                        zone.Container.TrashLevel >= zone.Container.TrashCapacity) continue;
                    used = true;
                    tool.EjectTrash();
                    return;
                }
            }
        }
    }
}
