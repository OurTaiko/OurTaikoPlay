using System;
using System.Collections.Generic;
using NUnit.Framework;
using OurTaiko.World;
using UnityEngine;

namespace OurTaiko.Tests
{
    /// <summary>
    /// The motions on bodies that rest differently. How it looks is for the eye: OurTaiko/Render Person Previews.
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
            var person = WorldPerson.Create(null, model);
            people.Add(person);
            return person;
        }

        static void Go(WorldPerson person, float seconds)
        {
            for (float t = 0; t < seconds; t += 1f / 60) person.Tick(1f / 60);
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
    }
}
