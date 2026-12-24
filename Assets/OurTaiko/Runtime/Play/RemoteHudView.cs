using OurTaiko.Multi;
using OurTaiko.Remote;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>
    /// What a remote play adds to the play scene: the wait for the start, the way out for a player without a Back
    /// key where other plays have their pause button and, with a partner, their lane of Play.Double darkened with
    /// the reason in its middle while nothing of theirs arrives. Built in code under the scene's 1920x1080 viewport.
    /// </summary>
    public sealed class RemoteHudView
    {
        /// <summary>Where the notes scroll and their text under them, inside the black frame of Play.Double's two lanes.</summary>
        static readonly float[] LaneTop = { 288, 552 };
        const float LaneX = 498, LaneWidth = 1422, LaneHeight = 240;
        const float LaneDark = 0.75f, NoticeSize = 72;

        /// <summary>Over the lanes' HUD (100) and the kusudama (130).</summary>
        const int SortingOrder = 140;

        readonly Image waiting, confirm, dark;
        readonly TextMeshProUGUI notice;
        string written;

        public Button Leave { get; }
        /// <summary>What stands on the partner's darkened lane; empty while both connections are well, and without a partner.</summary>
        public string Notice => dark != null && dark.gameObject.activeSelf ? notice.text : "";
        public bool IsWaiting => waiting.gameObject.activeSelf;

        public RemoteHudView(RectTransform viewport, RemoteMatch match)
        {
            var art = MultiArt.Load();
            var root = SkinUi.Rect("RemoteHud", viewport, 1920, 1080);
            root.TopLeft(0, 0);
            var canvas = root.gameObject.AddComponent<Canvas>();
            canvas.overrideSorting = true;
            canvas.sortingOrder = SortingOrder;
            root.gameObject.AddComponent<GraphicRaycaster>();

            if (!match.IsAlone)
            {
                dark = SkinUi.Image("PartnerLaneDark", root, null, LaneWidth, LaneHeight);
                dark.color = new Color(0, 0, 0, LaneDark);
                dark.rectTransform.TopLeft(LaneX, LaneTop[match.PartnerSeat]);
                notice = SkinUi.Text("Text", dark.transform, NoticeSize);
                notice.rectTransform.anchorMin = notice.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
                notice.rectTransform.anchoredPosition = Vector2.zero;
                // Resource Han in every language, as the lyrics.
                notice.font = UiFonts.Subtitles.font;
                notice.fontSharedMaterial = UiFonts.Subtitles.outline;
                UiFonts.Pin(notice);
                dark.gameObject.SetActive(false);
            }

            waiting = Plate("Waiting", root, art.panel, 980, 110, Color.white, L10n.Get("Play", match.IsAlone ? "remote.starting" : "remote.waiting"), 44, Color.white);
            waiting.rectTransform.Center(960, 540);
            waiting.gameObject.SetActive(false);
            confirm = Plate("LeaveConfirm", root, art.panel, 980, 90, Color.white, L10n.Get("Play", "remote.leaveConfirm"), 34, Color.white);
            confirm.rectTransform.Center(960, 1010);
            confirm.gameObject.SetActive(false);

            var leave = Plate("Leave", root, art.plate, 80, 48, PlateUi.Rose, L10n.Get("Play", "remote.leave"), 24, PlateUi.Ink);
            leave.rectTransform.Center(54, 26);
            leave.raycastTarget = true;
            Leave = leave.gameObject.AddComponent<Button>();
        }

        static Image Plate(string name, Transform parent, Sprite sprite, float width, float height, Color color, string words, float size, Color ink)
        {
            var image = SkinUi.Image(name, parent, sprite, width, height);
            image.color = color;
            var text = SkinUi.Text("Text", image.transform, size);
            text.rectTransform.anchorMin = text.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            text.rectTransform.anchoredPosition = Vector2.zero;
            text.color = ink;
            text.UseUiFont();
            text.text = words;
            text.Squeeze(width - 16);
            return image;
        }

        public void ShowWaiting(bool on) => waiting.gameObject.SetActive(on);
        public void ShowLeaveAsked(bool on) { if (confirm.gameObject.activeSelf != on) confirm.gameObject.SetActive(on); }

        /// <summary>
        /// Darkens the partner's lane while nothing of theirs can arrive, whichever of the two is cut off, and says
        /// what of it; the player's own line first, as theirs is not known without it. Only with a partner.
        /// </summary>
        public void ShowConnection(RemoteLine own, RemotePartnerState partner)
        {
            string key = own == RemoteLine.Lost ? "remote.lost"
                : own == RemoteLine.Reconnecting || partner == RemotePartnerState.Reconnecting ? "remote.reconnecting"
                : partner == RemotePartnerState.Left ? "remote.left" : null;
            if (key == written) return;
            written = key;
            dark.gameObject.SetActive(key != null);
            if (key != null) notice.text = L10n.Get("Play", key);
        }
    }
}
