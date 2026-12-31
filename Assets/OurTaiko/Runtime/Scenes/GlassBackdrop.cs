using System.Collections;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>
    /// Makes the Image it is on a plate of frosted glass: the screen as it was when Capture was
    /// asked, blurred (Resources/GlassBlur.shader), shows through the plate's shape under a wash of
    /// Tint (Resources/Glass.shader). The picture is taken once, at the end of the frame Capture is
    /// called in, so whatever should not be behind the glass (the plate itself) must not be drawn in
    /// that frame; what moves behind the plate afterwards is not followed. Until the picture is
    /// there, and where a frame's end never comes (batch mode), the plate is the tint alone.
    ///
    /// A plate that is up as its scene opens cannot have that picture: the cover of the switch is
    /// over the screen then. It is given what lies behind it instead (Show).
    ///
    /// Every scene draws on screen-space overlay canvases, which no camera texture holds: hence a
    /// picture of the finished screen. Each vertex carries its place on the picture in the second
    /// UV set, so the plate reads the right part of the picture wherever it is.
    /// </summary>
    [RequireComponent(typeof(Image))]
    public sealed class GlassBackdrop : BaseMeshEffect
    {
        /// <summary>How many times the picture is halved, and doubled back all but once: it ends at half size.</summary>
        const int Passes = 4;
        static readonly int GlassTex = Shader.PropertyToID("_GlassTex"), TintId = Shader.PropertyToID("_Tint"), GlassId = Shader.PropertyToID("_Glass");

        Material material, blur;
        RenderTexture blurred;
        /// <summary>Where the picture lies; null for the screen's.</summary>
        RectTransform area;
        Coroutine capture;
        Color tint = new Color(1, 1, 1, 0.6f);
        int screenWidth, screenHeight;

        /// <summary>Whether the blurred screen is behind the plate now.</summary>
        public bool HasPicture => blurred != null;

        /// <summary>The wash over the blurred screen: its alpha is how much of it.</summary>
        public Color Tint
        {
            get => tint;
            set { tint = value; if (material != null) material.SetColor(TintId, value); }
        }

        /// <summary>Makes an image the plate of the login panel's kind: its shape, its wash and the rim round it.</summary>
        public static GlassBackdrop Dress(Image plate)
        {
            SettingsShapes.Shape(plate, Color.white, GlassPalette.Corner);
            var glass = plate.gameObject.AddComponent<GlassBackdrop>();
            glass.Tint = GlassPalette.Glass;
            var rim = SettingsShapes.Box("Rim", plate.transform, GlassPalette.Rim, GlassPalette.Corner, outlined: true).rectTransform;
            rim.anchorMin = Vector2.zero;
            rim.anchorMax = Vector2.one;
            rim.sizeDelta = rim.anchoredPosition = Vector2.zero;
            return glass;
        }

        protected override void Awake()
        {
            base.Awake();
            if (!Application.isPlaying) return;
            material = new Material(Shader.Find("OurTaiko/Glass")) { hideFlags = HideFlags.DontSave };
            material.SetColor(TintId, tint);
            graphic.material = material;
        }

        protected override void OnEnable()
        {
            base.OnEnable();
            var canvas = graphic.canvas;
            if (canvas != null) canvas.rootCanvas.additionalShaderChannels |= AdditionalCanvasShaderChannels.TexCoord1;
        }

        protected override void OnDestroy()
        {
            Release();
            if (material != null) Destroy(material);
            if (blur != null) Destroy(blur);
            base.OnDestroy();
        }

        /// <summary>Takes the picture at the end of this frame.</summary>
        public void Capture()
        {
            Release();
            if (isActiveAndEnabled) capture = StartCoroutine(CaptureAtFrameEnd());
        }

        /// <summary>What is behind the plate is this image, of a whole texture, and stays where it is.</summary>
        public void Show(Image behind)
        {
            Release();
            area = behind.rectTransform;
            Take(behind.mainTexture);
        }

        /// <summary>Back to the tint alone; the picture is freed.</summary>
        public void Release()
        {
            if (capture != null) StopCoroutine(capture);
            capture = null;
            area = null;
            if (blurred != null) { blurred.Release(); Destroy(blurred); blurred = null; }
            if (material != null) material.SetFloat(GlassId, 0);
        }

        IEnumerator CaptureAtFrameEnd()
        {
            yield return new WaitForEndOfFrame();
            capture = null;
            var shot = ScreenCapture.CaptureScreenshotAsTexture();
            if (shot == null) yield break;
            try { Take(shot); }
            finally { Destroy(shot); }
        }

        void Take(Texture picture)
        {
            blurred = Blur(picture);
            material.SetTexture(GlassTex, blurred);
            material.SetFloat(GlassId, 1);
            graphic.SetVerticesDirty();
        }

        /// <summary>
        /// The source blurred into a new texture of half its size, which the caller owns: halved Passes
        /// times, then doubled back.
        /// </summary>
        RenderTexture Blur(Texture source)
        {
            if (blur == null) blur = new Material(Shader.Find("Hidden/OurTaiko/Glass Blur")) { hideFlags = HideFlags.DontSave };
            var steps = new RenderTexture[Passes];
            int width = source.width, height = source.height;
            Texture from = source;
            for (int i = 0; i < Passes; i++)
            {
                width = Mathf.Max(1, width / 2); height = Mathf.Max(1, height / 2);
                // The first is the one kept.
                steps[i] = i == 0
                    ? new RenderTexture(width, height, 0) { name = "Glass", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave }
                    : RenderTexture.GetTemporary(width, height, 0);
                steps[i].filterMode = FilterMode.Bilinear;
                Graphics.Blit(from, steps[i], blur, 0);
                from = steps[i];
            }
            for (int i = Passes - 2; i >= 0; i--) Graphics.Blit(steps[i + 1], steps[i], blur, 1);
            for (int i = 1; i < Passes; i++) RenderTexture.ReleaseTemporary(steps[i]);
            return steps[0];
        }

        void Update()
        {
            // A plate of the same size sits elsewhere on a screen of another size.
            if (Screen.width == screenWidth && Screen.height == screenHeight) return;
            screenWidth = Screen.width; screenHeight = Screen.height;
            if (graphic != null) graphic.SetVerticesDirty();
        }

        /// <summary>
        /// Writes each vertex's place on the picture (0 to 1) into the second UV set. An overlay canvas's
        /// world is the screen in pixels.
        /// </summary>
        public override void ModifyMesh(VertexHelper helper)
        {
            if (!IsActive()) return;
            var vertex = new UIVertex();
            float width = Mathf.Max(1, Screen.width), height = Mathf.Max(1, Screen.height);
            for (int i = 0; i < helper.currentVertCount; i++)
            {
                helper.PopulateUIVertex(ref vertex, i);
                Vector3 world = transform.TransformPoint(vertex.position);
                vertex.uv1 = area != null ? Rect.PointToNormalized(area.rect, area.InverseTransformPoint(world)) : new Vector2(world.x / width, world.y / height);
                helper.SetUIVertex(vertex, i);
            }
        }
    }
}
