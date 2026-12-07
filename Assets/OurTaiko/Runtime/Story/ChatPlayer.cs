using System;
using OurTaiko.Battle;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko.Story
{
    // Plays a story on the story screen (StoryScene.Player). A script with a scene goes to the player
    // of its kind (StoryReveal.For: the series' own, else the game's), or, of a kind none plays, to
    // its pages (StoryPresentationPlayer). A plain "chat" script (lines without a scene, as a series
    // can write one without any of the game's art) is played here: a backdrop, one character on each
    // side and a bubble in which the lines are typed out one after another. Advance() finishes the
    // line being typed, or goes to the next; after the last the story is done. It only draws and
    // counts time: the screen that owns it reads the input and decides what follows.
    //
    // The plain talk is after the chat player of YataiDON's Enso Battle story (chat.lua): characters
    // by side, the speaker's hop, text per language. The look and the timings are this game's own.
    public sealed class ChatPlayer
    {
        public const double CharactersPerSecond = 40, HopSeconds = 0.32;
        const float LeftX = 400, RightX = 1520, CastY = 660, BubbleY = 250, BubbleWidth = 1180, BubbleHeight = 300, TextSize = 46;
        static readonly Color Quiet = new Color(0.55f, 0.55f, 0.6f, 1);

        public readonly StoryPack Pack;
        public readonly RectTransform Root;
        public int Line { get; private set; } = -1;
        bool done;
        public bool IsDone => presentation?.Done ?? done;
        // The whole text of the line on screen, typed out or not.
        string lineText = "";
        public string LineText => presentation?.Text ?? lineText;
        public bool LineComplete => presentation?.Ready ?? (text == null || text.maxVisibleCharacters >= characters);
        // The pictures standing on each side now ("" for nobody).
        public string Left { get; private set; } = "";
        public string Right { get; private set; } = "";
        public string Speaker { get; private set; } = "";

        readonly string language;
        readonly IStoryPresenter presentation;
        readonly Image leftImage, rightImage, bubble;
        readonly TextMeshProUGUI text;
        double lineSeconds;
        int characters;
        bool revealLine;

        // series: the story's, whose players come first and whose pictures the game's players draw.
        public ChatPlayer(RectTransform parent, StoryPack pack, string language, Sprite fallbackBubble, BattleSeries series)
        {
            Pack = pack ?? throw new ArgumentNullException(nameof(pack));
            this.language = language;
            Root = SkinUi.Rect("Story:" + pack.Script.Id, parent, 1920, 1080);
            Root.TopLeft(0, 0);
            if (pack.Script.Presentation != null)
            {
                presentation = (IStoryPresenter)StoryReveal.For(Root, pack, language, series) ?? new StoryPresentationPlayer(Root, pack, language);
                return;
            }
            var backdrop = pack.Picture(pack.Script.Backdrop);
            var back = SkinUi.Image("Backdrop", Root, backdrop, 1920, 1080);
            back.rectTransform.Center(960, 540);
            if (backdrop == null) back.color = new Color(0.1f, 0.08f, 0.16f);
            leftImage = SkinUi.Image("Left", Root, null, 0, 0);
            rightImage = SkinUi.Image("Right", Root, null, 0, 0);
            bubble = SkinUi.Image("Bubble", Root, pack.Picture(pack.Script.Bubble) ?? fallbackBubble, BubbleWidth, BubbleHeight);
            text = SkinUi.Text("Line", Root, TextSize);
            text.color = PlateUi.Ink; text.UseUiFont();
            text.rectTransform.sizeDelta = new Vector2(BubbleWidth - 120, BubbleHeight - 60);
            text.lineSpacing = 12;
            Next();
        }

        void Next()
        {
            Line++;
            if (Line >= Pack.Script.Lines.Count) { done = true; return; }
            var line = Pack.Script.Lines[Line];
            if (line.Left != null) Left = line.Left;
            if (line.Right != null) Right = line.Right;
            Speaker = line.Speaker;
            Stand(leftImage, Left); Stand(rightImage, Right);
            leftImage.color = Speaker == "right" ? Quiet : Color.white;
            rightImage.color = Speaker == "left" ? Quiet : Color.white;
            lineText = StoryScript.Pick(line.Text, language);
            text.text = LineText;
            text.ForceMeshUpdate();
            characters = text.textInfo.characterCount;
            text.maxVisibleCharacters = 0;
            lineSeconds = 0; revealLine = false;
            Place();
        }

        void Stand(Image image, string picture)
        {
            var sprite = Pack.Picture(picture);
            image.sprite = sprite;
            image.enabled = sprite != null;
            if (sprite != null) image.rectTransform.sizeDelta = sprite.rect.size;
        }

        void Place()
        {
            float hop = lineSeconds < HopSeconds ? 44 * Mathf.Sin(Mathf.PI * (float)(lineSeconds / HopSeconds)) : 0;
            leftImage.rectTransform.Center(LeftX, CastY - (Speaker == "left" ? hop : 0));
            rightImage.rectTransform.Center(RightX, CastY - (Speaker == "right" ? hop : 0));
            // The bubble leans to whoever speaks.
            float x = Speaker == "left" ? 900 : Speaker == "right" ? 1020 : 960;
            bubble.rectTransform.Center(x, BubbleY);
            text.rectTransform.Center(x, BubbleY - 4);
        }

        public void Tick(double seconds)
        {
            if (IsDone) return;
            if (presentation != null) { presentation.Tick(seconds); return; }
            lineSeconds += Math.Max(0, seconds);
            text.maxVisibleCharacters = revealLine ? characters : Math.Min(characters, (int)(lineSeconds * CharactersPerSecond));
            Place();
        }

        // The line being typed is shown whole; a whole line gives way to the next.
        public void Advance()
        {
            if (IsDone) return;
            if (presentation != null) { presentation.Decide(); return; }
            if (!LineComplete) { revealLine = true; text.maxVisibleCharacters = characters; return; }
            Next();
        }

        // The one way on a touch has: the next line or page while there is one, then the end.
        public void Forward()
        {
            if (presentation != null && presentation.HasNext) presentation.Advance(1);
            else Advance();
        }

        // A page before this one can be turned back to.
        public bool HasPrevious => presentation?.HasPrevious ?? false;
        // The story is read in pages that turn both ways.
        public bool Paged => presentation is StoryIntro or StoryPresentationPlayer;

        public void Move(int delta)
        {
            if (presentation is StoryReveal) presentation.Advance(delta);
            else if (presentation != null && delta > 0) presentation.Advance();
        }

        public void Destroy()
        {
            if (Root != null) UnityEngine.Object.Destroy(Root.gameObject);
            presentation?.Dispose();
            Pack.Unload();
        }
    }
}
