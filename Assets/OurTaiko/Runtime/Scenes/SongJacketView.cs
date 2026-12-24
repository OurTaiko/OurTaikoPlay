using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>
    /// Song select's jacket: the focused song's cover picture in a white frame, on the side of
    /// the screen the lone player's plate and Don are not on: the right, above the 2P invite, or
    /// beside a lone 2P the left, under the control guide.
    /// Drawn in code on the 1920x1080 stage; SongSelectScene says each frame which picture, if
    /// any, it should show, and the frame fades between them.
    /// </summary>
    public sealed class SongJacketView
    {
        /// <summary>
        /// The frame's middle on the stage, the picture's longest side, and (Border, Edge and Radius
        /// below) the frame around it: a white border inside a black edge, like the boards'.
        /// </summary>
        public const float CentreX = 1740, CentreY = 430, Size = 288;
        /// <summary>The frame's middle beside a lone 2P.</summary>
        public const float LeftCentreX = 1920 - CentreX, LeftCentreY = 460;
        const float Border = 8, Edge = 6, Radius = 18;
        public const double FadeMs = 150;

        readonly RectTransform root;
        readonly CanvasGroup group;
        readonly Image edge, border, picture;
        double drawnAt = double.NaN;
        float alpha;

        public RectTransform Root => root;
        /// <summary>The picture in the frame, null while the frame is away.</summary>
        public Sprite Shown => alpha > 0 ? picture.sprite : null;
        public float Alpha => alpha;

        /// <summary>The frame on the stage, away until Show gives it a picture.</summary>
        /// <param name="order">Where among the stage's children the frame is drawn.</param>
        public SongJacketView(RectTransform stage, int order)
        {
            root = SkinUi.Rect("Jacket", stage);
            root.SetSiblingIndex(order);
            root.Center(CentreX, CentreY);
            group = root.gameObject.AddComponent<CanvasGroup>();
            group.blocksRaycasts = group.interactable = false;
            edge = SettingsShapes.Box("Edge", root, Color.black, Radius);
            border = SettingsShapes.Box("Border", root, Color.white, Radius - Edge);
            picture = SkinUi.Image("Picture", root, null, 0, 0);
            foreach (var image in new[] { edge, border, picture }) image.rectTransform.anchorMin = image.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            group.alpha = 0;
            root.gameObject.SetActive(false);
        }

        /// <summary>Puts the frame on the left of the stage or on the right.</summary>
        public void Place(bool left) => root.Center(left ? LeftCentreX : CentreX, left ? LeftCentreY : CentreY);

        /// <summary>
        /// Shows `jacket` (null: nothing) at time `now` in ms: the frame fades out, takes the new
        /// picture's shape and fades in with it.
        /// </summary>
        public void Show(Sprite jacket, double now)
        {
            float step = double.IsNaN(drawnAt) ? 1 : (float)((now - drawnAt) / FadeMs);
            drawnAt = now;
            // A picture that is gone (its sprite was let go of) is as good as none.
            var current = picture.sprite;
            bool same = jacket != null && current == jacket;
            alpha = Mathf.MoveTowards(alpha, same ? 1 : 0, Mathf.Max(0, step));
            if (alpha <= 0 && !same)
            {
                picture.sprite = jacket;
                if (jacket != null) Fit(jacket.rect.size);
            }
            group.alpha = alpha;
            bool active = alpha > 0 || picture.sprite != null;
            if (root.gameObject.activeSelf != active) root.gameObject.SetActive(active);
        }

        /// <summary>The picture keeps its proportions inside Size x Size; the frame hugs it.</summary>
        void Fit(Vector2 pixels)
        {
            float longest = Mathf.Max(1, Mathf.Max(pixels.x, pixels.y));
            var size = pixels * (Size / longest);
            picture.rectTransform.sizeDelta = size;
            border.rectTransform.sizeDelta = size + Vector2.one * (2 * Border);
            edge.rectTransform.sizeDelta = size + Vector2.one * (2 * (Border + Edge));
        }
    }
}
