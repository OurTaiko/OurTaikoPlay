using System;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>The sprites, cursor timeline and sounds of the 演奏オプション board (OptionPanel).</summary>
    [Serializable]
    public sealed class OptionPanelArt
    {
        public Sprite board, player, row, rowHighlight, box, arrow;
        public Sprite auto, doron, abekobe, kimagure, detarame;
        [Tooltip("mod_speed_x1_1 .. mod_speed_x4, in PlayOptions.SpeedBadgeValues order.")]
        public Sprite[] speed;
        public TextAsset cursorTimeline;
        public HitSoundLibrary hitSounds;
        public AudioClip voice;
    }

    /// <summary>
    /// Nijiiro's 演奏オプション board (song_select.lua draw_option_board, which replaces ModifierSelector::draw):
    /// modifier/top at (5, 532) when open, rows every 61 px from y 618, name at x 44, value centred at x 300.
    /// Off-default values get a yellow box, the cursor row pulses (anim/option_cursor), the pressed
    /// arrow nudges 5 px outward and the greyed row gets a flat grey plate and a 50 % black scrim.
    /// </summary>
    public sealed class OptionPanel
    {
        const float Nudge = 5;
        const double ChangeMs = 250;
        static readonly Color Grey = new Color32(166, 168, 171, 255), ChangedBox = new Color32(255, 255, 0, 255);

        readonly OptionPanelArt art;
        readonly RectTransform root, board;
        readonly OptionPanelView.RowView[] rows;
        readonly Vector2 boardRestPosition;
        readonly Vector2[] leftArrowRestPositions, rightArrowRestPositions;
        readonly LumenClip cursorClip;
        double openedAt, closedAt = -1, changedAt = -1;
        int changeDirection;
        /// <summary>The Don of the player whose menu is open; null with none on the screen.</summary>
        Chara.DonView don;

        public OptionMenu Menu { get; private set; }
        public bool IsOpen => Menu != null;
        public bool IsClosing => closedAt >= 0;
        /// <summary>Raised by touch: (row, direction) with direction -1/+1 for the value arrows, 0 for the row itself.</summary>
        public event Action<int, int> RowTapped;
        public event Action OutsideTapped;

        /// <summary>Binds the saved board and its seven rows, and their taps; hidden until Open.</summary>
        public OptionPanel(OptionPanelView view, OptionPanelArt art)
        {
            if (view == null) throw new ArgumentNullException(nameof(view));
            if (view.board == null || view.rows == null || view.rows.Length != OptionMenu.Rows.Length)
                throw new ArgumentException("The saved option panel must contain its board and seven rows.", nameof(view));
            this.art = art;
            cursorClip = art.cursorTimeline != null ? LumenClip.Parse(art.cursorTimeline.text) : LumenClip.Empty;
            root = view.Root;
            board = view.board;
            rows = view.rows;
            boardRestPosition = board.anchoredPosition;
            leftArrowRestPositions = new Vector2[rows.Length];
            rightArrowRestPositions = new Vector2[rows.Length];
            view.outsideClick.Clicked = () => OutsideTapped?.Invoke();
            for (int i = 0; i < rows.Length; i++)
            {
                int index = i;
                var row = rows[i];
                leftArrowRestPositions[i] = row.leftArrow.rectTransform.anchoredPosition;
                rightArrowRestPositions[i] = row.rightArrow.rectTransform.anchoredPosition;
                row.select.Clicked = () => RowTapped?.Invoke(index, 0);
                row.previous.Clicked = () => RowTapped?.Invoke(index, -1);
                row.next.Clicked = () => RowTapped?.Invoke(index, +1);
            }
            root.gameObject.SetActive(false);
        }

        /// <summary>
        /// Shows the scene's menu; the panel only draws it and slides. The player's Don, which stands
        /// where the board comes up and so belongs under it, plays the panel's motions with it.
        /// </summary>
        public void Open(OptionMenu menu, double now, Chara.DonView player)
        {
            Menu = menu ?? throw new ArgumentNullException(nameof(menu));
            don = player;
            openedAt = now; closedAt = -1; changedAt = -1;
            root.SetAsLastSibling();
            root.gameObject.SetActive(true);
            Animate(Chara.DonAnim.SelectPanelUp);
        }

        /// <summary>Starts the slide out: Draw does it once the menu is confirmed, by whichever way.</summary>
        void Close(double now)
        {
            closedAt = now;
            Animate(Chara.DonAnim.SelectPanelDown);
        }

        /// <summary>The Don can be gone by the time the panel closes: song select makes another when a player sits down.</summary>
        void Animate(Chara.DonAnim anim)
        {
            if (don != null) don.Chara?.SetAnim(anim);
        }

        /// <summary>A value went down (-1) or up (1): that side's arrow is nudged outward, easing back over 250 ms.</summary>
        public void Changed(int direction, double now)
        {
            changeDirection = direction;
            changedAt = now;
        }

        /// <summary>Draws the board at `now` (ms): its slide in or out, the cursor's pulse, each row.</summary>
        /// <returns>True on the frame the slide out ends; the panel is hidden from then on.</returns>
        public bool Draw(double now)
        {
            if (Menu == null) return false;
            if (Menu.IsConfirmed && closedAt < 0) Close(now);
            double drop = closedAt >= 0
                ? OptionMenu.SlideOut(now - closedAt)
                : OptionMenu.SlideDistance - OptionMenu.SlideIn(now - openedAt);
            board.anchoredPosition = boardRestPosition + Vector2.down * (float)drop;
            if (closedAt >= 0 && now - closedAt >= OptionMenu.SlideMs)
            {
                Menu = null;
                root.gameObject.SetActive(false);
                return true;
            }
            double pulse = cursorClip.IsEmpty ? 1
                : cursorClip.Get("#3@0", now * 0.06 % Math.Max(1, cursorClip.Last - cursorClip.First + 1), "a", 1);
            double change = changedAt < 0 ? 0 : Math.Min(1, (now - changedAt) / ChangeMs);
            float nudge = changedAt < 0 || change >= 1 ? 0 : Nudge * (float)(1 - change * (2 - change));
            for (int i = 0; i < rows.Length; i++) DrawRow(i, pulse, nudge);
            return false;
        }

        /// <summary>
        /// A greyed row's 50 % black scrim. The saved panel has one on the row that is always greyed;
        /// a row greyed only in some menus gets a copy of it the first time it is.
        /// </summary>
        UnityEngine.UI.Image Scrim(int index, bool wanted)
        {
            var view = rows[index];
            if (view.scrim != null || !wanted) return view.scrim;
            var saved = Array.Find(rows, row => row.scrim != null)?.scrim;
            if (saved == null) return null;
            view.scrim = UnityEngine.Object.Instantiate(saved, saved.transform.parent);
            view.scrim.name = saved.name;
            view.scrim.rectTransform.anchoredPosition = view.row.rectTransform.anchoredPosition;
            view.scrim.transform.SetSiblingIndex(view.rightArrow.transform.GetSiblingIndex() + 1);
            return view.scrim;
        }

        void DrawRow(int index, double pulse, float nudge)
        {
            var view = rows[index];
            var row = OptionMenu.Rows[index];
            bool greyed = Menu.IsGreyed(row);
            var scrim = Scrim(index, greyed);
            if (scrim != null) scrim.enabled = greyed;
            bool current = !Menu.IsConfirmed && Menu.Index == index;
            view.highlight.enabled = greyed || current;
            view.highlight.color = greyed ? Grey : new Color(1, 1, 1, (float)pulse);
            view.box.color = Menu.IsChanged(row) ? ChangedBox : Color.white;
            view.value.text = Value(row);
            var icon = Icon(row);
            view.icon.enabled = icon != null;
            view.icon.sprite = icon;
            view.leftArrow.enabled = view.rightArrow.enabled = current;
            view.leftArrow.rectTransform.anchoredPosition = leftArrowRestPositions[index]
                + Vector2.left * (changeDirection < 0 ? nudge : 0);
            view.rightArrow.rectTransform.anchoredPosition = rightArrowRestPositions[index]
                + Vector2.right * (changeDirection > 0 ? nudge : 0);
        }

        string Value(OptionRow row) => ValueText(Menu, row, art.hitSounds);

        /// <summary>A row's value as the panel writes it; practice's pause drawer writes the same.</summary>
        public static string ValueText(OptionMenu menu, OptionRow row, HitSoundLibrary hitSounds)
        {
            var options = menu.Options;
            switch (row)
            {
                case OptionRow.Speed: return (options.speed / 10.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
                case OptionRow.Random: return L10n.Get("Menu", options.random == RandomMode.Kimagure ? "options.random.whimsical" : options.random == RandomMode.Detarame ? "options.random.messy" : "options.off");
                case OptionRow.Neiro:
                    int slot = menu.NeiroSlot;
                    return hitSounds != null && slot < hitSounds.Count ? NeiroName(hitSounds, slot) : L10n.Get("Menu", "options.mute");
                case OptionRow.Skip: return L10n.Get("Menu", "options.off");
                default: return L10n.Get("Menu", menu.IsChanged(row) ? "options.on" : "options.off");
            }
        }

        /// <summary>
        /// A set's name in the selected language (Menu options.neiro.&lt;index>, in HitSounds.asset's
        /// order), else the asset's own name.
        /// </summary>
        static string NeiroName(HitSoundLibrary hitSounds, int slot)
        {
            string key = "options.neiro." + slot;
            return L10n.Has("Menu", key) ? L10n.Get("Menu", key) : hitSounds.names[slot];
        }

        /// <summary>The badge of the row's value (a speed, a random mode, a modifier that is on); null without one.</summary>
        Sprite Icon(OptionRow row)
        {
            var options = Menu.Options;
            switch (row)
            {
                case OptionRow.Speed:
                    int badge = PlayOptions.SpeedBadge(options.speed);
                    return badge >= 0 && art.speed != null && badge < art.speed.Length ? art.speed[badge] : null;
                case OptionRow.Random:
                    return options.random == RandomMode.Detarame ? art.detarame : options.random == RandomMode.Kimagure ? art.kimagure : null;
                case OptionRow.Auto: return Menu.IsChanged(row) ? art.auto : null;
                case OptionRow.Display: return options.display ? art.doron : null;
                case OptionRow.Inverse: return options.inverse ? art.abekobe : null;
                default: return null;
            }
        }
    }
}
