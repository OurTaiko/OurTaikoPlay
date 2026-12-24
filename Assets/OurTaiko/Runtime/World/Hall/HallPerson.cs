using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using OurTaiko.World.Proto;
using UnityEngine;

namespace OurTaiko.World
{
    /// <summary>
    /// One of the people drawn in the hall: the figure, its nameplate, the model it wears and, at a cabinet whose
    /// play is watched, its drumming. HallPeople says where it is and how fine it is to be.
    /// </summary>
    [DefaultExecutionOrder(100)]
    public sealed class HallPerson : MonoBehaviour
    {
        /// <summary>From walking to the sticks and back.</summary>
        const float BlendSeconds = 0.25f;

        public string UserId { get; private set; }
        public WorldPerson Figure { get; private set; }
        /// <summary>Null for the player themselves.</summary>
        public PersonPlate Plate { get; private set; }
        /// <summary>1 or 2 at a cabinet, 0 elsewhere.</summary>
        public int Seat { get; private set; }
        public int Cabinet { get; private set; }

        CancellationTokenSource gone;
        PersonModel own;
        bool fine;
        DrumPoser poser;
        // The bones as they were when the way of moving changed, to go over from.
        readonly List<(Transform Bone, Vector3 At, Quaternion Turn)> former = new List<(Transform, Vector3, Quaternion)>();
        float blend = 1;

        /// <param name="plate">Whether a nameplate hangs over them.</param>
        public static HallPerson Create(Transform parent, string userId, string nickname, bool plate)
        {
            var figure = WorldPerson.Create(parent, PersonModel.DefaultLow);
            var person = figure.gameObject.AddComponent<HallPerson>();
            person.Figure = figure; person.UserId = userId; person.gone = new CancellationTokenSource();
            if (plate) person.Plate = PersonPlate.Create(figure, userId, nickname);
            return person;
        }

        /// <summary>
        /// Wears the player's own model (or the full default one), or the plain one the many in the distance have. The
        /// own one is fetched the first time.
        /// </summary>
        public void SetFine(bool value)
        {
            if (value == fine) return;
            fine = value;
            if (fine && own == null) _ = FetchAsync();
            Dress();
        }

        async Task FetchAsync()
        {
            var cancel = gone.Token;
            var model = await PersonModels.OfAsync(UserId, cancel);
            if (cancel.IsCancellationRequested) return;
            own = model;
            Dress();
        }

        void Dress() => Figure.SetModel(!fine ? PersonModel.DefaultLow : own != null && own.Alive ? own : PersonModel.Default);

        /// <summary>Takes a place at a cabinet's drum, or leaves it (0).</summary>
        public void Sit(int cabinet, int seat)
        {
            if (cabinet == Cabinet && (cabinet == 0 || seat == Seat)) return;
            LayDown();
            Cabinet = cabinet; Seat = cabinet == 0 ? 0 : seat;
            Figure.DrumLoop(false, 0);
            Figure.Stance = cabinet == 0 ? PersonStance.Free : PersonStance.Ready;
            // It begins to measure the body at once.
            if (cabinet != 0) poser = new DrumPoser(Figure, Seat, DrumGeometry.Default);
        }

        /// <summary>Where the feet belong at the drum: as far from it as this body's arms want.</summary>
        public Vector3 SeatPlace => HallPlan.Cabinet(Cabinet) + poser.Stand;
        public float SeatYaw => poser.Yaw;

        /// <summary>
        /// Moves as the strikes say at a time of the song. Until the body has been measured it goes on with what it does.
        /// </summary>
        public void Drum(DrumPerformance performance, double ms)
        {
            var pose = poser?.Pose;
            if (pose == null) return;
            if (!Figure.PoseByHand) Remember();
            performance.Pose(ms, pose);
            poser.Apply(pose);
        }

        /// <summary>At the drum without anybody's strikes to go by: drums along, or rests, or looks about for a second player.</summary>
        public void Rest(CabinetState state)
        {
            if (Seat == 0) return;
            if (Figure.PoseByHand)
            {
                LayDown();
                poser = new DrumPoser(Figure, Seat, DrumGeometry.Default);
            }
            Figure.DrumLoop(state == CabinetState.Playing, 150);
            if (state != CabinetState.Playing) Figure.Stance = state == CabinetState.Waiting2P ? PersonStance.Waiting : PersonStance.Ready;
        }

        void LayDown()
        {
            if (poser == null) return;
            if (Figure.PoseByHand) Remember();
            poser.Dispose();
            poser = null;
        }

        void Remember()
        {
            former.Clear();
            var body = Figure.transform.Find("Body");
            if (body == null) return;
            foreach (var bone in body.GetComponentsInChildren<Transform>(true)) if (bone != body) former.Add((bone, bone.localPosition, bone.localRotation));
            blend = 0;
        }

        // After the figure and the drumming have put the bones.
        void LateUpdate()
        {
            if (blend >= 1) return;
            blend = Mathf.Min(1, blend + Time.deltaTime / BlendSeconds);
            float part = Mathf.SmoothStep(0, 1, blend);
            foreach (var (bone, at, turn) in former)
                if (bone != null) bone.SetLocalPositionAndRotation(Vector3.Lerp(at, bone.localPosition, part), Quaternion.Slerp(turn, bone.localRotation, part));
            if (blend >= 1) former.Clear();
        }

        void OnDestroy()
        {
            gone?.Cancel();
            poser?.Dispose();
        }
    }
}
