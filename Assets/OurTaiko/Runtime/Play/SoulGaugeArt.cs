using System;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// The soul gauge's art shared by the play lanes and the result boards: each seat's sprites and
    /// the empty cells' runs. 1P's gauge is red and 2P's teal; nothing else differs. The step up to
    /// the gold cells is the same on every difficulty, a cell (21 px) further right per later clear
    /// cell, so one narrow sprite per seat draws them all.
    /// </summary>
    [CreateAssetMenu(menuName = "OurTaiko/Soul Gauge Art")]
    public sealed class SoulGaugeArt : ScriptableObject
    {
        [Serializable]
        public sealed class Seat
        {
            [Tooltip("gauge/<1p|2p>_unfilled: the empty cells as a narrow sprite whose runs are emptyRuns.")]
            public Sprite empty;
            [Tooltip("gauge/<1p|2p>_bar and _bar_fade: a red cell, and a newly filled one fading in.")]
            public Sprite bar, barFade;
        }

        [Tooltip("1P's art, then 2P's.")]
        public Seat[] seats;
        [Tooltip("The empty cells' runs (red cells, gold cells, the 魂 block) for a clear cell of emptyRunsClearCell.")]
        public SoulGaugeStrip.Stretch[] emptyRuns;
        public int emptyRunsClearCell = 30;

        public Seat For(int seat) => seats[Math.Min(Math.Max(seat, 0), seats.Length - 1)];

        /// <summary>
        /// The seat's empty cells with the step at the clear cell: each later clear cell lengthens
        /// the red run by a cell and shortens the gold run by one.
        /// </summary>
        public SoulGaugeStrip.Art Empty(int seat, int clearCell)
        {
            var runs = (SoulGaugeStrip.Stretch[])emptyRuns.Clone();
            int shift = (clearCell - emptyRunsClearCell) * SoulGaugeView.CellWidth;
            runs[0].width += shift;
            runs[1].width -= shift;
            return new SoulGaugeStrip.Art { sprite = For(seat).empty, stretches = runs };
        }
    }
}
