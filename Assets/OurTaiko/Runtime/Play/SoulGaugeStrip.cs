using System;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko
{
    // A soul gauge strip (the empty cells or the border) drawn from a narrow sprite. The full-width
    // art is long runs of identical columns; the sprite keeps one column of each run and Art.stretches
    // says how wide each was, so this draws the run as one stretched quad and every other column as is.
    // The art's full width and height fill the rect, as an Image of the full-width sprite would.
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class SoulGaugeStrip : MaskableGraphic
    {
        [Serializable]
        public struct Stretch
        {
            [Tooltip("The sprite column that stands for the run.")]
            public int column;
            [Tooltip("The run's width in the full art.")]
            public int width;
        }

        [Serializable]
        public sealed class Art
        {
            public Sprite sprite;
            [Tooltip("The collapsed runs, left to right.")]
            public Stretch[] stretches;

            public float FullWidth
            {
                get
                {
                    float width = sprite.rect.width;
                    foreach (var s in stretches) width += s.width - 1;
                    return width;
                }
            }
        }

        [SerializeField] Art art;

        public Art Current
        {
            get => art;
            set { art = value; SetAllDirty(); }
        }

        public override Texture mainTexture => art?.sprite != null ? art.sprite.texture : s_WhiteTexture;

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            var sprite = art?.sprite;
            if (sprite == null) return;
            var r = rectTransform.rect;
            float spriteWidth = sprite.rect.width, spriteHeight = sprite.rect.height;
            float scaleX = r.width / art.FullWidth, scaleY = r.height / spriteHeight;
            // A packed sprite may have lost its fully transparent edges: draw only what is left.
            var pad = UnityEngine.Sprites.DataUtility.GetPadding(sprite);
            var uv = UnityEngine.Sprites.DataUtility.GetOuterUV(sprite);
            float left = pad.x, right = spriteWidth - pad.z, bottom = pad.y, top = spriteHeight - pad.w;
            if (right <= left || top <= bottom) return;
            float U(float x) => uv.x + (x - left) / (right - left) * (uv.z - uv.x);
            float y0 = r.yMin + bottom * scaleY, y1 = r.yMin + top * scaleY;
            Color32 c = color;

            void Quad(float x0, float x1, float u0, float u1)
            {
                int n = vh.currentVertCount;
                vh.AddVert(new Vector3(x0, y0), c, new Vector4(u0, uv.y));
                vh.AddVert(new Vector3(x0, y1), c, new Vector4(u0, uv.w));
                vh.AddVert(new Vector3(x1, y1), c, new Vector4(u1, uv.w));
                vh.AddVert(new Vector3(x1, y0), c, new Vector4(u1, uv.y));
                vh.AddTriangle(n, n + 1, n + 2);
                vh.AddTriangle(n + 2, n + 3, n);
            }

            // Columns copied as they are, from sprite column `from` (inclusive) to `to` (exclusive).
            float x = r.xMin;
            void Copy(float from, float to)
            {
                float a = Mathf.Max(from, left), b = Mathf.Min(to, right);
                if (b > a) Quad(x + (a - from) * scaleX, x + (b - from) * scaleX, U(a), U(b));
                x += (to - from) * scaleX;
            }

            float column = 0;
            foreach (var s in art.stretches)
            {
                Copy(column, s.column);
                // The whole run samples the middle of its one column, so it stays that column's colour.
                float width = s.width * scaleX;
                if (s.column >= left && s.column + 1 <= right)
                {
                    float u = U(s.column + 0.5f);
                    Quad(x, x + width, u, u);
                }
                x += width;
                column = s.column + 1;
            }
            Copy(column, spriteWidth);
        }
    }
}
