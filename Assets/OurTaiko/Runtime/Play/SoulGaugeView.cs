using System;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// A seat's soul gauge: 50 cells, red up to the clear cell and gold from it on, each newly
    /// filled cell fading in, the クリア label, 魂 with its fire, and the rainbow of a full gauge.
    /// With a clear threshold of the whole gauge and Dan's art it is drawn as 段位道場's.
    /// </summary>
    public sealed class SoulGaugeView : MonoBehaviour
    {
        /// <summary>
        /// 段位道場's gauge as the cabinet's tamashii_gauge draws it (Nijiiro gauge.lua draw_cab): the
        /// other gauges' pieces, but it never steps up. A gold track, the red track up to the gauge
        /// exam's border cell, the lit cells in the red bar until the border cell is lit and then all
        /// in the gold bar's upper part, a flat rainbow, and short dividers only.
        /// </summary>
        [Serializable]
        public sealed class Dan
        {
            [Tooltip("gauge_dan/border: the gold track and its frame, 88 px tall from y 202.")]
            public SoulGaugeStrip.Art housing;
            [Tooltip("SoulRainbowDan.anim: the flat full-gauge rainbow (gauge_dan/rainbow) on RainbowA/RainbowB.")]
            public AnimationClip rainbow;
        }

        [Tooltip("game/gauge/SoulGaugeArt: each seat's sprites and the empty cells' runs, shared with the result boards.")]
        public SoulGaugeArt art;
        [Tooltip("SoulRainbow<Easy|Normal|Hard>.anim, the full-gauge crossfade on RainbowA/RainbowB, for clear "
            + "thresholds under 70 %, under 80 % and from 80 %: the rainbow's art has the step drawn in.")]
        public AnimationClip[] rainbows;
        [Tooltip("The クリア label's x for a clear cell of art.emptyRunsClearCell; it moves with the step.")]
        public float clearLabelX = 1350;
        [Tooltip("段位道場's gauge (game/gauge_dan): used when the clear threshold is the whole gauge. Empty in the other play scenes.")]
        public Dan dan;
        [Tooltip("段位道場's red track, under the lit cells: the other gauges' red cell colour, 20.88 px a cell up to the border cell. Off in the other gauges.")]
        public UnityEngine.UI.Image danTrack;
        public SoulGaugeStrip border, empty;
        public UnityEngine.UI.Image red, clearCap, goldTop, goldBottom;
        public UnityEngine.UI.Image rainbowA, rainbowB, cellFade, clearLabel, soul, fire, soulOverlay;
        [Tooltip("The cell dividers: long from the clear cell on.")]
        public SoulGaugeTicks ticks;
        [Tooltip("The Rainbow group holding RainbowA and RainbowB.")]
        public ClipSampler rainbowSampler;
        public Sprite capFade, goldFade, clearLit, clearDark, soulLit, soulDark;
        [Tooltip("The クリア label's y: gauge/clear_ja index 0 (74) for 1P, index 3 (68) for 2P.")]
        public float clearLabelY = 74;
        [Tooltip("The y the code places the clear cap, gold top / bottom and the fading cell (red, gold) at: "
            + "texture.json index 0 for 1P; 2P's mirrored gauge under its lane saves its own.")]
        public float clearCapY = 63, goldTopY = 60, goldBottomY = 26, redFadeY = 27, goldFadeY = 60;

        public const int Cells = 50, CellWidth = 21;
        /// <summary>
        /// 段位道場's layout, DanRainbow below likewise.
        /// gauge_dan/texture.json against the gauge's top at y 276: the frame from y 202, the rainbow
        /// from 242; the red track is 20.88 px a cell, so the 50 cells' track is 1044 px.
        /// </summary>
        const float DanHousingY = 74, DanTrackCell = 20.88f;
        static readonly Rect DanRainbow = new Rect(720, 34, 1080, 48);

        /// <summary>
        /// The gauge exam's border cell in 段位道場 (its red cells): the lit cells turn yellow and 魂 lights
        /// when it is lit. Without a gauge exam the whole track is red and only a full gauge lights.
        /// </summary>
        public int DanBorderCell { get; set; }
        /// <summary>
        /// The rainbow clip: a 0.6 s intro (the 450 ms fade-in over the 75 ms crossfades), then a
        /// 0.6 s loop of the eight frames that repeats for as long as the gauge stays full.
        /// </summary>
        const double RainbowIntro = 0.6, RainbowLoop = 0.6;
        public bool IsClear => points >= clearPoints;
        public bool IsFull => points >= SoulGauge.MaximumPoints;
        public int FilledCells => (int)Math.Floor(points * Cells / SoulGauge.MaximumPoints);
        double points, previousPoints, threshold, clearPoints, cellChangedAt = double.NegativeInfinity;
        double rainbowStartedAt = double.NaN;
        Sprite bar, barFade;
        bool danMode;

        /// <summary>An empty gauge for a seat, with its step and クリア label at the clear threshold's cell.</summary>
        /// <param name="clearThreshold">The clear line as a fraction of the gauge; 1 is 段位道場's.</param>
        public void Initialize(double clearThreshold, int seat)
        {
            threshold = clearThreshold;
            clearPoints = clearThreshold * SoulGauge.MaximumPoints;
            int clearCell = (int)Math.Round(threshold * Cells);
            var seatArt = art.For(seat);
            red.sprite = bar = seatArt.bar;
            barFade = seatArt.barFade;
            danMode = threshold >= 1 && dan?.housing?.sprite != null;
            // A 段位 gauge has no norma zone: no クリア mark, only the full gauge counts.
            clearLabel.gameObject.SetActive(!danMode);
            // The other gauges' empty cells are the whole outline, so only 段位 draws its gold track.
            border.enabled = danMode;
            empty.enabled = !danMode;
            if (danTrack != null) danTrack.enabled = danMode;
            if (danMode)
            {
                border.Current = dan.housing;
                var frame = border.rectTransform;
                frame.anchoredPosition = new Vector2(frame.anchoredPosition.x, DanHousingY);
                frame.sizeDelta = new Vector2(frame.sizeDelta.x, dan.housing.sprite.rect.height);
                rainbowSampler.clip = dan.rainbow;
                foreach (var image in new[] { rainbowA, rainbowB })
                {
                    image.rectTransform.anchoredPosition = DanRainbow.position;
                    image.rectTransform.sizeDelta = DanRainbow.size;
                }
                // The red cells' rows, the same as the bar's.
                Place(danTrack, 738, redFadeY, bar.rect.height);
                ticks.LongFrom = Cells + 1;
            }
            else
            {
                empty.Current = art.Empty(seat, clearCell);
                rainbowSampler.clip = rainbows[threshold < 0.7 ? 0 : threshold < 0.8 ? 1 : 2];
                ticks.LongFrom = clearCell;
            }
            float labelX = clearLabelX + (clearCell - art.emptyRunsClearCell) * CellWidth;
            clearLabel.rectTransform.anchoredPosition = new Vector2(labelX, clearLabelY);
            points = previousPoints = 0;
            cellChangedAt = double.NegativeInfinity;
            rainbowStartedAt = double.NaN;
            ShowTime(0);
        }

        public void SetValue(double next, double time) => SetPoints(next * SoulGauge.MaximumPoints, time);

        /// <summary>
        /// Shows the gauge at `next` points; a rise starts the newly filled cell's fade at `time`.
        /// Called for every normal judgment. Long-note hits do not restart gauge cell animations.
        /// </summary>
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
            if (danMode) { ShowDan(time, length, solid, pending, cellElapsed); return; }

            // Same 50-cell grid and rounded first gold cell as Gauge::draw().
            Width(red, Math.Min(solid, clearCell - 1) * CellWidth);
            clearCap.enabled = IsClear && !(pending && length == clearCell);
            clearCap.rectTransform.anchoredPosition = new Vector2(738 + (clearCell - 1) * CellWidth, clearCapY);
            int goldWidth = Math.Max(0, solid - clearCell) * CellWidth;
            Width(goldTop, goldWidth);
            Width(goldBottom, goldWidth);
            Place(goldTop, 738 + clearCell * CellWidth, goldTopY, goldTop.sprite.rect.height);
            goldBottom.rectTransform.anchoredPosition = new Vector2(738 + clearCell * CellWidth, goldBottomY);

            ShowRainbow(time);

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
            ShowSoul(time, IsClear);
        }

        /// <summary>
        /// 段位道場's gauge (draw_cab): the red track to the border cell, the lit cells (the red bar, or once the border
        /// cell is lit the gold bar's upper part, as the cabinet's lamp_clear), the newly lit cell
        /// fading in as the other gauges' do, the rainbow at full, then 魂.
        /// </summary>
        void ShowDan(double time, int length, int solid, bool pending, double cellElapsed)
        {
            int borderCell = DanBorderCell > 0 ? Math.Min(DanBorderCell, Cells) : Cells;
            bool lit = length >= borderCell;
            var track = danTrack.rectTransform;
            track.sizeDelta = new Vector2(DanTrackCell * borderCell, track.sizeDelta.y);
            // A cell ends after its divider, so 50 of them would overrun the 1044 px track by the
            // last divider's width; the full gauge's cells stop at the frame.
            int width = Math.Min(solid * CellWidth, (int)Math.Round(DanTrackCell * Cells));
            Width(red, lit ? 0 : width);
            Width(goldTop, lit ? width : 0);
            Place(goldTop, 738, redFadeY, bar.rect.height);
            clearCap.enabled = false;
            Width(goldBottom, 0);
            ShowRainbow(time);
            cellFade.enabled = pending && length > 0;
            if (cellFade.enabled)
            {
                cellFade.sprite = lit ? goldTop.sprite : barFade;
                Place(cellFade, 738 + (length - 1) * CellWidth, redFadeY, bar.rect.height);
                cellFade.rectTransform.sizeDelta = new Vector2(CellWidth, bar.rect.height);
                Sampler(cellFade).Sample(Math.Max(0, cellElapsed));
            }
            ShowSoul(time, lit);
        }

        void ShowRainbow(double time)
        {
            rainbowA.enabled = rainbowB.enabled = IsFull;
            if (!IsFull) return;
            double elapsed = Math.Max(0, time - rainbowStartedAt);
            rainbowSampler.Sample(elapsed < RainbowIntro + RainbowLoop ? elapsed : RainbowIntro + (elapsed - RainbowIntro) % RainbowLoop);
        }

        void ShowSoul(double time, bool lit)
        {
            soul.sprite = lit ? soulLit : soulDark;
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

        static void Place(UnityEngine.UI.Image image, float x, float y, float height)
        {
            var rect = image.rectTransform;
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(rect.sizeDelta.x, height);
        }
    }
}
