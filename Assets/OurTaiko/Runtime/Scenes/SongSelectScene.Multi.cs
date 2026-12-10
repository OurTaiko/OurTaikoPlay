using OurTaiko.Multi;
using TMPro;
using UnityEngine;

namespace OurTaiko
{
    /// <remarks>
    /// Song select in a マルチ演奏 room's draw: the wheel's boards are the members' picks
    /// (SongSelectManager.ShowRoomDraw), and each wears whose pick it is at its left end, the
    /// member's picture and name, with the title narrowed to make room.
    /// </remarks>
    public sealed partial class SongSelectScene
    {
        const string PickName = "RoomPick";
        const float PickLeft = -396, PickDisc = 84, PickTitleWidth = 600;
        PlateUi pickUi;

        /// <summary>
        /// Puts whose pick a board is at its left end and narrows the title; null for a board that
        /// is no pick. Boards are pooled: a board that showed a pick and is bound to another item
        /// loses it.
        /// </summary>
        void ShowPick(RectTransform root, TextMeshProUGUI title, SongSelectManager.RoomPick pick)
        {
            var old = root.Find(PickName);
            if (old != null) { old.gameObject.SetActive(false); Destroy(old.gameObject); }
            if (pick == null) return;
            pickUi ??= new PlateUi(null, MultiArt.Load(), null);
            var badge = SkinUi.Rect(PickName, root, PickDisc, PickDisc);
            badge.anchorMin = badge.anchorMax = new Vector2(0.5f, 0.5f);
            badge.anchoredPosition = new Vector2(PickLeft, 0);
            pickUi.Avatar(badge, pick.Slot, pick.Nickname, PickDisc, PickDisc / 2, PickDisc / 2, pick.AvatarUrl);
            var name = pickUi.Label(badge, MultiText.Name(pick.Nickname), 28, PickDisc + 12, 6, 300, false, -1);
            name.raycastTarget = false;
            title.Squeeze(PickTitleWidth);
        }
    }
}
