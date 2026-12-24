using System;
using System.Collections.Generic;
using System.Linq;
using OurTaiko.Remote;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko.World
{
    /// <summary>How much of a watched play is heard.</summary>
    public enum WatchHearing
    {
        Nothing,
        /// <summary>Somebody walks by: the drums alone, faintly.</summary>
        Nearby,
        /// <summary>It is watched: the music, the drums and the voices as in a play.</summary>
        Focus,
    }

    /// <summary>
    /// A play at a cabinet drawn as the play screen draws one: one or two PlayerLanes, both struck by what came of their
    /// players (WatchMatch), under a camera of its own that draws into a texture. It is a prefab made from Play.Double
    /// (Editor.WatchSceneAsset), stands out of every other camera's sight, and reads no input: several may be there at
    /// once.
    /// </summary>
    public sealed class WatchScene : PlaySceneBase
    {
        public const string ResourceName = "World/WatchScreen";
        /// <summary>Over the lanes' HUD (100), as remote two-player play's notice.</summary>
        const int NoticeOrder = 140;
        const float JacketSide = 420;
        /// <summary>How far apart the scenes stand, below the hall and everything else.</summary>
        static readonly Vector3 Apart = new Vector3(100, 0, 0), Below = new Vector3(0, -1000, 0);
        static readonly HashSet<int> places = new HashSet<int>();

        [Tooltip("Draws the screen into the texture it is given.")]
        public Camera view;
        [Tooltip("The 1920x1080 stage.")]
        public RectTransform stage;
        [Tooltip("The lower lane, for the second of two seats.")]
        public LaneViews secondLane;
        public TMP_Text title, subtitle;
        [Tooltip("The drums as they are heard walking by.")]
        public AudioSource faintDrum;

        sealed class Shown
        {
            public WatchSeat Seat;
            public PlayerLane Lane;
            public LaneNotice Notice;
            public NameplateView Plate;
        }

        readonly List<Shown> shown = new List<Shown>();
        WatchMatch match;
        int place = -1;
        double chartTime, endingAt = double.NaN, endingSeconds;
        WatchHearing hearing;

        /// <summary>A strike as it is shown: the seat (0 or 1), its chart time and the side of the drum.</summary>
        public event Action<int, StrikeSeen> Struck;

        internal override double ChartTimeNow => chartTime;
        internal override double ChartTimeAt(double inputTime) => chartTime;
        /// <summary>Strikes come with their player's own offset taken off.</summary>
        internal override double JudgeOffset => 0;
        internal override bool AcceptsHits => false;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => places.Clear();

        /// <summary>The scene of a play that is about to be shown.</summary>
        /// <param name="partners">By seat: how its player looks.</param>
        internal static WatchScene Create(WatchMatch match, string title, string subtitle, IReadOnlyList<RemotePartner> partners, WatchHearing hearing)
        {
            var scene = Skin.Instantiate(Skin.Load<WatchScene>(ResourceName) ?? throw new InvalidOperationException("Missing Resources/" + ResourceName + "."));
            scene.place = Enumerable.Range(0, int.MaxValue).First(i => !places.Contains(i));
            places.Add(scene.place);
            scene.transform.position = Below + Apart * scene.place;
            scene.view.enabled = false;
            try { scene.Prepare(match, title, subtitle, partners, hearing); }
            catch { Destroy(scene.gameObject); throw; }
            return scene;
        }

        void Prepare(WatchMatch match, string songTitle, string songSubtitle, IReadOnlyList<RemotePartner> partners, WatchHearing hearing)
        {
            this.match = match;
            title.text = songTitle;
            subtitle.text = songSubtitle;
            var notices = SkinUi.Rect("Notices", stage, 1920, 1080);
            notices.TopLeft(0, 0);
            var canvas = notices.gameObject.AddComponent<Canvas>();
            canvas.overrideSorting = true;
            canvas.sortingOrder = NoticeOrder;
            var plates = stage.GetComponentsInChildren<NameplateView>(true);
            for (int i = 0; i < match.Seats.Count; i++)
            {
                var seat = match.Seats[i];
                var partner = partners[seat.Seat];
                // One who plays alone is above, on the side they stand at.
                var lane = new PlayerLane(this, i, i == 0 ? firstLane : secondLane, RemoteMode.OptionsOf(seat.Agreed), false, new Online.PlayRecord())
                {
                    Account = -1, Side = seat.Seat, Look = partner.Don, Remote = seat.Playout, Muted = hearing != WatchHearing.Focus,
                };
                lane.Prepare(seat.Session);
                shown.Add(new Shown { Seat = seat, Lane = lane, Notice = new LaneNotice(notices, i), Plate = plates.First(plate => plate.seat == i) });
                Wear(partner);
            }
            if (shown.Count == 1) ShowJacketBelow();
            Hearing = hearing;
        }

        Image jacket;

        /// <summary>Under a lone lane, where the play screen has its dancers: the song's picture.</summary>
        void ShowJacketBelow()
        {
            secondLane.gameObject.SetActive(false);
            secondLane.hud.gameObject.SetActive(false);
            jacket = SkinUi.Image("Jacket", stage, null, JacketSide, JacketSide);
            jacket.rectTransform.Center(960, 840);
            jacket.preserveAspect = true;
            jacket.enabled = false;
        }

        /// <summary>The song's picture once it is here; two lanes leave no room for it.</summary>
        public Sprite Jacket
        {
            set
            {
                if (jacket == null || jacket.sprite == value) return;
                jacket.sprite = value;
                jacket.enabled = value != null;
            }
        }

        public WatchHearing Hearing
        {
            get => hearing;
            set
            {
                hearing = value;
                foreach (var one in shown) one.Lane.Muted = value != WatchHearing.Focus;
            }
        }

        /// <summary>A player's nameplate and Don as far as they are known by now.</summary>
        internal void Wear(RemotePartner partner)
        {
            foreach (var one in shown)
            {
                if (one.Seat.Seat != partner.Seat) continue;
                one.Plate.Pin(partner.Player, partner.Seat);
                one.Lane.Wear(partner.Don);
            }
        }

        /// <summary>The ending has been shown to its end, or there is none: the play is over and nobody played it through.</summary>
        public bool IsOver { get; private set; }
        /// <summary>How loud the music still is under the ending.</summary>
        public float MusicFade => double.IsNaN(endingAt) ? 1 : SongEnd.Fade(GameTimeline.FrameTime - endingAt, endingSeconds);

        /// <summary>Draws the play as it stands at a time of its view.</summary>
        internal void Show(double time)
        {
            foreach (var one in shown)
            {
                // The seats are at the same time unless one waits for its strikes.
                chartTime = TjaTime.Truncate(one.Seat.TimeAt(time));
                one.Lane.Advance(chartTime);
                one.Lane.ShowVisuals(chartTime, chartTime, false, false);
                var state = one.Seat.StateAt(time);
                one.Notice.Show(state == WatchSeatState.Reconnecting ? "remote.reconnecting" : state == WatchSeatState.Left ? "remote.left" : null);
            }
            if (match.IsOver) ShowEnding();
        }

        /// <summary>The endings of the seats that played to the song's end, as the play screen shows them.</summary>
        void ShowEnding()
        {
            if (double.IsNaN(endingAt))
            {
                endingAt = GameTimeline.FrameTime;
                foreach (var one in shown)
                {
                    if (!one.Seat.IsJudged) continue;
                    var result = one.Lane.Result = PlayResult.From(one.Lane.Session, "", false);
                    one.Lane.Views.ending.Begin(result, one.Lane.Muted);
                    one.Lane.DonChara?.OnEnding(result.IsClear, result.Bad);
                    endingSeconds = Math.Max(endingSeconds, one.Lane.Views.ending.Duration);
                }
            }
            double elapsed = GameTimeline.FrameTime - endingAt;
            foreach (var one in shown)
                if (one.Lane.Result != null) one.Lane.Views.ending.ShowTime(Math.Min(elapsed, endingSeconds));
            IsOver = elapsed >= endingSeconds;
        }

        internal override void DrumStruck(int seat, bool ka, bool right)
        {
            var one = shown[seat];
            if (hearing == WatchHearing.Nearby)
            {
                var clip = ka ? one.Lane.Ka : one.Lane.Don;
                if (clip != null) faintDrum.PlayAudioOneShot(clip, AudioGroup.Drum);
            }
            Struck?.Invoke(one.Seat.Seat, new StrikeSeen(one.Seat.Playout.JudgedTo * 1000, ka, right));
        }

        void OnDestroy()
        {
            foreach (var one in shown) one.Lane.Release();
            places.Remove(place);
        }
    }

    /// <summary>A strike of a watched play at the moment its lane shows it.</summary>
    public readonly struct StrikeSeen
    {
        /// <summary>The song time it was struck at.</summary>
        public readonly double Ms;
        public readonly bool Ka, Right;

        public StrikeSeen(double ms, bool ka, bool right) { Ms = ms; Ka = ka; Right = right; }
    }
}
