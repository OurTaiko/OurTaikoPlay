using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

namespace OurTaiko.World
{
    /// <summary>
    /// One person in the hall: a model on its skeleton, moved every frame by PersonMotion, or by whoever set
    /// PoseByHand. The transform is where the feet are, facing +Z, and is the caller's to move; Walk only says
    /// how fast it goes, so that the feet keep up with it. Which model everybody wears (the full one or
    /// DefaultLow) is the caller's choice too, SetModel at any time.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class WorldPerson : MonoBehaviour
    {
        /// <summary>Metres from the eye within which a person moves every frame, and every other; beyond, every third.</summary>
        const float Near = 7, Middling = 13;

        /// <summary>
        /// Where the hall is seen from, set by its camera: people far from it move in fewer frames. Null: all in every one.
        /// </summary>
        public static Transform Eye;

        /// <summary>
        /// Up to so many bones are made as the model is put on, which takes a person's of 200 under a millisecond;
        /// of more, as many a frame as can be in BuildTime milliseconds.
        /// </summary>
        const int BonesAtOnce = 512;
        const double BuildTime = 2;

        static int count;
        int number;
        // Who they are about to be, whose bones are being made.
        PersonModel coming;
        GameObject comingBody;
        Transform[] comingBones;
        int built;
        PersonModel model;
        PersonMotion motion;
        PersonBody.Posed posed;
        GameObject body;
        Transform[] bones;
        SkinnedMeshRenderer skin;
        readonly Dictionary<string, Transform> named = new Dictionary<string, Transform>();
        GameObject[] sticks;
        float yaw, waited, nextBlink = 1;
        bool byHand, fresh = true;
        PersonStance besides;

        /// <summary>What they look like now.</summary>
        public PersonModel Model => model;

        /// <summary>Somebody at rest under `parent`, wearing `model`, in the parent's layer.</summary>
        public static WorldPerson Create(Transform parent, PersonModel model)
        {
            var made = new GameObject("Person");
            if (parent != null)
            {
                made.transform.SetParent(parent, false);
                made.layer = parent.gameObject.layer;
            }
            var person = made.AddComponent<WorldPerson>();
            person.number = count++;
            person.motion = new PersonMotion(person.number);
            PersonProps.Shadow(made.transform);
            person.SetModel(model);
            return person;
        }

        /// <summary>
        /// Changes who it is, where it stands and in the middle of what it does. One with very many bones takes
        /// some frames, in which they are who they were: Model says who.
        /// </summary>
        public void SetModel(PersonModel next)
        {
            if (next == (coming ?? model)) return;
            NoLongerComing();
            if (next == model) return;
            next.PutOn();
            coming = next;
            comingBody = new GameObject("Coming") { layer = gameObject.layer };
            comingBody.transform.SetParent(transform, false);
            comingBody.SetActive(false);
            comingBones = new Transform[next.Bones.Length];
            built = 0;
            Build(model == null || comingBones.Length <= BonesAtOnce ? double.PositiveInfinity : BuildTime);
        }

        /// <summary>Makes bones of who is coming until `milliseconds` are over, and has them come when all are made.</summary>
        void Build(double milliseconds)
        {
            var since = Stopwatch.StartNew();
            for (; built < comingBones.Length; built++)
            {
                if (since.Elapsed.TotalMilliseconds > milliseconds) return;
                ref var bone = ref coming.Bones[built];
                var made = comingBones[built] = new GameObject(bone.Name) { layer = comingBody.layer }.transform;
                made.SetParent(bone.Parent < 0 ? comingBody.transform : comingBones[bone.Parent], false);
                made.SetLocalPositionAndRotation(bone.LocalPosition, bone.LocalRotation);
                made.localScale = bone.LocalScale;
            }
            Undress();
            (model, body, bones) = (coming, comingBody, comingBones);
            (coming, comingBody, comingBones) = (null, null, null);
            body.name = "Body";
            body.SetActive(true);
            Dress();
        }

        void NoLongerComing()
        {
            if (coming == null) return;
            GlbAssets.Discard(comingBody);
            coming.TakeOff();
            (coming, comingBody, comingBones) = (null, null, null);
        }

        /// <summary>The model's mesh on its bones, and the sticks in its hands.</summary>
        void Dress()
        {
            posed = new PersonBody.Posed(model.Body);
            for (int i = 0; i < bones.Length; i++) named.TryAdd(model.Bones[i].Name, bones[i]);
            var joints = new Transform[model.Joints.Length];
            for (int i = 0; i < joints.Length; i++) joints[i] = bones[model.Joints[i]];
            skin = body.AddComponent<SkinnedMeshRenderer>();
            skin.sharedMesh = model.Mesh;
            skin.sharedMaterials = model.Materials;
            skin.bones = joints;
            skin.rootBone = body.transform;
            // Room for the arms, a jump and a bow: worked out once, not from the bones every frame.
            var room = model.Bounds;
            float height = model.Body.Height;
            room.Encapsulate(new Bounds(new Vector3(0, height * 0.6f, 0), new Vector3(1.2f, 1.3f, 1.3f) * height));
            skin.localBounds = room;
            skin.updateWhenOffscreen = false;
            // The project's quality levels allow phones fewer, which tears hands and hair.
            skin.quality = SkinQuality.Bone4;
            skin.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            skin.receiveShadows = false;
            skin.skinnedMotionVectors = false;
            sticks = new[] { PersonProps.Stick(bones[model.Body.Wrist(0)], model.Body.StickIn(0)), PersonProps.Stick(bones[model.Body.Wrist(1)], model.Body.StickIn(1)) };
            fresh = true;
        }

        void Undress()
        {
            named.Clear();
            if (model == null) return;
            if (body != null)
            {
                body.SetActive(false);
                GlbAssets.Discard(body);
            }
            model.TakeOff();
            model = null;
        }

        void OnDestroy()
        {
            NoLongerComing();
            Undress();
        }

        // ---- its bones ----

        /// <summary>A bone by MakeHuman's name ("upperarm01_L"); null when this model has none. Another one after SetModel.</summary>
        public Transform Bone(string name) => named.TryGetValue(name, out var bone) ? bone : null;

        /// <summary>How the bone is turned against its parent at rest; none for a bone the model lacks.</summary>
        public Quaternion RestRotation(string name)
        {
            int at = model.IndexOf(name);
            return at < 0 ? Quaternion.identity : model.Bones[at].LocalRotation;
        }

        /// <summary>
        /// While true nothing here moves the bones: somebody else does, every frame. All of them are put to
        /// rest as it begins (setting it again does nothing) and as the model changes; the clips take over
        /// again as it ends.
        /// </summary>
        public bool PoseByHand
        {
            get => byHand;
            set
            {
                if (value == byHand) return;
                byHand = value;
                fresh = !value;
                if (byHand) Rest();
            }
        }

        void Rest()
        {
            foreach (var stick in sticks) stick.SetActive(false);
            for (int i = 0; i < bones.Length; i++) bones[i].SetLocalPositionAndRotation(model.Bones[i].LocalPosition, model.Bones[i].LocalRotation);
        }

        // ---- what it does ----

        /// <summary>How fast the caller moves the transform, in metres a second: stands, walks (2.5) or runs (4.5), and what is between.</summary>
        public void Walk(float speed) => motion.Walk(speed);

        /// <summary>1 wave, 2 clap, 3 cheer, 4 thanks, 5 point, 6 bow (world.proto, Emote); others are nothing. The same again begins anew.</summary>
        public void PlayEmote(int id) => motion.Emote(id);

        /// <summary>What it does where it stands. A change takes about half a second.</summary>
        public PersonStance Stance
        {
            get => motion.Stance;
            set => motion.Stand(value);
        }

        /// <summary>
        /// Drums along at `bpm`, for a player seen from afar; off, it is back in the stance it had. The tempo
        /// may change as it goes.
        /// </summary>
        public void DrumLoop(bool on, float bpm)
        {
            if (on)
            {
                motion.Drum(bpm);
                if (motion.Stance == PersonStance.Drumming) return;
                besides = motion.Stance;
                motion.Stand(PersonStance.Drumming);
            }
            else if (motion.Stance == PersonStance.Drumming) motion.Stand(besides);
        }

        // ---- every frame ----

        void LateUpdate() => Tick(Time.deltaTime);

        /// <summary>
        /// Moves on by some seconds, and the bones with it when this is a frame they move in. Every frame's own
        /// work; called besides by who draws a person without a game running (PersonPreview).
        /// </summary>
        public void Tick(float seconds)
        {
            if (coming != null) Build(BuildTime);
            float now = transform.eulerAngles.y;
            float turned = fresh ? 0 : Mathf.DeltaAngle(yaw, now);
            yaw = now;
            if (seconds > 0) motion.Step(seconds, turned / seconds, model.Body.LegLength);
            Blink(seconds);
            // A new model is at rest already.
            if (byHand) return;
            waited += seconds;
            if (!fresh && !Due()) return;
            waited = 0;
            fresh = false;
            Pose();
        }

        bool Due()
        {
            if (Eye == null) return true;
            // One nobody sees is posed now and then only, so as not to come into view as they were long ago.
            if (!skin.isVisible && waited < 0.25f) return false;
            float away = (Eye.position - transform.position).sqrMagnitude;
            int every = away < Near * Near ? 1 : away < Middling * Middling ? 2 : 3;
            return (Time.frameCount + number) % every == 0;
        }

        void Pose()
        {
            var pose = motion.Pose(model.Body.LegLength);
            model.Body.Solve(pose, posed);
            foreach (int i in model.Body.Driven) bones[i].localRotation = posed.Local[i];
            bones[model.Body.Hips].localPosition = posed.Hips;
            for (int side = 0; side < 2; side++)
            {
                var (first, second) = model.Body.SleevesOf(side);
                if (first < 0) continue;
                bones[first].localPosition = posed.Sleeves[side * 2];
                bones[second].localPosition = posed.Sleeves[side * 2 + 1];
            }
            bool holds = pose.Holding > 0.5f;
            foreach (var stick in sticks) if (stick.activeSelf != holds) stick.SetActive(holds);
        }

        /// <summary>The eyes close for a moment every few seconds, on a model that has eyelids.</summary>
        void Blink(float seconds)
        {
            if (model.Blink < 0) return;
            const float Lasts = 0.16f;
            float before = nextBlink;
            nextBlink -= seconds;
            if (nextBlink < Lasts || before < Lasts)
                skin.SetBlendShapeWeight(model.Blink, 100 * Mathf.Clamp01(1.4f * Mathf.Sin(Mathf.PI * Mathf.Clamp01(nextBlink / Lasts))));
            if (nextBlink <= 0) nextBlink = Random.Range(2.2f, 6.5f);
        }
    }
}
