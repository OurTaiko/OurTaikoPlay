using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>
    /// Keeps every UI text in the face of its own script (UiFontSet.Pick): Japanese in the Japanese
    /// face, Simplified and Traditional Chinese in theirs, and text of no particular script in the
    /// interface language's (the Latin face in English). A text whose font is one of the set's gets a FaceSelector as its TMP text
    /// preprocessor, which TMP runs whenever it parses the text, before it measures or draws it, so the
    /// face changes with the text and layout always measures the face that is drawn.
    ///
    /// Texts get the selector from SkinUi.UseUiFont, from a scan of every loaded scene, and otherwise
    /// the first time TMP draws them (prefabs instantiated at run time), which then redraws them in the
    /// right face before they are shown.
    /// </summary>
    public static class UiFonts
    {
        static UiFontSet set;
        static TextScript? languageScript;
        static readonly List<FaceSelector> selectors = new List<FaceSelector>();

        public static UiFontSet Set => set != null ? set : set = Resources.Load<UiFontSet>(UiFontSet.ResourcePath)
            ?? throw new System.InvalidOperationException("Missing " + UiFontSet.ResourcePath + " font set.");

        /// <summary>
        /// The script that text of no particular script is drawn in: the interface language's. Read from
        /// GameLanguages rather than L10n, so choosing a face never forces Localization to initialize;
        /// before the settings load it is the system's, and not kept.
        /// </summary>
        public static TextScript LanguageScript
        {
            get
            {
                if (languageScript.HasValue) return languageScript.Value;
                var script = ScriptOf(GameLanguages.Interface);
                if (SettingManager.Instance != null) languageScript = script;
                return script;
            }
        }

        /// <summary>
        /// The script of an interface language (a GeneralSettings code).
        /// English text is drawn in the Latin face; Japanese and any other language in the Japanese face,
        /// which the skin was drawn with.
        /// </summary>
        public static TextScript ScriptOf(string language) => language switch
        {
            "zh" => TextScript.SimplifiedChinese,
            "en" => TextScript.Latin,
            _ => TextScript.Japanese,
        };

        /// <summary>The face for new text in the interface language.</summary>
        public static TMP_FontAsset Default => Set.FaceFor(LanguageScript).font;

        /// <summary>
        /// The face text is drawn in (Use picks it): for a caller that draws with a material of its own,
        /// made from that face's.
        /// </summary>
        public static UiFontSet.Face FaceFor(string text) => Set.Pick(text, LanguageScript);

        /// <summary>The face of lyrics and the game's own panels (UiFontSet.Common): one for every language, not chosen by script.</summary>
        public static UiFontSet.Face Common => Set.Common;

        public static bool IsUiFont(TMP_FontAsset font) => Set.FaceOf(font) != null;

        /// <summary>Whether text has its face's black outline (light text) rather than none.</summary>
        public static bool IsOutlined(TMP_Text text)
        {
            var face = Set.FaceOf(text.font);
            return face != null && text.fontSharedMaterial == face.outline;
        }

        /// <summary>
        /// Draws text in the face of its current content, outlined or plain, and keeps it in the right
        /// face as the text changes. A pinned text keeps its face and only changes its material.
        /// </summary>
        public static void Use(TMP_Text text, bool outlined)
        {
            var face = IsPinned(text) ? Set.FaceOf(text.font) : Set.Pick(text.text, LanguageScript);
            Draw(text, face, outlined);
            Attach(text);
        }

        /// <summary>
        /// Draws text in the common face, outlined or plain, and keeps it there whatever its content or the
        /// interface language: for the game's own panels.
        /// </summary>
        public static void UseCommon(TMP_Text text, bool outlined)
        {
            Draw(text, Common, outlined);
            Pin(text);
        }

        static void Draw(TMP_Text text, UiFontSet.Face face, bool outlined)
        {
            text.font = face.font;
            text.fontSharedMaterial = outlined ? face.outline : face.font.material;
        }

        static bool IsPinned(TMP_Text text) => text.textPreprocessor is FaceSelector { Pinned: true };

        /// <summary>Lets a text that already uses one of the faces follow its content from now on.</summary>
        public static void Attach(TMP_Text text)
        {
            if (text == null || text.textPreprocessor is FaceSelector || !IsUiFont(text.font)) return;
            var selector = new FaceSelector(text);
            text.textPreprocessor = selector;
            selectors.Add(selector);
            selector.Select(text.text);
        }

        /// <summary>
        /// Keeps a text in the face it uses now, whatever its content or the interface language: for a
        /// label drawn in one face everywhere (FpsCounter). Call before the scene finishes loading or the
        /// text is first drawn, so it is never moved to another face first.
        /// </summary>
        public static void Pin(TMP_Text text)
        {
            if (text == null || !IsUiFont(text.font)) return;
            if (text.textPreprocessor is FaceSelector attached) { attached.Pinned = true; return; }
            var selector = new FaceSelector(text) { Pinned = true };
            text.textPreprocessor = selector;
            selectors.Add(selector);
        }

        /// <summary>
        /// The same for a text whose writing system is known, such as a song's original title: where its
        /// characters are of no particular script it is drawn in neutral's face, not the interface language's.
        /// </summary>
        public static void Attach(TMP_Text text, TextScript neutral)
        {
            Attach(text);
            if (!(text.textPreprocessor is FaceSelector selector)) return;
            selector.Neutral = neutral;
            selector.Select(text.text);
        }

        /// <summary>Forgets the last session's set, script and selectors, and subscribes the three hooks below.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Install()
        {
            set = null;
            languageScript = null;
            selectors.Clear();
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            TMPro_EventManager.TEXT_CHANGED_EVENT.Remove(OnTextChanged);
            TMPro_EventManager.TEXT_CHANGED_EVENT.Add(OnTextChanged);
            L10n.LanguageChanged -= OnLanguageChanged;
            L10n.LanguageChanged += OnLanguageChanged;
        }

        /// <summary>
        /// Gives every text of a scene its selector as the scene loads. The hooks (this and the two below)
        /// stay subscribed after the Editor leaves Play mode; they must not touch scenes being edited.
        /// </summary>
        static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (!Application.isPlaying) return;
            selectors.RemoveAll(selector => selector.Text == null);
            foreach (var root in scene.GetRootGameObjects())
                foreach (var text in root.GetComponentsInChildren<TMP_Text>(true))
                    Attach(text);
        }

        /// <summary>
        /// A text TMP drew before it had a selector: select now and, if that changed the face, draw it
        /// again at once so the wrong face never reaches the screen.
        /// </summary>
        static void OnTextChanged(Object changed)
        {
            if (!Application.isPlaying || !(changed is TMP_Text text) || text.textPreprocessor != null || !IsUiFont(text.font)) return;
            var font = text.font;
            Attach(text);
            if (text.font != font) text.ForceMeshUpdate();
        }

        /// <summary>Selects every text's face again: text of no particular script follows the interface language.</summary>
        static void OnLanguageChanged()
        {
            languageScript = null;
            if (!Application.isPlaying) return;
            selectors.RemoveAll(selector => selector.Text == null);
            foreach (var selector in selectors) selector.Select(selector.Text.text);
        }

        /// <summary>One text's preprocessor: changes nothing in the text, moves it to the face of what it is about to parse.</summary>
        sealed class FaceSelector : ITextPreprocessor
        {
            public readonly TMP_Text Text;
            /// <summary>The script Text's neutral content is in; none: the interface language's.</summary>
            public TextScript? Neutral;
            /// <summary>Text stays in its face (UiFonts.Pin).</summary>
            public bool Pinned;

            public FaceSelector(TMP_Text text) => Text = text;

            public string PreprocessText(string text)
            {
                Select(text);
                return text;
            }

            /// <summary>
            /// Moves the text to the face for content, keeping its outlined or plain material. TMP parses
            /// inside the canvas's graphic rebuild, where it ignores new dirty flags: the face then takes
            /// effect in the parse under way, and the material goes to the renderer here.
            /// </summary>
            public void Select(string content)
            {
                if (Pinned) return;
                var current = Set.FaceOf(Text.font);
                if (current == null) return;
                var face = Set.Pick(content, Neutral ?? LanguageScript);
                if (face == current) return;
                Draw(Text, face, outlined: Text.fontSharedMaterial == current.outline);
                if (Text is TextMeshProUGUI ui && CanvasUpdateRegistry.IsRebuildingGraphics())
                {
                    ui.canvasRenderer.materialCount = 1;
                    ui.canvasRenderer.SetMaterial(ui.materialForRendering, 0);
                }
            }
        }
    }
}
