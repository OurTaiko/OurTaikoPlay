using TMPro;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// A player's nameplate.
    /// All scenes present the same composition on a 408 x 96 canvas, drawn from the nameplate set
    /// in use (NameplateItems.Set) and again when another one comes (a sign-in check downloads it);
    /// before there is one, the plate is its text alone.
    /// </summary>
    [RequireComponent(typeof(RectTransform))]
    public sealed class NameplateView : MonoBehaviour
    {
        /// <summary>The prefab, for a plate made at run time: Resources.Load&lt;NameplateView>(Resource).</summary>
        public const string Resource = "Nameplate";

        public TMP_Text title => composition?.Title;
        public TMP_Text playerName => composition?.PlayerName;
        [Tooltip("0 = 1P, 1 = 2P.")]
        public int seat;
        /// <summary>
        /// Whose player the plate shows, and the side it is marked with: a single-player screen's plate (seat 0)
        /// shows the lone player, 1P or a lone 2P (InputManager.Lead), at the side they stand at
        /// (SceneSwitcher.LeadPlace). A pinned plate shows a given player on a given side (a ghost battle) instead.
        /// </summary>
        int Player => seat == 0 ? InputManager.Lead.Index() : seat;
        int Shown => pinned != null ? pinnedSide
            : seat == 0 && SceneSwitcher.Instance != null ? SceneSwitcher.Instance.LeadPlace.Index() : Player;
        PlayerInfo pinned;
        int pinnedSide;
        (int player, int side) applied = (-1, -1);

        public PlayerInfo Info { get; private set; }
        /// <summary>The worn layers; null until the plate first wears one.</summary>
        public NameplateLayers Layers => composition?.Layers;
        public RectTransform RectTransform => (RectTransform)transform;

        PlayerInfoController controller;
        PlateComposition composition;
        double animationStart;
        float renderedCanvasScale;

        void OnEnable()
        {
            controller = PlayerInfoController.EnsureInstance();
            controller.Changed += ShowFirst;
            controller.SecondChanged += ShowSecond;
            NameplateItems.SetChanged += ApplyShown;
            animationStart = GameTimeline.FrameTime;
            renderedCanvasScale = float.NaN;
            Canvas.willRenderCanvases += RefreshCanvasScale;
            ApplyShown();
        }

        void ShowFirst(PlayerInfo info) { if (pinned == null && Player == 0) Show(info); }
        void ShowSecond(PlayerInfo info) { if (pinned == null && Player == 1) Show(info); }
        void ApplyShown()
        {
            applied = (Player, Shown);
            Apply(pinned ?? (Player == 0 ? controller.Info : controller.SecondInfo));
            ShowAt(GameTimeline.FrameTime - animationStart);
        }

        /// <summary>Shows `info` with the badge of `side` (0 1P, 1 2P) from now on, whoever sits at the seat.</summary>
        public void Pin(PlayerInfo info, int side)
        {
            pinned = info ?? new PlayerInfo();
            pinnedSide = side == 1 ? 1 : 0;
            ApplyShown();
        }

        void OnDisable()
        {
            if (controller != null) { controller.Changed -= ShowFirst; controller.SecondChanged -= ShowSecond; }
            NameplateItems.SetChanged -= ApplyShown;
            Canvas.willRenderCanvases -= RefreshCanvasScale;
        }

        /// <summary>Lays the text out again when the canvas's scale factor is not the one it was last rendered at.</summary>
        void RefreshCanvasScale()
        {
            var canvas = composition?.TextCanvas;
            if (canvas == null || Mathf.Approximately(renderedCanvasScale, canvas.scaleFactor)) return;
            renderedCanvasScale = canvas.scaleFactor;
            // CanvasScaler runs in preWillRenderCanvases. TMP's incremental scale update only
            // accounts for lossyScale, missing the cancelling Canvas factor in Overlay mode.
            // Rebuild on first render / Canvas resize only, after that factor has settled.
            composition.RefreshText();
        }

        public bool PlayLayerClip(NameplateSlot slot, string clip, bool foreground = false) =>
            PlayLayerClipAt(slot, clip, GameTimeline.FrameTime - animationStart, foreground);

        /// <summary>
        /// Restarts a named clip of what the slot wears at `seconds` on the plate's clock; false when
        /// nothing there has such a clip.
        /// The rank-up effect answers to the icon slot first: a title that wears an icon has "idle"
        /// too, and "idle" is how the rank-up is put back.
        /// </summary>
        public bool PlayLayerClipAt(NameplateSlot slot, string clip, double seconds, bool foreground = false) =>
            (slot == NameplateSlot.Icon && composition?.PlayRank(clip, seconds) == true) ||
            Layers?.Play(slot, clip, seconds, foreground) == true;

        /// <summary>Nameplate animations continue while gameplay is paused.</summary>
        void Update()
        {
            // The players sat down (SceneSwitcher.Seated) after this plate was shown.
            if (applied != (Player, Shown)) ApplyShown();
            ShowAt(GameTimeline.FrameTime - animationStart);
        }

        /// <summary>
        /// The plate `seconds` into its animations. The editor drives the same animation clock explicitly
        /// when seeking.
        /// </summary>
        public void ShowAt(double seconds) => composition?.Show(seconds);

        /// <summary>Top-left of the plate canvas, in its stage-anchored parent's skin pixels.</summary>
        public void Place(float x, float y)
        {
            var rect = RectTransform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            rect.sizeDelta = new Vector2(NameplateLayout.Width, NameplateLayout.Height);
            rect.anchoredPosition = new Vector2(x, -y);
        }

        public void Show(PlayerInfo info)
        {
            Apply(info);
            ShowAt(GameTimeline.FrameTime - animationStart);
        }

        void Apply(PlayerInfo info)
        {
            Info = info = info ?? new PlayerInfo();
            var catalog = PlateComposition.ReadCatalog();
            composition ??= new PlateComposition(RectTransform);
            var rows = catalog != null ? (Newtonsoft.Json.Linq.JArray)catalog.States[PlateComposition.StateFor(info, Shown)] : PlateComposition.TextOnly(info);
            composition.Apply(catalog, rows, info, Shown);
        }
    }
}
