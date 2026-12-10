using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>
    /// One player's result board (result_player.lua): success backdrop, difficulty, option icons, judge
    /// rows, score, high score, rank, crown, message and gauge. ResultView derives from it, so Result
    /// keeps 1P's board on the view as before; a two-player result adds a second board for 2P
    /// (ResultView.secondBoard).
    /// </summary>
    public class ResultBoardView : MonoBehaviour
    {
        [Serializable]
        public sealed class DigitRow
        {
            [Tooltip("Ones digit first.")]
            public Image[] digits;
        }

        public Image success;
        [Tooltip("footer_2p: this board's half of the clear backdrop when two played (result_player.lua t_success).")]
        public Image successTwoPlayers;

        [Header("Board")]
        public Image difficulty;
        [Tooltip("mod_sanbai: the plate under the option icons, its frame by their count (result_player.lua t_opt_bg). It lies under the difficulty, whose rounded end covers its square left edge.")]
        public Image optionPlate;
        [Tooltip("The option icon slots, left to right, 43 apart (result_player.lua OPTION_PITCH); 39 x 38 for the HudAtlas badges, a pixel below the skin's 40 x 40 place.")]
        public Image[] optionIcons;
        [Tooltip("良, 可, 不可, 連打数, 最大コンボ.")]
        public DigitRow[] judgeRows;
        [Tooltip("Ones digit first.")]
        public Image[] scoreOutline, scoreFill;

        [Header("High score")]
        public RectTransform highScore;
        public CanvasGroup highScoreGroup;
        [Tooltip("Ones digit first.")]
        public Image[] highScoreDigits;

        public ScoreRankView scoreRank;

        [Header("Crown and message")]
        public Image crown;
        public Image crownFade, burstA, burstB, stars, shine, message;
        public TextMeshProUGUI messageText;

        [Header("Gauge")]
        [Tooltip("Gauge art (0 easy, 1 normal, 2 hard/oni) the clear marks are placed for; other arts shift them by their clear cell.")]
        public int gaugeArt = 2;
        [Tooltip("The empty cells, drawn as the play lane draws them.")]
        public SoulGaugeStrip unfilled;
        public Image bar, clearTransition, clearTop, clearBottom;
        public Image[] rainbow;
        [Tooltip("The cell dividers, at the play lane's 0.15.")]
        public SoulGaugeTicks ticks;
        public Image clearCaption, soulFire, soul, soulSheen;

        public NameplateView nameplate;
    }
}
