using OurTaiko.Chara;
using OurTaiko.Multi;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko.Remote
{
    /// <summary>
    /// The two players on the loading curtain of a remote play with a partner, under the song's title: 1P on the left and 2P on
    /// the right, each with the Don and the nameplate they had in the room and how far their game is, in place of the hint. It is part
    /// of the curtain, which is drawn over everything else, and comes and goes with its title.
    /// </summary>
    public sealed class RemoteLoadView
    {
        static readonly float[] X = { 560, 1360 };
        const float DonY = 860, PlateY = 880, StateY = 1010;

        readonly SongTransition curtain;
        readonly MultiArt art;
        CanvasGroup root;
        RemoteMatch shown;
        readonly RectTransform[] players = new RectTransform[2];
        readonly DonView[] dons = new DonView[2];
        readonly Image[] plates = new Image[2];
        readonly TextMeshProUGUI[] texts = new TextMeshProUGUI[2];

        public RemoteLoadView(SongTransition curtain, MultiArt art) { this.curtain = curtain; this.art = art; }

        public bool IsShown => root != null && root.gameObject.activeInHierarchy;
        /// <summary>What a seat's plate says; "" while the curtain is not a remote play's.</summary>
        public string StateOf(int seat) => IsShown ? texts[seat].text : "";

        /// <summary>Each frame: the seats' progress while the curtain is up for the session's round.</summary>
        public void Show(RemoteSession session, SceneSwitcher switcher)
        {
            var match = curtain != null && curtain.IsVisible && switcher.PlaysRemotePair && session?.Match == switcher.Request.Remote ? session.Match : null;
            if (match != shown)
            {
                // The players stand where the hints of the game are.
                if (curtain != null) curtain.hint.gameObject.SetActive(match == null);
                if (root != null) Object.Destroy(root.gameObject);
                root = null;
                shown = match;
                if (match != null) Build(match);
            }
            if (root == null) return;
            root.alpha = curtain.InfoAlpha;
            for (int seat = 0; seat < 2; seat++)
            {
                if (dons[seat] != null) dons[seat].Alpha = curtain.InfoAlpha;
                bool own = seat == match.LocalSeat;
                var load = own && session.Status == RemoteStatus.Reconnecting ? RemoteLoad.Reconnecting
                    : RemoteFlow.LoadOf(session.MemberAt(seat), session.MemberAt(1 - seat), own);
                string text = TextOf(load);
                if (texts[seat].text == text) continue;
                texts[seat].text = text;
                texts[seat].Squeeze(370);
                plates[seat].color = load == RemoteLoad.Ready ? PlateUi.Teal : load == RemoteLoad.Reconnecting ? PlateUi.Rose
                    : load == RemoteLoad.WaitingForPartner ? PlateUi.Gold : PlateUi.Paper;
            }
        }

        public static string TextOf(RemoteLoad load) => load switch
        {
            RemoteLoad.Downloading => RemoteText.Get("load.downloading"),
            RemoteLoad.WaitingForPartner => RemoteText.Get("load.waiting"),
            RemoteLoad.Reconnecting => RemoteText.Get("state.reconnecting"),
            _ => RemoteText.Get("load.ready"),
        };

        /// <summary>A seat's Don and nameplate, as the match has them now.</summary>
        void Place(int seat)
        {
            if (players[seat] != null) Object.Destroy(players[seat].gameObject);
            var place = shown.Seats[seat];
            bool own = seat == shown.LocalSeat;
            var rect = players[seat] = SkinUi.Rect(seat == 0 ? "1P" : "2P", root.transform, 1920, 1080);
            rect.TopLeft(0, 0);
            dons[seat] = RemotePlayers.Don(rect, seat, own, place.Don, X[seat], DonY, 0.7f);
            if (dons[seat] != null) dons[seat].Alpha = root.alpha;
            RemotePlayers.Plate(rect, seat, place.Player, X[seat], PlateY);
        }

        /// <summary>More is known of how the partner of a match looks.</summary>
        public void PartnerChanged(RemoteMatch match) { if (root != null && match == shown) Place(match.PartnerSeat); }

        void Build(RemoteMatch match)
        {
            var rect = SkinUi.Rect("RemoteLoad", curtain.transform, 1920, 1080);
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            root = rect.gameObject.AddComponent<CanvasGroup>();
            root.blocksRaycasts = false;
            for (int seat = 0; seat < 2; seat++)
            {
                players[seat] = null;
                Place(seat);
                plates[seat] = SkinUi.Image("State", rect, art.plate, 408, 62);
                plates[seat].rectTransform.Center(X[seat], StateY);
                texts[seat] = SkinUi.Text("Text", plates[seat].transform, 32);
                texts[seat].color = PlateUi.Ink;
                texts[seat].UseUiFont();
                texts[seat].rectTransform.Center(204, 29);
            }
        }
    }
}
