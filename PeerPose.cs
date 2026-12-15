using System;
using System.Buffers.Binary;
using UnityEngine;

namespace ScheduleOneVR
{
    // Fixed little-endian payload. No names, world coordinates or arbitrary type tags.
    internal struct PeerPose
    {
        internal const int Size = 96;
        internal uint Sequence;
        internal Vector3 Head, Forward, Left, Right;
        internal Quaternion LeftRot, RightRot;
        internal float Arrived;

        internal static PeerPose Capture(Transform root, Transform camera, VRHands hands)
        {
            var inverse = Quaternion.Inverse(root.rotation);
            return new PeerPose {
                Head = root.InverseTransformPoint(camera.position),
                Forward = inverse * camera.forward,
                Left = root.InverseTransformPoint(hands.Left.T.position),
                Right = root.InverseTransformPoint(hands.Right.T.position),
                LeftRot = inverse * hands.Left.T.rotation,
                RightRot = inverse * hands.Right.T.rotation
            };
        }

        internal bool Valid =>
            Head.sqrMagnitude < 10 && (Left-Head).sqrMagnitude < 3.24f &&
            (Right-Head).sqrMagnitude < 3.24f && Unit(Forward.sqrMagnitude) &&
            Unit(Quaternion.Dot(LeftRot,LeftRot)) && Unit(Quaternion.Dot(RightRot,RightRot));
        static bool Unit(float n) => n > .98f && n < 1.02f;

        internal void Write(byte[] data, uint source, uint destination)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(data,0x31525653);
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4),source);
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(8),destination);
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(12),Sequence);
            int i = 16;
            void F(float n) { BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(i),n); i += 4; }
            void V(Vector3 v) { F(v.x); F(v.y); F(v.z); }
            void Q(Quaternion q) { F(q.x); F(q.y); F(q.z); F(q.w); }
            V(Head); V(Forward); V(Left); V(Right); Q(LeftRot); Q(RightRot);
        }

        internal static bool Read(byte[] data, uint source, uint destination, out PeerPose pose)
        {
            pose = default;
            if (data.Length != Size || BinaryPrimitives.ReadUInt32LittleEndian(data) != 0x31525653 ||
                BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4)) != source ||
                BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8)) != destination) return false;
            int i = 16;
            float F() { float n = BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(i)); i += 4; return n; }
            Vector3 V() => new Vector3(F(),F(),F());
            Quaternion Q() => new Quaternion(F(),F(),F(),F());
            pose = new PeerPose {
                Sequence = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(12)),
                Head = V(), Forward = V(), Left = V(), Right = V(), LeftRot = Q(), RightRot = Q()
            };
            return pose.Valid;
        }

        internal void Smooth(PeerPose previous, float t)
        {
            Head = Vector3.Lerp(previous.Head,Head,t);
            Forward = Vector3.Slerp(previous.Forward,Forward,t);
            Left = Vector3.Lerp(previous.Left,Left,t);
            Right = Vector3.Lerp(previous.Right,Right,t);
            LeftRot = Quaternion.Slerp(previous.LeftRot,LeftRot,t);
            RightRot = Quaternion.Slerp(previous.RightRot,RightRot,t);
        }
    }
}
