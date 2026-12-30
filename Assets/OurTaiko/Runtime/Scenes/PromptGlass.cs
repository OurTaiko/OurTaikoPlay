using TMPro;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// The plate of frosted glass under the result screen's question (ChartRatingPrompt): the login
    /// panel's look (GlassBackdrop, GlassPalette) in the middle of a 1920x1080 layer, with a shade over
    /// the screen around it. The picture behind it is taken when it shows and kept until Hide.
    /// </summary>
    [RequireComponent(typeof(CanvasGroup))]
    public sealed class PromptGlass : MonoBehaviour
    {
        CanvasGroup group;
        RectTransform plate;
        GlassBackdrop glass;
        int shownFrame;

        /// <summary>The glass over a layer, hidden until Show.</summary>
        public static PromptGlass Create(RectTransform layer)
        {
            var root = SkinUi.Rect("PromptGlass", layer, 1920, 1080);
            root.TopLeft(0, 0);
            var made = root.gameObject.AddComponent<PromptGlass>();
            made.group = root.GetComponent<CanvasGroup>();
            // The shade also keeps taps from what is under the question, on any screen shape.
            var shade = SkinUi.Image("Shade", root, null, 6000, 4000);
            shade.rectTransform.Center(960, 540);
            shade.color = GlassPalette.Shade;
            shade.raycastTarget = true;
            var plate = SkinUi.Image("Plate", root, null);
            made.plate = plate.rectTransform;
            made.plate.Center(960, 540);
            made.glass = GlassBackdrop.Dress(plate);
            root.gameObject.SetActive(false);
            return made;
        }

        /// <summary>Shows the plate at a size, over everything else on its layer.</summary>
        public void Show(float width, float height)
        {
            plate.sizeDelta = new Vector2(width, height);
            if (gameObject.activeSelf) return;
            gameObject.SetActive(true);
            transform.SetAsLastSibling();
            // Drawn from the next frame: this one's end is the picture behind the glass.
            group.alpha = 0;
            shownFrame = Time.frameCount;
            glass.Capture();
        }

        public void Hide()
        {
            glass.Release();
            gameObject.SetActive(false);
        }

        void Update()
        {
            if (Time.frameCount > shownFrame) group.alpha = 1;
        }

        /// <summary>Makes a text one that lies on the glass itself: plain, without the outline light text has elsewhere.</summary>
        public static void Write(TextMeshProUGUI label, Color color)
        {
            label.color = color;
            UiFonts.UseCommon(label, outlined: false);
            label.UpdateMeshPadding();
        }
    }
}
