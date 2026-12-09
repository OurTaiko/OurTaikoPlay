using System;
using UnityEngine;

namespace OurTaiko
{
    public sealed class SoulGaugeView : MonoBehaviour
    {
        // 段位道場's gauge, which has its own art.
        [Serializable]
        public sealed class Style
        {
            [Tooltip("The border and the empty cells, each a narrow sprite and the runs it stretches.")]
            public SoulGaugeStrip.Art border, empty;
            [Tooltip("SoulRainbow<Style>.anim: the full-gauge crossfade on RainbowA/RainbowB.")]
            public AnimationClip rainbow;
            public float clearLabelX;
        }

        [Tooltip("game/gauge/SoulGaugeArt: each seat's sprites and the empty cells' runs, shared with the result boards.")]
        public SoulGaugeArt art;
        [Tooltip("SoulRainbow<Easy|Normal|Hard>.anim, the full-gauge crossfade on RainbowA/RainbowB, for clear "
            + "thresholds under 70 %, under 80 % and from 80 %: the rainbow's art has the step drawn in.")]
        public AnimationClip[] rainbows;
        [Tooltip("The クリア label's x for a clear cell of art.emptyRunsClearCell; it moves with the step.")]
        public float clearLabelX = 1350;
        [Tooltip("段位道場's gauge (game/gauge_dan): used when the clear threshold is the whole gauge. Empty in the other play scenes.")]
        public Style danStyle;
        public SoulGaugeStrip border, empty;
        public UnityEngine.UI.Image red, clearCap, goldTop, goldBottom;
        public UnityEngine.UI.Image rainbowA, rainbowB, cellFade, clearLabel, soul, fire, soulOverlay;
        [Tooltip("The cell dividers: long from the clear cell on.")]
        public SoulGaugeTicks ticks;
        [Tooltip("段位道場's long dividers start here (it has no clear cell); 40 is the hard gauge's.")]
        public int danLongTicksFrom = 40;
        [Tooltip("The Rainbow group holding RainbowA and RainbowB.")]
        public ClipSampler rainbowSampler;
        public Sprite capFade, goldFade, clearLit, clearDark, soulLit, soulDark;
        [Tooltip("The クリア label's y: gauge/clear_ja index 0 (74) for 1P, index 3 (68) for 2P.")]
        public float clearLabelY = 74;
        [Tooltip("The y the code places the clear cap, gold top / bottom and the fading cell (red, gold) at: "
            + "texture.json index 0 for 1P; 2P's mirrored gauge under its lane saves its own.")]
        public float clearCapY = 63, goldTopY = 60, goldBottomY = 26, redFadeY = 27, goldFadeY = 60;

        public const int Cells = 50, CellWidth = 21;
        // The rainbow clip: a 0.6 s intro (the 450 ms fade-in over the 75 ms crossfades), then a
        // 0.6 s loop of the eight frames that repeats for as long as the gauge stays full.
        const double RainbowIntro = 0.6, RainbowLoop = 0.6;
        public bool IsClear => points >= clearPoints;
        public bool IsFull => points >= SoulGauge.MaximumPoints;
        public int FilledCells => (int)Math.Floor(points * Cells / SoulGauge.MaximumPoints);
        double points, previousPoints, threshold, clearPoints, cellChangedAt = double.NegativeInfinity;
        double rainbowStartedAt = double.NaN;
        Sprite barFade;

        public void Initialize(double clearThreshold, int seat)
        {
            threshold = clearThreshold;
            clearPoints = clearThreshold * SoulGauge.MaximumPoints;
            int clearCell = (int)Math.Round(threshold * Cells);
            var seatArt = art.For(seat);
            red.sprite = seatArt.bar;
            barFade = seatArt.barFade;
            bool dan = threshold >= 1 && danStyle?.border?.sprite != null;
            // A 段位 gauge has no norma zone: no クリア mark, only the full gauge counts.
            clearLabel.gameObject.SetActive(!dan);
            // The other gauges' empty cells are the whole outline, so only 段位 draws a border.
            border.enabled = dan;
            if (dan)
            {
                border.Current = danStyle.border;
                empty.Current = danStyle.empty;
                rainbowSampler.clip = danStyle.rainbow;
            }
            else
            {
                empty.Current = art.Empty(seat, clearCell);
                rainbowSampler.clip = rainbows[threshold < 0.7 ? 0 : threshold < 0.8 ? 1 : 2];
            }
            ticks.LongFrom = dan ? danLongTicksFrom : clearCell;
            float labelX = dan ? danStyle.clearLabelX : clearLabelX + (clearCell - art.emptyRunsClearCell) * CellWidth;
            clearLabel.rectTransform.anchoredPosition = new Vector2(labelX, clearLabelY);
            points = previousPoints = 0;
            cellChangedAt = double.NegativeInfinity;
            rainbowStartedAt = double.NaN;
            ShowTime(0);
        }

        public void SetValue(double next, double time) => SetPoints(next * SoulGauge.MaximumPoints, time);

        // Called for every normal judgment. Long-note hits do not restart gauge cell animations.
        public void SetPoints(double next, double time)
        {
            next = Math.Max(0, Math.Min(SoulGauge.MaximumPoints, next));
            previousPoints = points;
            cellChangedAt = next > points ? time : double.NegativeInfinity;
            points = next;
            if (!IsFull) rainbowStartedAt = double.NaN;
            else if (double.IsNaN(rainbowStartedAt)) rainbowStartedAt = time;
            ShowTime(time);
        }

        public void ShowTime(double time)
        {
            if (barFade == null) return;
            int length = FilledCells;
            int clearCell = (int)Math.Round(threshold * Cells);
            // CellFade.anim: the newly filled cell fades in over 450 ms.
            var cellFadeClip = Sampler(cellFade);
            double cellElapsed = time - cellChangedAt;
            bool pending = length > (int)Math.Floor(previousPoints * Cells / SoulGauge.MaximumPoints) && cellElapsed < cellFadeClip.clip.length;
            int solid = pending ? length - 1 : length;

            // Same 50-cell grid and rounded first gold cell as Gauge::draw().
            Width(red, Math.Min(solid, clearCell - 1) * CellWidth);
            clearCap.enabled = IsClear && !(pending && length == clearCell);
            clearCap.rectTransform.anchoredPosition = new Vector2(738 + (clearCell - 1) * CellWidth, clearCapY);
            int goldWidth = Math.Max(0, solid - clearCell) * CellWidth;
            Width(goldTop, goldWidth);
            Width(goldBottom, goldWidth);
            goldTop.rectTransform.anchoredPosition = new Vector2(738 + clearCell * CellWidth, goldTopY);
            goldBottom.rectTransform.anchoredPosition = new Vector2(738 + clearCell * CellWidth, goldBottomY);

            rainbowA.enabled = rainbowB.enabled = IsFull;
            if (IsFull)
            {
                double elapsed = Math.Max(0, time - rainbowStartedAt);
                rainbowSampler.Sample(elapsed < RainbowIntro + RainbowLoop ? elapsed : RainbowIntro + (elapsed - RainbowIntro) % RainbowLoop);
            }

            // Nijiiro enables gauge_cell_fade_in: only the newly filled cell fades in.
            // There is no fixed-interval whole-bar yellow flash in the reference code.
            cellFade.enabled = pending;
            if (pending)
            {
                cellFade.sprite = length == clearCell ? capFade : length > clearCell ? goldFade : barFade;
                cellFade.rectTransform.anchoredPosition = new Vector2(738 + (length - 1) * CellWidth, length >= clearCell ? goldFadeY : redFadeY);
                cellFade.rectTransform.sizeDelta = cellFade.sprite.rect.size;
                cellFadeClip.Sample(Math.Max(0, cellElapsed));
            }
            clearLabel.sprite = IsClear ? clearLit : clearDark;
            soul.sprite = IsClear ? soulLit : soulDark;
            // SoulFire.anim (8 frames, 50 ms each) and SoulOverlay.anim (lit on frames 0, 1, 4, 5)
            // share the song clock.
            fire.enabled = IsFull;
            if (IsFull)
            {
                Sampler(fire).SampleLoop(time);
                Sampler(soulOverlay).SampleLoop(time);
            }
            else soulOverlay.enabled = false;
            Alpha(soulOverlay, 0.5f);
        }

        static ClipSampler Sampler(UnityEngine.UI.Image image) => image.GetComponent<ClipSampler>();

        static void Width(UnityEngine.UI.Image image, int width)
        {
            image.enabled = width > 0;
            var size = image.rectTransform.sizeDelta;
            image.rectTransform.sizeDelta = new Vector2(Math.Max(0, width), size.y);
        }
        static void Alpha(UnityEngine.UI.Image image, float alpha) => image.color = new Color(1, 1, 1, alpha);
    }
}
