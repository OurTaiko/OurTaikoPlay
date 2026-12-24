using UnityEngine;

namespace OurTaiko
{
    /// <remarks>
    /// Song select: which side the lone player stands on. The saved scene is laid out for 1P, whose plate, Don,
    /// score table and best score are on the left with the focused song's jacket opposite. For a lone 2P
    /// (SceneSwitcher.LeadPlace: their own drum, or the seat a remote room gave them) all of it is the other way
    /// round, the plate and the Don where 2P's stand with two players. A マルチ演奏 room's roster has the right side,
    /// and the 演奏バトル select a layout of its own (BindRpgView): both stay as they are.
    /// </remarks>
    public sealed partial class SongSelectScene
    {
        /// <summary>Whose Don and plate the lone player's are, the side they stand at, and whether the screen is the other way round.</summary>
        (int Player, int Place, bool Mirrored)? sides;
        /// <summary>What a search found, beside a lone 2P: on the left, under the jacket.</summary>
        static readonly Vector2 MirroredSummary = new Vector2(270, -720);
        Vector2 nameplateAt, bestScoreAt, markAt, summaryAt;
        /// <summary>The option board each seat has open: 2P's place is also a lone 2P's, who is the manager's seat 0.</summary>
        readonly OptionPanel[] openPanels = new OptionPanel[2];

        /// <summary>A lone 2P has the right side of the screen.</summary>
        public bool Mirrored => sides?.Mirrored ?? false;

        void SaveSides()
        {
            if (view.nameplate != null) nameplateAt = view.nameplate.RectTransform.anchoredPosition;
            if (view.bestScore != null) bestScoreAt = ((RectTransform)view.bestScore.transform).anchoredPosition;
            if (view.search != null) summaryAt = view.search.summary.rectTransform.anchoredPosition;
            markAt = mark.rectTransform.anchoredPosition;
        }

        /// <summary>Lays the lone player's things out where they stand; every frame, for a player may sit down here.</summary>
        void PlaceSides()
        {
            if (rpgWheel != null) return;
            int place = switcher.LeadPlace.Index();
            bool mirrored = place == 1 && switcher.Seated.Count < 2 && !switcher.MultiPick;
            var now = (switcher.Lead.Index(), place, mirrored);
            if (sides == now) return;
            sides = now;
            if (view.nameplate != null)
            {
                view.nameplate.RectTransform.anchoredPosition = mirrored && view.nameplate2P != null ? view.nameplate2P.RectTransform.anchoredPosition : nameplateAt;
                if (don1P != null) Destroy(don1P.gameObject);
                don1P = Chara.DonStage.Place(view.nameplate, "Don1P", mirrored ? Chara.DonStage.SongSelect2P : Chara.DonStage.SongSelect1P,
                    now.Item1, mirrored, Chara.DonAnim.SelectLoop, side: place);
            }
            if (view.bestScore != null) ((RectTransform)view.bestScore.transform).anchoredPosition = Side(bestScoreAt);
            if (view.search != null) view.search.summary.rectTransform.anchoredPosition = mirrored ? MirroredSummary : summaryAt;
            mark.rectTransform.anchoredPosition = Side(markAt);
            ScoreTable?.Place(mirrored);
            jacket?.Place(mirrored);

            Vector2 Side(Vector2 saved) => mirrored ? new Vector2(1920 - saved.x, saved.y) : saved;
        }

        OptionPanel PanelFor(int seat) => seat == 1 || Mirrored && optionPanel2P != null ? optionPanel2P : optionPanel;

        /// <summary>Draws the option boards that are open, and tells the manager when one has gone.</summary>
        void DrawOptionPanels(double now)
        {
            for (int seat = 0; seat < openPanels.Length; seat++)
            {
                if (openPanels[seat]?.Draw(now) != true) continue;
                openPanels[seat] = null;
                Manager.OptionsHidden(seat);
            }
        }
    }
}
