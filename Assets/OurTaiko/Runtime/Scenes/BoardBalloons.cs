using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// Song select's balloons (Nijiiro song_count_balloon): a white speech balloon resting on an open
    /// board's top edge, its pointer dipping into the board, with one line of text: how many songs
    /// a folder holds, who charted a song. They are drawn in a layer of their own over the wheel,
    /// since the wheel goes round and the board above an open one may be drawn after it.
    /// </summary>
    public sealed class BoardBalloons
    {
        /// <summary>
        /// The picture (864x144): its pointer's tip is Tip px below its top (the shadow under it goes
        /// on to 133) and goes Dip px into the board, and its body's middle, where the text sits, is
        /// BodyCentre px below its top.
        /// </summary>
        const float Height = 144, Tip = 123, Dip = 8, BodyCentre = 72;
        const float TextSize = 40;
        /// <summary>The widest the text gets before it is squeezed to fit the body.</summary>
        public const float TextWidth = 780;

        sealed class Balloon
        {
            public RectTransform Root;
            public CanvasGroup Group;
            public TextMeshProUGUI Label;
        }

        readonly RectTransform layer;
        readonly Sprite picture;
        readonly Dictionary<object, Balloon> shown = new Dictionary<object, Balloon>();
        readonly Stack<Balloon> pool = new Stack<Balloon>();

        /// <summary>The texts of the balloons on screen.</summary>
        public IEnumerable<string> Texts => shown.Values.Select(balloon => balloon.Label.text);

        /// <param name="order">Where among the stage's children the balloons are drawn.</param>
        public BoardBalloons(RectTransform stage, int order, Sprite picture)
        {
            this.picture = picture;
            layer = SkinUi.Rect("BoardBalloons", stage);
            layer.SetSiblingIndex(order);
            var group = layer.gameObject.AddComponent<CanvasGroup>();
            group.blocksRaycasts = group.interactable = false;
        }

        /// <summary>
        /// Draws `owner`'s balloon on `board`, whose top edge (its frame's, not its picture's) is `top`
        /// px above its middle; an alpha of 0 or an empty text takes it away.
        /// </summary>
        public void Show(object owner, string text, RectTransform board, float top, float alpha)
        {
            if (alpha <= 0.001f || string.IsNullOrEmpty(text)) { Hide(owner); return; }
            if (!shown.TryGetValue(owner, out var balloon))
            {
                shown[owner] = balloon = pool.Count > 0 ? pool.Pop() : Create();
                balloon.Root.gameObject.SetActive(true);
            }
            if (balloon.Label.text != text)
            {
                balloon.Label.text = text;
                balloon.Label.Squeeze(TextWidth);
            }
            balloon.Root.position = board.TransformPoint(new Vector3(0, top - Dip + Tip - Height / 2));
            balloon.Group.alpha = alpha;
        }

        /// <summary>Takes `owner`'s balloon away, if it has one.</summary>
        public void Hide(object owner)
        {
            if (!shown.Remove(owner, out var balloon)) return;
            balloon.Root.gameObject.SetActive(false);
            pool.Push(balloon);
        }

        Balloon Create()
        {
            var root = SkinUi.Image("Balloon", layer, picture).rectTransform;
            var label = SkinUi.Text("Text", root, TextSize);
            label.rectTransform.anchorMin = label.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            label.rectTransform.anchoredPosition = new Vector2(0, Height / 2 - BodyCentre);
            // Centred by its capitals: the faces' line boxes sit differently around their glyphs, and a
            // line box's middle would put each language's text at another height in the body.
            label.verticalAlignment = VerticalAlignmentOptions.Capline;
            return new Balloon { Root = root, Group = root.gameObject.AddComponent<CanvasGroup>(), Label = label };
        }
    }
}
