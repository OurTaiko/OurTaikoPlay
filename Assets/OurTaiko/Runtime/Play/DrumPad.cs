using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>
    /// The original's touch drum (OurTaiko.cpp / input.cpp touch_quadrant_vkey): a half drum at the
    /// bottom of the 1920x1080 design area. Inside the drum's ellipse is don and everywhere else ka,
    /// split left/right at the centre. DrumPadLayout.Sides moves the drum to the two bottom corners
    /// instead, a quarter in each, and the size setting scales it about its centre (issue #173). InputManager
    /// hit-tests touches and the mouse against every enabled pad in its per-frame update, alongside
    /// the keyboard.
    /// </summary>
    [RequireComponent(typeof(RectTransform))]
    public sealed class DrumPad : MonoBehaviour
    {
        /// <summary>Ellipse radii at 100% as fractions of the design width, centred on the bottom edge.</summary>
        public const float RadiusX = 0.262f, RadiusY = 0.242f;
        [Tooltip("The drum picture; DrumSqueeze.anim scales it about its bottom-centre pivot when pressed.")]
        public RectTransform drum;
        /// <summary>Sides: `drum` is the left corner's drum and this copy of it the right corner's.</summary>
        RectTransform rightDrum;
        ClipSampler squeeze, rightSqueeze;
        RectTransform rect;
        Canvas canvas;
        double pressedAt = double.NegativeInfinity, rightPressedAt = double.NegativeInfinity;
        static readonly List<RaycastResult> hits = new List<RaycastResult>();

        public DrumPadLayout Layout { get; private set; }
        public int SizePercent { get; private set; } = PlaySettings.DrumPadSizeDefault;
        /// <summary>The right corner's drum picture; null in the Centre layout.</summary>
        public RectTransform RightDrum => Layout == DrumPadLayout.Sides ? rightDrum : null;

        /// <summary>Where a drum's centre sits along the bottom edge, in design widths from the left.</summary>
        public static float CentreX(DrumPadLayout layout, bool left) => layout == DrumPadLayout.Sides ? left ? 0 : 1 : 0.5f;

        /// <summary>
        /// Lays the pad out and sizes it. The drum pictures are the same full-area art, placed so that the drum's centre (their
        /// bottom-centre pivot) lands where the layout puts it and sized by the setting; what leaves
        /// the design area is not shown.
        /// </summary>
        public void Use(DrumPadLayout layout, int sizePercent)
        {
            Layout = layout;
            SizePercent = sizePercent;
            if (drum == null) return;
            bool sides = layout == DrumPadLayout.Sides;
            if (sides && rightDrum == null)
            {
                rightDrum = Instantiate(drum, drum.parent);
                rightDrum.name = drum.name + "Right";
            }
            if (rightDrum != null) rightDrum.gameObject.SetActive(sides);
            Place(drum, layout, true, sizePercent);
            if (sides) Place(rightDrum, layout, false, sizePercent);
            Rest();
        }

        /// <summary>
        /// Puts a full-area drum picture (pivot at its bottom centre) where the layout's left or right
        /// drum goes; the settings preview places its pictures the same way.
        /// </summary>
        public static void Place(RectTransform picture, DrumPadLayout layout, bool left, int sizePercent)
        {
            float centre = CentreX(layout, left), scale = sizePercent / 100f;
            picture.anchorMin = new Vector2(centre - scale / 2, 0);
            picture.anchorMax = new Vector2(centre + scale / 2, scale);
        }

        void Rest()
        {
            pressedAt = rightPressedAt = double.NegativeInfinity;
            if (drum != null) drum.localScale = Vector3.one;
            if (rightDrum != null) rightDrum.localScale = Vector3.one;
        }

        void OnEnable()
        {
            rect = (RectTransform)transform;
            canvas = GetComponentInParent<Canvas>();
            Rest();
            InputManager.RegisterPad(this);
        }
        void OnDisable()
        {
            InputManager.UnregisterPad(this);
            Rest();
        }

        /// <summary>
        /// Starts the squeeze of the drum a key struck. Real time, like the original's get_current_ms;
        /// disabled pads cannot animate or emit input. With a drum on each side only the struck side's
        /// drum squeezes.
        /// </summary>
        public void Press(InputKey key)
        {
            if (!isActiveAndEnabled) return;
            if (Layout == DrumPadLayout.Sides && key.IsRight()) rightPressedAt = GameTimeline.FrameTime;
            else pressedAt = GameTimeline.FrameTime;
        }

        void Update()
        {
            if (drum == null) return;
            Squeeze(drum, ref squeeze, pressedAt);
            if (RightDrum != null) Squeeze(rightDrum, ref rightSqueeze, rightPressedAt);
        }

        /// <summary>Global animation 66, restarted per press; the clip ends back at full size.</summary>
        static void Squeeze(RectTransform picture, ref ClipSampler sampler, double pressedAt)
        {
            if (sampler == null) sampler = picture.GetComponent<ClipSampler>();
            sampler.Sample(System.Math.Min(GameTimeline.FrameTime - pressedAt, sampler.clip.length));
        }

        /// <summary>The drum face a point strikes; points beside the design area count too.</summary>
        /// <param name="x">From the design area's left edge in design widths, so the area is 1 wide.</param>
        /// <param name="y">From the design area's bottom edge, in design widths as well.</param>
        public static InputKey Zone(DrumPadLayout layout, int sizePercent, float x, float y)
        {
            bool left = x < 0.5f;
            float scale = sizePercent / 100f;
            float nx = (x - CentreX(layout, left)) / (RadiusX * scale), ny = y / (RadiusY * scale);
            bool don = nx * nx + ny * ny <= 1;
            return don ? left ? InputKey.LeftDon : InputKey.RightDon : left ? InputKey.LeftKa : InputKey.RightKa;
        }

        /// <summary>
        /// The drum face a screen point strikes on this pad. Covers the whole screen like the original;
        /// points over a uGUI control are left to that control.
        /// </summary>
        /// <returns>False when the pad is disabled or a control takes the point.</returns>
        public bool TryHit(Vector2 screenPoint, out InputKey key)
        {
            key = default;
            if (!isActiveAndEnabled) return false;
            var root = canvas != null ? canvas.rootCanvas : null;
            var camera = root == null || root.renderMode == RenderMode.ScreenSpaceOverlay ? null : root.worldCamera;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, screenPoint, camera, out var local)) return false;
            if (OverControl(screenPoint)) return false;
            var area = rect.rect;
            key = Zone(Layout, SizePercent, (local.x - area.xMin) / area.width, (local.y - area.yMin) / area.width);
            return true;
        }

        static bool OverControl(Vector2 screenPoint)
        {
            var events = EventSystem.current;
            if (events == null) return false;
            hits.Clear();
            events.RaycastAll(new PointerEventData(events) { position = screenPoint }, hits);
            return hits.Count > 0 && hits[0].gameObject.GetComponentInParent<Selectable>() != null;
        }
    }
}
