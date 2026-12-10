using System;
using OurTaiko.Online;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>
    /// Entry's "about" corner pieces, drawn over the arcade chrome (not the arcade's): the game's
    /// version in small print above the control guide, and at the top right, beside the status
    /// chips, two round buttons (feedback: the project's issues; GitHub: its repository) with the
    /// repository's star count and a request for one on a pill below them. The count is GitHub's
    /// (GitHubProject), read as Entry opens; until it is known, and when it cannot be read, the
    /// pill shows the request alone. Buttons and pill open their page in the system's browser.
    /// </summary>
    public sealed class EntryAbout
    {
        const float Right = 1884, ButtonY = 80, ButtonSize = 80, ButtonGap = 14, PillTop = 150, PillHeight = 50;
        static readonly Color Ink = new Color32(0x1A, 0x1A, 0x1A, 0xFF), Pressed = new Color32(0xFF, 0xE9, 0x4D, 0xFF),
            Shadow = new Color(0, 0, 0, 0.35f);

        readonly Func<bool> canOpen;
        readonly RectTransform pill, pillFace;
        readonly Image pillShadow, pillRim, pillFill, star, divider;
        readonly TextMeshProUGUI count, request;

        public RectTransform Root { get; }
        public TMP_Text Version { get; }
        public PointerRelay Feedback { get; }
        public PointerRelay GitHub { get; }
        public PointerRelay Stars { get; }
        /// <summary>The count on the pill, "" while there is none.</summary>
        public string StarCount => count.gameObject.activeSelf ? count.text : "";

        /// <summary>Opens a page; the system's browser unless a test listens instead.</summary>
        public Action<string> Open = Application.OpenURL;

        /// <summary>Builds the pieces on Entry's stage, with the count known so far, and asks GitHub for it.</summary>
        /// <param name="stage">Entry's 1920×1080 stage.</param>
        /// <param name="canOpen">Whether the screen takes input now (not while it is covered or leaving).</param>
        public EntryAbout(RectTransform stage, Func<bool> canOpen)
        {
            this.canOpen = canOpen;
            Root = SkinUi.Rect("About", stage);
            Root.anchoredPosition = Vector2.zero;

            var version = SkinUi.Text("Version", Root, 22);
            version.text = "v" + GameVersion.Full;
            UiFonts.Attach(version);
            version.rectTransform.Center(18 + version.preferredWidth / 2, 18);
            Version = version;

            GitHub = Button("GitHub", Right - ButtonSize / 2, "github", 50, GitHubProject.Url);
            Feedback = Button("Feedback", Right - ButtonSize * 1.5f - ButtonGap, "feedback", 44, GitHubProject.IssuesUrl);

            pill = SkinUi.Rect("Stars", Root);
            pillShadow = SettingsShapes.Box("Shadow", pill, Shadow, PillHeight / 2);
            pillFace = SkinUi.Rect("Face", pill);
            pillRim = SettingsShapes.Box("Rim", pillFace, Ink, PillHeight / 2);
            pillFill = SettingsShapes.Box("Fill", pillFace, Color.white, PillHeight / 2 - 4);
            star = SkinUi.Image("Star", pillFace, Icon("star"), 30, 30);
            count = DarkText("Count", pillFace, 26);
            divider = SettingsShapes.Box("Divider", pillFace, new Color(Ink.r, Ink.g, Ink.b, 0.25f), 1.5f);
            divider.rectTransform.sizeDelta = new Vector2(3, 22);
            request = DarkText("Request", pillFace, 22);
            request.text = L10n.Get("Menu", "entry.about.star");
            Stars = Pressable(pill, pillFace, pillFill, GitHubProject.Url);

            ShowStars(GitHubProject.Stars);
            ReadStars();
        }

        /// <summary>Shows GitHub's answer once it comes, unless the screen has gone by then.</summary>
        async void ReadStars()
        {
            int? stars = await GitHubProject.RefreshStars();
            if (Root != null) ShowStars(stars);
        }

        /// <summary>Lays the pill out for its texts, its right edge under the GitHub button's.</summary>
        void ShowStars(int? stars)
        {
            count.gameObject.SetActive(stars.HasValue);
            divider.gameObject.SetActive(stars.HasValue);
            float y = PillHeight / 2, x = 14;
            star.rectTransform.Center(x + 15, y);
            x += 30 + 10;
            if (stars.HasValue)
            {
                count.text = GitHubProject.Abbreviate(stars.Value);
                x = Place(count, x, y) + 10;
                divider.rectTransform.Center(x + 1.5f, y);
                x += 3 + 10;
            }
            float width = Place(request, x, y) + 20;

            pill.sizeDelta = pillFace.sizeDelta = new Vector2(width, PillHeight);
            pill.TopLeft(Right - width, PillTop);
            pillFace.Center(width / 2, y);
            Fit(pillShadow, width, PillHeight, 4);
            Fit(pillRim, width, PillHeight, 0);
            Fit(pillFill, width - 8, PillHeight - 8, 0);
        }

        /// <summary>Puts a text's left edge at x; returns its right edge.</summary>
        static float Place(TMP_Text text, float x, float y)
        {
            UiFonts.Attach(text);
            float width = text.preferredWidth;
            text.rectTransform.Center(x + width / 2, y);
            return x + width;
        }

        /// <summary>Centres a box of that size in the pill, `drop` pixels lower.</summary>
        void Fit(Image box, float width, float height, float drop)
        {
            box.rectTransform.sizeDelta = new Vector2(width, height);
            box.rectTransform.Center(pill.sizeDelta.x / 2, PillHeight / 2 + drop);
        }

        static TextMeshProUGUI DarkText(string name, Transform parent, float size)
        {
            var text = SkinUi.Text(name, parent, size);
            text.color = Ink;
            text.UseUiFont(); // dark text has no outline
            return text;
        }

        static Sprite Icon(string name) => Resources.Load<Sprite>("About/" + name)
            ?? throw new InvalidOperationException("Missing Resources/About/" + name + ".");

        /// <summary>A round white button with a dark rim and icon, on a drop shadow.</summary>
        PointerRelay Button(string name, float x, string icon, float iconSize, string url)
        {
            var root = SkinUi.Rect(name, Root, ButtonSize, ButtonSize);
            root.Center(x, ButtonY);
            float half = ButtonSize / 2;
            SettingsShapes.Dot("Shadow", root, Shadow, ButtonSize).rectTransform.Center(half, half + 5);
            var face = SkinUi.Rect("Face", root, ButtonSize, ButtonSize);
            face.Center(half, half);
            SettingsShapes.Dot("Rim", face, Ink, ButtonSize).rectTransform.Center(half, half);
            var fill = SettingsShapes.Dot("Fill", face, Color.white, ButtonSize - 10);
            fill.rectTransform.Center(half, half);
            var image = SkinUi.Image("Icon", face, Icon(icon), iconSize, iconSize);
            image.color = Ink;
            image.rectTransform.Center(half, half);
            return Pressable(root, face, fill, url);
        }

        /// <summary>Makes `root` take the pointer: its face sinks and turns yellow while held, a click opens the page.</summary>
        PointerRelay Pressable(RectTransform root, RectTransform face, Image fill, string url)
        {
            var hit = root.gameObject.AddComponent<Image>();
            hit.color = Color.clear;
            var press = root.gameObject.AddComponent<PressedFace>();
            press.face = face;
            press.fill = fill;
            press.pressed = Pressed;
            var relay = root.gameObject.AddComponent<PointerRelay>();
            relay.Clicked = () => { if (canOpen()) Open(url); };
            return relay;
        }

        /// <summary>While the pointer holds the object, its face sits 4 pixels lower and its fill takes the pressed colour.</summary>
        sealed class PressedFace : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerExitHandler
        {
            const float Sink = 4;
            public RectTransform face;
            public Image fill;
            public Color pressed;
            Color released;
            bool held;

            public void OnPointerDown(PointerEventData eventData) => Hold(true);
            public void OnPointerUp(PointerEventData eventData) => Hold(false);
            public void OnPointerExit(PointerEventData eventData) => Hold(false);
            void OnDisable() => Hold(false);

            void Hold(bool hold)
            {
                if (hold == held) return;
                held = hold;
                if (hold) released = fill.color;
                fill.color = hold ? pressed : released;
                face.anchoredPosition += new Vector2(0, hold ? -Sink : Sink);
            }
        }
    }
}
