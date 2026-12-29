// The player's two hands on the desktop, for the self-test: the controllers go where the test puts them, and a hand
// holds a gun's grip through the game's own grab.
using System;
using System.Collections;
using System.Reflection;
using Footlong;
using PortTest;
using UnityEngine;
using XRHand = Footlong.Input.XRHand;

namespace MagAssist
{
    internal sealed class TestHands
    {
        const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        readonly Transform right, left;
        internal readonly InteractionHand Right, Left;
        internal readonly Transform Head;

        internal TestHands()
        {
            var player = Singleton<Player>.I;
            DesktopRig.Apply(player);
            var driver = UnityEngine.Object.FindFirstObjectByType<HandTrackingDriver>();
            right = (Transform)typeof(HandTrackingDriver).GetField("rightController", F).GetValue(driver);
            left = (Transform)typeof(HandTrackingDriver).GetField("leftController", F).GetValue(driver);
            Right = player.GetInteractionHand(XRHand.Right);
            Left = player.GetInteractionHand(XRHand.Left);
            Head = player.Head;
        }

        InteractionHand Hand(XRHand h) => h == XRHand.Right ? Right : Left;

        /// <summary>Puts the hand's controller (the transform the rig reads) at a world pose from the next frame on.</summary>
        internal void Put(XRHand h, Pose world)
        {
            Transform tracked = h == XRHand.Right ? right : left, parent = tracked.parent, used = Hand(h).controller;
            Quaternion offRot = Quaternion.Inverse(tracked.rotation) * used.rotation;
            Vector3 offPos = Quaternion.Inverse(tracked.rotation) * (used.position - tracked.position);
            Quaternion rot = world.rotation * Quaternion.Inverse(offRot);
            Vector3 pos = world.position - rot * offPos;
            DesktopRig.HandPoses[h] = parent == null ? new Pose(pos, rot)
                : new Pose(parent.InverseTransformPoint(pos), Quaternion.Inverse(parent.rotation) * rot);
        }

        internal void Grab(XRHand h, Interactable item, GrabPoint point)
        {
            Grip(h, 1f);
            Hand(h).ForceGrab(item, point);
        }

        internal void Grip(XRHand h, float v)
        {
            var i = Singleton<Footlong.Input>.I;
            if (h == XRHand.Right) i.rightGrip_raw = v; else i.leftGrip_raw = v;
        }

        internal void Let(XRHand h)
        {
            Grip(h, 0f);
            if (Hand(h).HoldingInteractable != null) Hand(h).ForceDrop();
        }

        /// <summary>Waits n sixtieths of a second of game time, and at least n frames. The desktop draws far faster.</summary>
        internal static IEnumerator Frames(int n)
        {
            float end = Time.time + n / 60f;
            for (int i = 0; i < n || Time.time < end; i++) yield return null;
        }

        internal static object Get(object o, string field)
        {
            for (Type t = o.GetType(); t != null; t = t.BaseType)
            {
                var f = t.GetField(field, F | BindingFlags.DeclaredOnly);
                if (f != null) return f.GetValue(o);
            }
            throw new MissingFieldException(o.GetType().Name, field);
        }
    }
}
