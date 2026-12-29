// MagazineWell.Update runs each frame for every well. After it, an empty well of a gun held by its main grip takes the
// magazine in the other hand when that is near enough to where it would start to go in, and roughly lined up. The game's
// own TryInsertMagazine does it, with all its rules (does it fit, was it just taken out). From there the magazine moves in
// with the hand as always.
//
// Wells the magazine is hooked into and then turned home (AK, SCAR-H: InsertionType.Hinge) need more. There the game keeps
// where the hand holds the magazine as an arm that turns with the hand. Taken from a distance, that distance would be part
// of the arm: turning the hand swings the magazine's place away from the hinge, and past about 1 cm the game takes it out
// again. So the hand counts as being at the magazine from then on (Well.Shift), for as long as it holds it there. When the
// hand then comes nearer, as it does by itself while turning, the shift gets smaller instead of the magazine being pushed
// out; moved away from the gun, it comes out as always. And the magazine starts turned as far as it was held, not all the
// way back.
using System;
using System.Runtime.CompilerServices;
using Footlong;
using HarmonyLib;
using UnityEngine;

namespace MagAssist
{
    internal static class MagWellPatch
    {
        /// <summary>Metres a magazine that was just pulled out has to come back before it is taken again.</summary>
        const float ComeBack = 0.03f;

        /// <summary>Metres the hand may move away from a hooked magazine before the game's own rule for taking it out counts.</summary>
        const float Slack = 0.01f;

        // The magazine that last left the well, and the farthest it has been since.
        sealed class Well
        {
            internal Magazine Before, Left; internal float Farthest;
            // In the well's space: where the hand would hold the magazine that was taken (Hold), and from the hand to there
            // (Shift). For this hand only.
            internal bool Shifted, Settled; internal Vector3 Hold, Shift; internal InteractionHand Hand;
            // The nearest the hand has been to where it would hold the magazine, along the plane it turns in.
            internal float Nearest;
        }

        static readonly ConditionalWeakTable<MagazineWell, Well> Wells = new ConditionalWeakTable<MagazineWell, Well>();
        static AccessTools.FieldRef<MagazineWell, FirearmBase> firearmOf;
        static AccessTools.FieldRef<MagazineWell, MagazineWell.InsertionType> insertionOf;
        static AccessTools.FieldRef<MagazineWell, Pose> offsetOf;
        static AccessTools.FieldRef<MagazineWell, VerletIntegrator> integratorOf;
        static bool failed;

        internal static int Taken;      // for the self-test

        internal static void Apply(Harmony harmony)
        {
            var field = AccessTools.DeclaredField(typeof(MagazineWell), "_firearm") ?? throw new MissingFieldException("MagazineWell", "_firearm");
            firearmOf = AccessTools.FieldRefAccess<MagazineWell, FirearmBase>(field);
            var insertion = AccessTools.DeclaredField(typeof(MagazineWell), "_insertionType") ?? throw new MissingFieldException("MagazineWell", "_insertionType");
            insertionOf = AccessTools.FieldRefAccess<MagazineWell, MagazineWell.InsertionType>(insertion);
            var offset = AccessTools.DeclaredField(typeof(MagazineWell), "_controllerPoseOffset") ?? throw new MissingFieldException("MagazineWell", "_controllerPoseOffset");
            offsetOf = AccessTools.FieldRefAccess<MagazineWell, Pose>(offset);
            var integrator = AccessTools.DeclaredField(typeof(MagazineWell), "_magazineIntegrator") ?? throw new MissingFieldException("MagazineWell", "_magazineIntegrator");
            integratorOf = AccessTools.FieldRefAccess<MagazineWell, VerletIntegrator>(integrator);
            var update = AccessTools.DeclaredMethod(typeof(MagazineWell), "Update") ?? throw new MissingMethodException("MagazineWell", "Update");
            harmony.Patch(update, new HarmonyMethod(typeof(MagWellPatch), nameof(Before)), new HarmonyMethod(typeof(MagWellPatch), nameof(After)));
            var held = AccessTools.DeclaredMethod(typeof(MagazineWell), "IsMagazineGrabPointHeld") ?? throw new MissingMethodException("MagazineWell", "IsMagazineGrabPointHeld");
            harmony.Patch(held, postfix: new HarmonyMethod(typeof(MagWellPatch), nameof(Held)));
        }

        // The hand as MagazineWell.Update reads it, once a frame while a magazine is in the well.
        static void Held(MagazineWell __instance, bool __result, GrabPoint grabPoint, InteractionHand holdingHand, ref Pose controllerPoseLocal)
        {
            if (!Wells.TryGetValue(__instance, out var state) || !state.Shifted) return;
            if (!__result || holdingHand != state.Hand)
            {
                state.Shifted = false;      // let go, or the other hand: the game reads the new hold from where it is
                return;
            }
            if (state.Settled)
            {
                try { Nearer(__instance, state, grabPoint, controllerPoseLocal); }
                catch (Exception e) { Fail(e); }
            }
            else
            {
                // The first frame: the game reads the hold in it.
                state.Settled = true;
                state.Shift = state.Hold - controllerPoseLocal.position;
                state.Nearest = Vector3.ProjectOnPlane(state.Shift, __instance.HingeAxis).magnitude;
            }
            controllerPoseLocal.position += state.Shift;
        }

        // The game takes a hooked magazine out when the hand has it off the hinge (the well's origin) on the far side of the
        // shelf, or pushes it back past where the turn starts. While the hand is no farther from the magazine than it was,
        // it is coming to it, and those parts go into the shift instead.
        static void Nearer(MagazineWell well, Well state, GrabPoint grabPoint, Pose hand)
        {
            if (integratorOf(well).position >= well.HingeExtractionThresholdNrm) return;
            Vector3 axis = well.HingeAxis;
            Vector3 off = Vector3.ProjectOnPlane(hand.position + hand.rotation * offsetOf(well).position, axis);
            float away = off.magnitude;
            if (away > state.Nearest + Slack) return;
            state.Nearest = Mathf.Min(state.Nearest, away);
            Vector3 normal = well.HingeShelfNormal;
            float past = -Vector3.Dot(off + state.Shift, normal);
            if (past > 0f) state.Shift += normal * past;
            // The way the held point goes when the magazine turns home.
            Vector3 home = Vector3.Cross(well.GetMagazinePose(integratorOf(well).position).rotation * HeldPoint(well, state, grabPoint), axis).normalized;
            float back = -Vector3.Dot(off + state.Shift, home);
            if (back > 0f) state.Shift += home * back;
        }

        // The point of the magazine the game turns it by, in the magazine's space, as MagazineWell.Update has it.
        static Vector3 HeldPoint(MagazineWell well, Well state, GrabPoint grabPoint)
        {
            Vector3 point = Vector3.zero;
            if (grabPoint.poseMatching == GrabPoint.PoseMatchingMode.Wrist)
            {
                var pose = grabPoint.ReadBlendedPose(state.Hand.xrHand);
                point = pose.bonePositions[1] + pose.boneRotations[1] * new Vector3(0f, 0f, 0.08f);
            }
            return well.CurrentMagazine.transform.InverseTransformPoint(grabPoint.transform.TransformPoint(point));
        }

        static void Before(MagazineWell __instance) => Wells.GetOrCreateValue(__instance).Before = __instance.CurrentMagazine;

        static void After(MagazineWell __instance)
        {
            try { Reach(__instance, Wells.GetOrCreateValue(__instance)); }
            catch (Exception e) { Fail(e); }
        }

        static void Fail(Exception e)
        {
            if (failed) return;
            failed = true;
            Plugin.Mod.Log.Error("Mag well reach failed: " + e);
        }

        static void Reach(MagazineWell well, Well state)
        {
            if (well.CurrentMagazine != null) return;
            state.Shifted = false;
            if (state.Before != null)
            {
                state.Left = state.Before;
                state.Farthest = 0f;
            }
            float reach = Settings.Reach;
            if (reach <= 0f || Pause.IsPaused) return;
            var gun = firearmOf(well);
            var gunHand = gun != null && gun.mainGrip != null ? gun.mainGrip.MainHoldingHand : null;
            if (gunHand == null) return;
            var other = Singleton<Player>.I.GetInteractionHand(
                gunHand.xrHand == Footlong.Input.XRHand.Right ? Footlong.Input.XRHand.Left : Footlong.Input.XRHand.Right);
            var held = other != null ? other.HoldingInteractable : null;
            var magazine = held != null ? held.GetComponent<Magazine>() : null;
            if (magazine != state.Left) state.Left = null;      // the hand let go of it
            if (magazine == null || magazine.IsInternal || magazine.currentMagazineWell != null) return;

            Pose start = well.GetMagazinePose(0f);
            Transform w = well.transform, m = magazine.transform;
            float distance = Vector3.Distance(m.position, w.TransformPoint(start.position));
            if (!(distance < reach))
            {
                state.Left = null;
                return;
            }
            if (state.Left != null)
            {
                state.Farthest = Mathf.Max(state.Farthest, distance);
                if (distance > state.Farthest - ComeBack) return;
            }
            if (Quaternion.Angle(m.rotation, w.rotation * start.rotation) > Settings.Angle) return;
            float turned = 0f;
            Vector3 hold = Vector3.zero;
            Pose hand = Pose.identity;
            bool hinge = insertionOf(well) == MagazineWell.InsertionType.Hinge && magazine.IsHeld(out _, out hand);
            if (hinge)
            {
                // The game takes one turned up to HingeExtractionThresholdNrm; from there on it could not come out again.
                turned = Mathf.Clamp(well.GetNearestNormalizedPosition(m.position, m.rotation), 0f, Mathf.Max(0f, well.HingeExtractionThresholdNrm - 0.01f));
                Pose hooked = well.GetMagazinePose(turned);
                hold = hooked.position + hooked.rotation * m.InverseTransformPoint(hand.position);
            }
            if (!well.TryInsertMagazine(magazine, turned)) return;
            state.Shifted = hinge;
            state.Settled = false;
            state.Hold = hold;
            state.Hand = other;
            state.Left = null;
            Taken++;
        }
    }
}
