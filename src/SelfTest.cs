// The mod's desktop self-test, suite "main": test.cmd. Left out of the players' build.
// A gun in the right hand and its magazine in the left, both through the game's own grab. The magazine is put at set
// distances and tilts from where it starts to go in, and the well is read.
using System.Collections;
using Footlong;
using TubeKit;
using UnityEngine;
using XRHand = Footlong.Input.XRHand;

namespace MagAssist
{
    internal static class SelfTests
    {
        internal static void Add(TubeMod mod) =>
            mod.SelfTest.Suite("main", run => new Test(run).Run(), new SelfTestOptions { TimeLimitSeconds = 900 });

        sealed class Test
        {
            readonly SelfTestRun run;
            TestHands hands;
            GameObject gun, mag;
            MagazineWell well;
            Magazine magazine;

            internal Test(SelfTestRun r) { run = r; }

            internal IEnumerator Run()
            {
                run.Stage("wait for the Hub", 900);
                yield return run.WaitForHub();
                yield return run.WaitSettled();
                run.Check("the patch is in place", Plugin.Patch.IsAvailable, Plugin.Patch.ToString());
                run.Log($"settings: reach {Settings.ReachChoice.Value}, angle {Settings.AngleChoice.Value}");
                Settings.ReachChoice.ConfigFile.SaveOnConfigSet = false;
                run.Stage("settings page", 120);
                yield return run.OpenSettings(Settings.Page);
                run.Check("the page has its two rows", Settings.Page.Rows.Count == 2 && run.SettingShown(Settings.Page.Rows[0]) == Settings.ReachChoice.Value,
                    run.SettingShown(Settings.Page.Rows[0]) + ", " + run.SettingShown(Settings.Page.Rows[1]));
                hands = new TestHands();
                yield return TestHands.Frames(60);
                foreach (string id in new[] { "AKM", "M4A1", "SCARL", "G17Gen3" })
                {
                    run.Stage(id, 240);
                    yield return run.Guard(id, OneGun(id));
                    hands.Let(XRHand.Left);
                    hands.Let(XRHand.Right);
                    yield return TestHands.Frames(5);
                    if (mag != null) Object.Destroy(mag);
                    if (gun != null) Object.Destroy(gun);
                    yield return TestHands.Frames(5);
                }
            }

            // The magazine's place: back along the way it goes in, and tilted.
            void PutMag(float back, float tilt)
            {
                Pose start = well.GetMagazinePose(0f);
                Vector3 inward = well.transform.TransformPoint(well.GetMagazinePose(1f).position) - well.transform.TransformPoint(start.position);
                if (inward.sqrMagnitude < 1e-8f) inward = well.transform.up;
                Quaternion rot = well.transform.rotation * start.rotation * Quaternion.AngleAxis(tilt, Vector3.right);
                Vector3 pos = well.transform.TransformPoint(start.position) - inward.normalized * back;
                Transform c = hands.Left.controller, m = magazine.transform;
                Quaternion relRot = Quaternion.Inverse(m.rotation) * c.rotation;
                Vector3 relPos = Quaternion.Inverse(m.rotation) * (c.position - m.position);
                hands.Put(XRHand.Left, new Pose(pos + rot * relPos, rot * relRot));
            }

            IEnumerator Place(float back, float tilt)
            {
                for (int i = 0; i < 4; i++)     // the hold settles, so its offset is read again
                {
                    if (well.CurrentMagazine != null) yield break;
                    PutMag(back, tilt);
                    yield return TestHands.Frames(12);
                }
            }

            // A well the magazine is hooked into and then turned: hooked from 'back' metres away with the turn already
            // 'turned' done, then the hand turns it home. 'closing': the hand also comes the rest of the way meanwhile.
            // It must stay in the well, follow the hand, and lock.
            IEnumerator RockIn(string id, Vector3 at, Quaternion level, float back, float turned, bool closing, Vector3 aside = default)
            {
                string what = $"{id}: hooked in at {back * 100f:0} cm{(turned > 0f ? $", {turned * 100f:0}% turned" : "")}{(closing ? ", hand closing in" : "")}{(aside != default ? ", from the side " + aside.ToString("F2") : "")}";
                well.RemoveMagazine(false);
                hands.Put(XRHand.Left, new Pose(at + level * new Vector3(-0.35f, -0.35f, 0f), level));
                yield return TestHands.Frames(70);
                Settings.ReachChoice.Value = back > 0.1f ? "20 cm" : "10 cm";
                Transform w = well.transform, m = magazine.transform, c = hands.Left.controller;
                Vector3 off = new Vector3(0f, -back, 0f) + aside;
                Quaternion relRot = Quaternion.identity; Vector3 relPos = Vector3.zero;
                void Rel() { relRot = Quaternion.Inverse(m.rotation) * c.rotation; relPos = Quaternion.Inverse(m.rotation) * (c.position - m.position); }
                void Put(float t, Vector3 o)
                {
                    Pose p = well.GetMagazinePose(t);
                    Quaternion rot = w.rotation * p.rotation;
                    hands.Put(XRHand.Left, new Pose(w.TransformPoint(p.position + o) + rot * relPos, rot * relRot));
                }
                for (int i = 0; i < 12 && well.CurrentMagazine == null; i++)
                {
                    Rel();
                    Put(turned, i < 4 ? new Vector3(0f, -0.15f - back, 0f) : off);     // out of reach until the hold has settled
                    float end = Time.time + 0.2f;
                    while (Time.time < end && well.CurrentMagazine == null) yield return null;
                }
                if (well.CurrentMagazine == null) { run.Check(what + ": taken", false, Where()); yield break; }
                bool lost = false;
                float worst = 0f;
                string path = "";
                float from = Position();
                float start = Time.time;
                const float Turn = 1f;
                for (int next = 0; Time.time < start + Turn + 0.4f;)
                {
                    float s = Mathf.Clamp01((Time.time - start) / Turn), t = Mathf.Lerp(turned, 1.05f, s);
                    Put(t, closing ? off * (1f - s) : off);
                    yield return null;
                    if (well.CurrentMagazine == null) { lost = true; path += $" out at {s:0.00}"; break; }
                    if (s < 1f) worst = Mathf.Max(worst, Mathf.Abs(Position() - Mathf.Clamp01(t)));
                    if (s >= next * 0.25f) { path += $" {t:0.00}>{Position():0.00}"; next++; }
                }
                bool locked = !lost && (bool)TestHands.Get(well, "_magazineLocked");
                run.Check(what + ": turned home and locked", locked, $"started at {from:0.00}, hand>magazine{path}, farthest apart {worst:0.00}");
            }

            // Hooked in from 'back' metres, then pulled 12 cm along 'pull' (the gun's directions) without turning.
            IEnumerator PullOut(string id, Vector3 at, Quaternion level, float back, string way, Vector3 pull, System.Action<bool> done)
            {
                well.RemoveMagazine(false);
                hands.Put(XRHand.Left, new Pose(at + level * new Vector3(-0.35f, -0.35f, 0f), level));
                yield return TestHands.Frames(70);
                Settings.ReachChoice.Value = "10 cm";
                Transform w = well.transform, m = magazine.transform, c = hands.Left.controller;
                Vector3 from = Vector3.zero; Quaternion rot = Quaternion.identity;
                for (int i = 0; i < 12 && well.CurrentMagazine == null; i++)
                {
                    Quaternion relRot = Quaternion.Inverse(m.rotation) * c.rotation;
                    Vector3 relPos = Quaternion.Inverse(m.rotation) * (c.position - m.position);
                    Pose p = well.GetMagazinePose(0f);
                    Quaternion r = w.rotation * p.rotation;
                    from = w.TransformPoint(p.position + new Vector3(0f, -back * (i < 4 ? 7f : 1f), 0f)) + r * relPos;
                    rot = r * relRot;
                    hands.Put(XRHand.Left, new Pose(from, rot));
                    float end = Time.time + 0.2f;
                    while (Time.time < end && well.CurrentMagazine == null) yield return null;
                }
                if (well.CurrentMagazine == null) { run.Check($"{id}: pull {way} from {back * 100f:0} cm: taken", false, Where()); yield break; }
                float start = Time.time, moved = 0f;
                while (Time.time < start + 0.8f && well.CurrentMagazine != null)
                {
                    moved = Mathf.Clamp01((Time.time - start) / 0.6f) * 0.12f;
                    hands.Put(XRHand.Left, new Pose(from + level * pull.normalized * moved, rot));
                    yield return null;
                }
                bool came = well.CurrentMagazine == null;
                run.Log($"{id}: from {back * 100f:0} cm pulled {way}: " + (came ? $"out after {moved * 100f:0.0} cm" : $"stays, at {Position():0.00}"));
                done(came);
            }

            float Position() => (float)TestHands.Get(TestHands.Get(well, "_magazineIntegrator"), "position");

            string Where()
            {
                Pose s = well.GetMagazinePose(0f);
                return $"{Vector3.Distance(magazine.transform.position, well.transform.TransformPoint(s.position)) * 100f:0.0} cm, " +
                    $"{Quaternion.Angle(magazine.transform.rotation, well.transform.rotation * s.rotation):0} degrees, in the well: {well.CurrentMagazine != null}";
            }

            IEnumerator OneGun(string id)
            {
                Vector3 ahead = Vector3.ProjectOnPlane(hands.Head.forward, Vector3.up).normalized;
                Quaternion level = Quaternion.LookRotation(ahead, Vector3.up);
                Vector3 at = hands.Head.position + ahead * 0.4f - Vector3.up * 0.15f;
                hands.Put(XRHand.Right, new Pose(at, level));
                hands.Put(XRHand.Left, new Pose(at + level * new Vector3(-0.35f, -0.35f, 0f), level));
                yield return run.Spawn(id, at + ahead * 0.3f, g => gun = g);
                yield return run.Spawn(run.Arms.MagazineFor(id), at + level * new Vector3(-0.35f, -0.35f, 0.1f), g => mag = g);
                magazine = mag.GetComponentInChildren<Magazine>();
                var firearm = gun.GetComponentInChildren<FirearmBase>();
                well = gun.GetComponentInChildren<MagazineWell>();
                if (well.CurrentMagazine != null)
                {
                    yield return run.Arms.Release(gun, g => { if (g != null) Object.Destroy(g); });
                    yield return TestHands.Frames(5);
                }
                foreach (var b in gun.GetComponentsInChildren<Rigidbody>()) b.isKinematic = false;
                hands.Grab(XRHand.Right, firearm.interactable.Root, firearm.mainGrip);
                hands.Grab(XRHand.Left, magazine.GetComponent<Interactable>().Root, null);
                yield return TestHands.Frames(40);
                run.Check(id + ": both hands hold", firearm.mainGrip.IsBeingHeld && hands.Left.HoldingInteractable != null && hands.Left.HoldingInteractable.GetComponent<Magazine>() == magazine);

                Settings.AngleChoice.Value = "60 degrees";
                Settings.ReachChoice.Value = "Off";
                yield return Place(0.07f, 0f);
                run.Check(id + ": off, at 7 cm it is not taken", well.CurrentMagazine == null, Where());
                Settings.ReachChoice.Value = "10 cm";
                yield return Place(0.16f, 0f);
                run.Check(id + ": reach 10 cm, at 16 cm it is not taken", well.CurrentMagazine == null, Where());
                yield return Place(0.16f, 80f);
                yield return Place(0.07f, 80f);
                run.Check(id + ": at 7 cm and 80 degrees off it is not taken", well.CurrentMagazine == null, Where());
                yield return Place(0.16f, 80f);
                yield return Place(0.16f, 0f);
                int before = MagWellPatch.Taken;
                yield return Place(0.07f, 0f);
                run.Check(id + ": at 7 cm and lined up it is taken", MagWellPatch.Taken == before + 1, Where());
                if ((string)TestHands.Get(well, "_insertionType").ToString() == "Hinge")
                {
                    Quaternion toGun = Quaternion.Inverse(level) * well.transform.rotation;
                    run.Log($"{id}: hinge axis {toGun * well.HingeAxis}, shelf normal {toGun * well.HingeShelfNormal}, well up {toGun * Vector3.up}, in the gun's directions; turns {well.HingeRotationDegrees:0} degrees, can come out below {well.HingeExtractionThresholdNrm:0.00}, {well.HingeExtractionMovement * 100f:0.0} cm");
                    foreach (float back in new[] { 0.02f, 0.05f, 0.09f, 0.14f })
                    {
                        yield return RockIn(id, at, level, back, 0f, false);
                        yield return RockIn(id, at, level, back, 0f, true);
                        yield return RockIn(id, at, level, back, 0.4f, false);
                    }
                    foreach (bool closing in new[] { false, true })
                    {
                        yield return RockIn(id, at, level, 0.03f, -0.35f, closing);
                        foreach (float x in new[] { -0.035f, 0.035f })
                            foreach (float z in new[] { -0.035f, 0.035f })
                                yield return RockIn(id, at, level, 0.04f, 0f, closing, new Vector3(x, 0f, z));
                    }
                    foreach (float back in new[] { 0.02f, 0.09f })
                    {
                        int came = 0;
                        foreach (var (way, pull) in new[] { ("down", Vector3.down), ("forward", Vector3.forward), ("back", Vector3.back),
                            ("down and forward", new Vector3(0f, -1f, 1f)), ("down and back", new Vector3(0f, -1f, -1f)) })
                            yield return PullOut(id, at, level, back, way, pull, o => { if (o) came++; });
                        run.Check($"{id}: hooked in at {back * 100f:0} cm, it can be pulled out again", came > 0, came + " of 5 ways");
                    }
                }
                yield return run.Picture(id, at + level * new Vector3(-0.8f, 0f, 0.2f), at + ahead * 0.2f, 50f);
            }
        }
    }
}
