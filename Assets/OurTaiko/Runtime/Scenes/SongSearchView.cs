using System;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>
    /// Song select's search, a saved uGUI dialog; the manager owns results so a played song returns to the same search.
    /// The scene holds its layout; its look is a plate of frosted glass like the login panel's
    /// (GlassBackdrop, GlassPalette), put on in Dress: the shapes are drawn at runtime.
    /// </summary>
    public sealed class SongSearchView : MonoBehaviour, IPointerClickHandler
    {
        public GameObject panel;
        /// <summary>
        /// The dim over the song select, the plate, and (boxes below) the three filters' boxes
        /// (Keyword's is the field's own).
        /// </summary>
        public Image shade, plate;
        public Image[] boxes;
        public TMP_InputField keyword;
        public Button apply, close;
        public Button[] previous, next;
        public TextMeshProUGUI[] values, labels;
        public TextMeshProUGUI title, status, summary, hint;
        public RectTransform cursor;
        SongSelectManager manager;
        /// <summary>
        /// The filters' values (difficulty: 0 all, then Easy to Ura; level: 0 all, then 1 to 10), the
        /// focused row (0 the keyword, 1 to 3 the filters, 4 search, 5 back), and the frames things
        /// last happened in.
        /// </summary>
        int difficulty, level, order, row, closedFrame = -1, fieldSubmitFrame = -1, openedFrame = -1, editingFrame = -1, compositionFrame = -1;
        bool editingKeyword, outsidePressHeld, hardwareHint;
        string composition = "";
        Keyboard keyboard;
        GlassBackdrop glass;
        CanvasGroup group;
        float openedAt;
        const float FadeSeconds = 0.16f;
        void OnEnable() { keyboard = Keyboard.current; if (keyboard != null) keyboard.onIMECompositionChange += OnComposition; }
        void OnComposition(UnityEngine.InputSystem.LowLevel.IMECompositionString value) { composition = value.ToString(); compositionFrame = Time.frameCount; }
        public bool IsOpen => panel.activeSelf;
        public bool EditingKeyword => editingKeyword;
        public int FocusedRow => row;
        /// <summary>
        /// The frame typing ended in, and the rest of an outside press that ended it: what ended typing
        /// does not also operate the menu.
        /// </summary>
        bool Settling => Time.frameCount <= fieldSubmitFrame;
        /// <summary>Open, or closed in this very frame: song select does not read the press that closed it.</summary>
        public bool BlocksInput => IsOpen || Time.frameCount == closedFrame;
        static string Words(string key) => L10n.Get("Menu", key);
        /// <summary>The difficulty filter's values, from Easy.</summary>
        static readonly string[] DifficultyKeys = { "difficulty.easy", "difficulty.normal", "difficulty.hard", "difficulty.oni", "difficulty.ura" };

        /// <summary>Wires the saved controls to the manager and dresses the panel, which starts closed.</summary>
        public void Bind(SongSelectManager model)
        {
            manager = model;
            apply.onClick.AddListener(Submit);
            close.onClick.AddListener(Close);
            for (int i = 0; i < previous.Length; i++)
            {
                int index = i;
                previous[i].onClick.AddListener(() => Change(index, -1));
                next[i].onClick.AddListener(() => Change(index, 1));
            }
            keyword.onSubmit.AddListener(_ => FinishKeyword());
            keyword.onTouchScreenKeyboardStatusChanged.AddListener(OnTouchKeyboardStatusChanged);
            keyword.shouldActivateOnSelect = false;
            keyword.enabled = false;
            Dress();
            panel.SetActive(false);
            RefreshSummary();
        }
        /// <summary>Dark glass with light, plain text: rounded shapes in place of the scene's bare rectangles.</summary>
        void Dress()
        {
            group = panel.AddComponent<CanvasGroup>();
            shade.color = GlassPalette.Shade;
            SettingsShapes.Shape(plate, Color.white, GlassPalette.Corner);
            glass = plate.gameObject.AddComponent<GlassBackdrop>();
            glass.Tint = GlassPalette.Glass;
            Stretch(SettingsShapes.Box("Rim", plate.transform, GlassPalette.Rim, GlassPalette.Corner, outlined: true));

            SettingsShapes.Shape(cursor.GetComponent<Image>(), GlassPalette.Lit, 24);
            Stretch(SettingsShapes.Box("Rim", cursor, GlassPalette.Accent, 24, outlined: true));
            foreach (var box in boxes) SettingsShapes.Shape(box, GlassPalette.Faint, box.rectTransform.sizeDelta.y / 2);
            // The field is a well in the plate, darker than the filters' boxes.
            var field = (Image)keyword.targetGraphic;
            SettingsShapes.Shape(field, new Color(0, 0, 0, 0.3f), field.rectTransform.sizeDelta.y / 2);
            foreach (var arrow in previous) Disc(arrow);
            foreach (var arrow in next) Disc(arrow);
            SettingsShapes.Shape((Image)apply.targetGraphic, Color.white, 38);
            SettingsShapes.Shape((Image)close.targetGraphic, Color.white, 38);

            foreach (var text in panel.GetComponentsInChildren<TMP_Text>(true)) { UiFonts.Use(text, outlined: false); text.color = GlassPalette.Ink; }
            status.color = hint.color = GlassPalette.Muted;
            keyword.placeholder.color = new Color(GlassPalette.Muted.r, GlassPalette.Muted.g, GlassPalette.Muted.b, 0.7f);
            keyword.customCaretColor = true; keyword.caretColor = GlassPalette.Ink;
            keyword.selectionColor = new Color(GlassPalette.Accent.r, GlassPalette.Accent.g, GlassPalette.Accent.b, 0.45f);
        }
        static void Disc(Button arrow)
        {
            var image = (Image)arrow.targetGraphic;
            image.sprite = SettingsShapes.Circle; image.color = GlassPalette.Lit;
        }
        static Image Stretch(Image image)
        {
            image.rectTransform.anchorMin = Vector2.zero; image.rectTransform.anchorMax = Vector2.one;
            image.rectTransform.sizeDelta = Vector2.zero; image.rectTransform.anchoredPosition = Vector2.zero;
            image.raycastTarget = false;
            return image;
        }
        void OnDisable() { editingKeyword = false; if (keyboard != null) keyboard.onIMECompositionChange -= OnComposition; if (manager != null) manager.SearchDialogOpen = false; }
        /// <summary>Opens on the manager's current query with the first filter focused; only while song select is browsing.</summary>
        public void Open()
        {
            if (manager == null || manager.Phase != SongSelectManager.State.Browsing || SceneSwitcher.EnsureInstance().IsInputBlocked) return;
            var query = manager.SearchQuery;
            difficulty = query.Difficulty.HasValue ? (int)query.Difficulty.Value + 1 : 0;
            level = query.Level; order = (int)query.Order; row = 1;
            editingKeyword = outsidePressHeld = false; composition = ""; keyword.enabled = false;
            EventSystem.current?.SetSelectedGameObject(null);
            keyword.SetTextWithoutNotify(query.Keyword);
            openedFrame = Time.frameCount; openedAt = Time.unscaledTime;
            manager.SearchDialogOpen = true;
            // Drawn from the next frame: this one's end is the picture behind the glass.
            group.alpha = 0;
            panel.SetActive(true);
            glass.Capture();
            status.text = "";
            Draw();
        }
        public void Close() => CloseDialog(true);
        void CloseDialog(bool playSound)
        {
            if (editingKeyword || Settling) return;
            if (playSound) manager.PlaySearchSound(SongSelectManager.Sound.Don);
            keyword.DeactivateInputField();
            EventSystem.current?.SetSelectedGameObject(null);
            glass.Release();
            panel.SetActive(false); manager.SearchDialogOpen = false; closedFrame = Time.frameCount;
            RefreshSummary();
        }
        /// <summary>
        /// A click on the keyword field: focuses its row, or starts typing when it has the focus.
        /// The disabled TMP field lets its pointer clicks bubble to this saved parent view.
        /// Selecting a row and activating text entry are deliberately separate gestures.
        /// </summary>
        public void OnPointerClick(PointerEventData eventData)
        {
            var hit = eventData.pointerPressRaycast.gameObject;
            if (!IsOpen || editingKeyword || Settling || eventData.button != PointerEventData.InputButton.Left
                || hit == null || !hit.transform.IsChildOf(keyword.transform)) return;
            if (row == 0) BeginKeyword();
            else { MoveRow(-row, SongSelectManager.Sound.Ka); Draw(); }
        }
        void BeginKeyword()
        {
            manager.PlaySearchSound(SongSelectManager.Sound.Ka);
            status.text = ""; editingKeyword = true; editingFrame = Time.frameCount;
            keyword.enabled = true;
            keyword.Select(); keyword.ActivateInputField(); Draw();
        }
        /// <summary>
        /// The field's submit ends typing, except in the frame typing began and while an IME
        /// composition is open or changed this frame.
        /// </summary>
        void FinishKeyword()
        {
            if (!editingKeyword || Time.frameCount == editingFrame || !string.IsNullOrEmpty(composition) || Time.frameCount == compositionFrame) return;
            EndKeywordEditing();
        }
        void OnTouchKeyboardStatusChanged(TouchScreenKeyboard.Status status)
        {
            if (!editingKeyword || status == TouchScreenKeyboard.Status.Visible) return;
            // TMP has copied the native keyboard text before reporting dismissal.
            // Done, Cancel and LostFocus all end this session, even during IME composition.
            composition = ""; compositionFrame = -1;
            EndKeywordEditing();
        }
        void EndKeywordEditing()
        {
            fieldSubmitFrame = Time.frameCount;
            editingKeyword = false;
            keyword.DeactivateInputField(); keyword.enabled = false;
            EventSystem.current?.SetSelectedGameObject(null);
            Draw();
        }
        /// <summary>An arrow of filter `index`: focuses its row and steps its value, round its ends.</summary>
        void Change(int index, int delta)
        {
            if (editingKeyword || Settling) return;
            manager.PlaySearchSound(SongSelectManager.Sound.Ka);
            row = index + 1;
            keyword.DeactivateInputField(); EventSystem.current?.SetSelectedGameObject(null);
            if (index == 0) difficulty = (difficulty + delta + 6) % 6;
            if (index == 1) level = (level + delta + 11) % 11;
            if (index == 2) order = (order + delta + OrderWords.Length) % OrderWords.Length;
            status.text = ""; Draw();
        }
        /// <summary>The search button (a tap, Enter): the lone player's side, 1P with two players.</summary>
        public void Submit() => Submit(InputManager.Lead.Index());

        /// <summary>The Menu table's name of each SongSearchOrder.</summary>
        static readonly string[] OrderWords = { "search.order.default", "search.order.notClear", "search.order.notFc", "search.order.notAp" };

        /// <summary>
        /// Searches with the dialog's values and closes it; a keyword that is too long, or takes too
        /// long to match, is said in the status line instead. The search is answered at once, from
        /// the songs in memory.
        /// </summary>
        /// <param name="seat">The side whose don confirmed; its account's plays order the result.</param>
        public void Submit(int seat)
        {
            if (!IsOpen || editingKeyword || Settling || Time.frameCount == openedFrame) return;
            SongSearchQuery query;
            try { query = new SongSearchQuery(keyword.text, difficulty == 0 ? (Difficulty?)null : (Difficulty)(difficulty - 1), level, (SongSearchOrder)order, seat); }
            catch (ArgumentException) { status.text = Words("search.keywordTooLong"); return; }
            manager.PlaySearchSound(SongSelectManager.Sound.Don);
            // The keyword is a pattern (% and _): one that takes too long to match is given up on.
            try { manager.Search(query); }
            catch (RegexMatchTimeoutException error) { status.text = L10n.Format("Menu", "search.failed", error.Message); return; }
            CloseDialog(false);
        }
        void MoveRow(int delta, SongSelectManager.Sound sound)
        {
            row = (row + delta + 6) % 6;
            manager.PlaySearchSound(sound);
        }
        /// <summary>
        /// The side whose drum pressed the key this frame (either of the two, given a second), or -1:
        /// the lone player's own drum, or either player's with two.
        /// </summary>
        int DrumSeat(InputKey a, InputKey? b = null)
        {
            for (int seat = 0; seat < InputManager.Players.Count; seat++)
            {
                if (SceneSwitcher.EnsureInstance().Seated.Count < 2 && seat != InputManager.Lead.Index()) continue;
                if (InputManager.Players[seat].GetKeyDown(a) || b.HasValue && InputManager.Players[seat].GetKeyDown(b.Value)) return seat;
            }
            return -1;
        }

        /// <summary>Each frame, from song select: fades the panel in and reads the keys, drums and pointer.</summary>
        public void Tick()
        {
            summary.gameObject.SetActive(manager.Phase == SongSelectManager.State.Browsing && !IsOpen);
            if (IsOpen && Time.frameCount > openedFrame) group.alpha = Mathf.Clamp01((Time.unscaledTime - openedAt) / FadeSeconds);
            if (SceneSwitcher.EnsureInstance().IsInputBlocked) return;
            if (!IsOpen || Time.frameCount == openedFrame) return;
            if (outsidePressHeld)
            {
                // Through the frame after it is let go, so its click reaches no button either.
                if (PointerHeld()) fieldSubmitFrame = Time.frameCount + 1; else outsidePressHeld = false;
            }
            if (Settling) return;
            // Confirmation, native keyboard dismissal or a press outside the field releases text entry.
            // TMP owns typing, arrows and IME; escape, Tab, drum bindings and that press never operate the menu here.
            if (editingKeyword)
            {
                if (InputManager.GetKeyDown(InputKey.Confirm)) FinishKeyword();
                // The way out that needs neither Enter nor an on-screen keyboard to dismiss: with a hardware
                // keyboard connected iOS shows none, and a drum on keyboard keys has no Enter.
                else if (PressedOutsideKeyword()) { composition = ""; compositionFrame = -1; EndKeywordEditing(); outsidePressHeld = true; fieldSubmitFrame = Time.frameCount + 1; }
                if (editingKeyword && !keyword.isFocused) { keyword.Select(); keyword.ActivateInputField(); }
                if (editingKeyword && hardwareHint != InputManager.HardwareKeyboardConnected) Draw();
                return;
            }
            if (InputManager.GetKeyDown(InputKey.Back)) { Close(); return; }
            if (Keyboard.current?.tabKey.wasPressedThisFrame == true)
            {
                keyword.DeactivateInputField(); EventSystem.current?.SetSelectedGameObject(null);
                MoveRow(Keyboard.current.shiftKey.isPressed ? -1 : 1, SongSelectManager.Sound.Ka); Draw(); return;
            }
            int donSeat = DrumSeat(InputKey.LeftDon, InputKey.RightDon);
            if (InputManager.GetKeyDown(InputKey.MenuUp)) MoveRow(-1, SongSelectManager.Sound.Ka);
            else if (InputManager.GetKeyDown(InputKey.MenuDown)) MoveRow(1, SongSelectManager.Sound.Ka);
            else if (row == 0 && InputManager.GetKeyDown(InputKey.Confirm)) BeginKeyword();
            else if (DrumSeat(InputKey.LeftKa) >= 0 || InputManager.GetKeyDown(InputKey.MenuLeft))
            { if (row > 0 && row < 4) Change(row - 1, -1); else MoveRow(-1, SongSelectManager.Sound.Ka); }
            else if (DrumSeat(InputKey.RightKa) >= 0 || InputManager.GetKeyDown(InputKey.MenuRight))
            { if (row > 0 && row < 4) Change(row - 1, 1); else MoveRow(1, SongSelectManager.Sound.Ka); }
            else if (donSeat >= 0 || InputManager.GetKeyDown(InputKey.Confirm))
            {
                if (row < 4) MoveRow(1, SongSelectManager.Sound.Don);
                // The search is made by the side whose don confirmed it.
                else if (row == 4) Submit(donSeat >= 0 ? donSeat : InputManager.Lead.Index()); else Close();
            }
            Draw();
        }
        /// <summary>A mouse button or finger that went down this frame somewhere other than on the field.</summary>
        bool PressedOutsideKeyword()
        {
            var mouse = Mouse.current;
            if (mouse != null && mouse.leftButton.wasPressedThisFrame && !OnKeyword(mouse.position.ReadValue())) return true;
            var touchscreen = Touchscreen.current;
            if (touchscreen == null) return false;
            foreach (var touch in touchscreen.touches)
                if (touch.press.wasPressedThisFrame && !OnKeyword(touch.position.ReadValue())) return true;
            return false;
        }
        bool OnKeyword(Vector2 screen)
        {
            var canvas = keyword.GetComponentInParent<Canvas>().rootCanvas;
            return RectTransformUtility.RectangleContainsScreenPoint((RectTransform)keyword.transform, screen,
                canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera);
        }
        static bool PointerHeld()
        {
            if (Mouse.current?.leftButton.isPressed == true) return true;
            var touchscreen = Touchscreen.current;
            if (touchscreen == null) return false;
            foreach (var touch in touchscreen.touches) if (touch.press.isPressed) return true;
            return false;
        }
        void Draw()
        {
            title.text = Words("search.title");
            string all = Words("search.all");
            labels[0].text = Words("search.difficulty"); labels[1].text = Words("search.stars");
            labels[2].text = Words("search.sortBy"); labels[3].text = Words("search.keyword");
            ((TMP_Text)keyword.placeholder).text = Words("search.keywordPlaceholder");
            values[0].text = difficulty == 0 ? all : L10n.Get("Common", DifficultyKeys[difficulty - 1]);
            values[1].text = level == 0 ? all : "★ " + level;
            values[2].text = Words(OrderWords[order]);
            apply.GetComponentInChildren<TMP_Text>().text = Words("search.search");
            close.GetComponentInChildren<TMP_Text>().text = Words("search.back");
            hardwareHint = InputManager.HardwareKeyboardConnected;
            hint.text = editingKeyword && hardwareHint
                ? Words("search.hint.hardwareTyping")
                : Application.isMobilePlatform
                ? editingKeyword
                    ? Words("search.hint.touchTyping")
                    : row == 0
                        ? Words("search.hint.touchKeyword")
                        : Words("search.hint.touchRows")
                : editingKeyword
                    ? Words("search.hint.keysTyping")
                    : row == 0
                        ? Words("search.hint.keysKeyword")
                        : Words("search.hint.keysRows");
            cursor.gameObject.SetActive(row < 4);
            if (row < 4) cursor.anchoredPosition = new Vector2(cursor.anchoredPosition.x, labels[row == 0 ? 3 : row - 1].rectTransform.anchoredPosition.y);
            apply.interactable = !editingKeyword;
            close.interactable = !editingKeyword;
            foreach (var button in previous) button.interactable = !editingKeyword;
            foreach (var button in next) button.interactable = !editingKeyword;
            // The two buttons have no cursor: the one the keys are on is lit.
            var accent = GlassPalette.Accent;
            apply.targetGraphic.color = row == 4 ? accent : new Color(accent.r, accent.g, accent.b, 0.5f);
            close.targetGraphic.color = row == 5 ? new Color(1, 1, 1, 0.36f) : GlassPalette.Lit;
        }
        /// <summary>The line shown outside the dialog while a search is on: how many it found, the keyword, the manager's status.</summary>
        public void RefreshSummary()
        {
            summary.text = manager.SearchActive
                ? L10n.Format("Menu", "search.results", manager.SearchCount) + (manager.SearchQuery.Keyword.Length > 0 ? "  ·  " + manager.SearchQuery.Keyword : "")
                  + (manager.SearchStatus.Length > 0 ? "\n" + manager.SearchStatus : "")
                : "";
        }
    }
}
