using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Unity.Mathematics;
using UnityEngine;

namespace OurTaiko.World
{
    /// <summary>
    /// Puts a DrumPose on a person of the hall, with a stick in each hand:
    /// <code>performance.Pose(ms, poser.Pose); poser.Apply(poser.Pose);</code>
    /// each frame. How someone holds their sticks is first found from their model, which takes a moment on a worker:
    /// until then Pose is null, both calls do nothing and the person goes on with what they do. So it is again when
    /// they are given another model.
    /// </summary>
    public sealed class DrumPoser : IDisposable
    {
        /// <summary>How each model holds its sticks, found once while the model lives.</summary>
        static readonly ConditionalWeakTable<PersonModel, Task<DrumBody>> bodies = new ConditionalWeakTable<PersonModel, Task<DrumBody>>();

        readonly WorldPerson person;
        readonly int seat;
        readonly DrumGeometry geometry;
        readonly Transform[] bones = new Transform[DrumPose.Bones.Count], sticks = new Transform[2];
        PersonModel model;
        Task<DrumBody> body;
        DrumPose pose;

        /// <param name="seat">1 or 2.</param>
        public DrumPoser(WorldPerson person, int seat, DrumGeometry geometry)
        {
            (this.person, this.seat, this.geometry) = (person, seat, geometry);
            Meet();
        }

        /// <summary>Takes the person for who they are now.</summary>
        void Meet()
        {
            if (person.Model == model) return;
            if (model != null) LayDown();
            model = person.Model;
            body = Measure(model, geometry);
            pose = null;
            for (int i = 0; i < bones.Length; i++) bones[i] = person.Bone(DrumPose.Bones[i]);
        }

        /// <summary>The person at their seat, to be posed; null until they have been measured.</summary>
        public DrumPose Pose
        {
            get
            {
                Meet();
                return pose ??= body.IsCompletedSuccessfully ? new DrumPose(body.Result, seat) : null;
            }
        }

        /// <summary>
        /// Where the person's feet belong, from the middle of the floor under the cabinet, whose screen is towards +z:
        /// as far from the drum as their model says, or nearer once it is known that their arms need that.
        /// </summary>
        public Vector3 Stand => GlbSpace.Point(geometry.StandAt(seat, Pose?.Body.Away ?? model.Away ?? geometry.Away));

        /// <summary>How they are turned there about the upright, in degrees.</summary>
        public float Yaw => -math.degrees(geometry.Of(seat).Turn);

        /// <summary>Finds how a model holds its sticks, ahead of when someone who wears it sits down. On the main thread.</summary>
        public static Task<DrumBody> Measure(PersonModel model, DrumGeometry geometry) => bodies.GetValue(model, _ =>
        {
            var known = ModelOf(model);
            // The game's own are said in drum.json: nothing to look for.
            if (known.Skin == null) return Task.FromResult(new DrumBody(known, geometry));
            var measuring = Task.Run(() => new DrumBody(known, geometry));
            measuring.ContinueWith(failed => Debug.LogWarning($"A person cannot drum: {failed.Exception.InnerException.Message}"), TaskContinuationOptions.OnlyOnFaulted);
            return measuring;
        });

        static DrumModel ModelOf(PersonModel model)
        {
            bool isOurs = model.IsShipped;
            var known = new DrumModel { Away = model.Away, Eyes = model.Eyes, Skin = isOurs ? null : new Dictionary<string, float3[]>() };
            foreach (var name in model.BoneNames)
            {
                known.Bones.Add(name, new DrumModel.Bone(model.ParentOf(name), GlbSpace.Point(model.RestPosition(name)),
                    model.Tail(name) is Vector3 tail ? GlbSpace.Point(tail) : (float3?)null));
                var skin = isOurs ? Array.Empty<Vector3>() : model.SkinOf(name);
                if (skin.Count == 0) continue;
                var points = new float3[skin.Count];
                for (int i = 0; i < points.Length; i++) points[i] = GlbSpace.Point(skin[i]);
                known.Skin.Add(name, points);
            }
            return known;
        }

        /// <summary>The person takes the pose, this one's own; from the first on they are posed by hand, until Dispose.</summary>
        public void Apply(DrumPose pose)
        {
            if (pose == null || pose != Pose) return;
            person.PoseByHand = true;
            for (int i = 0; i < bones.Length; i++) if (bones[i] != null) bones[i].localRotation = GlbSpace.Turn(pose.Turns[i]);
            for (int hand = 0; hand < 2; hand++)
            {
                for (int nth = 0; nth < 2; nth++)
                {
                    var sleeve = bones[DrumPose.Arms + hand * DrumPose.PerArm + DrumPose.Sleeve + nth];
                    if (sleeve != null && pose.Body.HasSleeve(hand)) sleeve.localPosition = GlbSpace.Point(pose.Sleeves[hand * 2 + nth]);
                }
                if (sticks[hand] == null)
                {
                    sticks[hand] = PersonProps.Stick(person.transform, (Vector3.zero, Vector3.forward)).transform;
                    sticks[hand].gameObject.SetActive(true);
                }
                sticks[hand].SetLocalPositionAndRotation(GlbSpace.Point(pose.StickAt[hand]), Quaternion.LookRotation(GlbSpace.Point(pose.StickTo[hand])));
            }
        }

        /// <summary>The person lays their sticks down and moves on their own again.</summary>
        void LayDown()
        {
            foreach (var stick in sticks) if (stick != null) GlbAssets.Discard(stick.gameObject);
            Array.Clear(sticks, 0, sticks.Length);
            person.PoseByHand = false;
        }

        public void Dispose()
        {
            // Not of someone who has left with their sticks.
            if (person != null) LayDown();
        }
    }
}
