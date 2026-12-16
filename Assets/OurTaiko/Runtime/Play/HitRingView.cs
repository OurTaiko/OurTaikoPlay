using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>Outer ring and the independent radial flashes of a large hit.</summary>
    [RequireComponent(typeof(ClipSampler))]
    public sealed class HitRingView : MonoBehaviour
    {
        public Image image;
        public AnimationClip good, ok, goodBig, okBig;
        [SerializeField] Sprite goodRay, okRay;

        public bool IsPlaying { get; private set; }
        ClipSampler sampler;
        double start, rayStart;
        bool large, doubleFlash;
        Image first, second;

        void Awake()
        {
            sampler = GetComponent<ClipSampler>();
            // Scale around the judge without moving the lane's top-left anchored artwork.
            var rect = image.rectTransform;
            var centre = Vector2.one * .5f;
            rect.anchoredPosition += Vector2.Scale(centre - rect.pivot, rect.rect.size);
            rect.pivot = centre;
            first = Ray("HitRay");
            second = Ray("HitRayEcho");
            ResetDisplay();
        }

        Image Ray(string label)
        {
            var ray = new GameObject(label, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            ray.rectTransform.SetParent(transform, false);
            ray.rectTransform.sizeDelta = image.rectTransform.rect.size;
            ray.material = image.material;
            ray.raycastTarget = false;
            return ray;
        }

        public void Play(Judgment result, bool big, double time)
        {
            if (result != Judgment.Good && result != Judgment.Ok) return;
            sampler.clip = result == Judgment.Good ? (big ? goodBig : good) : (big ? okBig : ok);
            start = time;
            large = big;
            if (big)
            {
                rayStart = time;
                doubleFlash = result == Judgment.Good;
                first.sprite = second.sprite = Skin.Resolve(doubleFlash ? goodRay : okRay);
            }
            IsPlaying = true;
        }

        public void ResetDisplay()
        {
            IsPlaying = image.enabled = false;
            rayStart = double.NegativeInfinity;
            if (first != null) first.enabled = second.enabled = false;
            transform.localScale = Vector3.one;
        }

        public void ShowTime(double time)
        {
            double elapsed = time - start;
            if (IsPlaying && (elapsed < 0 || elapsed >= sampler.clip.length)) IsPlaying = false;
            if (IsPlaying) sampler.Sample(elapsed);
            else image.enabled = false;
            float scale = IsPlaying && large ? Mathf.Lerp(.4f, 1, (float)elapsed / .05f) : 1;
            transform.localScale = new Vector3(scale, scale, 1);

            // A following small note may replace the dotted ring before the echo ends.
            float age = (float)(time - rayStart);
            first.enabled = age >= 0 && age < .1167f;
            second.enabled = doubleFlash && age >= .1f && age < .3f;
            if (first.enabled)
                Draw(first, age / .1167f, .575f, 1, (.1167f - age) / .05f, scale);
            if (second.enabled)
                Draw(second, (age - .1f) / .2f, .247f, .856f, 1 - Mathf.Abs(age - .2f) / .1f, scale);
        }

        static void Draw(Image ray, float t, float from, float to, float alpha, float parentScale)
        {
            float size = Mathf.Lerp(from, to, t * (2 - t)) / parentScale;
            ray.rectTransform.localScale = new Vector3(size, size, 1);
            ray.color = new Color(1, 1, 1, Mathf.Clamp01(alpha));
        }
    }
}
