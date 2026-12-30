using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OurTaiko.Multi;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>
    /// The drawing and the focus of the screens made of plates: マルチ演奏's room (MultiRoomScene) and
    /// ゴーストバトル's list (GhostSelectScene). A screen is drawn in code on the 1920x1080 stage, in
    /// skin pixels from the top left, from the MultiArt sprites and the one UI font; it is drawn again
    /// whenever what it shows changes (Begin, the screen's own drawing, Settle).
    ///
    /// What the player can press is a control. One control has the focus: ka moves it through the
    /// controls in the order they were drawn, the up and down keys move it to the row above or
    /// below where a screen lets them (MoveRow), don presses it, and a tap or click focuses and
    /// presses a control directly. Across a redraw the focus stays
    /// on the control it was on when the player has moved it in this context (the screen's view and
    /// state); until then it is on the control the screen prefers there.
    /// </summary>
    public sealed class PlateUi
    {
        public static readonly Color Ink = new Color(0.1f, 0.08f, 0.16f);
        public static readonly Color Orange = new Color(1f, 0.62f, 0.2f), Teal = new Color(0.3f, 0.82f, 0.74f), Violet = new Color(0.74f, 0.6f, 0.96f),
            Slate = new Color(0.72f, 0.78f, 0.88f), Rose = new Color(1f, 0.52f, 0.5f), Paper = new Color(1f, 0.98f, 0.93f), Dim = new Color(0.55f, 0.55f, 0.6f),
            Gold = new Color(1f, 0.9f, 0.5f), Highlight = new Color(1f, 0.9f, 0.45f, 0.9f);

        /// <summary>One thing the player can press.</summary>
        public sealed class Control
        {
            public string Key = "";
            public RectTransform Root;
            public Image Ring;
            public Action Press;
        }

        public readonly MultiArt Art;
        /// <summary>What the screen now shows; replaced by Begin.</summary>
        public RectTransform Content { get; private set; }
        public IReadOnlyList<Control> Controls => controls;
        public Control Focused => focus >= 0 && focus < controls.Count ? controls[focus] : null;
        /// <summary>The texts on screen, for tests.</summary>
        public string AllText => Content == null ? "" : string.Join("\n", Content.GetComponentsInChildren<TextMeshProUGUI>().Select(t => t.text));

        readonly RectTransform stage;
        readonly Action<string> tapped;
        readonly List<Control> controls = new List<Control>();
        int focus;
        string focusKey = "", focusContext = "";
        bool focusMoved;

        /// <summary>A screen's drawing on its stage, from the art's sprites.</summary>
        /// <param name="tapped">A control was tapped or clicked (its key); the screen focuses and presses it.</param>
        public PlateUi(RectTransform stage, MultiArt art, Action<string> tapped)
        {
            this.stage = stage; Art = art; this.tapped = tapped;
        }

        /// <summary>A new drawing: the last one goes (at the end of the frame) with its controls.</summary>
        public void Begin()
        {
            if (Content != null) UnityEngine.Object.Destroy(Content.gameObject);
            Content = SkinUi.Rect("Content", stage, 1920, 1080);
            Content.TopLeft(0, 0);
            controls.Clear();
        }

        /// <summary>The drawing is done: the focus settles (see the class comment).</summary>
        public void Settle(string context, string preferred)
        {
            if (context != focusContext) { focusContext = context; focusMoved = false; }
            int kept = controls.FindIndex(c => c.Key == focusKey), wanted = controls.FindIndex(c => c.Key == preferred);
            focus = Math.Max(0, focusMoved && kept >= 0 ? kept : wanted >= 0 ? wanted : kept);
            focusKey = Focused?.Key ?? "";
            ShowFocus();
        }

        /// <summary>The focus goes to the next or the previous control, round the ends. False without controls.</summary>
        public bool Move(int delta)
        {
            if (controls.Count == 0) return false;
            focus = ((focus + delta) % controls.Count + controls.Count) % controls.Count;
            focusKey = controls[focus].Key;
            focusMoved = true;
            ShowFocus();
            return true;
        }

        /// <summary>
        /// The focus goes to the nearest row of controls above (-1) or below (1) the focused one,
        /// and in that row to the control nearest across. False when there is no such row: the focus
        /// stays. Rows are told by where the controls are on the stage, so a grid of keys or stamps
        /// is walked as it looks.
        /// </summary>
        public bool MoveRow(int direction)
        {
            var from = Focused;
            if (from == null) return false;
            Vector2 here = Place(from);
            int best = -1;
            float bestDown = 0, bestAcross = 0;
            for (int i = 0; i < controls.Count; i++)
            {
                Vector2 there = Place(controls[i]);
                // Stage pixels grow downwards.
                float down = (there.y - here.y) * direction, across = Mathf.Abs(there.x - here.x);
                if (down < RowTolerance) continue;
                bool sameRow = best >= 0 && Mathf.Abs(down - bestDown) < RowTolerance;
                if (best < 0 || (sameRow ? across < bestAcross : down < bestDown)) { best = i; bestDown = sameRow ? bestDown : down; bestAcross = across; }
            }
            if (best < 0) return false;
            focus = best; focusKey = controls[best].Key;
            focusMoved = true;
            ShowFocus();
            return true;
        }

        /// <summary>Controls whose centres are this near in height are one row.</summary>
        const float RowTolerance = 12;

        /// <summary>A control's centre on the stage, in skin pixels from the top left.</summary>
        Vector2 Place(Control control)
        {
            Vector3 local = stage.InverseTransformPoint(control.Root.position);
            return new Vector2(local.x + stage.rect.width * stage.pivot.x, stage.rect.height * (1 - stage.pivot.y) - local.y);
        }

        /// <summary>The focus goes to a control by its key. False when there is none.</summary>
        public bool Focus(string key)
        {
            int index = controls.FindIndex(c => c.Key == key);
            if (index < 0) return false;
            focus = index; focusKey = key;
            focusMoved = true;
            ShowFocus();
            return true;
        }

        void ShowFocus()
        {
            for (int i = 0; i < controls.Count; i++)
                if (controls[i].Ring != null) controls[i].Ring.enabled = i == focus && marksFocus;
        }

        bool marksFocus = true;
        /// <summary>Whether the focus shows. A screen turns it off while its keys do something else and only taps count.</summary>
        public bool MarksFocus
        {
            get => marksFocus;
            set { if (marksFocus == value) return; marksFocus = value; ShowFocus(); }
        }

        /// <summary>Whether the labels are drawn in the one face of the game's own panels (SkinUi.UseCommonFont).</summary>
        public bool CommonFace;

        // ---------------------------------------------------------------- pieces

        /// <summary>
        /// A line of text at x, y, white or (dark) in Ink with the plain UI font, squeezed into maxWidth
        /// when one is given.
        /// </summary>
        /// <param name="align">-1 left of x, 0 centred on x, 1 right of x.</param>
        public TextMeshProUGUI Label(Transform parent, string text, float size, float x, float y, float maxWidth = 0, bool dark = false, int align = 0)
        {
            var label = SkinUi.Text("Label", parent, size);
            if (dark) label.color = Ink;
            if (CommonFace) label.UseCommonFont();
            else if (dark) label.UseUiFont();
            label.alignment = align < 0 ? TextAlignmentOptions.Left : align > 0 ? TextAlignmentOptions.Right : TextAlignmentOptions.Center;
            label.rectTransform.pivot = new Vector2(align < 0 ? 0 : align > 0 ? 1 : 0.5f, 0.5f);
            label.rectTransform.anchoredPosition = new Vector2(x, -y);
            label.text = text ?? "";
            if (maxWidth > 0) label.Squeeze(maxWidth);
            return label;
        }

        /// <summary>A sprite, or without one a plain box, of a size and centred on x, y.</summary>
        public Image Picture(Transform parent, Sprite sprite, float width, float height, float x, float y, Color? color = null)
        {
            var image = SkinUi.Image(sprite != null ? sprite.name : "Image", parent, sprite, width, height);
            image.rectTransform.Center(x, y);
            if (color.HasValue) image.color = color.Value;
            return image;
        }

        /// <summary>A plate the player can press. Its children are placed from its top left corner.</summary>
        public RectTransform Button(string key, Transform parent, float width, float height, float x, float y, Color color, Action press, bool enabled = true)
        {
            var root = SkinUi.Rect(key, parent, width, height);
            root.Center(x, y);
            var plate = Picture(root, Art.plate, width, height, width / 2, height / 2, enabled ? color : Dim);
            var ring = Picture(root, Art.focus, width + 34, height + 34, width / 2, height / 2 - 2);
            ring.enabled = false;
            if (!enabled) return root;
            plate.raycastTarget = true;
            plate.gameObject.AddComponent<PointerRelay>().Clicked = () => tapped?.Invoke(key);
            controls.Add(new Control { Key = key, Root = root, Ring = ring, Press = press });
            return root;
        }

        /// <summary>A Button with a line of dark text on it.</summary>
        public RectTransform TextButton(string key, Transform parent, float width, float height, float x, float y, Color color, string text, float size, Action press, bool enabled = true)
        {
            var root = Button(key, parent, width, height, x, y, color, press, enabled);
            Label(root, text, size, width / 2, height / 2 - 3, width - 36, true);
            return root;
        }

        /// <summary>One of a menu's boards: an icon, a title and two lines of information.</summary>
        public RectTransform Board(string key, Transform parent, float x, float y, Color color, Sprite icon, string title, string info0, string info1, Action press, bool enabled = true)
        {
            var root = Button(key, parent, 520, 340, x, y, color, press, enabled);
            Picture(root, Art.inset, 464, 132, 260, 258, new Color(1, 1, 1, 0.5f));
            Picture(root, icon, 100, 100, 260, 70);
            Label(root, title, 44, 260, 148, 470, true);
            Label(root, info0, 26, 260, 236, 440, true);
            Label(root, info1, 26, 260, 278, 440, true);
            return root;
        }

        /// <summary>
        /// A player's disc: with an address, their account picture once it has come (MultiAvatars);
        /// until then, and without one, their colour and the first letter of their name.
        /// </summary>
        public void Avatar(Transform parent, int slot, string nickname, float size, float x, float y, string pictureUrl = null)
        {
            var picture = MultiAvatars.Get(pictureUrl);
            Picture(parent, Art.disc, size, size, x, y, picture != null ? Color.white : MultiArt.SlotColor(slot));
            if (picture != null) { Picture(parent, picture, size * 0.84f, size * 0.84f, x, y); return; }
            string name = MultiText.Name(nickname);
            Label(parent, StringInfo.GetNextTextElement(name).ToUpperInvariant(), size * 0.5f, x, y - size * 0.03f);
        }

        /// <summary>
        /// A course as the skin's own icon with its stars beside it; a course the skin has no icon
        /// for keeps its name.
        /// </summary>
        public void CourseIcon(Transform parent, string course, int level, float height, float x, float y)
        {
            var icon = Art.CourseIcon(course);
            if (icon == null) { CoursePill(parent, course, level, 210, Math.Min(54, height), x, y); return; }
            float width = height * icon.rect.width / icon.rect.height;
            Picture(parent, icon, width, height, x - 34, y);
            if (level > 0) Label(parent, "★" + level, height * 0.44f, x + width / 2 - 26, y - 2, 0, false, -1);
        }

        /// <summary>The result screen's own labels, each with its count, one after another from x.</summary>
        public void Counts(Transform parent, float x, float y, float height, float gap, params (Sprite Label, int Count)[] counts)
        {
            foreach (var (label, count) in counts)
            {
                if (label != null)
                {
                    float width = height * label.rect.width / label.rect.height;
                    Picture(parent, label, width, height, x + width / 2, y);
                    x += width + 6;
                }
                var number = Label(parent, count.ToString(CultureInfo.InvariantCulture), height * 0.84f, x, y - 2, 0, false, -1);
                x += number.preferredWidth + gap;
            }
        }

        /// <summary>A course's name and stars on its colour.</summary>
        public void CoursePill(Transform parent, string course, int level, float width, float height, float x, float y)
        {
            Picture(parent, Art.plate, width, height, x, y, MultiArt.CourseColor(course));
            string text = MultiText.Course(course) + (level > 0 ? " ★" + level : "");
            Label(parent, text, height * 0.46f, x, y - 3, width - 30);
        }

        /// <summary>
        /// What the leading player's drum and the menu keys ask of such a screen this frame: Back; don or Confirm on
        /// the focused control; up and down by rows (-1, 1); ka or left and right along the controls (-1, 1).
        /// </summary>
        public static void ReadKeys(Action back, Action confirm, Action<int> moveRow, Action<int> move)
        {
            if (InputManager.GetKeyDown(InputKey.Back)) back();
            else if (InputManager.PlayerKeyDown(InputKey.LeftDon) || InputManager.PlayerKeyDown(InputKey.RightDon) || InputManager.GetKeyDown(InputKey.Confirm)) confirm();
            else if (InputManager.GetKeyDown(InputKey.MenuUp)) moveRow(-1);
            else if (InputManager.GetKeyDown(InputKey.MenuDown)) moveRow(1);
            else if (InputManager.PlayerKeyDown(InputKey.LeftKa) || InputManager.GetKeyDown(InputKey.MenuLeft)) move(-1);
            else if (InputManager.PlayerKeyDown(InputKey.RightKa) || InputManager.GetKeyDown(InputKey.MenuRight)) move(1);
        }

        public static string Number(long value) => value.ToString("N0", CultureInfo.InvariantCulture);
    }
}
