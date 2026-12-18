using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace OurTaiko.Chara
{
    /// <summary>
    /// Shows an imported .otanim on a canvas, fitted into this rect: whoever owns it (the stage's
    /// bands, a dancer) says which clip and how far into it. Parts blended as a screen need a blend
    /// of their own, so the frame is drawn as runs of parts, each run by one child graphic, in order.
    /// </summary>
    [RequireComponent(typeof(RectTransform))]
    public sealed class OtanimView : MonoBehaviour
    {
        public OtanimAsset asset;
        [Tooltip("The clip Show(seconds) plays.")]
        public string clip;

        static readonly ProfilerMarker ShowMarker = new ProfilerMarker("Otanim.Show");
        static Shader shader;
        Material normal, screen;
        // A band owns its layers together. Its first view of a file owns the materials
        // so adjacent layers with the same texture and blend can batch on the canvas.
        internal OtanimView MaterialOwner;
        bool normalPremultiplied, screenPremultiplied;
        Otanim.Clip shown;
        Otanim.Clip still;
        Rect stillRect;
        Color32 stillTint;
        readonly List<Run> runs = new List<Run>();
        readonly List<UIVertex> vertices = new List<UIVertex>();
        readonly List<int> indices = new List<int>();

        /// <summary>A child graphic drawing one run of the frame's parts.</summary>
        sealed class Run : MaskableGraphic
        {
            /// <summary>
            /// The frame last shown (this picture and the two lists below), not saved: a copy of the
            /// view (Instantiate) would otherwise get the indices without the vertices (UIVertex is
            /// not serialized) and a mesh that cannot be built. A copy draws nothing until it is shown.
            /// </summary>
            [System.NonSerialized] public Texture picture;
            [System.NonSerialized] public List<UIVertex> vertices = new List<UIVertex>();
            [System.NonSerialized] public List<int> indices = new List<int>();

            public override Texture mainTexture => picture != null ? picture : s_WhiteTexture;

            protected override void OnPopulateMesh(VertexHelper vh)
            {
                vh.Clear();
                vh.AddUIVertexStream(vertices, indices);
            }
        }

        public Otanim File => asset != null ? asset.File : null;
        public Otanim.Clip Clip => shown ??= File?.Find(clip);
        /// <summary>How many graphics the last frame took: one unless it mixes screen parts with others.</summary>
        public int RunCount { get; private set; }

        /// <summary>Another file, and the clip of it Show(seconds) plays.</summary>
        public void Use(OtanimAsset file, string clipName)
        {
            MaterialOwner = null;
            asset = file;
            clip = clipName;
            shown = still = null;
        }

        public void Show(double seconds, float alpha = 1, float shade = 1) => Show(Clip, seconds, alpha, shade);

        /// <summary>
        /// Draws `which` at `seconds`, as see-through as `alpha` says and as dark as `shade` (1 is its
        /// own colours, 0 black); null, or an alpha of 0, draws nothing.
        /// </summary>
        public void Show(Otanim.Clip which, double seconds, float alpha = 1, float shade = 1)
        {
            using var marker = ShowMarker.Auto();
            var file = File;
            var previousStill = still;
            still = null;
            int used = 0;
            if (file != null && which != null && alpha > 0)
            {
                shade = Mathf.Clamp01(shade);
                Color32 tint = new Color(shade, shade, shade, Mathf.Clamp01(alpha));
                var draws = Otanim.DrawsAt(which, seconds);
                for (int first = 0; first < draws.Length;)
                {
                    bool asScreen = file.Parts[draws[first].Part].Blend == Otanim.Blend.Screen;
                    int end = first + 1;
                    while (end < draws.Length && file.Parts[draws[end].Part].Blend == Otanim.Blend.Screen == asScreen) end++;
                    var run = RunAt(used++);
                    var box = run.rectTransform.rect;
                    // A footer is often a single picture. Restrict this to one draw: repeated
                    // parts in a one-frame loop can still ease toward the first occurrence.
                    bool reuse = false;
                    if (which.Frames.Length == 1 && draws.Length == 1)
                    {
                        reuse = previousStill == which && stillRect.Equals(box)
                            && stillTint.r == tint.r && stillTint.a == tint.a;
                        still = which;
                        stillRect = box;
                        stillTint = tint; // shade is the same in all three channels
                    }
                    if (!reuse)
                    {
                        run.vertices.Clear();
                        run.indices.Clear();
                        file.Sample(which, seconds, box, false, tint, run.vertices, run.indices, first, end - first);
                        run.SetVerticesDirty();
                    }
                    var owner = MaterialOwner != null && MaterialOwner.asset == asset ? MaterialOwner : this;
                    run.material = owner.MaterialFor(asScreen, file);
                    // Graphic.material dirties itself on a blend switch. The texture is ours.
                    if (!ReferenceEquals(run.picture, asset.texture))
                    {
                        run.picture = asset.texture;
                        run.SetMaterialDirty();
                    }
                    first = end;
                }
            }
            // Only the runs crossing the visible boundary need an activation change.
            for (int i = used; i < RunCount; i++) runs[i].gameObject.SetActive(false);
            RunCount = used;
        }

        Run RunAt(int index)
        {
            if (index < runs.Count)
            {
                if (index >= RunCount) runs[index].gameObject.SetActive(true);
                return runs[index];
            }
            while (runs.Count <= index)
            {
                var child = new GameObject("Run" + runs.Count, typeof(RectTransform), typeof(CanvasRenderer)) { hideFlags = HideFlags.DontSave };
                child.layer = gameObject.layer;
                var rect = (RectTransform)child.transform;
                rect.SetParent(transform, false);
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = rect.offsetMax = Vector2.zero;
                var run = child.AddComponent<Run>();
                run.raycastTarget = false;
                runs.Add(run);
            }
            return runs[index];
        }

        Material MaterialFor(bool asScreen, Otanim file)
        {
            ref var material = ref asScreen ? ref screen : ref normal;
            ref bool premultiplied = ref asScreen ? ref screenPremultiplied : ref normalPremultiplied;
            if (material == null)
            {
                if (shader == null) shader = Resources.Load<Shader>(DonLibrary.Root + "Otanim");
                material = new Material(shader) { hideFlags = HideFlags.DontSave };
                material.SetFloat("_DstBlend", (float)(asScreen ? BlendMode.OneMinusSrcColor : BlendMode.OneMinusSrcAlpha));
            }
            else if (premultiplied == file.Premultiplied) return material;
            premultiplied = file.Premultiplied;
            material.SetFloat("_Premultiplied", file.Premultiplied ? 1 : 0);
            return material;
        }

        void OnDestroy()
        {
            foreach (var material in new[] { normal, screen })
                if (material != null) { if (Application.isPlaying) Destroy(material); else DestroyImmediate(material); }
            foreach (var run in runs)
                if (run != null) { if (Application.isPlaying) Destroy(run.gameObject); else DestroyImmediate(run.gameObject); }
        }
    }
}
