using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>The pictures of global/course_guide, from which CourseGuideView draws its drums and sticks.</summary>
    [Serializable]
    public sealed class CourseGuideArt
    {
        /// <summary>A stick's picture: the fill is drawn over the drum, the outline under it.</summary>
        [Serializable]
        public sealed class Stick
        {
            public Sprite outline, fill;
        }

        public Sprite panel, pill, drum, rimSoft, rimSharp, flash, glow;
        [Tooltip("The select hand: raised, just before a hit and just after it.")]
        public Stick up, lift, drop;
        [Tooltip("The decide hands: raised, the two steps down, and resting on the drum.")]
        public Stick raised, tapA, tapB, hold;
    }

    /// <summary>
    /// CourseGuide (Scripts/global/course_guide.lua): the guide at the foot of the course panel. One
    /// plate holds two drums with their words: on the left a stick taps the left rim twice, then
    /// another the right rim (ka: select); on the right both sticks tap the face (don: decide).
    /// Frames are arcade frames (60 a second): the left side loops in 420, the right in 210. Positions
    /// are the script's own, in skin pixels from the plate's middle.
    /// </summary>
    public sealed class CourseGuideView
    {
        public const float CentreX = 960, CentreY = 978;
        public const int LoopFrames = 420, DecideFrames = 210;
        const float SelectX = -133, DecideX = 40, PillX = -14, PillY = -28, FlashY = -34;
        /// <summary>The words' middles, and the room each has between its drum and its pill's end.</summary>
        const float SelectLabelX = 904 - CentreX, DecideLabelX = 1077 - CentreX, LabelY = 980 - CentreY, LabelWidth = 78, LabelSize = 24;
        static readonly Color LabelColor = new Color32(40, 40, 40, 255);

        /// <summary>A hand of the select side: when it hits, where it rises to, and how the drum and its rim give.</summary>
        sealed class Hand
        {
            public int Shift;
            public int[] Hits, Flashes;
            public Vector2 Low, High, Top, RimGive, DrumGive;
            public float RimX, FlashX;
            public bool Mirror;
        }

        static readonly Hand[] Hands =
        {
            new Hand
            {
                Shift = 0, Hits = new[] { 60, 145 }, Flashes = new[] { 60, 145 },
                Low = new Vector2(-26, -32), High = new Vector2(-29.15f, -43.2f), Top = new Vector2(-29, -44),
                RimX = -48, RimGive = new Vector2(1.32f, 1.6f), DrumGive = new Vector2(1.32f, 1.52f), FlashX = -21,
            },
            new Hand
            {
                Shift = 210, Hits = new[] { 270, 354 }, Flashes = new[] { 270, 355 }, Mirror = true,
                Low = new Vector2(2, -32), High = new Vector2(4.9f, -43.25f), Top = new Vector2(5, -44),
                RimX = 0, RimGive = new Vector2(-0.36f, 1.6f), DrumGive = new Vector2(0.6f, 1.52f), FlashX = 21,
            },
        };

        readonly CourseGuideArt art;
        readonly CanvasGroup group;
        readonly RectTransform root;
        /// <summary>One image for each Put of a frame, in drawing order; every frame makes the same Puts.</summary>
        readonly List<Image> layers = new List<Image>();
        int next;

        public RectTransform Root => root;
        public float Alpha => group.alpha;
        /// <summary>The arcade frame shown, 0 to LoopFrames.</summary>
        public double Frame { get; private set; }
        public TextMeshProUGUI SelectLabel { get; }
        public TextMeshProUGUI DecideLabel { get; }

        public CourseGuideView(Transform parent, CourseGuideArt art)
        {
            this.art = art;
            root = SkinUi.Rect("CourseGuide", parent, art.panel.rect.width, art.panel.rect.height);
            root.Center(CentreX, CentreY);
            group = root.gameObject.AddComponent<CanvasGroup>();
            group.blocksRaycasts = group.interactable = false;
            Draw(0);
            SelectLabel = Label("SelectLabel", L10n.Get("Menu", "select.guideSelect"), SelectLabelX);
            DecideLabel = Label("DecideLabel", L10n.Get("Menu", "select.guideDecide"), DecideLabelX);
            Show(0, 0);
        }

        TextMeshProUGUI Label(string name, string words, float x)
        {
            var label = SkinUi.Text(name, root, LabelSize);
            label.color = LabelColor;
            label.UseUiFont();
            label.characterSpacing = 2 * 100 / LabelSize;
            label.text = words;
            label.rectTransform.anchorMin = label.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            label.rectTransform.Center(x, LabelY);
            label.Shrink(LabelWidth);
            return label;
        }

        /// <summary>Shows the loop elapsedMs in, on the caller's clock, at the given alpha; nothing is drawn at 0.</summary>
        public void Show(double elapsedMs, float alpha)
        {
            group.alpha = alpha;
            root.gameObject.SetActive(alpha > 0);
            if (alpha <= 0) return;
            Frame = Math.Max(0, elapsedMs) * 0.06 % LoopFrames;
            Draw((float)Frame);
        }

        void Draw(float frame)
        {
            next = 0;
            Put(art.panel, -186, -48, 1);
            DrawSelect(frame);
            DrawDecide(frame % DecideFrames);
        }

        // ---------------------------------------------------------------- ka: select

        void DrawSelect(float f)
        {
            Put(art.pill, SelectX + PillX, PillY, 1);
            DrawHands(f, fill: false);
            foreach (var hand in Hands)
                foreach (int hit in hand.Flashes)
                {
                    float t = f - hit;
                    float scale = t < 5 ? Ramp(t, 0, 5, 0.8333f, 1.25f) : Ramp(t, 5, 10, 1.25f, 1.5f);
                    float alpha = t < -1 || t >= 10 ? 0 : Ramp(t, -1, 0, 0, 1) * Ramp(t, 5, 10, 1, 0);
                    Put(art.flash, SelectX + hand.FlashX - 20 * scale, FlashY - 20 * scale, alpha, scale);
                }
            DrawRims(art.rimSoft, f);
            float left = Press(f, Hands[0].Flashes), right = Press(f, Hands[1].Flashes);
            var give = Hands[0].DrumGive * left + Hands[1].DrumGive * right;
            Put(art.drum, SelectX - 48 + give.x, -48 + give.y, 1, 1 - 0.02f * (left + right));
            DrawRims(art.rimSharp, f);
            DrawHands(f, fill: true);
        }

        /// <summary>The rim the hand at work hits, breathing with a 20 frame period.</summary>
        void DrawRims(Sprite sprite, float f)
        {
            foreach (var hand in Hands)
            {
                float g = f - hand.Shift, press = Press(f, hand.Flashes);
                float alpha = g < 0 || g >= 210 ? 0 : Pulse(f) * Ramp(g, 0, 10, 0, 1) * Ramp(g, 200, 209, 1, 0);
                Put(sprite, SelectX + hand.RimX + hand.RimGive.x * press, -52 + hand.RimGive.y * press,
                    alpha, 1 - 0.02f * press, mirror: hand.Mirror);
            }
        }

        void DrawHands(float f, bool fill)
        {
            foreach (var hand in Hands)
            {
                float g = f - hand.Shift;
                bool before = false, after = false;
                foreach (int hit in hand.Hits)
                {
                    before |= f >= hit - 5 && f < hit;
                    after |= f >= hit && f < hit + 5;
                }
                var at = g < 54 ? Vector2.Lerp(hand.Low, hand.High, Ramp(g, 40, 54, 0, 1))
                    : Vector2.Lerp(hand.High, hand.Top, Ramp(g, 54, 64, 0, 1));
                float alpha = before || after ? 0 : Ramp(g, 0, 20, 0, 1) * Ramp(g, 180, 190, 1, 0);
                Put(Side(art.up, fill), SelectX + at.x, at.y, alpha, mirror: hand.Mirror);
                Put(Side(art.lift, fill), SelectX + hand.Top.x, hand.Top.y, before ? 1 : 0, mirror: hand.Mirror);
                Put(Side(art.drop, fill), SelectX + hand.Top.x, hand.Top.y, after ? 1 : 0, mirror: hand.Mirror);
            }
        }

        // ---------------------------------------------------------------- don: decide

        void DrawDecide(float f)
        {
            Put(art.pill, DecideX + PillX, PillY, 1);
            DrawTaps(f, fill: false);
            float press = f >= 100 ? Ramp(f, 100, 105, 1, 0) : 0;
            Put(art.drum, DecideX - 48 + 1.92f * press, -48 + 3.27f * press, 1, 1 - 0.04f * press);
            // The face glows as it waits, and the glow bursts on the tap.
            float x = -40, y = -40, scale = 1, alpha;
            if (f < 20) alpha = Ramp(f, 0, 20, 0, 1);
            else if (f < 100) alpha = 0.5f + 0.05f * Math.Abs((f - 20) % 20 - 10);
            else if (f < 105)
            {
                x = Ramp(f, 100, 105, -40, -65); y = Ramp(f, 100, 105, -40, -58.75f);
                scale = Ramp(f, 100, 105, 1, 1.625f); alpha = Ramp(f, 100, 105, 1, 0.75f);
            }
            else
            {
                x = Ramp(f, 105, 120, -65, -70); y = Ramp(f, 105, 120, -58.75f, -62.5f);
                scale = Ramp(f, 105, 120, 1.625f, 1.75f); alpha = Ramp(f, 105, 120, 0.75f, 0);
            }
            Put(art.glow, DecideX + x, y, alpha, scale);
            DrawTaps(f, fill: true);
        }

        /// <summary>Both sticks fade in, tilt over the drum, tap it at frame 100 and rest on it.</summary>
        void DrawTaps(float f, bool fill)
        {
            float alpha = Ramp(f, 0, 20, 0, 1) * Ramp(f, 179, 190, 1, 0), tilt = Ramp(f, 70, 84, 0, 1);
            var stick = f < 85 ? art.raised : f < 95 ? art.tapA : f < 100 ? art.tapB : art.hold;
            var sprite = Side(stick, fill);
            if (f < 85)
            {
                Put(sprite, DecideX + Mathf.Lerp(-49, -43.45f, tilt), Mathf.Lerp(-15, -24.19f, tilt), alpha, rotation: 5.526f * tilt);
                Put(sprite, DecideX + Mathf.Lerp(9, 3.604f, tilt), Mathf.Lerp(-15, -20.33f, tilt), alpha, rotation: -5.526f * tilt, mirror: true);
            }
            else
            {
                Put(sprite, DecideX - 46, -23, alpha);
                Put(sprite, DecideX + 6, -23, alpha, mirror: true);
            }
        }

        // ---------------------------------------------------------------- drawing

        static Sprite Side(CourseGuideArt.Stick stick, bool fill) => fill ? stick.fill : stick.outline;

        /// <summary>v0 up to f0, v1 from f1 on, and straight between.</summary>
        static float Ramp(float f, float f0, float f1, float v0, float v1) => Mathf.Lerp(v0, v1, (f - f0) / (f1 - f0));

        /// <summary>1 on the frame of a hit, back to 0 over the next five.</summary>
        static float Press(float f, int[] hits)
        {
            foreach (int hit in hits)
                if (f >= hit && f < hit + 5) return 1 - (f - hit) / 5;
            return 0;
        }

        static float Pulse(float f)
        {
            float p = f % 20;
            return p < 10 ? 1 - 0.05f * p : Ramp(p, 10, 19, 0.5f, 1);
        }

        /// <summary>
        /// Draws a picture over the last one. As in the skin's scripts x and y are its top-left corner,
        /// from the plate's middle, about which it scales and turns (clockwise degrees); a mirrored
        /// picture keeps its place.
        /// </summary>
        void Put(Sprite sprite, float x, float y, float alpha, float scale = 1, float rotation = 0, bool mirror = false)
        {
            if (next == layers.Count)
            {
                var added = SkinUi.Image(sprite.name, root, sprite);
                added.rectTransform.anchorMin = added.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
                // Flipped about its right edge, a mirrored picture still starts at x and turns about its top-left corner.
                added.rectTransform.pivot = new Vector2(mirror ? 1 : 0, 1);
                layers.Add(added);
            }
            var image = layers[next++];
            image.Alpha(alpha);
            if (!image.enabled) return;
            image.sprite = sprite;
            var rect = image.rectTransform;
            rect.anchoredPosition = new Vector2(x, -y);
            rect.localScale = new Vector3(mirror ? -scale : scale, scale, 1);
            rect.localRotation = Quaternion.Euler(0, 0, -rotation);
        }
    }
}
