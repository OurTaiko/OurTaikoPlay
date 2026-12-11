using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>
    /// A song's lyrics (LyricTrack, from its LYRICS files) over the play screen, on the music's clock.
    /// Each shown line is one TMP text in the subtitle face (UiFonts.Subtitles, whatever the language):
    /// its spans keep their sizes, italics and colours, karaoke syllables turn from the secondary
    /// to the primary colour as they are sung (\kf and word times sweep across the syllable), and
    /// the line takes its place from \pos / \move or its alignment and margins, lines in the same
    /// place stacking as in ASS. Border and shadow are the line's own material (one per look);
    /// BorderStyle 3 draws a box behind it. The track's canvas is scaled onto 1920 × 1080.
    /// </summary>
    public sealed class LyricsView : MonoBehaviour
    {
        RectTransform rect;
        LyricTrack track;
        float sx = 1, sy = 1;
        readonly List<LyricLine> shown = new List<LyricLine>();
        readonly Dictionary<LyricLine, Row> rows = new Dictionary<LyricLine, Row>();
        readonly Stack<Row> spare = new Stack<Row>();
        readonly List<LyricLine> gone = new List<LyricLine>();
        readonly List<Row> stacked = new List<Row>();
        readonly Dictionary<int, float> taken = new Dictionary<int, float>();
        readonly Dictionary<Look, Material> materials = new Dictionary<Look, Material>();
        bool reorder;

        sealed class Row
        {
            public RectTransform root;
            public TextMeshProUGUI text;
            public Image box;
            public LyricLine line;
            /// <summary>The span of each character TMP counts (null when the counts disagree: one colour).</summary>
            public int[] spanOf;
            /// <summary>Each span's syllable's left and right, for a sweep.</summary>
            public Vector2[] sweep;
            public float height;
            public bool karaoke;
        }

        /// <summary>A line's border and shadow, in the face it is drawn in.</summary>
        readonly struct Look : System.IEquatable<Look>
        {
            readonly Material face;
            readonly uint outline, back;
            readonly int border, shadow, size;

            public Look(Material face, Color32 outline, Color32 back, float border, float shadow, float size)
            {
                this.face = face;
                this.outline = Pack(outline); this.back = Pack(back);
                this.border = Mathf.RoundToInt(border * 10); this.shadow = Mathf.RoundToInt(shadow * 10); this.size = Mathf.RoundToInt(size);
            }

            static uint Pack(Color32 c) => (uint)(c.r | c.g << 8 | c.b << 16 | c.a << 24);
            public bool Equals(Look other) => face == other.face && outline == other.outline && back == other.back && border == other.border && shadow == other.shadow && size == other.size;
            public override bool Equals(object obj) => obj is Look other && Equals(other);
            public override int GetHashCode() => (face != null ? face.GetHashCode() : 0) ^ (int)outline * 31 ^ (int)back * 17 ^ border * 7 ^ shadow * 13 ^ size;
        }

        public LyricTrack Track => track;
        /// <summary>The lines on screen now, in drawing order (tests read them).</summary>
        public IReadOnlyList<LyricLine> Shown => shown;
        public TMP_Text TextOf(LyricLine line) => rows.TryGetValue(line, out var row) ? row.text : null;

        /// <summary>The view over the play screen's viewport, drawn just above `after` (the last lane).</summary>
        public static LyricsView Create(Transform after)
        {
            var go = new GameObject("Lyrics", typeof(RectTransform));
            var rect = (RectTransform)go.transform;
            rect.SetParent(after.parent, false);
            rect.SetSiblingIndex(after.GetSiblingIndex() + 1);
            rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            return go.AddComponent<LyricsView>();
        }

        void Awake() => rect = (RectTransform)transform;

        void OnDestroy()
        {
            foreach (var material in materials.Values) Destroy(material);
            materials.Clear();
        }

        /// <summary>
        /// Shows a track from now on (null: none). Its characters go into the faces' atlases at once,
        /// so no line rebuilds an atlas while the song plays.
        /// </summary>
        public void Load(LyricTrack lyrics)
        {
            Clear();
            track = lyrics;
            if (track == null) return;
            var size = rect.rect.size;
            sx = size.x / track.Width; sy = size.y / track.Height;
            var chars = new StringBuilder();
            foreach (var line in track.Lines) chars.Append(line.Text);
            UiFonts.Subtitles.font.TryAddCharacters(chars.ToString());
        }

        public void Clear()
        {
            foreach (var row in rows.Values) Release(row);
            rows.Clear();
            shown.Clear();
            track = null;
        }

        /// <summary>The lines at a song time (HeardTime: the music's position as it is heard, seconds).</summary>
        public void Show(double time)
        {
            if (track == null) return;
            track.Shown(time, shown);
            gone.Clear();
            foreach (var line in rows.Keys) if (!shown.Contains(line)) gone.Add(line);
            foreach (var line in gone) { Release(rows[line]); rows.Remove(line); reorder = true; }
            foreach (var line in shown)
                if (!rows.ContainsKey(line)) { rows[line] = Take(line); reorder = true; }
            if (reorder)
            {
                foreach (var line in shown) rows[line].root.SetAsLastSibling();
                reorder = false;
            }
            Place(time);
            foreach (var line in shown) Colour(rows[line], time);
        }

        /// <summary>
        /// A row set up for a line: its markup, material, alignment and size, its syllables' extents,
        /// and the box behind it for BorderStyle 3.
        /// </summary>
        Row Take(LyricLine line)
        {
            var row = spare.Count > 0 ? spare.Pop() : NewRow();
            row.line = line;
            row.root.gameObject.SetActive(true);
            var style = line.Style;
            var face = UiFonts.Subtitles;
            float fontSize = style.FontSize * sy;
            var text = row.text;
            text.font = face.font;
            text.fontSharedMaterial = MaterialFor(face, style, fontSize);
            text.fontSize = fontSize;
            int h = (line.Alignment - 1) % 3, v = (line.Alignment - 1) / 3;
            text.alignment = v == 0 ? (h == 0 ? TextAlignmentOptions.BottomLeft : h == 1 ? TextAlignmentOptions.Bottom : TextAlignmentOptions.BottomRight)
                : v == 1 ? (h == 0 ? TextAlignmentOptions.Left : h == 1 ? TextAlignmentOptions.Center : TextAlignmentOptions.Right)
                : (h == 0 ? TextAlignmentOptions.TopLeft : h == 1 ? TextAlignmentOptions.Top : TextAlignmentOptions.TopRight);
            bool wraps = !line.NoWrap && !line.Position.HasValue;
            text.textWrappingMode = wraps ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
            text.text = Markup(line, out row.spanOf);
            float width = wraps
                ? Mathf.Max(1, (track.Width - line.MarginL - line.MarginR) * sx)
                : text.GetPreferredValues(float.PositiveInfinity, float.PositiveInfinity).x;
            var pivot = new Vector2(h * .5f, v * .5f);
            row.root.pivot = pivot;
            row.root.sizeDelta = new Vector2(width, 0);
            text.ForceMeshUpdate();
            row.height = text.preferredHeight;
            row.root.sizeDelta = new Vector2(width, row.height);
            row.root.localScale = new Vector3(style.ScaleY > 0 ? style.ScaleX / style.ScaleY : 1, 1, 1);
            text.ForceMeshUpdate();
            if (row.spanOf != null && row.spanOf.Length != text.textInfo.characterCount) row.spanOf = null;
            row.karaoke = false;
            foreach (var span in line.Spans) row.karaoke |= span.Karaoke != KaraokeKind.None;
            Sweeps(row);
            bool boxed = style.BorderStyle == 3;
            row.box.enabled = boxed;
            if (boxed)
            {
                var bounds = text.textBounds;
                float pad = style.OutlineWidth * (track.ScaledBorder ? sy : 1);
                row.box.rectTransform.anchoredPosition = bounds.center;
                row.box.rectTransform.sizeDelta = (Vector2)bounds.size + Vector2.one * pad * 2;
            }
            return row;
        }

        Row NewRow()
        {
            var root = new GameObject("Line", typeof(RectTransform));
            var row = new Row { root = (RectTransform)root.transform };
            row.root.SetParent(rect, false);
            row.root.anchorMin = row.root.anchorMax = new Vector2(0, 1);
            var box = new GameObject("Box", typeof(RectTransform), typeof(Image));
            box.transform.SetParent(row.root, false);
            row.box = box.GetComponent<Image>();
            row.box.raycastTarget = false;
            var boxRect = row.box.rectTransform;
            boxRect.anchorMin = boxRect.anchorMax = boxRect.pivot = new Vector2(.5f, .5f);
            var words = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            words.transform.SetParent(row.root, false);
            var text = row.text = words.GetComponent<TextMeshProUGUI>();
            text.raycastTarget = false;
            text.richText = true;
            text.parseCtrlCharacters = false;
            text.textPreprocessor = OwnFace.Instance;
            text.overflowMode = TextOverflowModes.Overflow;
            text.color = Color.white;
            var textRect = text.rectTransform;
            textRect.anchorMin = Vector2.zero; textRect.anchorMax = Vector2.one;
            textRect.offsetMin = textRect.offsetMax = Vector2.zero;
            return row;
        }

        void Release(Row row)
        {
            row.line = null;
            row.root.gameObject.SetActive(false);
            spare.Push(row);
        }

        /// <summary>The spans as TMP rich text, each one's words kept from TMP's own tags.</summary>
        string Markup(LyricLine line, out int[] spanOf)
        {
            var text = new StringBuilder();
            var owner = new List<int>();
            float baseSize = line.Style.FontSize * sy;
            for (int s = 0; s < line.Spans.Count; s++)
            {
                var span = line.Spans[s];
                float size = span.FontSize * sy;
                bool sized = Mathf.Abs(size - baseSize) > .01f, spaced = span.Spacing != 0;
                if (sized) text.Append("<size=").Append(size.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)).Append('>');
                if (spaced) text.Append("<cspace=").Append((span.Spacing * sx).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)).Append('>');
                if (span.Italic) text.Append("<i>");
                if (span.Underline) text.Append("<u>");
                if (span.StrikeOut) text.Append("<s>");
                text.Append("<noparse>").Append(span.Text.Replace("</noparse>", "</ noparse>")).Append("</noparse>");
                if (span.StrikeOut) text.Append("</s>");
                if (span.Underline) text.Append("</u>");
                if (span.Italic) text.Append("</i>");
                if (spaced) text.Append("</cspace>");
                if (sized) text.Append("</size>");
                for (int i = 0; i < span.Text.Length; i++)
                {
                    if (char.IsHighSurrogate(span.Text[i]) && i + 1 < span.Text.Length && char.IsLowSurrogate(span.Text[i + 1])) i++;
                    owner.Add(s);
                }
            }
            spanOf = owner.ToArray();
            return text.ToString();
        }

        /// <summary>Each span's syllable's extent on screen: the spans of one sweep share it.</summary>
        void Sweeps(Row row)
        {
            var spans = row.line.Spans;
            row.sweep = new Vector2[spans.Count];
            for (int s = 0; s < spans.Count; s++) row.sweep[s] = new Vector2(float.PositiveInfinity, float.NegativeInfinity);
            if (row.spanOf == null) return;
            var info = row.text.textInfo;
            for (int i = 0; i < info.characterCount; i++)
            {
                var c = info.characterInfo[i];
                if (!c.isVisible) continue;
                ref var extent = ref row.sweep[row.spanOf[i]];
                extent.x = Mathf.Min(extent.x, c.bottomLeft.x);
                extent.y = Mathf.Max(extent.y, c.topRight.x);
            }
            for (int s = 0; s < spans.Count; s++)
            {
                if (spans[s].Karaoke != KaraokeKind.Sweep) continue;
                int first = s;
                while (first > 0 && SameSyllable(spans[first - 1], spans[s])) first--;
                int last = s;
                while (last + 1 < spans.Count && SameSyllable(spans[last + 1], spans[s])) last++;
                var extent = new Vector2(float.PositiveInfinity, float.NegativeInfinity);
                for (int k = first; k <= last; k++) { extent.x = Mathf.Min(extent.x, row.sweep[k].x); extent.y = Mathf.Max(extent.y, row.sweep[k].y); }
                for (int k = first; k <= last; k++) row.sweep[k] = extent;
                s = last;
            }
        }

        static bool SameSyllable(LyricSpan a, LyricSpan b)
            => a.Karaoke == b.Karaoke && a.KaraokeStart == b.KaraokeStart && a.KaraokeEnd == b.KaraokeEnd;

        /// <summary>
        /// Lines placed by \pos or \move go there; the others take their alignment's place, a later
        /// line in the same place going above (bottom) or below (top) the ones already there.
        /// </summary>
        void Place(double time)
        {
            stacked.Clear();
            foreach (var line in shown) stacked.Add(rows[line]);
            stacked.Sort((a, b) => a.line.Start != b.line.Start ? a.line.Start.CompareTo(b.line.Start) : a.line.Order.CompareTo(b.line.Order));
            taken.Clear();
            foreach (var row in stacked)
            {
                var line = row.line;
                var position = line.PositionAt(time);
                float x, y;
                if (position.HasValue) { x = position.Value.x * sx; y = position.Value.y * sy; }
                else
                {
                    int h = (line.Alignment - 1) % 3, v = (line.Alignment - 1) / 3;
                    x = (h == 0 ? line.MarginL : h == 1 ? (line.MarginL + track.Width - line.MarginR) / 2 : track.Width - line.MarginR) * sx;
                    taken.TryGetValue(line.Alignment, out float below);
                    y = v == 0 ? (track.Height - line.MarginV) * sy - below
                        : v == 1 ? track.Height / 2 * sy
                        : line.MarginV * sy + below;
                    if (v != 1) taken[line.Alignment] = below + row.height;
                }
                var at = new Vector2(x, -y);
                if (row.root.anchoredPosition != at) row.root.anchoredPosition = at;
            }
        }

        /// <summary>The characters' colours now: karaoke, and the line's fade.</summary>
        void Colour(Row row, double time)
        {
            var line = row.line;
            float opacity = line.Opacity(time);
            if (row.box.enabled)
            {
                Color32 boxColour = line.Style.Outline;
                boxColour.a = (byte)(boxColour.a * opacity);
                row.box.color = boxColour;
            }
            var info = row.text.textInfo;
            if (info.characterCount == 0) return;
            double t = time - line.Start;
            var spans = line.Spans;
            for (int i = 0; i < info.characterCount; i++)
            {
                var c = info.characterInfo[i];
                if (!c.isVisible) continue;
                int s = row.spanOf != null ? row.spanOf[i] : 0;
                var span = spans[s];
                var mesh = info.meshInfo[c.materialReferenceIndex];
                var colours = mesh.colors32;
                var vertices = mesh.vertices;
                if (colours == null || vertices == null) continue;
                for (int k = 0; k < 4; k++)
                {
                    int vi = c.vertexIndex + k;
                    if (vi >= colours.Length) break;
                    var colour = Sung(span, t, row.sweep[s], vertices[vi].x) ? span.Primary : span.Secondary;
                    colour.a = (byte)(colour.a * opacity);
                    colours[vi] = colour;
                }
            }
            row.text.UpdateVertexData(TMP_VertexDataUpdateFlags.Colors32);
        }

        /// <summary>Whether a vertex at x of a span is in its sung colour at t (seconds into the line).</summary>
        static bool Sung(LyricSpan span, double t, Vector2 sweep, float x)
        {
            switch (span.Karaoke)
            {
                case KaraokeKind.None: return true;
                case KaraokeKind.Sweep:
                    if (t >= span.KaraokeEnd) return true;
                    if (t < span.KaraokeStart) return false;
                    if (!(sweep.y > sweep.x)) return true;
                    float edge = Mathf.Lerp(sweep.x, sweep.y, (float)((t - span.KaraokeStart) / (span.KaraokeEnd - span.KaraokeStart)));
                    return x <= edge;
                default: return t >= span.KaraokeStart;
            }
        }

        /// <summary>
        /// A preprocessor that changes nothing, set on every line's text.
        /// A line keeps the subtitle face Take gave it: UiFonts' selector (which would put back the
        /// face's own material) leaves a text with a preprocessor alone.
        /// </summary>
        sealed class OwnFace : ITextPreprocessor
        {
            public static readonly OwnFace Instance = new OwnFace();
            public string PreprocessText(string text) => text;
        }

        /// <summary>The face's material with the line's border and shadow; the plain one without either.</summary>
        Material MaterialFor(UiFontSet.Face face, LyricStyle style, float fontSize)
        {
            float k = track.ScaledBorder ? sy : 1;
            float border = style.BorderStyle == 3 ? 0 : style.OutlineWidth * k;
            float shadow = style.BorderStyle == 3 ? 0 : style.Shadow * k;
            if (border <= 0 && shadow <= 0) return face.font.material;
            var look = new Look(face.outline, style.Outline, style.Back, border, shadow, fontSize);
            if (materials.TryGetValue(look, out var material)) return material;
            material = new Material(face.outline) { name = face.outline.name + " (lyric)" };
            // Atlas texels per screen pixel at this size, by the SDF's gradient scale.
            float texels = material.GetFloat(ShaderUtilities.ID_GradientScale) * fontSize / face.font.faceInfo.pointSize;
            material.SetColor(ShaderUtilities.ID_OutlineColor, style.Outline);
            if (shadow > 0)
            {
                // Nothing else draws with the shadow variant; Resources/Lyrics/LyricShadow.mat keeps it in builds.
                material.EnableKeyword(ShaderUtilities.Keyword_Underlay);
                material.SetColor(ShaderUtilities.ID_UnderlayColor, style.Back);
                material.SetFloat(ShaderUtilities.ID_UnderlaySoftness, 0);
            }
            // The ratios depend on the widths and the widths on the ratios: twice settles them.
            for (int pass = 0; pass < 2; pass++)
            {
                float ratioA = material.GetFloat(ShaderUtilities.ID_ScaleRatio_A), ratioC = material.GetFloat(ShaderUtilities.ID_ScaleRatio_C);
                if (ratioA <= 0) ratioA = 1;
                if (ratioC <= 0) ratioC = 1;
                // The border lies outside the letter: the face grows by it and the outline covers that.
                float width = Mathf.Min(.5f, border / (ratioA * texels));
                material.SetFloat(ShaderUtilities.ID_OutlineWidth, width);
                material.SetFloat(ShaderUtilities.ID_FaceDilate, width);
                if (shadow > 0)
                {
                    float offset = Mathf.Clamp(shadow / (ratioC * texels), -1, 1);
                    material.SetFloat(ShaderUtilities.ID_UnderlayOffsetX, offset);
                    material.SetFloat(ShaderUtilities.ID_UnderlayOffsetY, -offset);
                    material.SetFloat(ShaderUtilities.ID_UnderlayDilate, Mathf.Clamp(width * ratioA / ratioC, -1, 1));
                }
                ShaderUtilities.UpdateShaderRatios(material);
            }
            materials[look] = material;
            return material;
        }
    }
}
