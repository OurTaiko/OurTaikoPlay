using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OurTaiko.Multi;
using OurTaiko.Online;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>
    /// The cards that say a friend came, as a stack that knows nothing of drawing: which cards
    /// are up, since when, and what each says. At most MaxCards are up at a time, the oldest at the
    /// bottom; a friend who comes while it is full joins the top card, which then stands for all
    /// of them ("N more friends online") and stays its whole time again. A card is up for
    /// InSeconds + HoldSeconds + OutSeconds and then leaves; the ones above it move down.
    /// </summary>
    public sealed class FriendToastStack
    {
        public const int MaxCards = 3;
        public const double InSeconds = 0.3, HoldSeconds = 5, OutSeconds = 0.4, LifeSeconds = InSeconds + HoldSeconds + OutSeconds;

        public sealed class Card
        {
            /// <summary>The friend the card names; the first of them once it stands for several.</summary>
            public FriendOnline Friend;
            /// <summary>How many friends the card stands for: 1 names its friend, more says only how many.</summary>
            public int Count = 1;
            /// <summary>When it came (the stack's clock).</summary>
            public double Born;
        }

        readonly List<Card> cards = new List<Card>();
        /// <summary>The cards that are up, the oldest (the bottom one) first.</summary>
        public IReadOnlyList<Card> Cards => cards;

        /// <summary>A friend came at `now`. Returns the card that says so: a new one, or the top one that took them in.</summary>
        public Card Add(FriendOnline friend, double now)
        {
            if (friend == null) throw new ArgumentNullException(nameof(friend));
            if (cards.Count < MaxCards)
            {
                var card = new Card { Friend = friend, Born = now };
                cards.Add(card);
                return card;
            }
            var top = cards[cards.Count - 1];
            top.Count++;
            // It stays where it is and holds its whole time again.
            if (now - top.Born > InSeconds) top.Born = now - InSeconds;
            return top;
        }

        /// <summary>Takes away the cards whose time is over at `now`.</summary>
        /// <returns>Whether any left.</returns>
        public bool Tick(double now) => cards.RemoveAll(card => now - card.Born >= LifeSeconds) > 0;

        public void Clear() => cards.Clear();

        /// <summary>How far in a card is at `now`: 0 as it comes, 1 while it holds, back to 0 as it leaves.</summary>
        public static double Shown(Card card, double now)
        {
            double age = now - card.Born;
            if (age < InSeconds) return Math.Max(0, age / InSeconds);
            if (age < InSeconds + HoldSeconds) return 1;
            return Math.Max(0, 1 - (age - InSeconds - HoldSeconds) / OutSeconds);
        }
    }

    /// <summary>
    /// "A friend is online", in the bottom right corner of the picture (the 1920x1080 stage, not
    /// the bars a wider or taller screen has around it) of whatever screen the players are on, the
    /// way Steam says it: a small dark card with the friend's picture, their name and what they did
    /// (came online, or started the game) slides up from the picture's edge, stays five seconds and
    /// leaves. The friends are the ones the site names in its answers to the presence reports
    /// (Online.Presence.CameOnline); the cards and their times are FriendToastStack's.
    ///
    /// Nothing comes over a play, the loading before it or the result after it
    /// (PresenceScenes.IsBusy): cards that are up go as such a screen comes, and a friend who comes
    /// meanwhile is kept and shown once the players are back on a menu and its picture is there
    /// to see, unless that was more than KeepSeconds ago (they may be long gone again). The cards
    /// take no keys and no taps, and make no sound.
    /// </summary>
    public sealed class FriendOnlineOverlay : MonoBehaviour
    {
        /// <summary>A card's size, its distance from the stage's edges and from the card below, in stage pixels (1920x1080).</summary>
        public const float CardWidth = 460, CardHeight = 116, Margin = 28, Gap = 12;
        const float PictureSide = 84, MoveSpeed = 12;
        /// <summary>How long a friend who came during a play is still worth a card afterwards.</summary>
        public const double KeepSeconds = 600;

        /// <summary>The card's own colours: its plate, and the accents of a friend who is online and of one in the game.</summary>
        static readonly Color Plate = new Color(0.09f, 0.11f, 0.16f, 0.96f), OnlineBlue = new Color(0.34f, 0.8f, 0.94f),
            GameGreen = new Color(0.64f, 0.86f, 0.3f), Quiet = new Color(0.8f, 0.84f, 0.9f);

        public static FriendOnlineOverlay Instance { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            if (Instance != null) return;
            var root = new GameObject(nameof(FriendOnlineOverlay), typeof(RectTransform));
            DontDestroyOnLoad(root);
            root.AddComponent<FriendOnlineOverlay>();
        }

        /// <summary>What a card is drawn with.</summary>
        sealed class View
        {
            public RectTransform Rect;
            public CanvasGroup Group;
            public Image Picture;
            public TextMeshProUGUI Initial, Name, Line;
            /// <summary>How far above its place at the bottom it is drawn now; it follows its place in the stack.</summary>
            public float Lift;
            public int Count;
        }

        readonly FriendToastStack stack = new FriendToastStack();
        /// <summary>The friends who came over a screen nothing comes over, and when; the oldest first, each once.</summary>
        readonly List<(FriendOnline Friend, double At)> kept = new List<(FriendOnline, double)>();
        /// <summary>How many friends wait for a menu, for tests.</summary>
        public int KeptCount => kept.Count;
        readonly Dictionary<FriendToastStack.Card, View> views = new Dictionary<FriendToastStack.Card, View>();
        Presence presence;
        Canvas canvas;
        RectTransform stage, corner;

        public FriendToastStack Stack => stack;
        /// <summary>The canvas it draws on, for captures.</summary>
        public Canvas Canvas => canvas;
        /// <summary>The 1920x1080 stage the cards stand in, for tests.</summary>
        public RectTransform Stage => stage;
        /// <summary>The texts on the cards, the bottom card first, for tests.</summary>
        public string AllText => string.Join("\n", stack.Cards.Where(views.ContainsKey).Select(card => views[card].Name.text + "\n" + views[card].Line.text));

        static double Now => Time.realtimeSinceStartupAsDouble;

        void Awake()
        {
            Instance = this;
            canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            // Over every scene and the rewards (31000), under the settings (32000) and SceneSwitcher's cover (32767).
            canvas.sortingOrder = 31500;
            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            gameObject.layer = LayerMask.NameToLayer("UI");

            // The 1920x1080 stage, whole on any screen shape (Expand), centred.
            stage = SkinUi.Rect("Stage", transform, 1920, 1080);
            stage.anchorMin = stage.anchorMax = new Vector2(0.5f, 0.5f);
            stage.anchoredPosition = Vector2.zero;

            // The stage's bottom right corner: the cards stay on the picture, off a wide screen's bars.
            corner = new GameObject("Corner", typeof(RectTransform)).GetComponent<RectTransform>();
            corner.SetParent(stage, false);
            corner.anchorMin = corner.anchorMax = corner.pivot = new Vector2(1, 0);
            corner.sizeDelta = new Vector2(CardWidth, 0);
            corner.anchoredPosition = new Vector2(-Margin, Margin);
            canvas.enabled = false;

            presence = Presence.Shared;
            presence.CameOnline += Came;
            MultiAvatars.Loaded += ShowPictures;
            L10n.LanguageChanged += Write;
            SceneManager.activeSceneChanged += SceneChanged;
        }

        void OnDestroy()
        {
            presence.CameOnline -= Came;
            MultiAvatars.Loaded -= ShowPictures;
            L10n.LanguageChanged -= Write;
            SceneManager.activeSceneChanged -= SceneChanged;
            if (Instance == this) Instance = null;
        }

        void SceneChanged(Scene from, Scene to)
        {
            if (PresenceScenes.IsBusy(to.name)) Clear();
        }

        /// <summary>A friend came: a card for them now, or once the players are back on a menu.</summary>
        public void Came(FriendOnline friend)
        {
            if (friend == null) return;
            if (PresenceScenes.IsBusy(SceneManager.GetActiveScene().name))
            {
                // Told of them again meanwhile: once, as they came last.
                kept.RemoveAll(entry => entry.Friend.UserId == friend.UserId);
                kept.Add((friend, Now));
                return;
            }
            Show(friend);
        }

        void Show(FriendOnline friend)
        {
            var card = stack.Add(friend, Now);
            if (!views.TryGetValue(card, out var view))
            {
                views[card] = view = Build();
                // It comes from under its place.
                view.Lift = Place(stack.Cards.Count - 1);
            }
            Write(card, view);
            canvas.enabled = true;
            Draw();
        }

        /// <summary>Takes every card away at once (a play begins).</summary>
        public void Clear()
        {
            stack.Clear();
            Sweep();
        }

        /// <summary>Puts everything away, the friends kept for later too (a test's end).</summary>
        public void Reset()
        {
            kept.Clear();
            Clear();
        }

        /// <summary>
        /// Shows the friends kept during a play, once a menu is there to see: not while the scene
        /// changes or its cover is up. Those who came too long ago are let go.
        /// </summary>
        void ShowKept()
        {
            if (PresenceScenes.IsBusy(SceneManager.GetActiveScene().name)) return;
            var switcher = SceneSwitcher.Instance;
            if (switcher != null && (switcher.IsSwitching || switcher.IsCovered)) return;
            double now = Now;
            var due = kept.Where(entry => now - entry.At <= KeepSeconds).Select(entry => entry.Friend).ToList();
            kept.Clear();
            foreach (var friend in due) Show(friend);
        }

        void Update()
        {
            if (kept.Count > 0) ShowKept();
            if (views.Count == 0) return;
            if (stack.Tick(Now)) Sweep();
            Draw();
        }

        /// <summary>Destroys the drawings of the cards that left.</summary>
        void Sweep()
        {
            foreach (var gone in views.Keys.Where(card => !stack.Cards.Contains(card)).ToList())
            {
                Destroy(views[gone].Rect.gameObject);
                views.Remove(gone);
            }
            if (views.Count == 0) canvas.enabled = false;
        }

        /// <summary>How far above the bottom the card at a place in the stack stands.</summary>
        static float Place(int index) => index * (CardHeight + Gap);

        /// <summary>
        /// Puts every card where its time has it: it rises into its place as it comes, sinks out of
        /// it as it leaves, and moves down smoothly when one below it is gone.
        /// </summary>
        void Draw()
        {
            double now = Now;
            for (int i = 0; i < stack.Cards.Count; i++)
            {
                var card = stack.Cards[i];
                if (!views.TryGetValue(card, out var view)) continue;
                view.Lift = Mathf.Lerp(view.Lift, Place(i), 1 - Mathf.Exp(-MoveSpeed * Time.unscaledDeltaTime));
                if (Mathf.Abs(view.Lift - Place(i)) < 0.5f) view.Lift = Place(i);
                float shown = (float)SkinUi.CubicOut(FriendToastStack.Shown(card, now));
                view.Group.alpha = shown;
                view.Rect.anchoredPosition = new Vector2(0, view.Lift - (1 - shown) * (CardHeight + Margin));
            }
        }

        // ---------------------------------------------------------------- drawing

        /// <summary>
        /// An empty card: the dark plate, the picture's frame on its left with the picture (or the
        /// name's first letter) in it, and two lines of text beside it.
        /// </summary>
        View Build()
        {
            var art = MultiArt.Load();
            var plate = SkinUi.Image("Card", corner, art.plate, CardWidth, CardHeight);
            plate.color = Plate;
            var rect = plate.rectTransform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1, 0);
            var view = new View { Rect = rect, Group = rect.gameObject.AddComponent<CanvasGroup>() };
            view.Group.blocksRaycasts = view.Group.interactable = false;

            float middle = CardHeight / 2, left = (CardHeight - PictureSide) / 2 + PictureSide / 2;
            var frame = SkinUi.Image("Frame", rect, art.plate, PictureSide, PictureSide);
            frame.rectTransform.Center(left, middle);
            view.Picture = SkinUi.Image("Picture", rect, null, PictureSide - 8, PictureSide - 8);
            view.Picture.rectTransform.Center(left, middle);
            view.Picture.enabled = false;
            view.Initial = SkinUi.Text("Initial", rect, PictureSide * 0.5f);
            view.Initial.UseCommonFont();
            view.Initial.rectTransform.Center(left, middle);

            float text = left + PictureSide / 2 + 18;
            view.Name = Line(rect, 32, text, middle - 20);
            view.Line = Line(rect, 24, text, middle + 22);
            view.Line.color = Quiet;
            return view;
        }

        /// <summary>A line of text that starts at x, in the room right of the picture.</summary>
        static TextMeshProUGUI Line(Transform parent, float size, float x, float y)
        {
            var label = SkinUi.Text("Line", parent, size);
            label.UseCommonFont();
            label.alignment = TextAlignmentOptions.Left;
            label.rectTransform.pivot = new Vector2(0, 0.5f);
            label.rectTransform.anchoredPosition = new Vector2(x, -y);
            return label;
        }

        /// <summary>The room a line has: from where the text starts to the card's right edge.</summary>
        const float LineWidth = CardWidth - CardHeight - 18 - 20;

        /// <summary>Writes every card again (the language changed).</summary>
        void Write()
        {
            foreach (var pair in views) Write(pair.Key, pair.Value);
        }

        /// <summary>
        /// What a card says: its friend's name in their accent and what they did, with their
        /// picture; or, standing for several, only how many came.
        /// </summary>
        void Write(FriendToastStack.Card card, View view)
        {
            view.Count = card.Count;
            bool one = card.Count == 1;
            bool game = one && card.Friend.Kind == FriendOnline.Game;
            var accent = game ? GameGreen : OnlineBlue;
            view.Rect.Find("Frame").GetComponent<Image>().color = accent;
            string name = MultiText.Name(card.Friend.Nickname);
            view.Name.text = one ? name : L10n.Format("Online", "presence.friendsOnline", card.Count);
            view.Name.color = accent;
            view.Name.Squeeze(LineWidth);
            view.Line.text = one ? L10n.Get("Online", game ? "presence.startedGame" : "presence.cameOnline")
                : L10n.Format("Online", "presence.andOthers", name);
            view.Line.Squeeze(LineWidth);
            view.Initial.text = one ? StringInfo.GetNextTextElement(name).ToUpperInvariant() : "+" + card.Count.ToString(CultureInfo.InvariantCulture);
            view.Initial.Squeeze(PictureSide - 16);
            ShowPicture(card, view);
        }

        /// <summary>The pictures that have come since their cards were written.</summary>
        void ShowPictures()
        {
            foreach (var pair in views) ShowPicture(pair.Key, pair.Value);
        }

        /// <summary>A card's picture once the cache has it (it is asked for here); the letter until then, and for several friends.</summary>
        static void ShowPicture(FriendToastStack.Card card, View view)
        {
            var picture = card.Count == 1 ? MultiAvatars.GetSquare(card.Friend.AvatarUrl) : null;
            view.Picture.sprite = picture;
            view.Picture.enabled = picture != null;
            view.Initial.enabled = picture == null;
        }
    }
}
