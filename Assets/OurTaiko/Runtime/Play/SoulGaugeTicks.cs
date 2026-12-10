using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>
    /// The soul gauge's cell dividers, drawn from one tick sprite instead of a 1200 x 84 overlay per
    /// difficulty: 51 quads in one mesh, rebuilt only when the long ticks move. Ticks from LongFrom on
    /// (the clear zone) are full height, the ones before it show only the tick's lower part.
    /// Positions are the old 1200 x 84 overlays' pixels from their top-left; that art fills the rect,
    /// as SoulGaugeStrip's does, so a smaller rect (the result board's 0.7) scales the ticks with it.
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class SoulGaugeTicks : MaskableGraphic
    {
        [Tooltip("gauge/tick: one full-height divider.")]
        public Sprite tick;
        [Tooltip("The first tick's left edge, and the distance between ticks (a gauge cell).")]
        public float firstX = 12, spacing = SoulGaugeView.CellWidth;
        [Tooltip("Top of a long tick and of a short one, and the bottom of both.")]
        public float longTop = 12, shortTop = 45, bottom = 79;
        [SerializeField] int longFrom = SoulGaugeView.Cells + 1;

        public int LongFrom
        {
            get => longFrom;
            set { if (longFrom == value) return; longFrom = value; SetVerticesDirty(); }
        }

        const float ArtWidth = 1200, ArtHeight = 84;

        public override Texture mainTexture => tick != null ? tick.texture : s_WhiteTexture;

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if (tick == null) return;
            var uv = UnityEngine.Sprites.DataUtility.GetOuterUV(tick);
            float width = tick.rect.width, height = tick.rect.height;
            // The short tick is the long one's lower part, so its texture stops short of the top too.
            float shortV = uv.y + (uv.w - uv.y) * (bottom - shortTop) / height;
            var r = rectTransform.rect;
            float sx = r.width / ArtWidth, sy = r.height / ArtHeight;
            Color32 c = color;
            for (int i = 0; i <= SoulGaugeView.Cells; i++)
            {
                bool full = i >= longFrom;
                float x = r.xMin + (firstX + i * spacing) * sx;
                float yBottom = r.yMax - bottom * sy, yTop = r.yMax - (full ? longTop : shortTop) * sy;
                float vTop = full ? uv.w : shortV;
                int n = vh.currentVertCount;
                vh.AddVert(new Vector3(x, yBottom), c, new Vector4(uv.x, uv.y));
                vh.AddVert(new Vector3(x, yTop), c, new Vector4(uv.x, vTop));
                vh.AddVert(new Vector3(x + width * sx, yTop), c, new Vector4(uv.z, vTop));
                vh.AddVert(new Vector3(x + width * sx, yBottom), c, new Vector4(uv.z, uv.y));
                vh.AddTriangle(n, n + 1, n + 2);
                vh.AddTriangle(n + 2, n + 3, n);
            }
        }
    }
}
