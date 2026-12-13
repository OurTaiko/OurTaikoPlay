using System;
using System.Collections.Generic;
using System.Linq;
using OurTaiko.Multi.Proto;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko.Multi
{
    /// <summary>
    /// Over song select while a room picks: every member with whether their choice is in (a song
    /// while the room picks songs, a course once the song is drawn). What they chose is not shown;
    /// the draw shows it (on the wheel itself, SongSelectManager.ShowRoomDraw). It stands on the side of the screen the player's own plate is not on.
    /// </summary>
    public sealed class MultiRosterView
    {
        /// <summary>
        /// A row's size, the rows' pitch and the first row's height on the stage: under the director's
        /// banner, five rows clear of the Don and its plate at the foot of the screen.
        /// </summary>
        public const float RowWidth = 340;
        const float RowHeight = 78, Pitch = 86, Top = 160, StampsY = Top + 5 * Pitch + 6, StampsHeight = 72;
        /// <summary>The lower edge of the column: of the plate that opens the stamp list, under the rows.</summary>
        public const float Foot = StampsY + StampsHeight / 2;

        readonly PlateUi ui;
        string shown = "";

        /// <summary>The rows' texts, and whose choice is marked as in, for tests.</summary>
        public string AllText => ui.Content != null && ui.Content.gameObject.activeSelf ? ui.AllText : "";
        public IReadOnlyList<string> Done { get; private set; } = Array.Empty<string>();
        /// <summary>Whose stamp is shown beside their row, for tests.</summary>
        public IReadOnlyList<string> Stamped { get; private set; } = Array.Empty<string>();
        public bool IsShown => ui.Content != null && ui.Content.gameObject.activeSelf;
        /// <summary>The middle of the rows, in stage pixels from the left.</summary>
        public float CentreX { get; private set; }

        public MultiRosterView(RectTransform stage, MultiArt art)
        {
            ui = new PlateUi(stage, art, key => ui.Controls.FirstOrDefault(c => c.Key == key)?.Press?.Invoke());
            MultiAvatars.Loaded += () => shown = "";
        }

        public void Hide()
        {
            if (ui.Content != null) ui.Content.gameObject.SetActive(false);
        }

        /// <summary>
        /// Called when the plate under the rows that opens the stamp list is pressed (a tap; the up
        /// key does the same).
        /// </summary>
        public Action StampsPressed;

        /// <summary>Shows the members' rows, rebuilt only when what they show has changed.</summary>
        /// <param name="right">The rows stand on the right of the screen.</param>
        /// <param name="stamps">The stamp each member sent lately, shown beside their row.</param>
        public void Show(Room room, string myId, bool right, IReadOnlyDictionary<string, int> stamps)
        {
            bool course = room.Phase == Phase.Course;
            var members = room.Members.OrderBy(m => m.Slot).ToList();
            string state = right + "/" + room.Phase + "/" + string.Join(",", members.Select(m => m.UserId + ":" + (course ? m.Ready : m.Picked) + ":" + m.Connected + ":" + m.Nickname
                + ":" + (stamps.TryGetValue(m.UserId, out int sent) ? sent : -1)));
            if (state == shown && ui.Content != null) { ui.Content.gameObject.SetActive(true); return; }
            shown = state;
            ui.Begin();
            // Under the director's banner and toast.
            ui.Content.SetAsFirstSibling();
            CentreX = right ? 1920 - 30 - RowWidth / 2 : 30 + RowWidth / 2;
            var done = new List<string>();
            for (int i = 0; i < members.Count; i++)
            {
                var member = members[i];
                float y = Top + i * Pitch;
                var row = SkinUi.Rect("Member" + member.Slot, ui.Content, RowWidth, RowHeight);
                row.Center(CentreX, y);
                bool mine = member.UserId == myId;
                ui.Picture(row, ui.Art.plate, RowWidth, RowHeight, RowWidth / 2, RowHeight / 2, member.Connected ? (mine ? PlateUi.Gold : PlateUi.Paper) : PlateUi.Dim);
                ui.Avatar(row, member.Slot, member.Nickname, 58, 48, RowHeight / 2 - 2, member.AvatarUrl);
                ui.Label(row, MultiText.Name(member.Nickname), 28, 88, RowHeight / 2 - 4, RowWidth - 160, true, -1);
                bool isDone = course ? member.Ready : member.Picked;
                if (isDone) done.Add(member.UserId);
                ui.Picture(row, !member.Connected ? ui.Art.offline : isDone ? ui.Art.check : ui.Art.wait, 44, 44, RowWidth - 40, RowHeight / 2 - 2);
                // Their stamp, towards the middle of the screen.
                if (stamps.TryGetValue(member.UserId, out int stamp) && stamp >= 0 && stamp < ui.Art.stamps.Length)
                {
                    float x = right ? -64 : RowWidth + 64;
                    ui.Picture(row, ui.Art.plate, 112, 100, x, RowHeight / 2, PlateUi.Paper);
                    ui.Picture(row, ui.Art.stamps[stamp], 80, 80, x, RowHeight / 2 - 2);
                }
            }
            Done = done;
            Stamped = members.Where(m => stamps.ContainsKey(m.UserId)).Select(m => m.UserId).ToList();
            ui.TextButton("stamps", ui.Content, RowWidth, StampsHeight, CentreX, StampsY, PlateUi.Violet, MultiText.Get("stamp.hint"), 30, () => StampsPressed?.Invoke());
        }
    }

    /// <summary>
    /// The stamp list over a screen that is not the room's own (song select while the room picks):
    /// the sixteen stamps in two rows, chosen with the drum (ka moves, the up and down keys change
    /// row, don sends) or a tap. While it is up it takes the keys from the screen under it.
    /// </summary>
    public sealed class MultiStampView
    {
        readonly PlateUi ui;
        readonly Func<bool> isUp;
        public bool IsOpen { get; private set; }
        public PlateUi.Control Focused => ui.Focused;
        /// <summary>A stamp was chosen (its number); the list closes by itself.</summary>
        public Action<int> Chosen;

        public MultiStampView(RectTransform stage, MultiArt art)
        {
            ui = new PlateUi(stage, art, key => { if (ui.Focus(key)) Press(); });
            isUp = () => IsOpen;
            ModalLayers.Register(isUp);
        }

        public void Dispose() => ModalLayers.Unregister(isUp);

        public void Open()
        {
            if (IsOpen) return;
            IsOpen = true;
            ui.Begin();
            ui.Picture(ui.Content, null, 1920, 1080, 960, 540, new Color(0, 0, 0, 0.5f)).raycastTarget = true;
            ui.Picture(ui.Content, ui.Art.panel, 1560, 520, 960, 560);
            int count = Math.Min(MultiSession.StampCount, ui.Art.stamps.Length);
            for (int i = 0; i < count; i++)
            {
                int id = i;
                float x = 960 + (i % 8 - 3.5f) * 184, y = 440 + i / 8 * 196;
                var stamp = ui.Button("stamp:" + i, ui.Content, 172, 190, x, y, PlateUi.Paper, () => Choose(id));
                ui.Picture(stamp, ui.Art.stamps[i], 112, 112, 86, 70);
                ui.Label(stamp, MultiText.Stamp(i), 21, 86, 148, 150, true);
            }
            ui.TextButton("close", ui.Content, 300, 70, 960, 772, PlateUi.Slate, L10n.Get("Common", "close"), 34, Close);
            ui.Settle("stamps", "stamp:0");
        }

        public void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            // The key that closed it is not the screen's underneath.
            ModalLayers.Released();
            if (ui.Content != null) ui.Content.gameObject.SetActive(false);
        }

        void Choose(int id)
        {
            Close();
            Chosen?.Invoke(id);
        }

        public void Move(int delta) => ui.Move(delta);
        public void MoveRow(int direction) => ui.MoveRow(direction);
        public void Press() => ui.Focused?.Press?.Invoke();
    }
}
