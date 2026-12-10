using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OurTaiko.Multi;
using OurTaiko.Multi.Proto;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>
    /// マルチ演奏's scoreboard in the play scene: one card per player of the round along the top of
    /// the stage, between the nameplate and the song title, each with the player's place by score,
    /// name, score, combo and soul gauge, over the player's account picture when they have one
    /// (MultiAvatars; darkened, so the numbers stay readable). The cards keep their order (the room's
    /// places) while the rank numbers change. Built in code under the scene's 1920x1080 viewport when
    /// a round is played. In the corner where other plays have their pause button it has the way
    /// out of the room for a player without a Back key (a touch screen): a round cannot be paused.
    /// </summary>
    public sealed class MultiHudView
    {
        public const float CardWidth = 172, CardHeight = 204, Gap = 10, CentreX = 980, Top = 12;

        sealed class Card
        {
            public string UserId, AvatarUrl;
            public RectTransform Root;
            /// <summary>The account picture behind the card, hidden until it has come.</summary>
            public GameObject Backdrop;
            public Image Photo;
            public Image Frame, Gauge, Mark;
            public TextMeshProUGUI Rank, Name, Score, Combo;
            public Image RankDisc;
            public int Shown = -1;
            /// <summary>The gauge points this player's course clears at.</summary>
            public int ClearPoints = OniClearPoints;
        }

        /// <summary>The clear line of a course the room's song does not list: Oni's, the strictest.</summary>
        const int OniClearPoints = 8000;
        const float LeaveWidth = 80, LeaveHeight = 48;

        readonly MultiArt art;
        readonly RectTransform root;
        readonly List<Card> cards = new List<Card>();
        readonly Image waitingPlate;
        readonly TextMeshProUGUI waitingText;

        public int CardCount => cards.Count;
        public bool IsWaiting => waitingPlate.gameObject.activeSelf;
        /// <summary>The plate that leaves the room: pressed once it asks, pressed again it leaves (MultiMode).</summary>
        public Button Leave { get; }
        /// <summary>Whether a player's gauge is drawn as cleared, for tests.</summary>
        public bool ClearedOf(string userId) => cards.FirstOrDefault(c => c.UserId == userId)?.Gauge.color == ClearColor;
        static readonly Color ClearColor = new Color(1f, 0.85f, 0.2f), ShortColor = new Color(1f, 0.36f, 0.3f);
        /// <summary>A card's texts, for tests: rank, name, score.</summary>
        public (string Rank, string Name, string Score) CardOf(string userId)
        {
            var card = cards.FirstOrDefault(c => c.UserId == userId);
            return card == null ? default : (card.Rank.text, card.Name.text, card.Score.text);
        }

        /// <summary>The picture behind a player's card (null: none, or not here yet), for tests.</summary>
        public Sprite PhotoOf(string userId)
        {
            var card = cards.FirstOrDefault(c => c.UserId == userId);
            return card != null && card.Backdrop.activeSelf ? card.Photo.sprite : null;
        }

        public MultiHudView(RectTransform viewport)
        {
            art = MultiArt.Load();
            root = SkinUi.Rect("MultiHud", viewport, 1920, 1080);
            root.TopLeft(0, 0);
            waitingPlate = SkinUi.Image("Waiting", root, art.panel, 980, 110);
            waitingPlate.rectTransform.Center(960, 660);
            waitingText = SkinUi.Text("Text", waitingPlate.transform, 44);
            waitingText.rectTransform.anchorMin = waitingText.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            waitingText.rectTransform.anchoredPosition = Vector2.zero;
            waitingText.text = MultiText.Get("play.waiting");
            waitingText.Squeeze(920);
            waitingPlate.gameObject.SetActive(false);

            // Where the pause button is in other plays (the scene's Hud, 24 from the left).
            var leave = SkinUi.Image("Leave", root, art.plate, LeaveWidth, LeaveHeight);
            leave.rectTransform.Center(14 + LeaveWidth / 2, 2 + LeaveHeight / 2);
            leave.color = PlateUi.Rose;
            leave.raycastTarget = true;
            Leave = leave.gameObject.AddComponent<Button>();
            Leave.targetGraphic = leave;
            // The drum keys must not press it.
            Leave.navigation = new Navigation { mode = Navigation.Mode.None };
            var leaveText = SkinUi.Text("Text", leave.transform, 22);
            leaveText.rectTransform.anchorMin = leaveText.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            leaveText.rectTransform.anchoredPosition = Vector2.zero;
            leaveText.color = Color.black;
            leaveText.UseUiFont();
            leaveText.text = MultiText.Get("play.leave");
            leaveText.Squeeze(LeaveWidth - 12);
        }

        public void SetWaiting(bool waiting) => waitingPlate.gameObject.SetActive(waiting);

        /// <summary>Who has loaded the round, while it waits to start: the others' cards say who is waited for.</summary>
        readonly HashSet<string> loaded = new HashSet<string>();
        public void SetLoaded(IEnumerable<string> userIds)
        {
            loaded.Clear();
            foreach (string id in userIds) loaded.Add(id);
        }
        /// <summary>The waiting plate's words and each card's mark while waiting, for tests.</summary>
        public string WaitingText => waitingText.text;
        public bool? LoadedMarkOf(string userId)
        {
            var card = cards.FirstOrDefault(c => c.UserId == userId);
            return card == null || !card.Mark.enabled ? (bool?)null : card.Mark.sprite == art.check;
        }

        /// <summary>
        /// The round's players, in the room's order, and the song they play: each on a course of
        /// their own, which has its own clear line. Called when the room changes.
        /// </summary>
        public void SetPlayers(IEnumerable<Member> members, string myId, Song song)
        {
            var list = members.OrderBy(m => m.Slot).ToList();
            if (!list.Select(m => m.UserId).SequenceEqual(cards.Select(c => c.UserId))) BuildCards(list, myId);
            for (int i = 0; i < list.Count; i++)
            {
                string taken = list[i].Course;
                var course = song?.Courses.FirstOrDefault(c => c.Course_ == taken);
                cards[i].ClearPoints = course != null ? SoulGaugeRules.ForChart(course.Course_, course.Level).ClearPoints : OniClearPoints;
            }
        }

        /// <summary>Replaces every card, the row centred on CentreX; the player's own card is framed.</summary>
        void BuildCards(List<Member> list, string myId)
        {
            foreach (var card in cards) Object.Destroy(card.Root.gameObject);
            cards.Clear();
            float total = list.Count * CardWidth + (list.Count - 1) * Gap;
            for (int i = 0; i < list.Count; i++)
            {
                var member = list[i];
                var card = new Card { UserId = member.UserId, AvatarUrl = member.AvatarUrl };
                card.Root = SkinUi.Rect("Card" + i, root, CardWidth, CardHeight);
                card.Root.TopLeft(CentreX - total / 2 + i * (CardWidth + Gap), Top);
                var plate = SkinUi.Image("Plate", card.Root, art.panel, CardWidth, CardHeight);
                plate.rectTransform.Center(CardWidth / 2, CardHeight / 2);
                // The picture fills the card inside the plate's outline: cut to the plate's rounded
                // shape, covering the card's height, under a shade.
                var window = SkinUi.Image("Backdrop", card.Root, art.inset, CardWidth - 12, CardHeight - 12);
                window.rectTransform.Center(CardWidth / 2, CardHeight / 2);
                window.gameObject.AddComponent<Mask>().showMaskGraphic = false;
                card.Backdrop = window.gameObject;
                card.Photo = SkinUi.Image("Photo", window.transform, null, CardHeight, CardHeight);
                card.Photo.rectTransform.Center((CardWidth - 12) / 2, (CardHeight - 12) / 2);
                var shade = SkinUi.Image("Shade", window.transform, null, CardWidth, CardHeight);
                shade.rectTransform.Center((CardWidth - 12) / 2, (CardHeight - 12) / 2);
                shade.color = new Color(0.05f, 0.03f, 0.12f, 0.5f);
                card.Backdrop.SetActive(false);
                var stripe = SkinUi.Image("Stripe", card.Root, art.bar, CardWidth - 28, 34);
                stripe.color = MultiArt.SlotColor(member.Slot);
                stripe.rectTransform.Center(CardWidth / 2 + 14, 34);
                card.Name = SkinUi.Text("Name", card.Root, 22);
                card.Name.rectTransform.Center(CardWidth / 2 + 14, 34);
                card.Name.text = MultiText.Name(member.Nickname);
                card.Name.Squeeze(CardWidth - 44);
                card.RankDisc = SkinUi.Image("RankDisc", card.Root, art.disc, 50, 50);
                card.RankDisc.rectTransform.Center(27, 34);
                card.Rank = SkinUi.Text("Rank", card.Root, 28);
                card.Rank.color = Color.black;
                card.Rank.UseUiFont();
                card.Rank.rectTransform.Center(27, 33);
                card.Score = SkinUi.Text("Score", card.Root, 36);
                card.Score.rectTransform.Center(CardWidth / 2, 92);
                card.Combo = SkinUi.Text("Combo", card.Root, 22);
                card.Combo.rectTransform.Center(CardWidth / 2, 134);
                var gaugeBack = SkinUi.Image("GaugeBack", card.Root, art.bar, CardWidth - 32, 18);
                gaugeBack.color = new Color(0, 0, 0, 0.7f);
                gaugeBack.rectTransform.Center(CardWidth / 2, 170);
                card.Gauge = SkinUi.Image("Gauge", card.Root, art.bar, CardWidth - 38, 12);
                card.Gauge.rectTransform.pivot = new Vector2(0, 0.5f);
                card.Gauge.rectTransform.anchoredPosition = new Vector2(19, -170);
                card.Mark = SkinUi.Image("Mark", card.Root, art.check, 40, 40);
                card.Mark.rectTransform.Center(CardWidth - 22, 134);
                card.Mark.enabled = false;
                card.Frame = SkinUi.Image("Own", card.Root, art.focus, CardWidth + 28, CardHeight + 28);
                card.Frame.rectTransform.Center(CardWidth / 2, CardHeight / 2);
                card.Frame.enabled = member.UserId == myId;
                cards.Add(card);
            }
        }

        /// <summary>
        /// The cards from the room's statuses; `mine`, when given, is this player's own, newer than
        /// what the room has sent back. `cleared` is this player's own clear; the others' gauges are
        /// held against their course's clear line.
        /// </summary>
        public void Show(PlayStatuses statuses, string myId, PlayerStatus mine, bool cleared)
        {
            var byUser = new Dictionary<string, MemberStatus>();
            if (statuses != null) foreach (var s in statuses.Members) byUser[s.UserId] = s;
            var scores = new List<(Card Card, PlayerStatus Status, bool Connected, bool Finished)>();
            foreach (var card in cards)
            {
                byUser.TryGetValue(card.UserId, out var sent);
                bool own = card.UserId == myId && mine != null;
                scores.Add((card, own ? mine : sent?.Status, own || sent == null || sent.Connected, sent != null && sent.Finished));
            }
            foreach (var (card, status, connected, finished) in scores)
            {
                if (!card.Backdrop.activeSelf && MultiAvatars.GetSquare(card.AvatarUrl) is Sprite photo)
                {
                    card.Photo.sprite = photo;
                    card.Backdrop.SetActive(true);
                }
                int score = status?.Score ?? 0, combo = status?.Combo ?? 0, gauge = status?.Gauge ?? 0;
                // Equal scores share a place.
                int rank = 1 + scores.Count(other => (other.Status?.Score ?? 0) > score);
                card.Rank.text = rank.ToString(CultureInfo.InvariantCulture);
                card.RankDisc.color = RankColor(rank);
                if (card.Shown != score)
                {
                    card.Shown = score;
                    card.Score.text = score.ToString("N0", CultureInfo.InvariantCulture);
                    card.Score.Squeeze(CardWidth - 20);
                }
                card.Combo.text = combo >= 10 ? MultiText.Format("play.combo", combo) : "";
                float filled = Mathf.Clamp01(gauge / 10000f);
                card.Gauge.rectTransform.sizeDelta = new Vector2((CardWidth - 38) * filled, 12);
                bool clear = card.UserId == myId ? cleared : gauge >= card.ClearPoints;
                card.Gauge.color = clear ? ClearColor : ShortColor;
                card.Gauge.enabled = filled > 0.01f;
                // Waiting for the start: a tick on who has loaded, the waiting mark on who has not.
                bool ready = IsWaiting && loaded.Contains(card.UserId);
                card.Mark.enabled = !connected || finished || IsWaiting;
                if (card.Mark.enabled) card.Mark.sprite = !connected ? art.offline : IsWaiting && !ready ? art.wait : art.check;
            }
            if (!IsWaiting) return;
            // How long the room still waits for everyone to load.
            long left = MultiSession.RemainingMs;
            string words = MultiText.Get("play.waiting");
            if (left >= 0) words += "　" + MultiText.Format("banner.left", (left + 999) / 1000);
            if (waitingText.text != words) { waitingText.text = words; waitingText.Squeeze(920); }
        }

        /// <summary>Gold, silver, bronze, then plain.</summary>
        public static Color RankColor(int rank) => rank == 1 ? new Color(1f, 0.83f, 0.2f) : rank == 2 ? new Color(0.82f, 0.86f, 0.92f)
            : rank == 3 ? new Color(0.93f, 0.62f, 0.38f) : Color.white;
    }
}
