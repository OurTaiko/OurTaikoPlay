using System;
using OurTaiko.Chara;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// A lane's 3D Don during play (YataiDON's game Player and its chara): which motion the play
    /// calls for, its tempo, its tint, and where it stands. PlayerLane feeds it judgments and the
    /// frame's chart time.
    /// </summary>
    public sealed class DonLaneDriver
    {
        /// <summary>
        /// Where the Don stands during play.
        /// YataiDON skin chara_3d, Nijiiro layout (1920×1080), from the lane's top left: "game_p1",
        /// "game_p2" (a 2P lane, below it). The judge counter panel (JudgeCounterView) stands to the
        /// right of game_p1 and game_p2, clear of both.
        /// </summary>
        static readonly Vector2 SpotP1 = new Vector2(248, 29);
        static readonly Vector2 SpotP2 = new Vector2(240, 558);
        /// <summary>
        /// Where it stands while a balloon is being hit. YataiDON's Nijiiro skin inherits PyTaikoGreen's 720p
        /// "game_balloon" (420, 120) ×1.5 = (630, 180); against the cabinet (issue #161) the Don
        /// stands 15 to the left.
        /// </summary>
        static readonly Vector2 SpotBalloon = new Vector2(615, 180);
        /// <summary>game_balloon_counter_2p_offset: on the 2P lane the balloon (and its counter) is lower.</summary>
        const float Balloon2PDrop = 180;
        /// <summary>
        /// Player::draw_lane_cover: standing on the lane, over the header and the song title, under
        /// the lane (-50) and notes.
        /// </summary>
        public const int SortingOrder = -60;
        /// <summary>
        /// Player::draw_overlays: holding a balloon, over the lane, its notes and its foreground (50:
        /// drum, nameplate) and under the HUD (100) with the judge and balloon counters.
        /// </summary>
        public const int BalloonSortingOrder = 90;
        const int MissStreakTint = PlayerLane.MissStreakDark; // misses in a row that darken the Don

        /// <summary>
        /// Every motion a play can call for. They are baked while the play loads: the first clear,
        /// the first GOGO TIME or the first miss would otherwise stop the frame that reaches it to
        /// bake its motion (DonMotions), some 2.4 MB in all.
        /// </summary>
        public static readonly DonAnim[] PlayAnims =
        {
            DonAnim.Normal, DonAnim.NormLoop, DonAnim.NormUp, DonAnim.NormDown, DonAnim.FullGage,
            DonAnim.Sabi, DonAnim.SabiStart, DonAnim.Miss, DonAnim.Miss6, DonAnim.Combo, DonAnim.FullCombo,
            DonAnim.BalloonLoop, DonAnim.BalloonNoBeat, DonAnim.BalloonSuccess, DonAnim.BalloonFailure,
            DonAnim.Kusu1PNoBeat, DonAnim.Kusu1PIn, DonAnim.Kusu1PLoop, DonAnim.Kusu1PFailure,
        };

        readonly PlayerLane lane;
        public DonView View { get; }
        Chara3D Chara => View.Chara;
        readonly Vector2 home, balloonSpot;

        bool gogo, gaugeClear, gaugeFull, tintedMissStreak, tintedRainbow;
        /// <summary>A balloon: its note, whether hits stopped for a while, whether its counter is up.</summary>
        int balloon = -1, finishedBalloon = -1;
        bool balloonIdle, balloonCounting;
        double lastBalloonHit;
        /// <summary>A kusudama this Don is pumping (YataiDON kusu_anim): its note, until the ball breaks or ends.</summary>
        int kusudama = -1;

        public DonLaneDriver(PlayerLane lane, Transform laneRoot, bool lowerLane)
        {
            this.lane = lane;
            home = lowerLane ? SpotP2 : SpotP1;
            balloonSpot = lowerLane ? SpotBalloon + new Vector2(0, Balloon2PDrop) : SpotBalloon;
            View = DonView.Create(laneRoot, "Don", home.x, home.y, sortingOrder: SortingOrder);
            View.transform.SetAsFirstSibling();
            Dress(lane.Account >= 0 ? DonLooks.For(lane.Account, lane.Side) : lane.Look ?? DonLook.Default(lane.Side));
            View.Side = lane.Side;
            View.Seat = lane.Account;
        }

        void Dress(DonLook look) => View.Show(look, false, useSkinPose: true).Prepare(PlayAnims);

        /// <summary>Another look while it plays; it goes on from rest.</summary>
        internal void Wear(DonLook look)
        {
            Dress(look);
            Reset();
        }

        /// <summary>The loop the Don goes back to: GOGO's, the cleared gauge's, or the plain one.</summary>
        DonAnim RestAnim => gogo ? DonAnim.Sabi : gaugeClear ? DonAnim.NormLoop : DonAnim.Normal;

        /// <summary>
        /// A motion the play calls for (GOGO TIME, the gauge, a miss, a combo). While the Don holds a
        /// balloon or pumps a kusudama that motion is the roll's: the state behind the call is kept,
        /// and the roll's end goes to the loop it then asks for (RestAnim).
        /// </summary>
        void React(DonAnim anim)
        {
            if (balloon < 0 && kusudama < 0) Chara.SetAnim(anim);
        }

        /// <summary>A new play or practice attempt: the Don starts over, as at the start of a song.</summary>
        public void Reset()
        {
            gogo = gaugeClear = gaugeFull = tintedMissStreak = tintedRainbow = false;
            balloon = finishedBalloon = kusudama = -1; balloonIdle = balloonCounting = false;
            if (Chara == null) return;
            Chara.SetTint(Color.black, 0);
            Chara.SetAnim(DonAnim.Normal);
            Stand(false);
        }

        /// <summary>
        /// Where the Don stands and which layer draws it: on its spot under the lane, or holding the
        /// balloon over it.
        /// </summary>
        void Stand(bool holdingBalloon)
        {
            var spot = holdingBalloon ? balloonSpot : home;
            View.MoveTo(spot.x, spot.y);
            View.SortingOrder = holdingBalloon ? BalloonSortingOrder : SortingOrder;
        }

        /// <summary>
        /// A note was judged: a roll's hit goes to its balloon or kusudama, a 不可 plays a miss, and every
        /// tenth combo a cheer.
        /// </summary>
        public void OnJudged(int index, Judgment result)
        {
            if (Chara == null || lane.Session == null) return;
            var note = lane.Session.Chart.Notes[index];
            if (result == Judgment.Roll)
            {
                if (lane.Session.KindOf(index) == NoteKind.Balloon) BalloonHit(index, note);
                else if (lane.Session.KusudamaOf(index) is Kusudama ball) KusudamaHit(index, ball);
                return;
            }
            if (result == Judgment.Bad)
            {
                // Player::on_miss
                if (!gogo && lane.MissStreak <= MissStreakTint)
                    React(lane.MissStreak == MissStreakTint ? DonAnim.Miss6 : DonAnim.Miss);
                return;
            }
            // Player::on_note_correct: every tenth combo outside GOGO TIME
            int combo = lane.DisplayCombo;
            if (!note.IsLong && combo > 0 && combo % 10 == 0 && !gogo) React(DonAnim.Combo);
        }

        /// <summary>A hit on a balloon: the Don takes it up and pumps, and cheers on the hit that pops it.</summary>
        void BalloonHit(int index, ChartNote note)
        {
            if (index == finishedBalloon) return; // hits judged after it popped
            if (balloon != index) { balloon = index; balloonIdle = true; balloonCounting = false; }
            balloonCounting = true;
            if (balloonIdle)
            {
                balloonIdle = false;
                Chara.SetAnim(DonAnim.BalloonLoop);
            }
            lastBalloonHit = Chara3D.NowMs;
            if (lane.Session.LongHits[index] >= note.BalloonHits)
            {
                // Player::balloon_counter_manager: popped
                EndBalloon();
                Chara.SetAnim(RestAnim);
                Chara.SetAnim(DonAnim.BalloonSuccess);
            }
        }

        void EndBalloon()
        {
            finishedBalloon = balloon;
            balloon = -1; balloonIdle = false; balloonCounting = false;
        }

        /// <summary>
        /// Player::on_kusudama_hit: the first hit raises the arms, each later one pumps. The hit that
        /// breaks the ball ends it (the other seat's Don sees the ball broken at its next frame).
        /// </summary>
        void KusudamaHit(int index, Kusudama ball)
        {
            if (kusudama != index)
            {
                kusudama = index;
                Chara.SetAnim(DonAnim.Kusu1PNoBeat);
                Chara.SetAnim(DonAnim.Kusu1PIn);
            }
            else Chara.SetAnim(DonAnim.Kusu1PLoop);
            if (ball.IsBroken) EndKusudama();
        }

        /// <summary>
        /// Player::end_kusu_anim: broken, missed or over, the Don lowers its arms (YataiDON plays
        /// KUSU1P_FAILURE however the ball ended).
        /// </summary>
        void EndKusudama()
        {
            kusudama = -1;
            Chara.SetAnim(RestAnim);
            Chara.SetAnim(DonAnim.Kusu1PFailure);
        }

        /// <summary>Ends the kusudama once its ball is broken or gone, or its time is over.</summary>
        void UpdateKusudama(double time)
        {
            if (kusudama < 0) return;
            var note = lane.Session.Chart.Notes[kusudama];
            var ball = lane.Session.KusudamaOf(kusudama);
            if (ball == null || ball.IsBroken || time > note.EndTime + lane.JudgeOffset) EndKusudama();
        }

        /// <summary>Once a frame, on the chart clock: tempo, GOGO, the gauge, the balloon, the tint.</summary>
        public void Update(double time)
        {
            if (Chara == null || lane.Session == null) return;
            var session = lane.Session;
            Chara.Bpm = (float)Math.Abs(session.BpmAt(time));
            Chara.SetBeat(session.BeatAt(time));

            bool gogoNow = session.IsGogo(time);
            if (gogoNow != gogo)
            {
                gogo = gogoNow;
                if (gogo) { React(DonAnim.Sabi); React(DonAnim.SabiStart); }
                else
                {
                    // The loop first: a wince goes back to the loop it started from, and GOGO TIME's
                    // dance is over.
                    React(RestAnim);
                    if (lane.MissStreak >= MissStreakTint) React(DonAnim.Miss6);
                    else if (lane.MissStreak > 0) React(DonAnim.Miss);
                }
            }

            var shared = lane.SharedGauge;
            bool fullNow = shared?.IsFull ?? session.IsGaugeFull;
            if (fullNow && !gaugeFull) React(DonAnim.FullGage);
            gaugeFull = fullNow;
            bool streakNow = lane.MissStreak >= MissStreakTint;
            if (streakNow != tintedMissStreak || fullNow != tintedRainbow)
            {
                if (tintedMissStreak && !streakNow) React(RestAnim);
                tintedMissStreak = streakNow;
                tintedRainbow = fullNow;
                if (streakNow) Chara.SetTint(Color.black, 0.35f);
                else if (fullNow) Chara.SetTint(new Color32(125, 110, 5, 255), 0);
                else Chara.SetTint(Color.black, 0);
            }
            bool clearNow = shared?.IsClear ?? session.IsClear;
            if (clearNow != gaugeClear)
            {
                gaugeClear = clearNow;
                if (!gogo)
                {
                    React(RestAnim);
                    React(clearNow ? DonAnim.NormUp : DonAnim.NormDown);
                }
            }
            UpdateBalloon(time);
            UpdateKusudama(time);
            // Player::chara_at_balloon: the Don holds the balloon while it is hit, while its counter
            // shows (a popped one fades out first) and while it cheers or sulks about it.
            var counter = lane.Views.balloonCounter;
            Stand(balloonCounting || counter != null && counter.IsVisible || Chara.IsBalloonResult);
        }

        /// <summary>
        /// Ends a balloon whose time is over, sulking when it was not popped; while hits have stopped
        /// the Don waits with it.
        /// </summary>
        void UpdateBalloon(double time)
        {
            if (balloon < 0) return;
            var note = lane.Session.Chart.Notes[balloon];
            // (Session.Resolved turns true at the first hit, so only the time tells when it is over.)
            bool over = lane.JudgedTime(time) > note.EndTime + lane.JudgeOffset;
            if (over)
            {
                bool popped = lane.Session.LongHits[balloon] >= note.BalloonHits;
                EndBalloon();
                Chara.SetAnim(RestAnim);
                if (!popped) Chara.SetAnim(DonAnim.BalloonFailure);
                return;
            }
            // Hits stopped for 400 ms: the Don waits with the balloon.
            if (!balloonIdle && Chara3D.NowMs - lastBalloonHit > 400)
            {
                balloonIdle = true;
                Chara.SetAnim(DonAnim.BalloonNoBeat);
            }
        }

        /// <summary>Player::spawn_ending_anim: a cleared play without a 不可 cheers.</summary>
        public void OnEnding(bool cleared, int bad)
        {
            if (Chara == null) return;
            if (balloon >= 0) EndBalloon();
            kusudama = -1;
            if (cleared && bad == 0) Chara.SetAnim(DonAnim.FullCombo);
        }

        public void Hide() => View.Hide();
    }
}
