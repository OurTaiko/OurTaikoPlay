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
        static DrumModel Player()
        {
            var model = new DrumModel();
            foreach (var (name, bone) in (JObject)Said["rest"])
            {
                string parent = (string)bone["parent"];
                model.Bones.Add(name, new DrumModel.Bone(parent, (parent == null ? default : model.Bones[parent].Position) + Vector(bone["position"])));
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

        [Test]
        public void PersonOfTheHallTakesThePose()
        {
            const int seat = 1;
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
    }
}
