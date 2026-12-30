using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

namespace OurTaiko
{
    /// <summary>
    /// The UI fonts and the scripts each one is for (Resources/UiFonts/UiFontSet.asset, built by the
    /// Editor's UiFontBuilder). A text is drawn in one face only: Pick takes the face of the text's
    /// script if it has every character, otherwise the first face that has them all (the script's own
    /// backup faces first), so a missing glyph changes the whole text's face rather than mixing two
    /// faces in one line. Font fallbacks only catch what no face has.
    /// </summary>
    public sealed class UiFontSet : ScriptableObject
    {
        public const string ResourcePath = "UiFonts/UiFontSet";

        /// <summary>One font of the set, its outlined material and the scripts it is the face for.</summary>
        [Serializable]
        public sealed class Face
        {
            public TMP_FontAsset font;
            /// <summary>The font's material with the shared black outline (light text); dark text uses font.material.</summary>
            public Material outline;
            public TextScript[] scripts = Array.Empty<TextScript>();

            [NonSerialized] Dictionary<uint, bool> covered;

            /// <summary>
            /// Whether the source font file has a glyph for c. Asking never adds glyphs to an atlas, and
            /// unlike Font.HasCharacter it does not count the system fonts Unity falls back on. TMP loads
            /// its own face before every glyph it adds, so moving FontEngine's current face here is safe.
            /// </summary>
            public bool Has(uint c)
            {
                if (c < 0x20 || (c <= 0xFFFF && char.IsWhiteSpace((char)c))) return true;
                covered ??= new Dictionary<uint, bool>();
                if (!covered.TryGetValue(c, out bool has))
                    covered[c] = has = font.sourceFontFile != null
                        && FontEngine.LoadFontFace(font.sourceFontFile) == FontEngineError.Success
                        && FontEngine.TryGetGlyphIndex(c, out uint glyph) && glyph != 0;
                return has;
            }

            public bool IsFor(TextScript script) => Array.IndexOf(scripts, script) >= 0;
        }

        /// <summary>The set's faces, in order of preference when the text's own face lacks a character.</summary>
        [SerializeField] Face[] faces = Array.Empty<Face>();

        /// <summary>
        /// TMP's shader for color glyphs, which it finds by name when SymbolFont makes its font at run time;
        /// this reference is what puts it in builds.
        /// </summary>
        [SerializeField] Shader colorGlyphShader;

        /// <summary>The face of text that is drawn in one face whatever its script (one of faces): see Common.</summary>
        [SerializeField] TMP_FontAsset common;

        public IReadOnlyList<Face> Faces => faces;
        public Shader ColorGlyphShader => colorGlyphShader;
        /// <summary>
        /// The face of lyrics and of the game's own panels (settings, login, pause menu, ...), which are not
        /// drawn after the arcade's: Resource Han Rounded, in every language.
        /// </summary>
        public Face Common => FaceOf(common) ?? throw new InvalidOperationException("The font set names no common face of its own.");

        /// <summary>The face whose font this is; null for a font that is not one of the set's.</summary>
        public Face FaceOf(TMP_FontAsset font)
        {
            if (font == null) return null;
            foreach (var face in faces)
                if (face.font == font) return face;
            return null;
        }

        /// <summary>The face for script, the first that lists it; Neutral and unlisted scripts get the first face.</summary>
        public Face FaceFor(TextScript script)
        {
            foreach (var face in faces)
                if (face.IsFor(script)) return face;
            return faces[0];
        }

        /// <summary>
        /// The face to draw text in.
        /// When the script's first face lacks a character, the script's later faces are tried before
        /// the faces of other scripts, each group in set order.
        /// </summary>
        /// <param name="script">What Neutral text resolves to (the interface language's).</param>
        public Face Pick(string text, TextScript script)
        {
            var detected = TextScripts.Classify(text);
            if (detected != TextScript.Neutral) script = detected;
            var preferred = FaceFor(script);
            int fewest = Missing(preferred, text, int.MaxValue);
            if (fewest == 0) return preferred;
            var best = preferred;
            for (int pass = 0; pass < 2 && fewest > 0; pass++)
                foreach (var face in faces)
                {
                    if (face == preferred || face.IsFor(script) != (pass == 0)) continue;
                    int missing = Missing(face, text, fewest);
                    if (missing >= fewest) continue;
                    best = face;
                    fewest = missing;
                    if (missing == 0) break;
                }
            return best;
        }

        /// <summary>
        /// How many characters of text the face lacks, counting no further than limit. Emoji the system's
        /// symbol font draws are not the face's to draw.
        /// </summary>
        static int Missing(Face face, string text, int limit)
        {
            int missing = 0;
            if (text == null) return 0;
            for (int i = 0; i < text.Length && missing < limit; i++)
            {
                // Rich-text tags are markup, not characters to draw.
                if (text[i] == '<')
                {
                    int end = text.IndexOf('>', i + 1);
                    if (end > i) { i = end; continue; }
                }
                uint unicode = CodePoint(text, i, out int length);
                uint next = i + length < text.Length ? CodePoint(text, i + length, out _) : 0;
                if (!SymbolFont.Draws(unicode, next) && !face.Has(unicode)) missing++;
                i += length - 1;
            }
            return missing;
        }

        /// <summary>The code point at i, and how many chars it takes (2 for a surrogate pair).</summary>
        static uint CodePoint(string text, int i, out int length)
        {
            length = char.IsSurrogatePair(text, i) ? 2 : 1;
            return length == 2 ? (uint)char.ConvertToUtf32(text, i) : text[i];
        }
    }
}
