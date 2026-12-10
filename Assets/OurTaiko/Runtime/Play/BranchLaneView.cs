using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// The route of a lane whose chart branches: the route's label and lane background, and the
    /// change from one route to the next.
    /// </summary>
    [RequireComponent(typeof(ClipSampler))]
    public sealed class BranchLaneView : MonoBehaviour
    {
        public UnityEngine.UI.Image background, previousLabel, currentLabel, levelChange;
        public Sprite normalLabel, expertLabel, masterLabel, expertBackground, masterBackground, levelUp, levelDown;

        /// <summary>Written by BranchChange.anim: each label's distance from its saved position, in pixels.</summary>
        [SerializeField, HideInInspector] float previousOffset, currentOffset;

        ClipSampler sampler;
        BranchRoute route;
        Vector2 labelPosition;
        double changedAt;
        int direction;
        bool animating;

        void Awake() => labelPosition = currentLabel.rectTransform.anchoredPosition;

        /// <summary>Hidden for a chart without branches; otherwise back on the normal route, settled.</summary>
        public void Initialize(bool hasBranches)
        {
            gameObject.SetActive(hasBranches);
            if (!hasBranches) return;
            route = BranchRoute.Normal;
            animating = false;
            background.enabled = previousLabel.enabled = levelChange.enabled = false;
            currentLabel.sprite = normalLabel;
            currentLabel.color = Color.white;
            currentLabel.rectTransform.anchoredPosition = labelPosition;
        }

        /// <summary>Changes the route at a time: the labels, the background and the level-up or level-down badge, animated from then by ShowTime.</summary>
        public void Select(BranchRoute next, double time)
        {
            if (next == route) return;
            direction = next > route ? 1 : -1;
            previousLabel.sprite = currentLabel.sprite;
            previousLabel.enabled = levelChange.enabled = true;
            currentLabel.sprite = next == BranchRoute.Master ? masterLabel
                : next == BranchRoute.Expert ? expertLabel : normalLabel;
            background.sprite = next == BranchRoute.Master ? masterBackground : expertBackground;
            background.enabled = next != BranchRoute.Normal;
            levelChange.sprite = direction > 0 ? levelUp : levelDown;
            route = next;
            changedAt = time;
            animating = true;
            ShowTime(time);
        }

        /// <summary>Shows a route with its change already over. A seek restores a settled lane, independent of the previous animation's clock.</summary>
        public void SetImmediate(BranchRoute next)
        {
            Select(next, 0);
            if (!animating) return;
            sampler ??= GetComponent<ClipSampler>();
            changedAt = 0;
            ShowTime(sampler.clip.length);
        }

        /// <summary>
        /// Draws the route change at a time, until it is over.
        /// BranchChange.anim, from Nijiiro game/animation.json IDs 41–45: 100 ms nudge, then
        /// 133 ms slide/crossfade; the level badge pulses and fades out. The clip moves the two
        /// labels by offsets from their saved position, signed here by the change's direction.
        /// </summary>
        public void ShowTime(double time)
        {
            if (!animating) return;
            sampler ??= GetComponent<ClipSampler>();
            float elapsed = (float)(time - changedAt);
            float length = sampler.clip.length;
            sampler.Sample(Mathf.Min(elapsed, length));
            previousLabel.rectTransform.anchoredPosition = labelPosition + Vector2.down * (previousOffset * direction);
            currentLabel.rectTransform.anchoredPosition = labelPosition + Vector2.down * (currentOffset * direction);
            if (elapsed >= length)
            {
                levelChange.enabled = false;
                animating = false;
            }
        }
    }
}
