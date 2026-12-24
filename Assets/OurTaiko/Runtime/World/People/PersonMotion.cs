using System;
using UnityEngine;

namespace OurTaiko.World
{
    /// <summary>What a person does besides walking about.</summary>
    public enum PersonStance
    {
        /// <summary>Stands or walks (WorldPerson.Walk).</summary>
        Free,
        /// <summary>At a cabinet, until a second player comes: looks about, a hand on the hip.</summary>
        Waiting,
        /// <summary>At the drum with the sticks up, as a player rests between two notes; what WorldPerson.PoseByHand goes on from.</summary>
        Ready,
        /// <summary>Drums along with the beat (WorldPerson.DrumLoop).</summary>
        Drumming,
    }

    /// <summary>
    /// What one person does over time, worked out from clocks and curves: no clips to load, no two people in
    /// step, and a stride that is always as long as the way it makes. Step moves it on, Pose says how the body
    /// is then. Nothing of Unity's objects is touched here.
    /// </summary>
    sealed class PersonMotion
    {
        /// <summary>How long each thing takes to come and to go, in seconds.</summary>
        const float StanceTime = 0.55f, EmoteIn = 0.22f, EmoteOut = 0.32f;
        /// <summary>By id, from 1: wave, clap, cheer, thanks, point, bow (world.proto, Emote).</summary>
        static readonly float[] EmoteSeconds = { 0, 2.4f, 2.4f, 2.2f, 2.0f, 2.0f, 2.3f };

        /// <summary>Metres a second below which a person stands.</summary>
        const float Standing = 0.12f;

        readonly float own;
        float clock, speed, asked, phase, turning, turnRate;
        PersonStance stance, before;
        float stanceFor = 10;
        int emote;
        float emoteFor;
        float beats, bpm = 120;

        /// <param name="seed">Any number: it puts a person out of step with the others.</param>
        public PersonMotion(int seed)
        {
            own = Mathf.Repeat(seed * 0.6180339f, 1);
            clock = own * 40;
        }

        public PersonStance Stance => stance;
        public float Speed => speed;
        /// <summary>Of the right foot's step, from where it comes down (0) to where it does again (1).</summary>
        public float Phase => phase;
        public bool Emoting => emote > 0;

        public void Walk(float metresPerSecond) => asked = Mathf.Max(0, metresPerSecond);

        public void Stand(PersonStance next)
        {
            if (next == stance) return;
            (before, stance, stanceFor) = (stance, next, 0);
            if (next == PersonStance.Drumming) beats = 0;
        }

        public void Drum(float beatsPerMinute) => bpm = Mathf.Clamp(beatsPerMinute, 30, 400);

        public void Emote(int id)
        {
            if (id < 1 || id >= EmoteSeconds.Length) return;
            (emote, emoteFor) = (id, 0);
        }

        /// <param name="degreesPerSecond">How fast the person is being turned about, to the right.</param>
        /// <param name="leg">The model's leg, in metres.</param>
        public void Step(float seconds, float degreesPerSecond, float leg)
        {
            clock += seconds;
            stanceFor += seconds;
            float quickly = 1 - Mathf.Exp(-seconds * 14);
            speed = Mathf.Lerp(speed, asked, quickly);
            if (asked <= 0 && speed < 0.03f) speed = 0;
            turnRate = Mathf.Lerp(turnRate, degreesPerSecond, quickly);
            bool turns = speed < Standing && Mathf.Abs(turnRate) > 25;
            turning = Mathf.MoveTowards(turning, turns ? 1 : 0, seconds * 6);
            // One who stops comes to stand on both feet; one who sets off does so from there.
            if (speed > 0.02f || turning > 0) phase = Mathf.Repeat(phase + seconds * Mathf.Max(speed / Cycle(speed, leg), turning * 1.5f), 1);
            else phase = own < 0.5f ? 0.1f : 0.6f;
            beats += seconds * Mathf.Min(bpm, bpm > 220 ? bpm / 2 : bpm) / 60;
            if (emote == 0) return;
            emoteFor += seconds;
            // Nobody bows on the run.
            if (emote == 6 && speed > 0.5f) emoteFor = Mathf.Max(emoteFor, EmoteSeconds[emote] - EmoteOut);
            if (emoteFor >= EmoteSeconds[emote]) emote = 0;
        }

        // ---- walking ----

        /// <summary>The speed as legs feel it: the same for a child's walk and a grown-up's (Froude).</summary>
        static float Pace(float speed, float leg) => speed / Mathf.Sqrt(9.81f * leg);

        /// <summary>How far two steps go, in metres.</summary>
        public static float Cycle(float speed, float leg)
        {
            float pace = Pace(speed, leg);
            return leg * (pace < 0.9f ? Mathf.LerpUnclamped(0.85f, 2.05f, pace / 0.9f) : 2.05f + (pace - 0.9f) * 1.85f);
        }

        /// <summary>How much of a cycle a foot is on the ground: more than half in a walk, less in a run.</summary>
        static float Ground(float pace) => pace < 0.9f ? Mathf.Lerp(0.62f, 0.49f, Mathf.InverseLerp(0.3f, 0.9f, pace)) : Mathf.Lerp(0.49f, 0.29f, Mathf.InverseLerp(0.9f, 1.6f, pace));

        /// <summary>0 walks, 1 runs.</summary>
        static float Running(float pace) => Mathf.SmoothStep(0, 1, Mathf.InverseLerp(0.95f, 1.45f, pace));

        static float Wave(float turns) => Mathf.Cos(turns * 2 * Mathf.PI);
        static float Smooth(float from, float to, float at) => Mathf.SmoothStep(0, 1, Mathf.InverseLerp(from, to, at));

        /// <summary>
        /// A foot at a part of its cycle, from where it comes down: on the ground it goes back as fast as the
        /// body goes on, so that it stays where it is on the floor.
        /// </summary>
        static FootPose Stride(float at, float pace, float leg, float speed)
        {
            float run = Running(pace), ground = Ground(pace), cycle = Cycle(speed, leg) / leg;
            float way = cycle * ground;
            // Runners come down nearer below themselves.
            float middle = -0.13f - 0.03f * run;
            float land = Mathf.Lerp(-17, -4, run) * Mathf.InverseLerp(0, 0.6f, pace), push = Mathf.Lerp(Mathf.Lerp(20, 52, Mathf.InverseLerp(0, 0.8f, pace)), 58, run);
            var foot = new FootPose { Out = Mathf.Lerp(7, 3, run) };
            float beside = Mathf.Lerp(Mathf.Lerp(1, 0.72f, Mathf.InverseLerp(0, 0.5f, pace)), 0.35f, run);
            if (at < ground)
            {
                float t = at / ground;
                foot.At = new Vector3(beside, 0, middle + way * (0.5f - t));
                foot.Roll = t < 0.16f ? Mathf.Lerp(land, 0, t / 0.16f) : push * Mathf.Pow(Mathf.InverseLerp(Mathf.Lerp(0.46f, 0.36f, run), 1, t), 1.7f);
                return foot;
            }
            float u = (at - ground) / (1 - ground);
            // It leaves the ground, and meets it again, going back as the ground does: no jerk at either end.
            float back = cycle * (1 - ground);
            float u2 = u * u, u3 = u2 * u;
            float z = (2 * u3 - 3 * u2 + 1) * (middle - way / 2) + (u3 - 2 * u2 + u) * -back * 0.75f + (-2 * u3 + 3 * u2) * (middle + way / 2) + (u3 - u2) * -back * 0.45f;
            float lift = Mathf.Lerp(0.035f + 0.05f * Mathf.InverseLerp(0.2f, 0.9f, pace), 0.2f, run) * Mathf.Sin(Mathf.PI * Mathf.Pow(u, 0.75f));
            foot.At = new Vector3(beside, lift, z);
            float kick = Mathf.Lerp(12, 34, run) * Mathf.Sin(Mathf.PI * Mathf.Min(1, u * 2.2f));
            foot.Roll = u < 0.6f ? Mathf.Lerp(push, 0, Smooth(0, 0.6f, u)) + kick : Mathf.Lerp(0, land, Smooth(0.6f, 1, u));
            return foot;
        }

        /// <summary>An arm that hangs from the shoulder: swung forward by `swing` degrees, the elbow bent by `bend`.</summary>
        static ArmPose Hanging(float swing, float bend, float aside, float inward = 0)
        {
            float a = swing * Mathf.Deg2Rad, b = (swing + bend) * Mathf.Deg2Rad;
            var upper = new Vector3(aside, -Mathf.Cos(a), Mathf.Sin(a)).normalized;
            var lower = new Vector3(aside * 0.7f - inward, -Mathf.Cos(b), Mathf.Sin(b)).normalized;
            return new ArmPose
            {
                Wrist = upper * 0.52f + lower * 0.48f, Elbow = new Vector3(0.45f, 0, 0) + new Vector3(0, -Mathf.Sin(a), -Mathf.Cos(a)),
                Palm = new Vector3(-1, 0, 0.12f), Curl = 0.3f, Finger = 0.22f,
            };
        }

        BodyPose Walking(float leg)
        {
            float pace = Pace(speed, leg), run = Running(pace), ground = Ground(pace), brisk = Mathf.InverseLerp(0, 0.9f, pace);
            float other = Mathf.Repeat(phase + 0.5f, 1);
            var pose = new BodyPose { RightFoot = Stride(phase, pace, leg, speed), LeftFoot = Stride(other, pace, leg, speed) };
            // Down as the feet are apart in a walk; down over the foot, and up between two, in a run.
            float walkUp = -0.012f - 0.042f * brisk - 0.018f * brisk * Wave(2 * phase);
            float runUp = -0.075f - 0.036f * Wave(2 * (phase - ground / 2));
            float swing = Wave(phase);
            pose.Hips = new Vector3(0.028f * (1 - 0.6f * run) * Mathf.Sin(2 * Mathf.PI * (phase + 0.02f)) * (1 - 0.3f * brisk), Mathf.Lerp(walkUp, runUp, run), 0.01f * run);
            pose.HipsTurn = new Vector3(Mathf.Lerp(2 * brisk, 7, run), -Mathf.Lerp(7 * brisk, 9, run) * swing, 2.6f * Mathf.Sin(2 * Mathf.PI * phase) * (0.4f + 0.6f * brisk));
            pose.Spine = new Vector3(Mathf.Lerp(2.5f * brisk, 6, run) + 1.2f * Wave(2 * phase) * run, -pose.HipsTurn.y * Mathf.Lerp(1.8f, 2.1f, run), -pose.HipsTurn.z * 1.1f);
            pose.Head = new Vector3(-0.75f * (pose.HipsTurn.x + pose.Spine.x) + 1, -(pose.HipsTurn.y + pose.Spine.y) * 0.9f, 0);
            pose.Right = Swinging(-swing, brisk, run);
            pose.Left = Swinging(swing, brisk, run);
            return pose;
        }

        /// <summary>An arm that swings with the other side's leg: `with` 1 is all the way to the front.</summary>
        static ArmPose Swinging(float with, float brisk, float run)
        {
            float to = Mathf.Lerp(Mathf.Lerp(8, 27, brisk), 40, run), rest = Mathf.Lerp(2 - 3 * brisk, -12, run);
            float bend = Mathf.Lerp(Mathf.Lerp(16, 34, brisk) + 14 * brisk * with, 92 + 14 * with, run);
            var arm = Hanging(rest + to * with, bend, Mathf.Lerp(0.16f, 0.22f, run), Mathf.Lerp(0.05f, 0.24f, run) + 0.12f * run * with);
            arm.Curl = Mathf.Lerp(0.34f, 0.72f, run);
            arm.Finger = Mathf.Lerp(0.26f, 0.66f, run);
            return arm;
        }

        /// <summary>One foot after the other in its place, as the person is turned.</summary>
        BodyPose Turning()
        {
            var pose = Idle();
            float Up(float at) => at > 0.55f ? Mathf.Sin(Mathf.PI * (at - 0.55f) / 0.45f) : 0;
            float right = Up(phase), left = Up(Mathf.Repeat(phase + 0.5f, 1)), way = Mathf.Sign(turnRate);
            pose.RightFoot.At.y = 0.055f * right;
            pose.LeftFoot.At.y = 0.055f * left;
            pose.RightFoot.Roll = 16 * right;
            pose.LeftFoot.Roll = 16 * left;
            pose.RightFoot.Out += 9 * way * right;
            pose.LeftFoot.Out -= 9 * way * left;
            pose.Hips = new Vector3(0.02f * (left - right), -0.01f, 0);
            pose.Head.y += 14 * way;
            pose.Spine.y += 5 * way;
            return pose;
        }

        // ---- standing ----

        BodyPose Idle()
        {
            float breath = Mathf.Sin(clock * 1.55f), sway = Mathf.Sin(clock * 0.43f + own * 6), look = Mathf.Sin(clock * 0.31f + own * 11);
            float eager = Smooth(0.35f, 0.9f, Mathf.Abs(look)) * Mathf.Sign(look);
            var pose = new BodyPose
            {
                Hips = new Vector3(0.016f * sway, -0.003f - 0.001f * breath, 0),
                HipsTurn = new Vector3(0, 0, -1.2f * sway),
                Spine = new Vector3(1.5f + 0.7f * breath, 2 * eager, 1.6f * sway),
                Head = new Vector3(1 - 0.5f * breath, 11 * eager, -0.6f * sway),
                RightFoot = new FootPose { At = new Vector3(1.12f, 0, -0.03f), Out = 9 },
                LeftFoot = new FootPose { At = new Vector3(1.12f, 0, 0.012f), Out = 11 },
                Right = Hanging(1 + 0.8f * breath, 17, 0.17f, 0.06f),
                Left = Hanging(2 + 0.8f * breath, 19, 0.17f, 0.06f),
            };
            return pose;
        }

        BodyPose Waiting()
        {
            var pose = Idle();
            // One leg carries, the other hand is on the hip; now and then a look to where the other player would come from.
            float about = Mathf.Sin(clock * 0.62f + own * 9);
            float looks = Smooth(0.1f, 0.6f, Mathf.Abs(about)) * Mathf.Sign(about);
            pose.Hips = new Vector3(0.05f, -0.01f, 0);
            pose.HipsTurn = new Vector3(0, 5, 4.5f);
            pose.Spine = new Vector3(1.5f + 0.7f * Mathf.Sin(clock * 1.55f), -3 + 9 * looks, -7);
            pose.Head = new Vector3(2, 26 * looks, 3);
            pose.LeftFoot = new FootPose { At = new Vector3(1.75f, 0, 0.07f), Out = 24 };
            pose.RightFoot = new FootPose { At = new Vector3(1.0f, 0, -0.03f), Out = 6 };
            pose.Right = new ArmPose { Wrist = new Vector3(0.10f, -0.73f, 0.07f), Elbow = new Vector3(1, 0, -0.75f), Bend = new Vector3(-0.75f, -0.25f, 0.45f), Palm = new Vector3(-0.6f, 0.35f, -0.7f), Curl = 0.35f, Finger = 0.3f };
            return pose;
        }

        // ---- at the drum ----

        /// <summary>Along the drum's face up and away from the person, and out of it (drum.json: 35 degrees up).</summary>
        static readonly Vector3 Along = new Vector3(0, 0.819152f, 0.573576f), Out = new Vector3(0, 0.573576f, -0.819152f);
        const float GripToTip = 0.262f, Strike = 26 * Mathf.Deg2Rad, Inward = 0.12f, Rest = 0.3f;

        /// <summary>
        /// A stick `lift` (0 on the skin, 1 all the way up) over where a don lands: OTView's holdStick
        /// (src/hands/drum.ts) for a lone stroke.
        /// </summary>
        static StickHold Hold(float lift, float outward)
        {
            var across = Vector3.right * outward;
            var tip = across * 0.078f + Along * 0.062f + Out * 0.0084f;
            var direction = Along * (Mathf.Cos(Strike) * Mathf.Cos(Inward)) - across * (Mathf.Cos(Strike) * Mathf.Sin(Inward)) - Out * Mathf.Sin(Strike);
            var grip = tip - direction * GripToTip + Out * (lift * 0.12f * 0.7f) + Vector3.up * (lift * 0.12f * 0.6f);
            direction = Quaternion.AngleAxis(lift * 41, Vector3.Cross(direction, Out)) * direction;
            direction = Quaternion.AngleAxis(lift * 0.3f * Mathf.Rad2Deg * outward, Out) * direction;
            return new StickHold { Grip = grip, Direction = direction };
        }

        BodyPose AtDrum(float left, float right)
        {
            var pose = Idle();
            float down = 1 - (left + right) / 2;
            pose.HipsAtRest = pose.LeftFoot.AtRest = pose.RightFoot.AtRest = 1;
            pose.Spine = new Vector3(4 * (1.7f + 0.7f * down), (left - right) * 1.6f, 0);
            pose.Head = new Vector3(2 + 2.5f * down, 0, 0);
            pose.Holding = 1;
            pose.Sticks = (Hold(left, -1), Hold(right, 1));
            return pose;
        }

        /// <summary>
        /// How high a stick is that strikes at 0 and at 1: up at once from the skin, a wait, and down in the
        /// time a stroke takes, whatever the tempo.
        /// </summary>
        static float Stroke(float at, float seconds)
        {
            float down = Mathf.Min(0.12f / seconds, 0.3f);
            if (at > 1 - down) return 1 - Mathf.Pow((at - 1 + down) / down, 2);
            return Mathf.SmoothStep(0.12f, 1, Mathf.Min(1, at / Mathf.Min(0.55f, 1 - down)));
        }

        BodyPose Drumming()
        {
            float beat = 60 / (bpm > 220 ? bpm / 2 : bpm);
            // The right hand on the beat, the left between two.
            var pose = AtDrum(Stroke(Mathf.Repeat(beats + 0.5f, 1), beat), Stroke(Mathf.Repeat(beats, 1), beat));
            float nod = Mathf.Pow(Mathf.Max(0, Wave(beats)), 3);
            pose.Head.x += 5 * nod;
            pose.Spine.x += 1.5f * nod;
            return pose;
        }

        BodyPose In(PersonStance which, float leg)
        {
            switch (which)
            {
                case PersonStance.Waiting: return Waiting();
                case PersonStance.Ready: return AtDrum(Rest, Rest);
                case PersonStance.Drumming: return Drumming();
                default:
                    var pose = Idle();
                    if (turning > 0) pose = BodyPose.Mix(pose, Turning(), turning);
                    return speed > 0 ? BodyPose.Mix(pose, Walking(leg), Smooth(0, 0.8f, speed)) : pose;
            }
        }

        // ---- emotes ----

        /// <summary>The emote over whatever the body does: arms, trunk and head are its own, the feet nearly never.</summary>
        BodyPose WithEmote(BodyPose pose)
        {
            float t = emoteFor, all = EmoteSeconds[emote];
            float much = Mathf.Min(Smooth(0, EmoteIn, t), Smooth(all, all - EmoteOut, t));
            var to = pose;
            to.Holding = 0;
            switch (emote)
            {
                case 1: // wave
                {
                    float wave = Mathf.Sin(t * 2 * Mathf.PI * 1.9f);
                    to.Right = new ArmPose { Wrist = new Vector3(0.40f + 0.13f * wave, 0.56f, 0.24f), Elbow = new Vector3(0.8f, -1, 0.1f), Bend = new Vector3(0.28f * wave, 0.1f, 0), Palm = new Vector3(0, 0, 1), Curl = 0.03f, Finger = 0 };
                    to.Spine += new Vector3(0, -3, 4);
                    to.Head += new Vector3(-3, 0, -5);
                    break;
                }
                case 2: // clap
                {
                    // Together four times a second, and apart a little slower than together.
                    float at = Mathf.Repeat(t * 3.7f, 1), open = Mathf.Pow(Mathf.Sin(Mathf.PI * Mathf.Pow(at, 0.8f)), 1.5f);
                    var hand = new ArmPose { Wrist = new Vector3(0.075f + 0.2f * open, -0.18f, 0.56f), Middle = 1, Elbow = new Vector3(0.75f, -1, -0.2f), Bend = new Vector3(0.5f, 0.85f, 0.25f), Palm = new Vector3(-1, 0, 0), Curl = 0.06f, Finger = 0.03f };
                    to.Right = to.Left = hand;
                    to.Spine += new Vector3(2, 0, 0);
                    to.Head += new Vector3(-4 + 2 * open, 0, 0);
                    break;
                }
                case 3: // cheer: a fist to the shoulder and up, twice
                {
                    float at = Mathf.Repeat(t / 0.85f, 1), up = Smooth(0.05f, 0.3f, at) * (1 - Smooth(0.62f, 0.95f, at));
                    var low = new Vector3(0.2f, -0.28f, 0.42f);
                    to.Right = new ArmPose { Wrist = Vector3.Lerp(low, new Vector3(0.16f, 0.88f, 0.2f), up), Elbow = new Vector3(1, -0.7f, 0.25f), Palm = Vector3.Lerp(new Vector3(-1, 0, 0.1f), new Vector3(-0.7f, 0, 0.7f), up), Curl = 1, Finger = 1 };
                    to.Left = new ArmPose { Wrist = new Vector3(0.12f, -0.42f, 0.4f), Elbow = new Vector3(0.7f, -0.6f, -0.8f), Palm = new Vector3(-1, 0.2f, 0), Curl = 1, Finger = 1 };
                    to.Hips.y += -0.03f * (1 - up);
                    to.Spine += new Vector3(3 - 7 * up, -7 * up, 0);
                    to.Head += new Vector3(-9 * up, 4 * up, 0);
                    break;
                }
                case 4: // thanks: the palms together before the chest, and a nod
                {
                    float nod = Smooth(0.25f, 0.7f, t) * (1 - Smooth(1.25f, 1.7f, t));
                    var hand = new ArmPose { Wrist = new Vector3(0.062f, -0.2f, 0.45f), Middle = 1, Elbow = new Vector3(1, -0.55f, -0.1f), Bend = new Vector3(0.85f, 1.6f, 0.35f), Palm = new Vector3(-1, 0, 0), Curl = 0, Finger = 0 };
                    to.Right = to.Left = hand;
                    to.Spine += new Vector3(11 * nod, 0, 0);
                    to.Head += new Vector3(4 + 15 * nod, 0, 0);
                    break;
                }
                case 5: // point ahead
                {
                    float reach = Smooth(0.05f, 0.3f, t);
                    to.Right = new ArmPose { Wrist = Vector3.Lerp(new Vector3(0.1f, -0.25f, 0.5f), new Vector3(-0.02f, 0.06f, 0.97f), reach), Elbow = new Vector3(0.7f, -1, 0), Palm = new Vector3(-0.8f, -0.6f, 0), Curl = 1, Finger = 0 };
                    to.Spine += new Vector3(2, -9 * reach, 0);
                    to.Head += new Vector3(0, 8 * reach, 0);
                    break;
                }
                case 6: // bow, the hands at the seams
                {
                    float down = Smooth(0.1f, 0.65f, t) * (1 - Smooth(1.35f, 2.05f, t));
                    var hand = new ArmPose { Wrist = new Vector3(0.05f, -0.97f, 0.02f + 0.1f * down), Elbow = new Vector3(0.6f, 0, -1), Palm = new Vector3(-1, 0, 0.1f), Curl = 0.1f, Finger = 0.08f };
                    to.Right = to.Left = hand;
                    to.HipsTurn += new Vector3(24 * down, 0, 0);
                    to.Hips += new Vector3(0, 0.014f * down, -0.06f * down);
                    to.Spine = new Vector3(2 + 17 * down, 0, 0);
                    to.Head = new Vector3(2 + 6 * down, 0, 0);
                    to.LeftFoot.At.x = to.RightFoot.At.x = Mathf.Min(1, pose.RightFoot.At.x);
                    break;
                }
            }
            return BodyPose.Mix(pose, to, much);
        }

        static FootPose Placed(in FootPose from, in FootPose to, float t)
        {
            var foot = FootPose.Mix(from, to, t);
            foot.At.y += 0.05f * Mathf.Sin(Mathf.PI * t);
            return foot;
        }

        /// <summary>How the body is now.</summary>
        public BodyPose Pose(float leg)
        {
            var pose = In(stance, leg);
            if (stanceFor < StanceTime)
            {
                var from = In(before, leg);
                var to = pose;
                pose = BodyPose.Mix(from, to, Smooth(0, StanceTime, stanceFor));
                // One foot after the other, off the floor on its way.
                if (speed < Standing)
                {
                    pose.RightFoot = Placed(from.RightFoot, to.RightFoot, Smooth(0, StanceTime / 2, stanceFor));
                    pose.LeftFoot = Placed(from.LeftFoot, to.LeftFoot, Smooth(StanceTime / 2, StanceTime, stanceFor));
                }
            }
            return emote > 0 ? WithEmote(pose) : pose;
        }
    }
}
