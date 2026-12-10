using System.Collections.Generic;
using OurTaiko.Chara;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// What a player's drumroll throws across the play area (Nijiiro renda): every hit plays one of
    /// the set's clips once, on the wall clock, to its end, however many are out (the cabinet has no
    /// limit; at most one a frame, as the skin counts them). The files are 1920x1080 and a hit starts
    /// in their lower half; Play.Double shifts each player's layer so that band falls on the
    /// player's header and clips it to the player's half. The hit characters
    /// (UseCharacters) are a header-sized one on the header itself.
    /// </summary>
    [RequireComponent(typeof(RectTransform))]
    public sealed class StageRendaView : MonoBehaviour
    {
        [Tooltip("Whose drumroll this follows: 0 for 1P, 1 for 2P.")]
        public int player;

        /// <summary>How many are out now.</summary>
        public int Out { get; private set; }

        OtanimAsset file;
        readonly List<OtanimView> views = new List<OtanimView>();
        readonly List<double> startedAt = new List<double>();
        readonly List<Otanim.Clip> playing = new List<Otanim.Clip>();
        readonly List<double> rates = new List<double>();
        int[] good, bad;
        int lastHitFrame = -1;
        Vector2[] spread;

        /// <summary>Sets the file whose clips the hits play, and takes away what is out. Null: hits throw nothing.</summary>
        public void Use(OtanimAsset set, Vector2[] hitSpread = null)
        {
            file = set;
            spread = hitSpread;
            good = bad = null;
            lastHitFrame = -1;
            for (int i = 0; i < views.Count; i++) { playing[i] = null; views[i].Show(null, 0); }
            Out = 0;
        }

        /// <summary>A drumroll hit: throws one of the clips, drawn at random; at most one a frame.</summary>
        public void Hit()
        {
            if (Time.frameCount == lastHitFrame) return;
            lastHitFrame = Time.frameCount;
            Hit(GameTimeline.FrameTime, Random.Range(0, int.MaxValue));
        }

        /// <summary>
        /// Uses a set of hit characters instead: its good_* clips are the ones a hit brings out and
        /// its bad_* clips a miss (Judged).
        /// </summary>
        public void UseCharacters(OtanimAsset set)
        {
            Use(set);
            if (set == null) return;
            var positive = new List<int>();
            var negative = new List<int>();
            for (int i = 0; i < set.File.Clips.Length; i++)
            {
                string label = set.File.Clips[i].Name;
                if (label.StartsWith("good_", System.StringComparison.Ordinal)) positive.Add(i);
                if (label.StartsWith("bad_", System.StringComparison.Ordinal)) negative.Add(i);
            }
            good = positive.ToArray();
            bad = negative.ToArray();
        }

        public void Judged(bool missed, double bpm) => Judged(GameTimeline.FrameTime, missed, bpm);

        /// <summary>A judgement at wall-clock `now` brings out one of the characters for it.</summary>
        public void Judged(double now, bool missed, double bpm)
        {
            var options = missed ? bad : good;
            if (options == null || options.Length == 0) return;
            Hit(now, options[Random.Range(0, options.Length)], bpm > 0 ? bpm / 120 : 1);
        }

        /// <summary>Plays one of the file's clips from wall-clock `now`, over the ones already out.</summary>
        /// <param name="pick">Says which of the file's clips this hit plays.</param>
        public void Hit(double now, int pick, double rate = 1)
        {
            if (file == null || file.File.Clips.Length == 0) return;
            // The first that is free, else one more.
            int slot = playing.FindIndex(clip => clip == null);
            if (slot < 0)
            {
                slot = views.Count;
                var child = new GameObject("Hit" + views.Count, typeof(RectTransform)) { hideFlags = HideFlags.DontSave };
                var rect = (RectTransform)child.transform;
                rect.SetParent(transform, false);
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = rect.offsetMax = Vector2.zero;
                views.Add(child.AddComponent<OtanimView>());
                startedAt.Add(0);
                rates.Add(1);
                playing.Add(null);
            }
            var clips = file.File.Clips;
            views[slot].Use(file, null);
            int index = pick % clips.Length;
            playing[slot] = clips[index];
            var range = spread != null && spread.Length > 0 ? spread[index % spread.Length] : Vector2.zero;
            ((RectTransform)views[slot].transform).anchoredPosition = new Vector2(
                Random.Range(-range.x, range.x), Random.Range(-range.y, range.y));
            startedAt[slot] = now;
            rates[slot] = rate;
            // The newest is drawn over the others.
            views[slot].transform.SetAsLastSibling();
            Show(now);
        }

        void Update() => Show(GameTimeline.FrameTime);

        public void Show(double now)
        {
            int count = 0;
            for (int i = 0; i < views.Count; i++)
            {
                var clip = playing[i];
                if (clip == null) continue;
                double seconds = (now - startedAt[i]) * rates[i];
                if (seconds > clip.Frames.Length / clip.Fps) { playing[i] = null; views[i].Show(null, 0); continue; }
                views[i].Show(clip, seconds);
                count++;
            }
            Out = count;
        }

        void OnDestroy()
        {
            foreach (var view in views)
                if (view != null) { if (Application.isPlaying) Destroy(view.gameObject); else DestroyImmediate(view.gameObject); }
        }
    }
}
