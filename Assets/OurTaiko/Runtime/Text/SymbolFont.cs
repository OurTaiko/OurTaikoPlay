using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

namespace OurTaiko
{
    /// <summary>
    /// The platform's color emoji font, for emoji and symbols that no UI face has. It is read from the
    /// system at run time, never shipped (Segoe UI Emoji and Apple Color Emoji may not be redistributed),
    /// and belongs to no script: TMP draws emoji from it character by character (its emoji fallback) and
    /// anything no UI face can draw (its global fallback), while UiFontSet.Pick leaves the characters it
    /// draws out of choosing a text's face. Where the system has no such font, nothing changes.
    /// </summary>
    public static class SymbolFont
    {
        // The font's file names on each system, and where it is when the system does not list its fonts.
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        const string Family = "Segoe UI Emoji";
        static readonly string[] FileNames = { "seguiemj.ttf" };
        static string[] KnownPaths => new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "seguiemj.ttf") };
#elif UNITY_IOS || UNITY_STANDALONE_OSX || UNITY_EDITOR_OSX
        const string Family = "Apple Color Emoji";
        static readonly string[] FileNames = { "Apple Color Emoji.ttc", "AppleColorEmoji.ttc", "AppleColorEmoji@2x.ttc" };
        static string[] KnownPaths => new[] { "/System/Library/Fonts/Apple Color Emoji.ttc", "/System/Library/Fonts/Core/AppleColorEmoji.ttc" };
#else
        const string Family = "Noto Color Emoji";
        static readonly string[] FileNames = { "NotoColorEmoji.ttf", "NotoColorEmoji-Regular.ttf" };
        static string[] KnownPaths => new[] { "/system/fonts/NotoColorEmoji.ttf", "/usr/share/fonts/truetype/noto/NotoColorEmoji.ttf" };
#endif

        /// <summary>
        /// The font asset's sampling size, glyph padding and atlas side.
        /// Color emoji are bitmaps, sampled at the size of the UI faces; Apple Color Emoji has a 64 px strike.
        /// </summary>
        const int SamplingPointSize = 64, AtlasPadding = 2, AtlasSize = 1024;

        static bool loaded;
        static TMP_FontAsset font;
        static string sourcePath;
        static readonly Dictionary<uint, bool> covered = new Dictionary<uint, bool>();

        /// <summary>TMP's own test for which characters it takes from the emoji fallback first, so Pick agrees with it.</summary>
        static readonly Func<uint, bool> isEmoji = TmpTest("IsEmoji"), isEmojiPresentation = TmpTest("IsEmojiPresentationForm");

        /// <summary>The system font, or null where the system does not have it.</summary>
        public static TMP_FontAsset Font
        {
            get
            {
                if (!loaded)
                {
                    loaded = true;
                    font = Load();
                }
                return font;
            }
        }

        /// <summary>
        /// Whether TMP draws unicode from this font rather than from the text's face: an emoji it takes from
        /// the emoji fallback, or a part of an emoji sequence (selectors, joiner, keycap, tags).
        /// </summary>
        /// <param name="next">The code point after it, 0 at the end.</param>
        public static bool Draws(uint unicode, uint next)
        {
            if (Font == null) return false;
            if (IsSequencePart(unicode)) return true;
            bool emoji = (isEmojiPresentation(unicode) && next != 0xFE0E) || (isEmoji(unicode) && next == 0xFE0F);
            return emoji && Has(unicode);
        }

        /// <summary>Whether the system font has a glyph for a code point; false without the font.</summary>
        public static bool Has(uint unicode)
        {
            if (Font == null) return false;
            // As UiFontSet.Face.Has: asks the font file, adds nothing to the atlas; TMP loads its own face
            // before every glyph it adds.
            if (!covered.TryGetValue(unicode, out bool has))
                covered[unicode] = has = FontEngine.LoadFontFace(sourcePath, SamplingPointSize, 0) == FontEngineError.Success
                    && FontEngine.TryGetGlyphIndex(unicode, out uint glyph) && glyph != 0;
            return has;
        }

        /// <summary>The variation selectors, the zero-width joiner, the keycap mark and the tag characters.</summary>
        static bool IsSequencePart(uint c) =>
            c == 0xFE0E || c == 0xFE0F || c == 0x200D || c == 0x20E3 || (c >= 0xE0020 && c <= 0xE007F);

        /// <summary>Play mode starts without a domain reload in the Editor: forget the last session's font first.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset() => Uninstall();

        /// <summary>Puts the font in TMP's emoji fallbacks and its global fallbacks, until the application quits.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Install()
        {
            if (Font == null) return;
            Add(TMP_Settings.emojiFallbackTextAssets ??= new List<TMP_Asset>(), font);
            Add(TMP_Settings.fallbackFontAssets ??= new List<TMP_FontAsset>(), font);
            // TMP Settings is an asset: in the Editor the lists must not keep a font made at run time.
            Application.quitting -= Uninstall;
            Application.quitting += Uninstall;
        }

        /// <summary>Takes the font back out of TMP's fallbacks, destroys it and forgets what it covered.</summary>
        static void Uninstall()
        {
            if (font != null)
            {
                TMP_Settings.emojiFallbackTextAssets?.Remove(font);
                TMP_Settings.fallbackFontAssets?.Remove(font);
                foreach (var texture in font.atlasTextures) Release(texture);
                Release(font.material);
                Release(font);
            }
            font = null;
            loaded = false;
            covered.Clear();
        }

        static void Release(UnityEngine.Object made)
        {
            if (made == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(made);
            else UnityEngine.Object.DestroyImmediate(made);
        }

        static void Add<T>(List<T> list, T item)
        {
            if (!list.Contains(item)) list.Add(item);
        }

        /// <summary>
        /// A color font asset made from the first of Candidates TMP can read; null (and a log line)
        /// without TMP's sprite shader in the build or without the font on the system.
        /// </summary>
        static TMP_FontAsset Load()
        {
            // TMP makes a color font's material from this shader, found by name (UiFontSet keeps it in builds).
            if (Shader.Find("TextMeshPro/Sprite") == null)
            {
                Log.Warn("Text", "TextMeshPro/Sprite is not in the build; emoji show as missing.");
                return null;
            }
            foreach (var path in Candidates())
            {
                var asset = TMP_FontAsset.CreateFontAsset(path, 0, SamplingPointSize, AtlasPadding, GlyphRenderMode.COLOR, AtlasSize, AtlasSize);
                if (asset == null) continue;
                asset.name = Family;
                sourcePath = path;
                Log.Info("Text", "Emoji and symbols no UI face has come from the system's " + Family + " (" + path + ").");
                return asset;
            }
            Log.Info("Text", "The system has no " + Family + "; emoji show as missing.");
            return null;
        }

        /// <summary>The font's files that exist: the ones the system lists under FileNames, then KnownPaths.</summary>
        static IEnumerable<string> Candidates()
        {
            string[] listed;
            try { listed = UnityEngine.Font.GetPathsToOSFonts() ?? Array.Empty<string>(); }
            catch (Exception) { listed = Array.Empty<string>(); }
            foreach (var path in listed.Where(path => FileNames.Contains(Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)).Concat(KnownPaths).Distinct())
                if (File.Exists(path)) yield return path;
        }

        /// <summary>
        /// One of TMP_TextParsingUtilities' non-public tests of a code point, as a delegate;
        /// MissingMethodException when this TMP has none of that name.
        /// </summary>
        static Func<uint, bool> TmpTest(string name)
        {
            var method = typeof(TMP_TextParsingUtilities).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic, null, new[] { typeof(uint) }, null)
                ?? throw new MissingMethodException(nameof(TMP_TextParsingUtilities), name);
            return (Func<uint, bool>)Delegate.CreateDelegate(typeof(Func<uint, bool>), method);
        }
    }
}
