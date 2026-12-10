using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko.Story
{
    /// <summary>
    /// What plays a story's pictures and words: the pages of layers below, or a scene's own player
    /// (StoryReveal).
    /// </summary>
    internal interface IStoryPresenter
    {
        bool Done { get; }
        /// <summary>The player may go on (the page has been shown long enough, the reveal has settled).</summary>
        bool Ready { get; }
        /// <summary>What the page or scene on screen says (the story log reads it).</summary>
        string Text { get; }
        void Tick(double seconds);
        /// <summary>The rim: the next page or line (1), or the one before (-1).</summary>
        void Advance(int direction = 1);
        /// <summary>The face: on, or the end where the story waits for it.</summary>
        void Decide();
        /// <summary>
        /// Whether the rim has a page or line to go on to, or back to. A touch has one way on, so it
        /// goes by these: the rim while there is more, the face at the end (ChatPlayer.Forward).
        /// </summary>
        bool HasNext { get; }
        bool HasPrevious { get; }
        void Dispose();
    }

    /// <summary>
    /// The one fallback for a script with a presentation ("visual"): it plays the script's pages of
    /// layers when the script has no scene, or is of a kind that neither its series nor the game has a
    /// player for (StoryReveal.For). Every story of the game's own series has a scene of a kind the
    /// game plays, so none of them comes here.
    /// </summary>
    internal sealed class StoryPresentationPlayer : IStoryPresenter
    {
        readonly StoryPack pack;
        readonly StoryPresentation data;
        readonly RectTransform sharedRoot, pageRoot;
        readonly string language;
        readonly List<(StoryLayer Layer, Graphic Graphic)> shared, page = new();
        readonly PackAudio audio;
        float totalFrames, pageFrames;
        bool sounded;
        public int Index { get; private set; }
        public bool Done { get; private set; }
        public bool Ready => !Done && pageFrames >= data.Pages[Index].Hold;
        public string Text { get; private set; }

        public StoryPresentationPlayer(RectTransform parent, StoryPack pack, string language)
        {
            this.pack = pack;
            this.language = language;
            data = pack.Script.Presentation;
            audio = new PackAudio(pack.Sound);
            sharedRoot = MakeStage("Route", parent);
            pageRoot = MakeStage("Story Page", parent);
            shared = MakeLayers(sharedRoot, data.Layers);
            audio.Music(data.Music);
            Open(0);
        }

        /// <summary>A 1280x720 root at the parent's top left, at 1.5 times: the skin's pixels on the 1920x1080 screen.</summary>
        static RectTransform MakeStage(string name, Transform parent)
        {
            var root = SkinUi.Rect(name, parent, 1280, 720);
            root.pivot = new Vector2(0, 1);
            root.TopLeft(0, 0);
            root.localScale = Vector3.one * 1.5f;
            return root;
        }

        /// <summary>
        /// The graphics of some layers, in order: a picture (the cast's clipped to the right half, above
        /// the floor), a caption row by row, or a page dot. A picture the pack does not have is left out.
        /// </summary>
        List<(StoryLayer Layer, Graphic Graphic)> MakeLayers(RectTransform parent, IEnumerable<StoryLayer> layers)
        {
            var result = new List<(StoryLayer, Graphic)>();
            foreach (var layer in layers)
            {
                if (layer.Image != null)
                {
                    var sprite = pack.Picture(layer.Image);
                    if (sprite == null) continue;
                    Transform target = parent;
                    if (layer.Clip)
                    {
                        var clip = SkinUi.Rect("Cast clip", parent, 640, 466);
                        clip.TopLeft(640, 0);
                        clip.gameObject.AddComponent<RectMask2D>();
                        var origin = SkinUi.Rect("Cast", clip);
                        origin.TopLeft(-640, 0);
                        target = origin;
                    }
                    var image = SkinUi.Image(layer.Image, target, sprite);
                    result.Add((layer, image));
                }
                else if (layer.Text != null)
                {
                    string value = StoryScript.Pick(layer.Text, language).Replace("<c=", "<color=").Replace("</c>", "</color>");
                    var rows = value.Split('\n');
                    for (int i = 0; i < rows.Length; i++)
                    {
                        var text = SkinUi.Text("Caption", parent, language == "en" && layer.Ink && layer.Size == 30 ? 26 : layer.Size);
                        if (layer.Ink) { text.color = new Color32(32, 32, 32, 255); text.UseUiFont(); }
                        text.text = rows[i];
                        text.Squeeze(layer.Width);
                        float y = layer.Y + (i - (rows.Length - 1) * 0.5f) * layer.Gap;
                        text.rectTransform.Center(layer.X, y);
                        result.Add((layer, text));
                    }
                }
                else if (layer.Dot)
                {
                    var dot = SkinUi.Image("Page", parent, null, 14, 10);
                    dot.rectTransform.Center(layer.X, layer.Y);
                    dot.color = layer.Active ? new Color32(255, 214, 40, 255) : new Color32(96, 115, 146, 255);
                    result.Add((layer, dot));
                }
            }
            return result;
        }

        /// <summary>Goes to a page: its layers replace the last page's, Text becomes its captions, its music starts.</summary>
        void Open(int index)
        {
            Index = index;
            pageFrames = 0; sounded = false;
            foreach (Transform layer in pageRoot)
            {
                layer.gameObject.SetActive(false);
                UnityEngine.Object.Destroy(layer.gameObject);
            }
            var current = data.Pages[index];
            page.Clear();
            page.AddRange(MakeLayers(pageRoot, current.Layers));
            Text = string.Join("\n", current.Layers.Where(layer => layer.Text != null).Select(layer => StoryScript.Pick(layer.Text, language)));
            if (current.Music.Length > 0) audio.Music(current.Music);
            Tick(0);
        }

        public void Decide() => Advance();
        public bool HasNext => !Done && Index < data.Pages.Count - 1;
        public bool HasPrevious => !Done && Index > 0;

        /// <summary>Turns to the page after or before, once this one is Ready; past the last the story is done.</summary>
        public void Advance(int direction = 1)
        {
            if (!Ready) return;
            int next = Index + direction;
            if (next >= data.Pages.Count) Done = true;
            else if (next >= 0) Open(next);
        }

        /// <summary>
        /// Counts frames (60 a second): plays the page's sounds at SoundAt, shows the shared layers at the
        /// story's time and the page's at its own (looping from LoopFrom to LoopTo), and turns the page
        /// by itself at Auto.
        /// </summary>
        public void Tick(double seconds)
        {
            if (Done) return;
            float frames = Mathf.Max(0, (float)seconds * 60);
            totalFrames += frames;
            pageFrames += frames;
            var current = data.Pages[Index];
            if (!sounded && pageFrames >= current.SoundAt)
            {
                sounded = true;
                foreach (string sound in current.Sounds) audio.Effect(sound);
            }
            Show(shared, totalFrames);
            float shown = current.LoopTo > current.LoopFrom && pageFrames > current.LoopTo
                ? current.LoopFrom + (pageFrames - current.LoopFrom) % (current.LoopTo - current.LoopFrom + 1) : pageFrames;
            Show(page, shown);
            if (pageFrames >= current.Auto) Advance();
        }

        /// <summary>
        /// Sets each layer's graphic for a frame: seen or not, its fade, dim or wave, and for a picture its
        /// place and size with the layer's enter, exit, shake, bob and pulse.
        /// </summary>
        static void Show(List<(StoryLayer Layer, Graphic Graphic)> items, float frame)
        {
            foreach (var (layer, graphic) in items)
            {
                float age = frame - layer.At;
                bool visible = (age >= 0 || layer.ShowBefore) && frame <= layer.To;
                float fade = layer.Fade > 0 ? Mathf.Clamp01(age / layer.Fade) : 1;
                float opacity = layer.Dim.HasValue ? Mathf.Lerp(1, layer.Dim.Value, fade) : fade;
                if (layer.Wave.HasValue) opacity = 0.7f + 0.3f * Mathf.Cos((frame / 60 + layer.Wave.Value) * 2 * Mathf.PI);
                graphic.Alpha(visible ? opacity * layer.Alpha : 0);
                if (!visible || graphic is not Image image || layer.Image == null) continue;
                float t = layer.Move > 0 ? Mathf.Clamp01(age / layer.Move) : 1;
                float exit = float.IsPositiveInfinity(layer.To) ? 0 : Mathf.Clamp01(age / Mathf.Max(1, layer.To - layer.At));
                float x = layer.X + layer.EnterX * (1 - t) + layer.ExitX * exit
                    + layer.Shake * (1 - t) * Mathf.Sin(age * 1.7f);
                float y = layer.Y - layer.EnterY * (layer.Drop ? 1 - t * t : Mathf.Sin(t * Mathf.PI)) + layer.ExitY * exit
                    + layer.Bob * Mathf.Sin(frame * Mathf.PI / 60);
                var rect = image.rectTransform;
                float scale = layer.Scale * (1 + layer.Pulse * Mathf.Sin(frame * Mathf.PI / 30));
                rect.sizeDelta = image.sprite.rect.size * scale;
                rect.localScale = new Vector3(layer.Mirror ? -1 : 1, 1, 1);
                if (layer.Center) rect.Center(x, y - (layer.Bottom ? rect.sizeDelta.y * 0.5f : 0));
                // A picture at its place in the skin's layout grows or shrinks about its own centre.
                else rect.TopLeft(x + image.sprite.rect.width * (1 - scale) / 2, y + image.sprite.rect.height * (1 - scale) / 2);
            }
        }

        public void Dispose() => audio.Dispose();
    }
}
