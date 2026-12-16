using System.Collections.Generic;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>draw_arc_list: flying notes above the soul gauge, later arcs drawn over earlier ones.</summary>
    public sealed class NoteArcView : MonoBehaviour
    {
        /// <summary>The note lane whose top-left corner is the lane-local origin of NoteArcPath.</summary>
        public RectTransform lane;
        /// <summary>Takes over each note as it reaches the badge.</summary>
        public GaugeHitEffectView gaugeHitEffect;
        [Tooltip("0 = 1P (the gauge above the lane), 1 = 2P (below it).")]
        public int seat;

        [SerializeField] Sprite[] fireworkFrames;
        readonly List<(double start, double dx, double dy)> trails = new();
        readonly List<UnityEngine.UI.Image> sparks = new();
        public int VisibleSparkCount { get; private set; }

        const float NoteSize = 192;
        readonly List<Arc> active = new List<Arc>(), pool = new List<Arc>();

        sealed class Arc
        {
            public RectTransform Root;
            public UnityEngine.UI.Image Image;
            public double Start;
            public bool Big;
            /// <summary>Where the judge was when the note was hit, relative to its home (lane-local, y down).</summary>
            public double StartDx, StartDy;
        }

        public int ActiveCount => active.Count;
        public RectTransform ArcRoot(int index) => active[index].Root;

        /// <summary>
        /// A hit note starts flying at `time`, from where the judge was (startDx, startDy from its home).
        /// </summary>
        public void Spawn(Sprite sprite, bool big, double time, double startDx = 0, double startDy = 0)
        {
            Arc arc;
            if (pool.Count > 0) { arc = pool[pool.Count - 1]; pool.RemoveAt(pool.Count - 1); }
            else
            {
                var root = new GameObject("NoteArc", typeof(RectTransform)).GetComponent<RectTransform>();
                root.SetParent(transform, false);
                root.anchorMin = root.anchorMax = new Vector2(0, 1);
                root.pivot = new Vector2(0.5f, 0.5f);
                root.sizeDelta = new Vector2(NoteSize, NoteSize);
                var image = root.gameObject.AddComponent<UnityEngine.UI.Image>();
                image.raycastTarget = false;
                arc = new Arc { Root = root, Image = image };
            }
            arc.Image.sprite = sprite;
            arc.Start = time;
            arc.Big = big;
            arc.StartDx = startDx; arc.StartDy = startDy;
            arc.Root.SetAsLastSibling();
            arc.Root.gameObject.SetActive(true);
            active.Add(arc);
            if (big) trails.Add((time, startDx, startDy));
            Place(arc, 0);
        }

        public void ResetDisplay()
        {
            foreach (var arc in active) { arc.Root.gameObject.SetActive(false); pool.Add(arc); }
            active.Clear();
            trails.Clear();
            HideUnusedSparks(0);
            if (gaugeHitEffect != null) gaugeHitEffect.ResetDisplay();
        }

        public void ShowTime(double time)
        {
            for (int i = 0; i < active.Count; i++)
            {
                var arc = active[i];
                double elapsed = time - arc.Start;
                if (!NoteArcPath.IsFinished(elapsed)) { Place(arc, NoteArcPath.Progress(elapsed)); continue; }
                arc.Root.gameObject.SetActive(false);
                pool.Add(arc); active.RemoveAt(i--);
                if (gaugeHitEffect != null) gaugeHitEffect.Play(arc.Image.sprite, arc.Big, arc.Start + NoteArcPath.Duration);
            }
            ShowTrails(time);
            if (gaugeHitEffect != null) gaugeHitEffect.ShowTime(time);
        }

        // Each flash stays at a point the note crossed. The final flashes outlive
        // the flight, so recycling the note at the badge must not remove them.
        void ShowTrails(double time)
        {
            const int count = 9, first = 5, step = 3;
            int used = 0;
            for (int i = 0; i < trails.Count; i++)
            {
                var trail = trails[i];
                double frame = (time - trail.start) / NoteArcPath.FrameSeconds;
                if (frame < 0 || frame >= first + (count - 1) * step + fireworkFrames.Length)
                {
                    trails.RemoveAt(i--);
                    continue;
                }
                for (int j = 0; j < count; j++)
                {
                    double age = frame - (first + step * j);
                    if (age < 0) break;
                    if (age >= fireworkFrames.Length) continue;
                    double progress = (2.58 + 3.085 * j) / NoteArcPath.DurationFrames;
                    NoteArcPath.Position(progress, trail.dx, trail.dy, seat, out double x, out double y);
                    var spark = SparkAt(used++);
                    spark.rectTransform.anchoredPosition = LaneToLocal(lane, (RectTransform)transform, x, y);
                    spark.sprite = Skin.Resolve(fireworkFrames[(int)age]);
                    spark.enabled = true;
                }
            }
            HideUnusedSparks(used);
        }

        UnityEngine.UI.Image SparkAt(int index)
        {
            if (index < sparks.Count) return sparks[index];
            var spark = new GameObject("ArcSpark", typeof(RectTransform), typeof(UnityEngine.UI.Image))
                .GetComponent<UnityEngine.UI.Image>();
            spark.raycastTarget = false;
            var rect = spark.rectTransform;
            rect.SetParent(transform, false);
            rect.SetAsFirstSibling();
            rect.anchorMin = rect.anchorMax = new Vector2(0, 1);
            rect.sizeDelta = fireworkFrames[0].rect.size;
            sparks.Add(spark);
            return spark;
        }

        void HideUnusedSparks(int used)
        {
            for (int i = used; i < VisibleSparkCount; i++) sparks[i].enabled = false;
            VisibleSparkCount = used;
        }

        void Place(Arc arc, double progress)
        {
            NoteArcPath.Position(progress, arc.StartDx, arc.StartDy, seat, out double x, out double y);
            arc.Root.anchoredPosition = LaneToLocal(lane, (RectTransform)transform, x, y);
        }

        /// <summary>
        /// Map lane-local (Y down) through the lane's transform to a top-left anchored position
        /// in the layer, so the path follows the lane instead of fixed screen pixels.
        /// </summary>
        public static Vector2 LaneToLocal(RectTransform lane, RectTransform layer, double x, double y)
        {
            var corner = (Vector2)layer.InverseTransformPoint(lane.TransformPoint(new Vector3(lane.rect.xMin, lane.rect.yMax)));
            var own = layer.rect;
            return corner - new Vector2(own.xMin, own.yMax) + new Vector2((float)x, -(float)y);
        }
    }
}
