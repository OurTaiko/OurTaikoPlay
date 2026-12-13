using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace OurTaiko.Chara
{
    /// <summary>
    /// A Don that stands still: one picture of it in a look, made once and then only shown (the
    /// login panel's pedestals, one for each account of the device). A DonView keeps a model and
    /// a multisampled target as large as its area for a Don that moves; a row of those is more
    /// memory than a phone has to spare, and these never move. The picture is the Don's render as
    /// DonView makes it, resolved into a plain texture; it is shown through the same composite
    /// (the dark rim), so a still and a moving Don of one look are the same drawing. The
    /// puchichara and the background of a look are not in it.
    /// </summary>
    public static class DonStill
    {
        /// <summary>
        /// The area a still covers, in layout units at draw scale 1, and where in it the Don stands
        /// (as DonView's default area, cut closer to the Don).
        /// </summary>
        public const float Width = 440, Height = 460, PivotY = 0.18f;
        /// <summary>Texture pixels per layout unit: stills are shown below draw scale 1.</summary>
        const float PixelsPerUnit = 1.5f;

        static Shader shader;

        /// <summary>The picture of a Don in `look`, in its rest pose. The caller releases it (Release).</summary>
        public static RenderTexture Render(DonLook look, bool mirror)
        {
            int w = Mathf.CeilToInt(Width * PixelsPerUnit), h = Mathf.CeilToInt(Height * PixelsPerUnit);
            var still = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32)
            {
                name = "Don still", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave,
            };
            still.Create();
            var descriptor = DonView.TargetDescriptor(w, h);
            // A still has always been drawn in linear bytes; sRGB ones shade it up to 9 levels differently.
            descriptor.sRGB = false;
            var target = RenderTexture.GetTemporary(descriptor);
            var chara = new Chara3D(look, mirror);
            var cmd = new CommandBuffer { name = "Don still" };
            var active = RenderTexture.active;
            try
            {
                chara.SetAnim(DonAnim.Normal);
                chara.SetFrozen(true);
                chara.SetAnimProgress(0);
                float size = Chara3D.Scale720 * DonView.LayoutScale;
                chara.Render(cmd, target, Width, Height, Width * 0.5f, (1 - PivotY) * Height, size, 2.5f * (1080f * PixelsPerUnit) / 720f);
                Graphics.ExecuteCommandBuffer(cmd);
                Graphics.Blit(target, still);
            }
            finally
            {
                RenderTexture.active = active;
                cmd.Release();
                chara.Dispose();
                RenderTexture.ReleaseTemporary(target);
            }
            return still;
        }

        public static void Release(RenderTexture still)
        {
            if (still == null) return;
            still.Release();
            Object.Destroy(still);
        }

        /// <summary>The material every still of a screen is shown through; the caller destroys it.</summary>
        public static Material Material()
        {
            if (shader == null) shader = Resources.Load<Shader>(DonLibrary.Root + "DonComposite");
            var material = new Material(shader) { hideFlags = HideFlags.DontSave };
            material.SetFloat("_Thickness", 1.5f * PixelsPerUnit);
            material.SetFloat("_TintAmount", 0);
            return material;
        }

        /// <summary>
        /// An image of a still's area under `parent`, the Don's feet at its pivot, to be given a
        /// picture (RawImage.texture) and placed and scaled by its transform.
        /// </summary>
        public static RawImage Image(string name, Transform parent, Material material)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
            go.layer = parent.gameObject.layer;
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = new Vector2(0, 1);
            rect.pivot = new Vector2(0.5f, PivotY);
            rect.sizeDelta = new Vector2(Width, Height);
            var image = go.GetComponent<RawImage>();
            image.material = material;
            image.raycastTarget = false;
            return image;
        }
    }
}
