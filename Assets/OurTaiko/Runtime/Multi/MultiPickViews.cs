using System;
using System.Collections.Generic;
using System.Linq;
using OurTaiko.Multi.Proto;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko.Multi
{
    // Over song select while a room picks: every member with whether their choice is in (a song
    // while the room picks songs, a course once the song is drawn). What they chose is not shown;
    // the draw shows it (on the wheel itself, SongSelectManager.ShowRoomDraw). It stands on the side of the screen the player's own plate is not on.
    public sealed class MultiRosterView
    {
        // Under the director's banner, five rows clear of the Don and its plate at the foot of the screen.
        const float RowWidth = 340, RowHeight = 78, Pitch = 86, Top = 160;

        readonly PlateUi ui;
        string shown = "";

        // The rows' texts, and whose choice is marked as in, for tests.
        public string AllText => ui.Content != null && ui.Content.gameObject.activeSelf ? ui.AllText : "";
        public IReadOnlyList<string> Done { get; private set; } = Array.Empty<string>();
        public bool IsShown => ui.Content != null && ui.Content.gameObject.activeSelf;
        // The middle of the rows, in stage pixels from the left.
        public float CentreX { get; private set; }

        public MultiRosterView(RectTransform stage, MultiArt art)
        {
            ui = new PlateUi(stage, art, null);
            MultiAvatars.Loaded += () => shown = "";
        }

        public void Hide()
        {
            if (ui.Content != null) ui.Content.gameObject.SetActive(false);
        }

        // right: the rows stand on the right of the screen.
        public void Show(Room room, string myId, bool right)
        {
            bool course = room.Phase == Phase.Course;
            var members = room.Members.OrderBy(m => m.Slot).ToList();
            string state = right + "/" + room.Phase + "/" + string.Join(",", members.Select(m => m.UserId + ":" + (course ? m.Ready : m.Picked) + ":" + m.Connected + ":" + m.Nickname));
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
            }
            Done = done;
        }
    }
}
