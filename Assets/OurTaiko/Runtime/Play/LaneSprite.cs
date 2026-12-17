using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// Keeps the skin's authored rectangle while drawing with SpriteRenderer, not CanvasRenderer.
    /// Geometry changes only when the sprite or rectangle changes; moving the note just moves its transform.
    /// </summary>
    [DisallowMultipleComponent, RequireComponent(typeof(RectTransform))]
    public sealed class LaneSprite : MonoBehaviour
    {
        RectTransform rect;
        SpriteRenderer spriteRenderer;

        Sprite currentSprite;
        public Sprite sprite
        {
            get => currentSprite;
            set { if (!ReferenceEquals(currentSprite, value)) { spriteRenderer.sprite = currentSprite = value; Fit(); } }
        }
        public Color color { get => spriteRenderer.color; set => spriteRenderer.color = value; }
        public SpriteRenderer Renderer => spriteRenderer;

        /// <summary>
        /// Makes the child SpriteRenderer with the layer's clipped material at sorting order `order`.
        /// Without a source it draws the layer's white sprite.
        /// </summary>
        public void Initialize(LaneSpriteLayer owner, Sprite source, int order)
        {
            rect = (RectTransform)transform;
            var child = new GameObject("Sprite", typeof(SpriteRenderer));
            child.transform.SetParent(transform, false);
            spriteRenderer = child.GetComponent<SpriteRenderer>();
            spriteRenderer.sharedMaterial = owner.Material;
            spriteRenderer.sortingOrder = order;
            spriteRenderer.sprite = currentSprite = source != null ? source : owner.WhiteSprite;
            Fit();
        }

        void OnEnable() { if (spriteRenderer != null) { spriteRenderer.enabled = true; Fit(); } }
        void OnDisable() { if (spriteRenderer != null) spriteRenderer.enabled = false; }
        void OnRectTransformDimensionsChange() { if (spriteRenderer != null) Fit(); }

        /// <summary>Scales and places the child renderer so the sprite fills the rectangle.</summary>
        void Fit()
        {
            var source = currentSprite;
            if (source == null) return;
            var bounds = rect.rect;
            var size = bounds.size;
            var pixels = source.rect.size;
            var child = spriteRenderer.transform;
            child.localScale = new Vector3(size.x * source.pixelsPerUnit / pixels.x,
                size.y * source.pixelsPerUnit / pixels.y, 1);
            // Match Image's full sprite rectangle, including a non-centred sprite pivot.
            child.localPosition = new Vector3(bounds.xMin + size.x * source.pivot.x / pixels.x,
                bounds.yMin + size.y * source.pivot.y / pixels.y, 0);
        }
    }
}
