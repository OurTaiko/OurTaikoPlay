using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// The counter over a balloon note: the balloon's body inflating with the hits, the number of
    /// hits remaining, and the pop.
    /// </summary>
    [RequireComponent(typeof(ClipSampler), typeof(AnimatedFloat))]
    public sealed class BalloonCounterView : MonoBehaviour
    {
        public UnityEngine.UI.Image bubble, body;
        public RectTransform number;
        public CanvasGroup visuals;
        public Sprite[] digitSprites, bodyFrames;
        public Vector2 digitSize = new Vector2(77, 90);
        [Tooltip("TextStretch.anim while inflating; BalloonPop.anim (the same stretch plus the 166 ms fade) once popped.")]
        public AnimationClip stretchClip, popClip;

        public const double PopFadeSeconds = 0.166;
        public int NoteIndex { get; private set; } = -1;
        public int Remaining { get; private set; }
        public bool IsVisible => NoteIndex >= 0;
        public bool IsPopped { get; private set; }
        readonly List<UnityEngine.UI.Image> digits = new List<UnityEngine.UI.Image>();
        static readonly int[] InflationFrames = { 0, 2, 3, 4, 5, 6 };
        double lastHitTime, endTime;
        int digitCount;

        public void ResetDisplay()
        {
            NoteIndex = -1; Remaining = 0; IsPopped = false;
            visuals.alpha = 0;
            gameObject.SetActive(false);
        }

        /// <summary>
        /// Shows the balloon of note `index` after `hits` of its `total`: the body's frame, the number
        /// remaining, popped once the hits reach the total. `endsAt` is when an unpopped one goes away.
        /// </summary>
        /// <param name="judgedTo">See ShowTime; the hit's own time where the judgments run behind the chart.</param>
        public void RecordHit(int index, int total, int hits, double endsAt, double time, double? judgedTo = null)
        {
            NoteIndex = index;
            endTime = endsAt;
            lastHitTime = time;
            Remaining = Math.Max(0, total - hits);
            IsPopped = total > 0 && hits >= total;
            int step = total > 0 ? (int)Math.Min(5, (long)hits * 6 / total) : 0;
            body.sprite = bodyFrames[IsPopped ? 7 : InflationFrames[step]];
            SetNumber(Remaining);
            gameObject.SetActive(true);
            ShowTime(time, judgedTo);
        }

        void SetNumber(int remaining)
        {
            string text = remaining.ToString(CultureInfo.InvariantCulture);
            digitCount = text.Length;
            while (digits.Count < digitCount)
            {
                var rect = new GameObject("Digit" + digits.Count, typeof(RectTransform)).GetComponent<RectTransform>();
                rect.SetParent(number, false);
                rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
                var image = rect.gameObject.AddComponent<UnityEngine.UI.Image>();
                image.raycastTarget = false;
                digits.Add(image);
            }
            // Keep the balloon's original layout while sharing the larger drumroll sheet.
            float advance = digitSize.x * (64f / 77f);
            for (int i = 0; i < digits.Count; i++)
            {
                digits[i].gameObject.SetActive(i < digitCount);
                if (i >= digitCount) continue;
                digits[i].sprite = digitSprites[text[i] - '0'];
                digits[i].rectTransform.sizeDelta = digitSize;
                digits[i].rectTransform.anchoredPosition = new Vector2(-digitCount * advance / 2 + i * advance, 0);
            }
        }

        /// <summary>
        /// Draws the counter at a time: the number's stretch since the last hit; gone once an unpopped
        /// balloon's time is over or a popped one has faded (PopFadeSeconds).
        /// </summary>
        /// <param name="judgedTo">
        /// How far the lane is judged where that runs behind the chart (a remote partner's): the number
        /// stays until the balloon's tail is judged, while its body leaves with the chart.
        /// </param>
        public void ShowTime(double time, double? judgedTo = null)
        {
            if (!IsVisible) return;
            double elapsed = Math.Max(0, time - lastHitTime);
            if ((!IsPopped && (judgedTo ?? time) > endTime) || (IsPopped && elapsed >= PopFadeSeconds))
            {
                ResetDisplay();
                return;
            }
            // TextStretchAnimation id 6: 50 ms rise, then 116 ms of stepped return; a popped balloon
            // also fades out over 166 ms.
            if (!IsPopped) visuals.alpha = 1;
            body.enabled = !judgedTo.HasValue || time <= endTime;
            var sampler = GetComponent<ClipSampler>();
            sampler.clip = IsPopped ? popClip : stretchClip;
            sampler.SampleOnce(elapsed);
            float stretch = GetComponent<AnimatedFloat>().value;
            for (int i = 0; i < digitCount; i++)
            {
                var rect = digits[i].rectTransform;
                Vector2 size = digitSize;
                float offset = stretch * size.y / 90f;
                rect.anchoredPosition = new Vector2(rect.anchoredPosition.x, offset);
                rect.sizeDelta = new Vector2(size.x, size.y + offset);
            }
        }
    }
}
