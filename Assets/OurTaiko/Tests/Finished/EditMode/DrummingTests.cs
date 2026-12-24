using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OurTaiko.World;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    /// <summary>
    /// The arms of whoever plays at a cabinet (Runtime/World/Drumming) against OTView's, whose they are written after:
    /// Fixtures/World/drum-poses.json is one play acted out there (its `about` says what is in it), copied together
    /// with Resources/World/drum.json from what `pnpm export:cabinet` writes. And what OTView does not do: a play that
    /// becomes known bit by bit.
    /// </summary>
    public class DrummingTests
    {
        static JObject said;
        static DrumGeometry geometry;

        static JObject Said => said ??= JObject.Parse(File.ReadAllText("Assets/OurTaiko/Tests/Fixtures/World/drum-poses.json"));
        static DrumGeometry Geometry => geometry ??= new DrumGeometry(File.ReadAllText("Assets/OurTaiko/Resources/World/drum.json"));

        static float3 Vector(JToken t) => new float3((float)t[0], (float)t[1], (float)t[2]);
        static List<(double Ms, int Type)> Presses => Said["presses"].Select(p => ((double)p["time"] * 1000, (int)p["key"])).ToList();

        /// <summary>The game's own person at rest.</summary>
        static DrumModel Player() => Someone((name, from) => from, null, null);

        /// <summary>
        /// The game's own person made another: `change` moves each bone's place from the one above it. The hands have
        /// a little skin around each bone, by which it is found how they hold the sticks.
        /// </summary>
        static DrumModel Someone(Func<string, float3, float3> change, float? away)
        {
            var model = Someone(change, away, new Dictionary<string, float3[]>());
            foreach (var (name, bone) in model.Bones)
            {
                if (!name.StartsWith("finger") && !name.StartsWith("metacarpal") && !name.StartsWith("wrist")) continue;
                var ends = model.Bones.Values.Where(other => other.Parent == name).Select(other => other.Position - bone.Position).DefaultIfEmpty(bone.Position - model.Bones[bone.Parent].Position);
                model.Skin.Add(name, ends.SelectMany(end => Enumerable.Range(0, 24).Select(i =>
                {
                    var across = math.normalize(math.cross(end, new float3(0.3f, 0.9f, 0.1f)));
                    return bone.Position + end * (i / 8 / 2f) + math.rotate(quaternion.AxisAngle(math.normalize(end), i % 8 * math.PI / 4), across) * 0.008f;
                })).ToArray());
            }
            return model;
        }

        static DrumModel Someone(Func<string, float3, float3> change, float? away, Dictionary<string, float3[]> skin)
        {
            var model = new DrumModel { Away = away, Skin = skin };
            foreach (var (name, bone) in (JObject)Said["rest"])
            {
                string parent = (string)bone["parent"];
                var from = Vector(bone["position"]);
                model.Bones.Add(name, new DrumModel.Bone(parent, (parent == null ? default : model.Bones[parent].Position) + change(name, from)));
            }
            return model;
        }

        /// <summary>Where a pose has a model's bones, in the cabinet's axes.</summary>
        sealed class Posed
        {
            readonly DrumModel model;
            readonly DrumPose pose;
            readonly RigidTransform stand;

            public Posed(DrumModel model, DrumBody body, DrumPose pose, int seat)
            {
                (this.model, this.pose) = (model, pose);
                stand = new RigidTransform(quaternion.RotateY(Geometry.Of(seat).Turn), Geometry.StandAt(seat, body.Away));
            }

            RigidTransform Of(string bone)
            {
                if (bone == null) return stand;
                var from = model.Bones[bone];
                int nth = DrumPose.Bones.ToList().IndexOf(bone);
                var at = from.Position - (from.Parent == null ? default : model.Bones[from.Parent].Position);
                return math.mul(Of(from.Parent), new RigidTransform(nth < 0 ? quaternion.identity : pose.Turns[nth], at));
            }

            public float3 Bone(string name) => Of(name).pos;
            /// <summary>A place on a hand's stick, so far from the hand towards the tip.</summary>
            public float3 Stick(int hand, float on) =>
                math.transform(stand, pose.StickAt[hand] + pose.StickTo[hand] * on);
            public float3 Tip(int hand) => Stick(hand, Geometry.GripToTip);
        }

        /// <summary>Degrees from one turn to another: by the chord, which small angles do not lose in rounding as an arc cosine does.</summary>
        static float Between(quaternion a, quaternion b) =>
            math.degrees(4 * math.asin(math.min(math.min(math.distance(a.value, b.value), math.distance(a.value, -b.value)) / 2, 1)));

        [Test]
        public void StrokesAreOTViews()
        {
            var strokes = new DrumStrokes(Geometry);
            foreach (var (ms, type) in Presses) strokes.Add(ms / 1000, type);
            strokes.Make(double.PositiveInfinity);
            string[] rolls = { null, "same", "kd", "dk" };
            for (int hand = 0; hand < 2; hand++)
            {
                var theirs = Said["strokes"][hand == 0 ? "left" : "right"].ToList();
                var ours = strokes.Of(hand).ToArray();
                Assert.AreEqual(theirs.Count, ours.Length);
                for (int i = 0; i < ours.Length; i++)
                {
                    Assert.AreEqual((double)theirs[i]["time"], ours[i].Time, 1e-9);
                    Assert.AreEqual((bool)theirs[i]["rim"], ours[i].Rim, $"rim at {ours[i].Time}");
                    Assert.AreEqual((int)theirs[i]["n"], ours[i].N, $"n at {ours[i].Time}");
                    Assert.AreEqual((float)theirs[i]["arm"], ours[i].Arm, 1e-4f, $"arm at {ours[i].Time}");
                    Assert.AreEqual((string)theirs[i]["roll"], rolls[(int)ours[i].Roll], $"roll at {ours[i].Time}");
                }
            }
        }

        [Test]
        public void StrokesMadeBitByBitAreThoseOfAllAtOnce()
        {
            var random = new System.Random(20261224);
            double[] gaps = { 0.005, 0.02, 0.04, 0.05, 0.06, 0.08, 0.1, 0.15, 0.3 };
            for (int run = 0; run < 200; run++)
            {
                var bits = new DrumStrokes(Geometry);
                var all = new List<(double Time, int Type)>();
                double time = 1, until = 0;
                for (int i = 0; i < 60; i++)
                {
                    // Runs of a hand, and now and then the clock set back.
                    int type = random.Next(3) > 0 && i > 0 ? all[i - 1].Type / 2 * 2 + random.Next(2) : random.Next(4);
                    time += random.Next(12) == 0 ? -0.03 : gaps[random.Next(gaps.Length)];
                    all.Add((time, type));
                    bits.Add(time, type);
                    if (random.Next(3) > 0) continue;
                    until = math.max(until, time + (random.Next(2) == 0 ? 0.1 : -0.05));
                    bits.Make(until);
                    var whole = new DrumStrokes(Geometry);
                    foreach (var (at, each) in all) whole.Add(at, each);
                    whole.Make(until);
                    for (int hand = 0; hand < 2; hand++)
                    {
                        var expected = whole.Of(hand).ToArray();
                        var actual = bits.Of(hand).ToArray();
                        CollectionAssert.AreEqual(expected.Select(s => (s.Time, s.Rim, s.N, s.Roll)), actual.Select(s => (s.Time, s.Rim, s.N, s.Roll)), $"run {run}, hit {i}");
                        for (int k = 0; k < actual.Length; k++) Assert.AreEqual(expected[k].Arm, actual[k].Arm, 1e-5f, $"run {run}, hit {i}, stroke {k}");
                    }
                }
            }
        }

        [Test]
        public void ArmsAreWhereOTViewHasThem([Values(1, 2)] int seat)
        {
            var model = Player();
            var body = new DrumBody(model, Geometry);
            var pose = new DrumPose(body, seat);
            var posed = new Posed(model, body, pose, seat);
            var play = new DrumPerformance(Geometry);
            play.Play(Presses);
            var there = Said["seats"].First(s => (int)s["seat"] == seat);
            Assert.Less(math.distance(Vector(there["position"]), Geometry.StandAt(seat, body.Away)), 1e-5f);
            var bones = Said["bones"].Select(name => DrumPose.Bones.ToList().IndexOf((string)name)).ToArray();

            float furthest = 0, mostTurned = 0;
            string where = "", turnedWhere = "";
            foreach (var sample in there["samples"])
            {
                double time = (double)sample["time"];
                play.Pose(time * 1000, pose);
                for (int hand = 0; hand < 2; hand++)
                {
                    var theirs = sample[hand == 0 ? "left" : "right"];
                    string side = hand == 0 ? "_L" : "_R";
                    void Compare(string what, float3 ours)
                    {
                        float off = math.distance(Vector(theirs[what]), ours);
                        if (off > furthest) (furthest, where) = (off, $"{what}{side} at {time}");
                    }
                    Compare("shoulder", posed.Bone("upperarm01" + side));
                    Compare("elbow", posed.Bone("lowerarm01" + side));
                    Compare("wrist", posed.Bone("wrist" + side));
                    Compare("grip", posed.Stick(hand, 0));
                    Compare("tip", posed.Tip(hand));
                    Compare("end", posed.Stick(hand, Geometry.GripToTip - Geometry.StickLength));
                }
                var turns = sample["turns"].ToList();
                for (int i = 0; i < bones.Length; i++)
                {
                    float off = Between(pose.Turns[bones[i]], new quaternion(new float4(Vector(turns[i]), (float)turns[i][3])));
                    if (off > mostTurned) (mostTurned, turnedWhere) = (off, $"{DrumPose.Bones[bones[i]]} at {time}");
                }
            }
            TestContext.WriteLine($"furthest {furthest * 1000:0.###} mm ({where}), most turned {mostTurned:0.###}° ({turnedWhere})");
            Assert.Less(furthest, 0.0005f, where);
            Assert.Less(mostTurned, 0.1f, turnedWhere);
        }

        /// <summary>Plays the presses in batches (ms apart), each hit known at least `ahead` ms before it is shown, and calls `each` frame.</summary>
        static void Live(List<(double Ms, int Type)> presses, double ahead, double batch, DrumPerformance play, DrumPose pose, double until, Action<double> each, double frame = 1000 / 120.0)
        {
            int sent = 0;
            double known = double.NegativeInfinity;
            for (double ms = 0; ms <= until; ms += frame)
            {
                if (known < ms + ahead)
                {
                    known = ms + ahead + batch;
                    // A record goes back a little at times: what is sent is all there is up to then.
                    for (; sent < presses.Count && presses[sent].Ms <= known; sent++) play.Append(presses[sent].Ms, presses[sent].Type);
                    play.Known(known);
                }
                play.Pose(ms, pose);
                each(ms);
            }
        }

        [Test]
        public void KnownFarEnoughAheadItIsTheSameAsAllAtOnce()
        {
            var body = new DrumBody(Player(), Geometry);
            DrumPose live = new DrumPose(body, 1), whole = new DrumPose(body, 1);
            var play = new DrumPerformance(Geometry);
            play.Play(Presses);
            Live(Presses, 700, 100, new DrumPerformance(Geometry), live, 21000, ms =>
            {
                play.Pose(ms, whole);
                // Until its first hit is known a hand waits over the middle of where it strikes.
                if (ms < 1800) return;
                for (int hand = 0; hand < 2; hand++) Assert.Less(math.distance(live.StickAt[hand], whole.StickAt[hand]), 1e-4f, $"hand {hand} at {ms}");
                for (int i = 0; i < live.Turns.Length; i++)
                    Assert.Less(Between(live.Turns[i], whole.Turns[i]), 0.1f, $"{DrumPose.Bones[i]} at {ms}");
            });
        }

        [Test]
        public void HoweverLateItIsKnownNothingJumpsAndHitsLand([Values(400, 200, 100, 60, 0)] double ahead)
        {
            var model = Player();
            var body = new DrumBody(model, Geometry);
            var pose = new DrumPose(body, 2);
            var posed = new Posed(model, body, pose, 2);
            const double Frame = 1000 / 240.0;

            // The quickest a tip is when all is known, over as long as a frame.
            float Quickest(Action<Action<double>> run)
            {
                float most = 0;
                var last = new float3[2];
                run(ms =>
                {
                    for (int hand = 0; hand < 2; hand++)
                    {
                        var tip = posed.Tip(hand);
                        if (ms > 0) most = math.max(most, math.distance(tip, last[hand]));
                        last[hand] = tip;
                    }
                });
                return most * 240;
            }
            float usual = Quickest(each => Live(Presses, 5000, 0, new DrumPerformance(Geometry), pose, 21000, each, Frame));

            float off = 0;
            var hits = new DrumStrokes(Geometry);
            foreach (var (ms, type) in Presses) hits.Add(ms / 1000, type);
            hits.Make(double.PositiveInfinity);
            var next = new int[2];
            float quickest = Quickest(each => Live(Presses, ahead, 0, new DrumPerformance(Geometry), pose, 21000, ms =>
            {
                each(ms);
                for (int hand = 0; hand < 2; hand++)
                {
                    var strokes = hits.Of(hand);
                    if (next[hand] == strokes.Length || strokes[next[hand]].Time * 1000 > ms) continue;
                    next[hand]++;
                    // The first frame after it was struck: the tip is still by the skin.
                    DrumStick.Face(Geometry, Geometry.Of(2).Centre.y, body.Away, out var centre, out _, out var outward);
                    float over = math.dot(pose.StickAt[hand] + pose.StickTo[hand] * Geometry.GripToTip - centre, outward);
                    off = math.max(off, over);
                }
            }, Frame));
            TestContext.WriteLine($"{ahead} ms ahead: {quickest:0.0} m/s at most ({usual:0.0} when all is known), {off * 1000:0} mm over the drum at a hit");
            Assert.Less(quickest, math.max(usual * 1.5f, 12));
            if (ahead >= 60) Assert.Less(off, 0.05f);
        }

        [Test]
        public void NothingIsRaisedForAHitNotYetKnown()
        {
            var body = new DrumBody(Player(), Geometry);
            DrumPose pose = new DrumPose(body, 1), resting = new DrumPose(body, 1);
            DrumPerformance play = new DrumPerformance(Geometry), idle = new DrumPerformance(Geometry);
            // Appended, but there may be one before it still to come.
            play.Append(1000, 2);
            play.Known(800);
            float Off(double ms)
            {
                play.Pose(ms, pose);
                idle.Pose(ms, resting);
                return math.distance(pose.StickAt[1], resting.StickAt[1]);
            }
            for (double ms = 0; ms < 890; ms += 10) Assert.Less(Off(ms), 1e-5f, $"at {ms}");
            play.Known(1000);
            Assert.Less(Off(890), 0.005f);
            Assert.Greater(Off(1000), 0.03f);
        }

        [Test]
        public void AfterAJumpTheHandsAreWhereTheyBelongAtOnce()
        {
            var body = new DrumBody(Player(), Geometry);
            DrumPose live = new DrumPose(body, 1), whole = new DrumPose(body, 1);
            DrumPerformance play = new DrumPerformance(Geometry), all = new DrumPerformance(Geometry);
            all.Play(Presses);
            play.Known(0);
            play.Pose(0, live);
            foreach (var (ms, type) in Presses) play.Append(ms, type);
            play.Known(21000);
            foreach (double ms in new[] { 8110.0, 8900, 1000, 12700 })
            {
                play.Pose(ms, live);
                all.Pose(ms, whole);
                for (int hand = 0; hand < 2; hand++) Assert.Less(math.distance(live.StickAt[hand], whole.StickAt[hand]), 1e-5f, $"at {ms}");
            }
        }

        /// <summary>
        /// How the game's own person holds the sticks is in drum.json as OTView found it; found here from the same
        /// skin, as it is for everyone else, it is the same.
        /// </summary>
        [Test]
        public void HoldIsFoundFromTheSkinAsOTViewFindsIt()
        {
            var person = PersonModel.Default;
            var found = new DrumModel { Away = person.Away, Eyes = person.Eyes, Skin = new Dictionary<string, float3[]>() };
            foreach (var name in person.BoneNames)
            {
                found.Bones.Add(name, new DrumModel.Bone(person.ParentOf(name), GlbSpace.Point(person.RestPosition(name)), person.Tail(name) is Vector3 tail ? GlbSpace.Point(tail) : (float3?)null));
                found.Skin.Add(name, person.SkinOf(name).Select(point => (float3)GlbSpace.Point(point)).ToArray());
            }
            DrumPose ours = new DrumPose(new DrumBody(found, Geometry), 1), theirs = new DrumPose(new DrumBody(Player(), Geometry), 1);
            var play = new DrumPerformance(Geometry);
            play.Play(Presses);
            float furthest = 0, mostTurned = 0;
            for (double ms = 0; ms < 21000; ms += 100)
            {
                play.Pose(ms, ours);
                play.Pose(ms, theirs);
                for (int hand = 0; hand < 2; hand++) furthest = math.max(furthest, math.distance(ours.StickAt[hand], theirs.StickAt[hand]));
                for (int i = 0; i < ours.Turns.Length; i++) mostTurned = math.max(mostTurned, Between(ours.Turns[i], theirs.Turns[i]));
            }
            TestContext.WriteLine($"furthest {furthest * 1000:0.###} mm, most turned {mostTurned:0.###}°");
            Assert.Less(furthest, 0.001f);
            Assert.Less(mostTurned, 2f);
        }

        [Test]
        public void PersonOfTheHallTakesThePose([Values(1, 2)] int seat)
        {
            var person = WorldPerson.Create(null, PersonModel.Default);
            try
            {
                using var poser = new DrumPoser(person, seat, Geometry);
                person.transform.SetPositionAndRotation(poser.Stand, Quaternion.Euler(0, poser.Yaw, 0));
                var play = new DrumPerformance(Geometry);
                play.Play(Presses);
                void Compare(JToken samples)
                {
                    foreach (var sample in samples.Where((_, i) => i % 10 == 0))
                    {
                        play.Pose((double)sample["time"] * 1000, poser.Pose);
                        poser.Apply(poser.Pose);
                        for (int hand = 0; hand < 2; hand++)
                        {
                            var theirs = sample[hand == 0 ? "left" : "right"];
                            string side = hand == 0 ? "_L" : "_R";
                            void Near(string what, Vector3 ours) => Assert.Less(Vector3.Distance(GlbSpace.Point(Vector(theirs[what])), ours), 0.001f, $"{what}{side} at {sample["time"]}");
                            Near("elbow", person.Bone("lowerarm01" + side).position);
                            Near("wrist", person.Bone("wrist" + side).position);
                            var stick = person.transform.Cast<Transform>().Where(child => child.name == "Stick").ElementAt(hand);
                            Near("tip", stick.TransformPoint(0, 0, Geometry.GripToTip));
                        }
                    }
                }
                var said = Said["seats"].First(s => (int)s["seat"] == seat)["samples"];
                Compare(said);
                // In the middle of it they are seen from further away.
                person.SetModel(PersonModel.DefaultLow);
                Compare(said);
            }
            finally { UnityEngine.Object.DestroyImmediate(person.gameObject); }
        }

        /// <summary>
        /// The site takes a model with several nodes of one name, or of none (hair, a skirt): the first is meant, and
        /// what hangs on another hangs on the bone above that one.
        /// </summary>
        [UnityTest]
        public IEnumerator SomeoneWithBonesOfOneNameDrumsToo()
        {
            var model = PersonModel.Read(new PersonGlb
            {
                Change = json =>
                {
                    var nodes = (JArray)json["nodes"];
                    int Of(string name) => nodes.IndexOf(nodes.First(node => (string)node["name"] == name));
                    // Two locks and two of no name on the head, each a small body; and the hand hangs on a third "hair".
                    var children = new JArray();
                    foreach (string name in new[] { "hair", "hair", "", "" })
                    {
                        children.Add(nodes.Count);
                        nodes.Add(new JObject { ["name"] = name, ["mesh"] = 0, ["scale"] = new JArray(0.05f, 0.05f, 0.05f) });
                    }
                    nodes[Of("head")]["children"] = children;
                    int wrist = Of("wrist_R");
                    nodes[Of("lowerarm02_R")]["children"] = new JArray(nodes.Count);
                    nodes.Add(new JObject { ["name"] = "hair", ["children"] = new JArray(wrist) });
                },
            }.Make(), 64);
            var person = WorldPerson.Create(null, model);
            try
            {
                using var poser = new DrumPoser(person, 1, Geometry);
                Assert.That(model.BoneNames, Is.Unique);
                Assert.That(model.ParentOf("wrist_R"), Is.EqualTo("lowerarm02_R"));
                yield return Waits.Until(() => poser.Pose != null, "They were not measured.");
                var play = new DrumPerformance(Geometry);
                play.Play(Presses);
                play.Pose(1000, poser.Pose);
                poser.Apply(poser.Pose);
                Assert.That(person.PoseByHand, Is.True);
            }
            finally
            {
                person.SetModel(PersonModel.Default);
                UnityEngine.Object.DestroyImmediate(person.gameObject);
                model.Dispose();
            }
        }

        static readonly TestCaseData[] People =
        {
            new TestCaseData((Func<string, float3, float3>)((name, from) => name.StartsWith("lowerarm") || name.StartsWith("upperarm02") || name.StartsWith("wrist") ? from * 1.15f : from), null).SetName("LongArms"),
            // Arms straight out to the sides.
            new TestCaseData((Func<string, float3, float3>)((name, from) => name.StartsWith("lowerarm") || name.StartsWith("upperarm02") || name.StartsWith("wrist") ? new float3(math.sign(from.x) * math.length(from), 0, 0) : from), null).SetName("ArmsOut"),
            new TestCaseData((Func<string, float3, float3>)((name, from) => name.StartsWith("lowerarm") || name.StartsWith("upperarm02") || name.StartsWith("wrist") ? from * 0.8f : from), null).SetName("ShortArms"),
            new TestCaseData((Func<string, float3, float3>)((name, from) => from * 0.9f), 0.45f).SetName("SmallAndSaysHowFar"),
        };

        [TestCaseSource(nameof(People))]
        public void OthersStrikeTheDrumToo(Func<string, float3, float3> change, float? away)
        {
            var model = Someone(change, away);
            var body = new DrumBody(model, Geometry);
            var pose = new DrumPose(body, 1);
            var posed = new Posed(model, body, pose, 1);
            var hits = new DrumStrokes(Geometry);
            foreach (var (ms, type) in Presses) hits.Add(ms / 1000, type);
            hits.Make(double.PositiveInfinity);
            var play = new DrumPerformance(Geometry);
            play.Play(Presses);
            DrumStick.Face(Geometry, Geometry.Of(1).Centre.y, body.Away, out var centre, out _, out var outward);
            TestContext.WriteLine($"{body.Away} m from the drum");
            for (int hand = 0; hand < 2; hand++)
                foreach (var stroke in hits.Of(hand).ToArray())
                {
                    play.Pose(stroke.Time * 1000, pose);
                    var tip = pose.StickAt[hand] + pose.StickTo[hand] * Geometry.GripToTip - centre;
                    Assert.Less(math.abs(math.dot(tip, outward)), 0.01f, $"hand {hand} at {stroke.Time}");
                    Assert.Less(math.length(tip), Geometry.RimRadius + 0.01f, $"hand {hand} at {stroke.Time}");
                }
        }

        [Test]
        public void ArmsFarTooShortKeepTheirSticks()
        {
            var model = Someone((name, from) => name.StartsWith("lowerarm") || name.StartsWith("upperarm02") || name.StartsWith("wrist") ? from * 0.4f : from, null);
            var body = new DrumBody(model, Geometry);
            var pose = new DrumPose(body, 1);
            var posed = new Posed(model, body, pose, 1);
            var play = new DrumPerformance(Geometry);
            play.Play(Presses);
            for (double ms = 0; ms < 21000; ms += 50)
            {
                play.Pose(ms, pose);
                for (int hand = 0; hand < 2; hand++)
                    Assert.Less(math.distance(posed.Stick(hand, 0), posed.Bone(hand == 0 ? "wrist_L" : "wrist_R")), 0.12f, $"hand {hand} at {ms}");
            }
        }
    }
}
