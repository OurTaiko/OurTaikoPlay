using System;
using System.Collections.Generic;
using System.Linq;
using OurTaiko.Multi;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>
    /// 多人模式, from Entry's board: picks one of the modes played with others online. Over Entry's street lies a plate of
    /// frosted glass like the login panel's, and on it a row of cards that goes round, one for each mode and one that
    /// leads back to Entry, so that a drum alone can leave: the one in front large in the middle, the others smaller at
    /// its sides, the one opposite it out of sight. Ka turns the row, don takes the card in front. A pointer taps a card
    /// to bring it to the front and the front one to take it, and a finger dragged along the row turns it. Leaving a mode comes back
    /// here, with that mode in front.
    /// </summary>
    public sealed class OnlineModesScene : MonoBehaviour, ISettledScreen
    {
        [Serializable]
        public sealed class Mode
        {
            public string scene;
            [Tooltip("The Menu table's keys of its title and info begin with it.")]
            public string key;
            public Color color;
            public Sprite picture;
        }

        public RectTransform stage;
        public AudioSource bgm;
        [Tooltip("Entry's street, and what shows through the glass.")]
        public Sprite street;
        public Mode[] modes;

        /// <summary>The cards of the row, from the left: the modes, and Entry for the way back.</summary>
        public IReadOnlyList<Mode> Modes => modes;
        /// <summary>The card in front.</summary>
        public int Front { get; private set; }
        public bool HasLeft { get; private set; }
        public bool IsSettled => !HasLeft && turned == Front;

        const float PlateLeft = 90, PlateTop = 80, PlateWidth = 1920 - 2 * PlateLeft, PlateHeight = 920, Margin = 60;
        const float CardWidth = 500, CardHeight = 640, CardCorner = 36, RowY = 556;
        /// <summary>A card at the side: how far from the middle, how high (it ends below its title), how large and how visible.</summary>
        const float SideX = 490, SideHeight = 500, SideScale = 0.72f, SideAlpha = 0.72f;
        const float SwipeStep = 220;

        sealed class Card
        {
            public RectTransform Root;
            public CanvasGroup Group, Details;
            public Image Face, Rim;
        }

        SceneSwitcher switcher;
        Card[] cards;
        /// <summary>Which card is in front as drawn, on its way to Front.</summary>
        float turned;

        static string T(string key) => L10n.Get("Menu", key);

        void Awake()
        {
            switcher = SceneSwitcher.EnsureInstance();
            // Every mode here takes one player of this game: whoever led the way.
            switcher.SeatLeadAlone();
            switcher.PracticeMode = false;
            switcher.SceneChanging += OnSceneChanging;
            Front = switcher.FromScene == SceneSwitcher.EntryScene ? 0 : Math.Max(0, Array.FindIndex(modes, mode => mode.scene == switcher.FromScene));
            turned = Front;
            Build();
            Place();
        }

        void Start()
        {
            bgm.SetAudioGroup(AudioGroup.Bgm);
            bgm.clip = MultiArt.Load().bgm;
            bgm.loop = true;
            bgm.PlayAudio();
        }

        void OnDestroy()
        {
            if (switcher != null) switcher.SceneChanging -= OnSceneChanging;
        }

        void OnSceneChanging(string scene) => bgm.StopAudio();

        void Update()
        {
            if (!HasLeft && !switcher.IsInputBlocked) PlateUi.ReadKeys(Back, Decide, Turn, Turn);
            Roll(Time.unscaledDeltaTime);
        }

        // ---------------------------------------------------------------- input

        /// <summary>The row one card further to the left (-1) or right (1): a ka, a swipe, or an arrow beside the row.</summary>
        public void Turn(int delta) => Bring((Front + delta + modes.Length) % modes.Length);

        /// <summary>A tap on a card: the one in front is taken, another comes to the front.</summary>
        public void Tap(int card)
        {
            if (card == Front) Decide();
            else Bring(card);
        }

        void Bring(int card)
        {
            if (HasLeft || switcher.IsInputBlocked) return;
            Front = card;
            SettingsOverlay.EnsureInstance().PlayMenuSound(taken: false);
            Place();
        }

        /// <summary>Don: goes where the card in front leads.</summary>
        public void Decide() => Leave(modes[Front].scene, taken: true);

        /// <summary>To Entry, whatever is in front.</summary>
        public void Back() => Leave(SceneSwitcher.EntryScene, taken: false);

        void Leave(string scene, bool taken)
        {
            if (HasLeft || switcher.IsInputBlocked) return;
            HasLeft = true;
            SettingsOverlay.EnsureInstance().PlayMenuSound(taken);
            switcher.SwitchScene(scene);
        }

        // ---------------------------------------------------------------- drawing

        void Build()
        {
            var background = SkinUi.Image("Street", stage, street, 1920, 1080);
            background.rectTransform.Center(960, 540);
            var shade = SkinUi.Image("Shade", stage, null, 1920, 1080);
            shade.rectTransform.Center(960, 540);
            shade.color = GlassPalette.Shade;
            var plate = SkinUi.Image("Glass", stage, null, PlateWidth, PlateHeight);
            plate.rectTransform.TopLeft(PlateLeft, PlateTop);
            GlassBackdrop.Dress(plate).Show(background);
            plate.raycastTarget = true;
            var swipe = plate.gameObject.AddComponent<SwipeRelay>();
            swipe.horizontal = true;
            swipe.step = SwipeStep;
            swipe.Swiped = Turn;

            const float left = PlateLeft + Margin, bottom = PlateTop + PlateHeight - 40;
            Label("Title", stage, T("entry.multi.title"), 52, GlassPalette.Ink, left, PlateTop + 40, 800, TextAlignmentOptions.Left);
            Label("Lead", stage, T("onlineModes.lead"), 28, GlassPalette.Muted, left, PlateTop + 116, 800, TextAlignmentOptions.Left);
            Label("Keys", stage, T("onlineModes.keys"), 26, GlassPalette.Muted, 960 - 500, bottom - 54, 1000, TextAlignmentOptions.Center);

            // The cards are drawn from the back of the row to its front (Place), all of them in here.
            var row = SkinUi.Rect("Row", stage, 1920, 1080);
            row.TopLeft(0, 0);
            cards = modes.Select((mode, index) => NewCard(row, mode, index)).ToArray();
            Arrow("Previous", "‹", 206, -1);
            Arrow("Next", "›", 1920 - 206, 1);
        }

        Card NewCard(RectTransform row, Mode mode, int index)
        {
            var card = new Card { Face = SettingsShapes.Box(mode.scene, row, GlassPalette.Lit, CardCorner) };
            card.Root = card.Face.rectTransform;
            card.Root.sizeDelta = new Vector2(CardWidth, CardHeight);
            card.Group = card.Face.gameObject.AddComponent<CanvasGroup>();
            Tappable(card.Face, () => Tap(index));

            const float inset = 16, picture = 370;
            var box = SettingsShapes.Box("Picture", card.Root, mode.color, CardCorner - 10);
            box.rectTransform.sizeDelta = new Vector2(CardWidth - 2 * inset, picture);
            box.rectTransform.TopLeft(inset, inset);
            var drawing = SkinUi.Image("Drawing", card.Root, mode.picture, 330, 330);
            drawing.rectTransform.Center(CardWidth / 2, inset + picture / 2);
            Label("Title", card.Root, T(mode.key + ".title"), 52, GlassPalette.Ink, inset, inset + picture + 8, CardWidth - 2 * inset, TextAlignmentOptions.Center);

            // Only the card in front says more.
            var details = SkinUi.Rect("Details", card.Root, CardWidth, CardHeight);
            details.TopLeft(0, 0);
            card.Details = details.gameObject.AddComponent<CanvasGroup>();
            Label("Info", details, T(mode.key + ".info"), 25, GlassPalette.Muted, inset, 470, CardWidth - 2 * inset, TextAlignmentOptions.Top);
            Pill("Enter", details, mode.scene == SceneSwitcher.EntryScene ? L10n.Get("Common", "back") : T("onlineModes.enter"), GlassPalette.Accent, 240, 60, 28, CardWidth / 2, 588);
            card.Rim = Rim(card.Face, GlassPalette.Accent, CardCorner);
            return card;
        }

        void Arrow(string name, string sign, float x, int delta)
        {
            var disc = SettingsShapes.Dot(name, stage, GlassPalette.Lit, 72);
            disc.rectTransform.Center(x, RowY);
            Tappable(disc, () => Turn(delta));
            // The sign sits low in its line.
            Label("Sign", disc.transform, sign, 48, GlassPalette.Ink, 0, -4, 72, TextAlignmentOptions.Center, 72);
        }

        static Image Pill(string name, Transform parent, string text, Color color, float width, float height, float size, float x, float y)
        {
            var pill = SettingsShapes.Box(name, parent, color, height / 2);
            pill.rectTransform.sizeDelta = new Vector2(width, height);
            pill.rectTransform.Center(x, y);
            Label("Label", pill.transform, text, size, GlassPalette.Ink, 0, 0, width, TextAlignmentOptions.Center, height);
            return pill;
        }

        static Image Rim(Image box, Color color, float corner)
        {
            var rim = SettingsShapes.Box("Rim", box.transform, color, corner, outlined: true);
            rim.rectTransform.anchorMin = Vector2.zero;
            rim.rectTransform.anchorMax = Vector2.one;
            rim.rectTransform.sizeDelta = rim.rectTransform.anchoredPosition = Vector2.zero;
            return rim;
        }

        static void Tappable(Image image, Action onTap)
        {
            image.raycastTarget = true;
            image.gameObject.AddComponent<PointerRelay>().Clicked = onTap;
        }

        /// <summary>Plain text without an outline, from a top-left place in design pixels; its box is a line high unless given.</summary>
        static TextMeshProUGUI Label(string name, Transform parent, string text, float size, Color color, float x, float y, float width, TextAlignmentOptions alignment,
            float height = 0)
        {
            var label = SkinUi.Text(name, parent, size);
            label.color = color;
            UiFonts.UseCommon(label, outlined: false);
            label.UpdateMeshPadding();
            label.alignment = alignment;
            label.rectTransform.sizeDelta = new Vector2(width, height > 0 ? height : size * 1.6f);
            label.rectTransform.TopLeft(x, y);
            label.text = text;
            return label;
        }

        void Roll(float seconds)
        {
            float left = Away(Front);
            if (left == 0) { turned = Front; return; }
            turned = Mathf.Abs(left) < 0.002f ? Front : turned + left * (1 - Mathf.Exp(-14 * seconds));
            turned = Mathf.Repeat(turned, modes.Length);
            Place();
        }

        /// <summary>How many cards to the right of the middle a card is now, the short way round.</summary>
        float Away(int card)
        {
            float half = modes.Length * 0.5f;
            return Mathf.Repeat(card - turned + half, modes.Length) - half;
        }

        /// <summary>
        /// Every card where the row has it: the nearer the middle, the larger and the more visible, and drawn over the
        /// others. A card going round the back is gone when it changes sides.
        /// </summary>
        void Place()
        {
            foreach (int index in Enumerable.Range(0, cards.Length).OrderByDescending(i => Mathf.Abs(Away(i))))
            {
                var card = cards[index];
                float away = Away(index), side = Mathf.Min(1, Mathf.Abs(away));
                card.Root.Center(960 + away * SideX, RowY);
                card.Root.sizeDelta = new Vector2(CardWidth, Mathf.Lerp(CardHeight, SideHeight, side));
                card.Root.localScale = Vector3.one * Mathf.Lerp(1, SideScale, side);
                card.Group.alpha = Mathf.Lerp(1, SideAlpha, side) * Mathf.Clamp01(3 - 2 * Mathf.Abs(away));
                card.Group.blocksRaycasts = card.Group.alpha > 0;
                card.Details.alpha = 1 - side;
                card.Root.SetAsLastSibling();
                card.Rim.enabled = index == Front;
            }
        }
    }
}
