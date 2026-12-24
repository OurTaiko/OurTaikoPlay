using System;
using System.Collections.Generic;
using OurTaiko.World.Proto;
using UnityEngine;

namespace OurTaiko.World
{
    /// <summary>A place on the hall's floor and where somebody there looks: metres, and degrees clockwise from +z (world.proto's units, Unity's axes).</summary>
    public readonly struct HallPose : IEquatable<HallPose>
    {
        public readonly float X, Z, Yaw;
        public HallPose(float x, float z, float yaw) { X = x; Z = z; Yaw = yaw; }

        public float DistanceTo(HallPose other) => Mathf.Sqrt((other.X - X) * (other.X - X) + (other.Z - Z) * (other.Z - Z));
        /// <summary>Part of the way to another, turning the shorter way round.</summary>
        public HallPose Towards(HallPose other, float part)
            => new HallPose(Mathf.LerpUnclamped(X, other.X, part), Mathf.LerpUnclamped(Z, other.Z, part), Yaw + Mathf.DeltaAngle(Yaw, other.Yaw) * part);

        public bool Equals(HallPose other) => X.Equals(other.X) && Z.Equals(other.Z) && Yaw.Equals(other.Yaw);
        public override bool Equals(object other) => other is HallPose pose && Equals(pose);
        public override int GetHashCode() => (X, Z, Yaw).GetHashCode();
        public override string ToString() => "(" + X + ", " + Z + ") " + Yaw + "°";
    }

    /// <summary>
    /// One player's way through the hall from the server's frames (one every Limits.position_interval_ms, of
    /// those who moved), shown a little late so that there is nearly always a frame on either side. Times are
    /// the server's clock in ms.
    /// </summary>
    sealed class WorldTrack
    {
        /// <summary>A step longer than this is not walked but jumped.</summary>
        public const float JumpMetres = 3;
        /// <summary>Between two frames of somebody walking this is the most that is taken for lost ones, and not for standing.</summary>
        const double LostMs = 600;
        /// <summary>A frame that is late is walked on without for this long.</summary>
        const double AheadMs = 100;
        /// <summary>What a frame corrects of the place already shown is made up for over this time.</summary>
        const double SettleMs = 200;
        /// <summary>What stood still moves from this long before the first frame that says so: the time between two frames.</summary>
        const double FrameMs = 100;

        readonly List<(double Ms, HallPose Pose, Gait Gait)> samples = new List<(double, HallPose, Gait)>();
        float offX, offZ, offYaw;
        double offAt = double.NegativeInfinity;

        public HallPose Last => samples.Count > 0 ? samples[^1].Pose : default;

        /// <summary>The player is there now, without having walked.</summary>
        public void Jump(double ms, HallPose pose, Gait gait)
        {
            samples.Clear();
            samples.Add((ms, pose, gait));
            offAt = double.NegativeInfinity;
        }

        /// <summary>A frame of the server; one older than the last changes nothing.</summary>
        /// <param name="shownMs">The time now shown, at which the place must not jump.</param>
        public void Add(double ms, HallPose pose, Gait gait, double shownMs)
        {
            if (samples.Count == 0) { Jump(ms, pose, gait); return; }
            var last = samples[^1];
            if (ms <= last.Ms) return;
            if (last.Pose.DistanceTo(pose) > JumpMetres) { Jump(ms, pose, gait); return; }
            var before = At(shownMs, out _);
            double gap = ms - last.Ms;
            if (gap > FrameMs * 1.5 && (!Moves(last.Gait) || gap > LostMs)) samples.Add((ms - FrameMs, last.Pose, Gait.Standing));
            samples.Add((ms, pose, gait));
            // One before the time shown is enough.
            int old = 0;
            while (old + 1 < samples.Count && samples[old + 1].Ms <= shownMs) old++;
            samples.RemoveRange(0, old);
            var after = Raw(shownMs, out _);
            (offX, offZ, offYaw, offAt) = (before.X - after.X, before.Z - after.Z, Mathf.DeltaAngle(after.Yaw, before.Yaw), shownMs);
        }

        public HallPose At(double ms, out float speed)
        {
            var pose = Raw(ms, out speed);
            double left = 1 - (ms - offAt) / SettleMs;
            if (left <= 0 || left > 1) return pose;
            float part = (float)(left * left);
            return new HallPose(pose.X + offX * part, pose.Z + offZ * part, pose.Yaw + offYaw * part);
        }

        HallPose Raw(double ms, out float speed)
        {
            speed = 0;
            int count = samples.Count;
            if (count == 0) return default;
            if (ms <= samples[0].Ms) return samples[0].Pose;
            for (int i = 1; i < count; i++)
                if (ms < samples[i].Ms) return Between(samples[i - 1], samples[i], ms, out speed);
            var last = samples[^1];
            if (count == 1 || !Moves(last.Gait)) return last.Pose;
            var ahead = Between(samples[^2], last, Math.Min(ms, last.Ms + AheadMs), out speed);
            if (ms > last.Ms + AheadMs) speed = 0;
            return ahead;
        }

        static HallPose Between((double Ms, HallPose Pose, Gait Gait) a, (double Ms, HallPose Pose, Gait Gait) b, double ms, out float speed)
        {
            double length = b.Ms - a.Ms;
            speed = (float)(a.Pose.DistanceTo(b.Pose) / length * 1000);
            return a.Pose.Towards(b.Pose, (float)((ms - a.Ms) / length));
        }

        static bool Moves(Gait gait) => gait == Gait.Walking || gait == Gait.Running;
    }

    /// <summary>
    /// Somebody in the hall, the player here too. One object for as long as they are there; what it says
    /// changes with WorldSession.Changed.
    /// </summary>
    public sealed class WorldPlayer
    {
        readonly WorldSession session;
        internal readonly WorldTrack Track = new WorldTrack();

        internal WorldPlayer(WorldSession session, string userId) { this.session = session; UserId = userId; }

        public string UserId { get; }
        /// <summary>What the frames of the hall call them, while they are in it.</summary>
        internal uint Number { get; private set; }
        public string Nickname { get; private set; } = "";
        /// <summary>Their account picture (MultiAvatars.DownloadAsync); empty without one.</summary>
        public string AvatarUrl { get; private set; } = "";
        /// <summary>Their connection is lost, and their place kept.</summary>
        public bool IsAway { get; private set; }
        /// <summary>The cabinet they sit at, 0 for none, and the seat (0 is 1P).</summary>
        public uint CabinetId { get; private set; }
        public int Seat { get; private set; }
        public int Rules { get; private set; }
        public bool IsMe => UserId == session.MyUserId;

        /// <summary>
        /// Where they are to be drawn at a time of WorldSession.Now: as they were a moment before (world.proto's
        /// frames come every 100 ms), moving evenly. The player here is where the server was last told they are.
        /// </summary>
        public HallPose PoseAt(double now) => Track.At(session.ShownMs(now), out _);
        /// <summary>How fast they then move, in m/s: for the clip.</summary>
        public float SpeedAt(double now) { Track.At(session.ShownMs(now), out float speed); return speed; }

        /// <summary>The server's word on them. What is new of their seat or their connection says where they are too; else the frames do.</summary>
        internal void Take(Player player, double ms, double shownMs, bool anew)
        {
            var pose = new HallPose(player.X, player.Z, player.Yaw);
            int seat = player.Seat == Remote.Proto.Seat._2P ? 1 : 0;
            if (anew) Track.Jump(ms, pose, player.Gait);
            else if (IsAway != player.Away || CabinetId != player.CabinetId || Seat != seat) Track.Add(ms, pose, player.Gait, shownMs);
            Number = player.Number;
            Nickname = player.Nickname;
            AvatarUrl = player.AvatarUrl;
            IsAway = player.Away;
            CabinetId = player.CabinetId;
            Seat = seat;
            Rules = player.Rules;
        }
    }
}
