using System;
using System.Collections.Generic;
using NUnit.Framework;
using OurTaiko.World;
using UnityEngine;

namespace OurTaiko.Tests
{
    /// <summary>
    /// The motions on bodies that rest differently, and feet that stay where they are put. How it looks is
    /// for the eye: OurTaiko/Render Person Previews.
    /// </summary>
    public sealed class WorldPersonTests
    {
        readonly List<PersonModel> models = new List<PersonModel>();
        readonly List<WorldPerson> people = new List<WorldPerson>();

        [TearDown]
        public void TearDown()
        {
            foreach (var person in people) UnityEngine.Object.DestroyImmediate(person.gameObject);
            foreach (var model in models) model.Dispose();
            people.Clear();
            models.Clear();
            PersonModel.UnloadDefaults();
        }

        WorldPerson Somebody(PersonGlb glb)
        {
            var model = PersonModel.Read(glb.Make(), 64);
            models.Add(model);
            return Wearing(model);
        }

        WorldPerson Wearing(PersonModel model)
        {
            var person = WorldPerson.Create(null, model);
            people.Add(person);
            return person;
        }

        static void Go(WorldPerson person, float seconds)
        {
            for (float t = 0; t < seconds; t += 1f / 60) person.Tick(1f / 60);
        }

        /// <summary>One of very many bones is made over some frames, and until then they are who they were.</summary>
        [Test]
        public void SomeoneOfVeryManyBonesComesLater()
        {
            var many = PersonModel.Read(new PersonGlb { Change = json => PersonGlb.Hang(json, "head", Vector3.zero, between: 3000) }.Make(), 64);
            var other = PersonModel.Read(new PersonGlb().Make(), 64);
            models.Add(many);
            models.Add(other);
            var person = Wearing(PersonModel.DefaultLow);
            person.SetModel(many);
            Assert.That(person.Model, Is.SameAs(PersonModel.DefaultLow));
            Go(person, 0.05f);
            // Someone else after all: nothing is left of who was coming.
            person.SetModel(other);
            Assert.That(person.Model, Is.SameAs(other));
            Assert.That(person.GetComponentsInChildren<Transform>(true).Length, Is.LessThan(200));
            person.SetModel(many);
            for (int i = 0; i < 10000 && person.Model != many; i++) person.Tick(1f / 60);
            Assert.That(person.Model, Is.SameAs(many));
            Assert.That(person.GetComponentsInChildren<Transform>(true).Length, Is.GreaterThan(3000));
            Assert.That(person.GetComponentsInChildren<SkinnedMeshRenderer>(true).Length, Is.EqualTo(1));
            Go(person, 0.1f);
            person.SetModel(PersonModel.DefaultLow);
        }

        /// <summary>Hands come to the same sticks, and hang and wave alike, however the arms of the model rest.</summary>
        [Test]
        public void ArmsThatRestOtherwiseDoTheSame()
        {
            var all = new List<WorldPerson>();
            foreach (PersonGlb.Arms rest in Enum.GetValues(typeof(PersonGlb.Arms))) all.Add(Somebody(new PersonGlb { Rest = rest }));
            foreach (var person in all)
            {
                Vector3 At(string bone) => person.Bone(bone).position;
                Go(person, 1);
                foreach (string side in new[] { "_L", "_R" })
                {
                    float outward = side == "_L" ? -1 : 1;
                    Assert.That(At("wrist" + side).y, Is.LessThan(At("lowerarm01" + side).y));
                    Assert.That(At("lowerarm01" + side).y, Is.LessThan(At("upperarm01" + side).y - 0.2f), "The arms hang.");
                    Assert.That(At("wrist" + side).x * outward, Is.InRange(0.1f, 0.4f), "Beside the body.");
                    Assert.That(At("wrist" + side).z, Is.GreaterThan(At("lowerarm01" + side).z), "An elbow bends forward.");
                    Assert.That(At("finger1-1" + side).z, Is.GreaterThan(At("wrist" + side).z), "Thumbs are in front.");
                }
                person.PlayEmote(1);
                Go(person, 1);
                Assert.That(At("wrist_R").y, Is.GreaterThan(At("head").y), "It waves the right hand.");
                Assert.That(At("wrist_L").y, Is.LessThan(At("spine03").y));
                Go(person, 3);
                person.Stance = PersonStance.Ready;
                Go(person, 1);
            }
            foreach (string bone in new[] { "wrist_L", "wrist_R", "lowerarm01_L", "lowerarm01_R", "finger3-1_R" })
            foreach (var person in all)
                Assert.That(Vector3.Distance(person.Bone(bone).position, all[0].Bone(bone).position), Is.LessThan(0.002f), bone);
        }

        /// <summary>
        /// While a heel or a ball is on the floor it stays there as the body goes on over it: in a walk and a
        /// run, on the game's own person and on a child's legs.
        /// </summary>
        [Test]
        public void FeetDoNotSlide([Values(1.2f, 2.5f, 4.5f)] float speed)
        {
            foreach (var person in new[] { Wearing(PersonModel.Default), Somebody(new PersonGlb { Size = 0.75f }) })
            {
                const float Tick = 1f / 120;
                person.Walk(speed);
                Go(person, 2);
                var ends = new List<(Transform Foot, Vector3 At)>();
                foreach (string side in new[] { "_L", "_R" })
                {
                    float toe = float.MinValue, heel = float.MaxValue;
                    var ankle = person.Model.RestPosition("foot" + side);
                    foreach (var point in person.Model.SkinOf("foot" + side))
                    {
                        if (point.y > ankle.y * 0.6f) continue;
                        toe = Mathf.Max(toe, point.z);
                        heel = Mathf.Min(heel, point.z);
                    }
                    foreach (float z in new[] { Mathf.Lerp(ankle.z, toe, 0.7f), heel }) ends.Add((person.Bone("foot" + side), new Vector3(0, -ankle.y, z - ankle.z)));
                }
                var before = new Vector3[ends.Count];
                float worst = 0, lowest = 1;
                int held = 0;
                for (int i = 0; i < 240; i++)
                {
                    person.transform.position += new Vector3(0, 0, speed * Tick);
                    person.Tick(Tick);
                    bool any = false;
                    for (int e = 0; e < ends.Count; e++)
                    {
                        var now = ends[e].Foot.TransformPoint(ends[e].At);
                        lowest = Mathf.Min(lowest, now.y);
                        if (i > 0 && now.y < 0.0003f && before[e].y < 0.0003f)
                        {
                            any = true;
                            worst = Mathf.Max(worst, new Vector2(now.x - before[e].x, now.z - before[e].z).magnitude / Tick);
                        }
                        before[e] = now;
                    }
                    if (any) held++;
                }
                // A leg stretched as far as it goes draws the foot along a millimetre or two as it pushes off.
                Assert.That(worst, Is.LessThan(0.1f), "metres a second a foot slides at " + speed);
                Assert.That(lowest, Is.GreaterThan(-0.01f), "It does not go into the floor.");
                Assert.That(held, Is.GreaterThan(speed < 3 ? 200 : 80), "of 240 moments with a foot on the floor");
            }
        }

        /// <summary>Whoever poses the bones finds them at rest, once, and the clips have them back afterwards; a model may come in between.</summary>
        [Test]
        public void BonesPosedByHandBeginAtRest()
        {
            var person = Somebody(new PersonGlb());
            person.Walk(2);
            Go(person, 1);
            var turned = Quaternion.Euler(10, 20, 30);
            void AtRest()
            {
                foreach (string name in person.Model.BoneNames)
                    Assert.That(Vector3.Distance(person.Bone(name).position, person.Model.RestPosition(name)), Is.LessThan(1e-4f), name);
            }
            person.PoseByHand = true;
            AtRest();
            person.Bone("lowerarm01_L").localRotation = turned;
            person.PoseByHand = true;
            Go(person, 0.5f);
            Assert.That(Quaternion.Angle(person.Bone("lowerarm01_L").localRotation, turned), Is.LessThan(0.01f));
            var other = PersonModel.Read(new PersonGlb { Legs = false, Rest = PersonGlb.Arms.T }.Make(), 64);
            models.Add(other);
            person.SetModel(other);
            AtRest();
            person.PoseByHand = false;
            Go(person, 0.1f);
            Assert.That(person.Bone("wrist_L").position.y, Is.LessThan(other.RestPosition("wrist_L").y - 0.2f), "Its arms hang again.");
        }
    }
}
