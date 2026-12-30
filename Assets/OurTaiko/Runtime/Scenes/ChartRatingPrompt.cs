using System;
using OurTaiko.Multi;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// The result screen's question before it is left: "how was this chart?", on a plate of
    /// frosted glass (PromptGlass). Three plates from left to right, each under its face: upvote,
    /// no rating (where the focus starts), 何意味 ("what?", OurTaikoNet's name for the -1 vote). Ka moves the focus, don presses the focused plate,
    /// a tap or click presses a plate directly (PlateUi). The answer goes to `chosen` once.
    /// </summary>
    public sealed class ChartRatingPrompt
    {
        public const string Good = "good", Skip = "skip", Bad = "bad";

        public bool IsOpen { get; private set; }
        public string Focused => IsOpen ? ui.Focused?.Key : null;
        /// <summary>The texts shown, for tests.</summary>
        public string AllText => IsOpen ? ui.AllText : "";

        readonly PlateUi ui;
        readonly PromptGlass glass;
        readonly Action<string> chosen;

        public ChartRatingPrompt(RectTransform stage, Action<string> chosen)
        {
            this.chosen = chosen;
            glass = PromptGlass.Create(stage);
            var root = SkinUi.Rect("ChartRating", glass.transform, 1920, 1080);
            root.TopLeft(0, 0);
            ui = new PlateUi(root, MultiArt.Load(), Choose) { CommonFace = true };
        }

        public void Open(string songTitle)
        {
            if (IsOpen) return;
            IsOpen = true;
            glass.Show(1120, 610);
            var faces = RatingArt.Load();
            ui.Begin();
            var content = ui.Content;
            PromptGlass.Write(ui.Label(content, L10n.Get("Result", "rating.title"), 60, 960, 316, 1000), GlassPalette.Ink);
            PromptGlass.Write(ui.Label(content, songTitle, 34, 960, 388, 1000), GlassPalette.Muted);
            Answer(Good, 620, PlateUi.Orange, faces.good, "rating.good");
            Answer(Skip, 960, PlateUi.Slate, faces.skip, "rating.skip");
            Answer(Bad, 1300, PlateUi.Violet, faces.bad, "rating.bad");
            ui.Settle("rating", Skip);
        }

        void Answer(string key, float x, Color color, Sprite face, string text)
        {
            const float width = 300, height = 330;
            var plate = ui.Button(key, ui.Content, width, height, x, 622, color, () => Choose(key));
            ui.Picture(plate, face, 204, 204, width / 2, 126);
            ui.Label(plate, L10n.Get("Result", text), 44, width / 2, 270, width - 40, true);
        }

        /// <summary>Ka: the focus to the plate on that side, round the ends.</summary>
        public void Move(int delta) { if (IsOpen) ui.Move(delta); }
        /// <summary>Don: the focused plate.</summary>
        public void Press() { if (IsOpen) ui.Focused?.Press?.Invoke(); }

        /// <summary>Closes the prompt and hands the answer (Good, Skip or Bad) to `chosen`.</summary>
        public void Choose(string key)
        {
            if (!IsOpen) return;
            IsOpen = false;
            UnityEngine.Object.Destroy(ui.Content.gameObject);
            glass.Hide();
            chosen?.Invoke(key);
        }
    }
}
