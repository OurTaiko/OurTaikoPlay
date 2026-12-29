using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>
    /// The plate of frosted glass 「更多」 opens over the 段位道場 select (GlassBackdrop, GlassPalette:
    /// the login panel's and the song search's look). Its first page lists the packs, the local
    /// courses last, over two buttons: a course by its code, and back. The second is the code entry:
    /// a field for six letters and digits (typed letters become capitals), a line for how the lookup
    /// goes, and the buttons to send it and to go back to the list. The drum works both: a ka moves
    /// the cursor through everything on the page in order, round its ends, and a don takes it; a
    /// pointer taps, drags the list, or taps beside the plate to close it.
    ///
    /// Built in code over the scene's canvas, in its 1920×1080 pixels. The scene owns the packs and the
    /// lookup, reads the keys through ReadKeys and draws through Draw.
    /// </summary>
    public sealed class DanPackBoard
    {
        public enum Page { Closed, Packs, Code }

        const float Width = 1000, Pad = 56, Inner = Width - Pad * 2, ListTop = 136, RowHeight = 96, RowGap = 12, RowCorner = 18,
            ButtonHeight = 76, ButtonGap = 24, FooterHeight = 196, AsideWidth = 480, FadeSeconds = 0.16f, ScrollSeconds = 0.12f;
        /// <summary>The list's height, in rows: it grows with the packs to MaxRows and scrolls beyond; the code entry needs MinRows.</summary>
        const int MinRows = 2, MaxRows = 5;

        /// <summary>A pack was chosen; the board has closed.</summary>
        public Action<DanPack> Chosen;
        /// <summary>A code was sent, as typed. The answer comes through Say, or the board is closed.</summary>
        public Action<string> CodeSent;
        /// <summary>The player left the code entry: an answer still on its way is not wanted.</summary>
        public Action CodeLeft;
        /// <summary>The board's sounds: the cursor moved, something was taken, a way back.</summary>
        public Action Moved, Taken, WentBack;

        /// <summary>A box the cursor can stand on.</summary>
        sealed class Choice
        {
            public Image Box;
            public GameObject Rim;
            public TextMeshProUGUI Name;
        }

        public readonly RectTransform root;
        public readonly TMP_InputField field;
        public readonly TextMeshProUGUI title, message;
        readonly CanvasGroup group;
        readonly GlassBackdrop glass;
        readonly RectTransform plate, list, codePage;
        readonly ScrollRect scroll;
        readonly Image thumb;
        readonly TextMeshProUGUI keys, none, aside;
        readonly Choice[] buttons;
        readonly List<Choice> rows = new List<Choice>();
        IReadOnlyList<DanPack> packs = Array.Empty<DanPack>();
        float listHeight, openedAt, scrollFrom, scrollTo, scrolledAt = float.NegativeInfinity;
        /// <summary>The last frame whose keys are not the board's: the one it opened in, or one the field took.</summary>
        int quietFrame = -1, openedFrame = -1;
        bool refocus;
        string note = "";

        public Page Current { get; private set; }
        public bool IsOpen => Current != Page.Closed;
        /// <summary>The choice under the cursor: the packs in order, then the page's two buttons (0 and 1 on the code entry).</summary>
        public int Focus { get; private set; }
        public IReadOnlyList<DanPack> Packs => packs;
        /// <summary>The first of the page's two buttons in Focus: typing a code on the list, sending it on the code entry.</summary>
        public int FirstButton => Current == Page.Packs ? packs.Count : 0;

        public DanPackBoard(RectTransform canvas)
        {
            root = Stretch(SkinUi.Rect("PackBoard", canvas));
            group = root.gameObject.AddComponent<CanvasGroup>();
            var shade = SkinUi.Image("Shade", root, null);
            Stretch(shade.rectTransform);
            shade.color = GlassPalette.Shade;
            Tappable(shade, () => { if (IsOpen) Close(true); });

            var glassPlate = SkinUi.Image("Plate", root, null);
            glassPlate.raycastTarget = true; // a tap on the plate is not one beside it
            plate = glassPlate.rectTransform;
            plate.anchorMin = plate.anchorMax = new Vector2(0.5f, 0.5f);
            plate.anchoredPosition = Vector2.zero;
            glass = GlassBackdrop.Dress(glassPlate);
            title = Label("Title", plate, 48, GlassPalette.Ink, Pad, 40, Inner);

            var viewport = SkinUi.Image("Viewport", plate, null);
            viewport.color = Color.clear;
            viewport.raycastTarget = true; // a drag may begin between two rows
            viewport.gameObject.AddComponent<RectMask2D>();
            list = SkinUi.Rect("List", viewport.transform);
            list.pivot = new Vector2(0, 1);
            scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport.rectTransform;
            scroll.content = list;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 40;
            thumb = SettingsShapes.Box("Thumb", plate, GlassPalette.Rim, 3);
            none = Label("None", plate, 30, GlassPalette.Muted, Pad, ListTop + 72, Inner, TextAlignmentOptions.Center);
            aside = Label("Aside", plate, 24, GlassPalette.Muted, Pad + Inner - AsideWidth, 58, AsideWidth, TextAlignmentOptions.Right);

            codePage = SkinUi.Rect("CodePage", plate);
            codePage.sizeDelta = new Vector2(Inner, 0);
            field = CodeField(codePage);
            message = Label("Message", codePage, 26, GlassPalette.Muted, 0, 132, Inner, TextAlignmentOptions.Center);

            buttons = new Choice[2];
            float width = (Inner - ButtonGap) / 2;
            for (int i = 0; i < buttons.Length; i++)
            {
                int index = i;
                buttons[i] = MakeChoice("Button" + i, plate, width, ButtonHeight, () => Take(FirstButton + index));
                buttons[i].Name = Label("Name", buttons[i].Box.transform, 32, GlassPalette.Ink, 24, 13, width - 48, TextAlignmentOptions.Center);
            }
            keys = Label("Keys", plate, 26, GlassPalette.Muted, Pad, 0, Inner, TextAlignmentOptions.Center);
            root.gameObject.SetActive(false);
        }

        // ---------------------------------------------------------------- what it shows

        /// <summary>Opens on the list with the cursor on `current` (null: on the first choice).</summary>
        public void Open(IReadOnlyList<DanPack> packs, DanPack current, string language)
        {
            root.gameObject.SetActive(true);
            // Drawn from the next frame: this one's end is the picture behind the glass.
            group.alpha = 0;
            openedFrame = quietFrame = Time.frameCount;
            openedAt = Time.unscaledTime;
            Current = Page.Packs;
            Fill(packs, current, language);
            Focus = Mathf.Max(0, packs.ToList().IndexOf(current));
            Show();
            Reveal(0);
            glass.Capture();
        }

        /// <summary>
        /// What there is to say of the list itself (that more packs are on their way, or could not be
        /// had): beside the title, or in the list's place when it is empty. Empty: nothing.
        /// </summary>
        public string Note
        {
            get => note;
            set
            {
                if (note == value) return;
                note = value;
                if (IsOpen) Show();
            }
        }

        /// <summary>The packs have changed while the board is up: the cursor stays on its pack or button.</summary>
        public void Refresh(IReadOnlyList<DanPack> packs, DanPack current, string language)
        {
            if (!IsOpen) return;
            string focused = Current == Page.Packs && Focus < FirstButton ? this.packs[Focus].Id : null;
            int button = Focus - FirstButton;
            Fill(packs, current, language);
            Focus = focused != null ? Mathf.Max(0, packs.ToList().FindIndex(p => p.Id == focused)) : FirstButton + button;
            Show();
            Reveal(0);
        }

        /// <summary>Makes a row for each pack, `current` marked, and sizes the plate to them.</summary>
        void Fill(IReadOnlyList<DanPack> packs, DanPack current, string language)
        {
            this.packs = packs;
            // The code page puts the list away, and TMP measures nothing in a row made under it then;
            // Show, which follows, shows the page's own.
            scroll.gameObject.SetActive(true);
            foreach (var row in rows) UnityEngine.Object.Destroy(row.Box.gameObject);
            rows.Clear();
            for (int i = 0; i < packs.Count; i++) rows.Add(MakeRow(i, packs[i], packs[i] == current, language));
            list.sizeDelta = new Vector2(Inner, Mathf.Max(0, packs.Count * (RowHeight + RowGap) - RowGap));
            Lay();
        }

        /// <summary>Sizes the plate to its list, and puts what stands under the list in place.</summary>
        void Lay()
        {
            listHeight = Mathf.Clamp(packs.Count, MinRows, MaxRows) * (RowHeight + RowGap) - RowGap;
            plate.sizeDelta = new Vector2(Width, ListTop + listHeight + FooterHeight);
            scroll.viewport.sizeDelta = new Vector2(Inner, listHeight);
            scroll.viewport.TopLeft(Pad, ListTop);
            codePage.TopLeft(Pad, ListTop + (listHeight - (MinRows * (RowHeight + RowGap) - RowGap)) / 2);
            float y = ListTop + listHeight + 28;
            for (int i = 0; i < buttons.Length; i++)
                buttons[i].Box.rectTransform.TopLeft(Pad + i * (buttons[i].Box.rectTransform.sizeDelta.x + ButtonGap), y);
            keys.rectTransform.TopLeft(Pad, y + ButtonHeight + 24);
        }

        /// <summary>Writes the page's words and lights the choice under the cursor.</summary>
        void Show()
        {
            bool code = Current == Page.Code;
            scroll.gameObject.SetActive(!code);
            codePage.gameObject.SetActive(code);
            none.gameObject.SetActive(!code && packs.Count == 0);
            title.text = Words(code ? "code.title" : "pack.title");
            none.text = note.Length > 0 ? note : Words("pack.none");
            aside.gameObject.SetActive(!code && packs.Count > 0);
            aside.text = note;
            aside.Squeeze(AsideWidth);
            keys.text = Words(code ? "code.hint" : "pack.keys");
            buttons[0].Name.text = code ? L10n.Get("Common", "ok") : Words("code.title");
            buttons[1].Name.text = L10n.Get("Menu", "search.back");
            for (int i = 0; i < rows.Count; i++) Light(rows[i], !code && i == Focus);
            for (int i = 0; i < buttons.Length; i++) Light(buttons[i], Focus == FirstButton + i);
        }

        static void Light(Choice choice, bool lit)
        {
            choice.Box.color = lit ? GlassPalette.Lit : GlassPalette.Faint;
            choice.Rim.SetActive(lit);
        }

        static string Words(string key) => L10n.Get("Dan", key);

        /// <summary>Each frame: fades the plate in, slides the list to the cursor, and gives the field back its caret.</summary>
        public void Draw()
        {
            if (!IsOpen) return;
            if (Time.frameCount > openedFrame) group.alpha = Mathf.Clamp01((Time.unscaledTime - openedAt) / FadeSeconds);
            if (refocus) { refocus = false; if (Current == Page.Code) field.ActivateInputField(); }
            float t = (Time.unscaledTime - scrolledAt) / ScrollSeconds;
            if (!float.IsNegativeInfinity(scrolledAt))
            {
                list.anchoredPosition = new Vector2(0, Mathf.Lerp(scrollFrom, scrollTo, t));
                // Then the list is the pointer's again.
                if (t >= 1) scrolledAt = float.NegativeInfinity;
            }
            float height = list.sizeDelta.y;
            bool scrolls = Current == Page.Packs && height > listHeight;
            thumb.gameObject.SetActive(scrolls);
            if (!scrolls) return;
            thumb.rectTransform.sizeDelta = new Vector2(6, listHeight * listHeight / height);
            thumb.rectTransform.TopLeft(Width - Pad + 16, ListTop + listHeight * list.anchoredPosition.y / height);
        }

        /// <summary>Scrolls as little as brings the cursor's pack in view, over `seconds`.</summary>
        void Reveal(float seconds)
        {
            if (Current != Page.Packs || Focus >= rows.Count) return;
            float top = Focus * (RowHeight + RowGap);
            scrollFrom = list.anchoredPosition.y;
            scrollTo = Mathf.Clamp(scrollFrom, top + RowHeight - listHeight, top);
            scroll.StopMovement();
            scrolledAt = Time.unscaledTime - (ScrollSeconds - seconds);
        }

        // ---------------------------------------------------------------- what the player does

        /// <summary>The frame's drum hits and keys; none while the field takes them, nor what opened the board or ended typing.</summary>
        public void ReadKeys()
        {
            if (!IsOpen || Time.frameCount <= quietFrame || field.isFocused) return;
            if (Pressed(InputKey.Back)) Back();
            else if (Pressed(InputKey.LeftDon, InputKey.RightDon, InputKey.Confirm)) Take(Focus);
            else if (Pressed(InputKey.LeftKa, InputKey.MenuLeft, InputKey.MenuUp)) Move(-1);
            else if (Pressed(InputKey.RightKa, InputKey.MenuRight, InputKey.MenuDown)) Move(1);
        }

        static bool Pressed(params InputKey[] keys) => keys.Any(InputManager.PlayerKeyDown);

        /// <summary>A ka: the cursor to the choice before (-1) or after (1), round the ends.</summary>
        public void Move(int delta)
        {
            if (!IsOpen) return;
            int count = FirstButton + buttons.Length;
            Focus = ((Focus + delta) % count + count) % count;
            Moved?.Invoke();
            Show();
            Reveal(ScrollSeconds);
        }

        /// <summary>A don on the choice under the cursor.</summary>
        public void Take() => Take(Focus);

        /// <summary>A don or a tap on a choice (Focus's numbers).</summary>
        void Take(int choice)
        {
            if (!IsOpen) return;
            Focus = choice;
            if (choice == FirstButton + 1) { Back(); return; }
            if (Current == Page.Code) { Show(); CodeSent?.Invoke(field.text); return; }
            Taken?.Invoke();
            if (choice < FirstButton) { var pack = packs[choice]; Close(false); Chosen?.Invoke(pack); }
            else OpenCode();
        }

        void OpenCode()
        {
            Current = Page.Code;
            Focus = 0;
            quietFrame = Time.frameCount;
            Show();
            field.text = "";
            Say("");
        }

        /// <summary>Back: from the code entry to the list, from the list to the screen.</summary>
        public void Back()
        {
            if (Current != Page.Code) { if (IsOpen) Close(true); return; }
            Current = Page.Packs;
            Focus = FirstButton;
            LeaveField();
            Show();
            WentBack?.Invoke();
        }

        /// <summary>Puts the board away.</summary>
        /// <param name="back">The player turned back: with its sound.</param>
        public void Close(bool back)
        {
            if (!IsOpen) return;
            bool code = Current == Page.Code;
            Current = Page.Closed;
            if (code) LeaveField();
            glass.Release();
            root.gameObject.SetActive(false);
            if (back) WentBack?.Invoke();
        }

        void LeaveField()
        {
            refocus = false;
            field.DeactivateInputField();
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
            CodeLeft?.Invoke();
        }

        /// <summary>The lookup is under way: its line, and the field closed to typing.</summary>
        public void Wait(string text)
        {
            message.text = text;
            message.color = GlassPalette.Muted;
            field.interactable = false;
        }

        /// <summary>What was wrong with the code ("": nothing yet); the field takes typing again.</summary>
        public void Say(string text)
        {
            message.text = text;
            message.color = GlassPalette.Warn;
            field.interactable = true;
            // The field may be in the middle of ending its edit.
            refocus = true;
        }

        /// <summary>The field was submitted (Enter, an on-screen keyboard's done): that key was the field's.</summary>
        void FieldSubmitted(string typed)
        {
            quietFrame = Time.frameCount;
            if (Current == Page.Code) CodeSent?.Invoke(typed);
        }

        /// <summary>
        /// The field ended an edit: so was the key that ended it, and Esc is the way back at once. An
        /// on-screen keyboard that is put away counts as cancelled too, but only makes room for the buttons.
        /// </summary>
        void FieldEnded()
        {
            quietFrame = Time.frameCount;
            if (Current == Page.Code && field.wasCanceled && !TouchScreenKeyboard.isSupported) Back();
        }

        // ---------------------------------------------------------------- its pieces

        Choice MakeRow(int index, DanPack pack, bool current, string language)
        {
            var row = MakeChoice("Pack" + index, list, Inner, RowHeight, () => Take(index));
            row.Box.rectTransform.TopLeft(0, index * (RowHeight + RowGap));
            float right = Inner - 24;
            if (current) right = Tag(row.Box.transform, "Current", Words("pack.current"), GlassPalette.Rim, right);
            if (pack.Formal) right = Tag(row.Box.transform, "Formal", Words("pack.formal"), GlassPalette.Accent, right);
            float width = right - 28 - 12;
            row.Name = Label("Name", row.Box.transform, 34, GlassPalette.Ink, 28, 4, width);
            row.Name.text = pack.Title(language);
            row.Name.Squeeze(width);
            var about = Label("About", row.Box.transform, 22, GlassPalette.Muted, 28, 54, width);
            string description = pack.Description(language).Replace('\n', ' ');
            about.text = L10n.Format("Dan", "pack.count", pack.Courses.Count) + (description.Length > 0 ? "  ·  " + description : "");
            about.overflowMode = TextOverflowModes.Ellipsis;
            return row;
        }

        /// <summary>A small label in a pill that ends at `right`. Returns where the next one to its left ends.</summary>
        static float Tag(Transform parent, string name, string text, Color color, float right)
        {
            const float height = 38, size = 22;
            var pill = SettingsShapes.Box(name, parent, color, height / 2);
            var label = Label("Name", pill.transform, size, GlassPalette.Ink, 0, (height - size * LineHeight) / 2, 0, TextAlignmentOptions.Center);
            label.text = text;
            float width = Mathf.Ceil(label.GetPreferredValues(text).x) + 32;
            label.rectTransform.sizeDelta = new Vector2(width, label.rectTransform.sizeDelta.y);
            label.rectTransform.TopLeft(0, (height - size * LineHeight) / 2);
            pill.rectTransform.sizeDelta = new Vector2(width, height);
            pill.rectTransform.TopLeft(right - width, (RowHeight - height) / 2);
            return right - width - 10;
        }

        static Choice MakeChoice(string name, Transform parent, float width, float height, Action tapped)
        {
            var choice = new Choice { Box = SettingsShapes.Box(name, parent, GlassPalette.Faint, RowCorner) };
            choice.Box.rectTransform.sizeDelta = new Vector2(width, height);
            var rim = SettingsShapes.Box("Cursor", choice.Box.transform, GlassPalette.Accent, RowCorner, outlined: true);
            Stretch(rim.rectTransform);
            choice.Rim = rim.gameObject;
            Tappable(choice.Box, tapped);
            return choice;
        }

        static void Tappable(Image image, Action tapped)
        {
            image.raycastTarget = true;
            image.gameObject.AddComponent<PointerRelay>().Clicked = tapped;
        }

        /// <summary>TMP's stock input field, restyled: a dark well in the plate, six capitals wide apart in the UI face.</summary>
        TMP_InputField CodeField(RectTransform parent)
        {
            const float width = 520, height = 96;
            var made = TMP_DefaultControls.CreateInputField(new TMP_DefaultControls.Resources());
            made.name = "Code";
            var rect = made.GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = new Vector2(0, 1);
            rect.sizeDelta = new Vector2(width, height);
            rect.TopLeft((Inner - width) / 2, 16);
            SettingsShapes.Shape(made.GetComponent<Image>(), new Color(0, 0, 0, 0.3f), height / 2);
            var input = made.GetComponent<TMP_InputField>();
            input.characterLimit = 6;
            input.contentType = TMP_InputField.ContentType.Alphanumeric;
            input.restoreOriginalTextOnEscape = false;
            input.transition = Selectable.Transition.None;
            input.navigation = new Navigation { mode = Navigation.Mode.None };
            input.customCaretColor = true;
            input.caretColor = GlassPalette.Ink;
            input.selectionColor = new Color(GlassPalette.Accent.r, GlassPalette.Accent.g, GlassPalette.Accent.b, 0.45f);
            input.pointSize = 48;
            foreach (var text in made.GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                text.fontSize = 48;
                text.characterSpacing = 20;
                text.fontStyle = FontStyles.Normal;
                text.alignment = TextAlignmentOptions.Center;
                text.color = text == input.textComponent ? GlassPalette.Ink : new Color(GlassPalette.Muted.r, GlassPalette.Muted.g, GlassPalette.Muted.b, 0.45f);
                UiFonts.Use(text, outlined: false);
                // A code may hold both Z and 2, which look alike in the other faces.
                UiFonts.Attach(text, TextScript.Latin);
                text.UpdateMeshPadding();
            }
            if (input.placeholder is TextMeshProUGUI placeholder) placeholder.text = "ABC123";
            input.onValueChanged.AddListener(v => { string up = v.ToUpperInvariant(); if (up != v) input.text = up; });
            input.onSubmit.AddListener(FieldSubmitted);
            input.onEndEdit.AddListener(_ => FieldEnded());
            return input;
        }

        /// <summary>A line's box, in font sizes.</summary>
        const float LineHeight = 1.6f;

        /// <summary>One line of plain text, no outline, its box's corner at (x, y).</summary>
        static TextMeshProUGUI Label(string name, Transform parent, float size, Color color, float x, float y, float width,
            TextAlignmentOptions alignment = TextAlignmentOptions.Left)
        {
            var label = SkinUi.Text(name, parent, size);
            label.color = color;
            UiFonts.Use(label, outlined: false);
            label.UpdateMeshPadding();
            label.alignment = alignment;
            // Squeezed, it keeps the edge it is aligned to.
            if (alignment == TextAlignmentOptions.Left) label.rectTransform.pivot = new Vector2(0, 0.5f);
            else if (alignment == TextAlignmentOptions.Right) label.rectTransform.pivot = new Vector2(1, 0.5f);
            label.rectTransform.sizeDelta = new Vector2(width, size * LineHeight);
            label.rectTransform.TopLeft(x, y);
            return label;
        }

        /// <summary>Makes a rect cover its parent.</summary>
        static RectTransform Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.sizeDelta = rect.anchoredPosition = Vector2.zero;
            return rect;
        }
    }
}
