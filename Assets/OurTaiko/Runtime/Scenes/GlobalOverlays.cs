using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>
    /// Art for the Nijiiro global arcade chrome (Scripts/global/indicator.lua, coin_overlay.lua,
    /// entry_overlay.lua). Positions are the skin's texture.json origins. The arcade's timer is
    /// not shown anywhere (user decision: the simulator does not limit the player's time).
    /// </summary>
    [Serializable]
    public sealed class ArcadeOverlayArt
    {
        [Header("Control guide")]
        [Tooltip("ControlGuide.anim: global/indicator/background cells 210-324 (both sticks + 決定, the decide loop) at 30 fps.")]
        public AnimationClip guideClip;
        [Tooltip("ControlGuideKa.anim: cells 0-209 (a stick on the left rim, then on the right: the select loop) at 30 fps. Song select shows it.")]
        public AnimationClip selectClip;

        [Header("2P invite")]
        public Sprite inviteBubble;
        public TextAsset creditSideTimeline;
    }

    /// <summary>
    /// Indicator:draw — the top-left control guide, a baked loop at 30 fps (every 2nd arcade frame).
    /// Entry and single-board screens use the decide loop: both sticks and the 決定 pill; song select
    /// uses the select loop, a stick on each rim in turn (ArcadeOverlayArt.selectClip). The frames
    /// live in one sprite-swap clip; callers own the clock (Entry restarts it when 1P joins).
    /// </summary>
    public sealed class ControlGuideView
    {
        readonly AnimationClip clip;
        readonly Image image;
        readonly ClipSampler sampler;

        public int Frame { get; private set; }
        public int FrameCount { get; }
        public Image Image => image;

        /// <summary>
        /// Binds a saved guide image (Entry places it at (0,12), 352x276); its ClipSampler plays
        /// the overlay art's clip.
        /// </summary>
        public ControlGuideView(Image image, ArcadeOverlayArt art) : this(image, art.guideClip) { }

        /// <summary>The same for another of the guide's loops (MultiArt.kaGuide: a stick on each rim in turn).</summary>
        public ControlGuideView(Image image, AnimationClip clip)
        {
            this.clip = clip;
            FrameCount = Mathf.RoundToInt(clip.length * clip.frameRate);
            this.image = image;
            sampler = image.GetComponent<ClipSampler>();
            if (sampler == null) sampler = ClipSampler.Attach(image.gameObject, clip);
            sampler.clip = clip;
            Sample(0);
        }

        /// <summary>Shows the loop's frame at elapsedMs on the caller's clock, at the given alpha.</summary>
        public void Show(double elapsedMs, float alpha)
        {
            Sample((int)Math.Floor(Math.Max(0, elapsedMs) / 1000 * clip.frameRate) % FrameCount);
            image.Alpha(alpha);
        }

        /// <summary>Sample mid-frame so float rounding never lands on the previous key.</summary>
        void Sample(int frame)
        {
            Frame = frame;
            sampler.Sample((frame + 0.5) / clip.frameRate);
        }
    }

    /// <summary>
    /// CoinOverlay:draw: 「フリープレイ」 centred at (960,1046) and, while only 1P is in, the 2P invite
    /// cloud on the right seat, blinking on anim/credit_side (2 s shown, 1 s blink, 3 s period) after
    /// a 133 ms pop-in. Each screen shows its own subset (coin_overlay.lua): Entry both, song select
    /// the cloud, result the credit line only. The arcade's status chips (QR, IC card, stage count,
    /// 段位道場) are not shown (user decision: they only ever said NG here).
    /// </summary>
    public sealed class CoinOverlayView
    {
        const float BubbleWidth = 416, SeatX = 1700, PlayerY = 749, MessageY = 802;
        readonly LumenClip clip;
        readonly Image bubble;
        readonly TextMeshProUGUI player, message;

        public float BubbleAlpha { get; private set; }
        public TMP_Text FreePlay { get; }
        public bool HasInvite => bubble != null;

        /// <summary>Builds the overlay under parent; freePlay and invite pick the parts this screen shows.</summary>
        public CoinOverlayView(Transform parent, ArcadeOverlayArt art,
            bool freePlay = true, bool invite = true)
        {
            clip = art.creditSideTimeline != null ? LumenClip.Parse(art.creditSideTimeline.text) : LumenClip.Empty;
            var root = SkinUi.Rect("CoinOverlay", parent);
            if (freePlay)
            {
                // credit: size 40, white
                FreePlay = Text(root, "FreePlay", L10n.Get("Menu", "overlay.freePlay"));
                FreePlay.rectTransform.Center(960, 1046);
            }
            if (!invite) return;
            bubble = SkinUi.Image("InviteBubble", root, art.inviteBubble);
            bubble.rectTransform.TopLeft(1492, 638);
            player = Text(root, "InvitePlayer", L10n.Get("Menu", "overlay.invitePlayer"));
            player.rectTransform.Center(SeatX, PlayerY);
            player.Squeeze(BubbleWidth);
            message = Text(root, "InviteMessage", L10n.Get("Menu", "overlay.inviteMessage"));
            message.rectTransform.Center(SeatX, MessageY);
            message.Squeeze(BubbleWidth);
            ShowInvite(false, 0);
        }

        public CoinOverlayView(SongSelectOverlayView view, ArcadeOverlayArt art)
            : this(art, null, view.inviteBubble, view.invitePlayer, view.inviteMessage) { }

        /// <summary>Binds saved objects; a null part is a part this screen does not show.</summary>
        public CoinOverlayView(ArcadeOverlayArt art, TMP_Text freePlay,
            Image inviteBubble, TextMeshProUGUI invitePlayer, TextMeshProUGUI inviteMessage)
        {
            clip = art.creditSideTimeline != null ? LumenClip.Parse(art.creditSideTimeline.text) : LumenClip.Empty;
            FreePlay = freePlay;
            bubble = inviteBubble;
            player = invitePlayer;
            message = inviteMessage;
        }

        /// <summary>The credit line's text (size 40, white, 2 px apart), which other screens' announcements share.</summary>
        public static TextMeshProUGUI Text(Transform parent, string name, string value)
        {
            var text = SkinUi.Text(name, parent, 40);
            text.characterSpacing = 2 * 100f / 40;
            text.text = value;
            return text;
        }

        /// <summary>
        /// Draws the 2P invite at elapsedMs since it came up: the pop-in over the first 8 arcade
        /// frames times the anim/credit_side loop. Hidden when not visible; nothing on a screen without it.
        /// </summary>
        public void ShowInvite(bool visible, double elapsedMs)
        {
            if (bubble == null) return;
            double f = elapsedMs * 0.06;
            float pop = (float)Math.Min(1, Math.Max(0, f / 8));
            double length = Math.Max(1, clip.Last - clip.First + 1);
            double loop = f % length;
            BubbleAlpha = visible ? (float)clip.Get("#3@0", loop, "a", 0) * pop : 0;
            float textAlpha = visible ? (float)clip.Get("credit_all_instance", loop, "a", 0) * pop : 0;
            bubble.Alpha(BubbleAlpha);
            player.alpha = message.alpha = textAlpha;
            player.enabled = message.enabled = textAlpha > 0.002f;
        }
    }
}
