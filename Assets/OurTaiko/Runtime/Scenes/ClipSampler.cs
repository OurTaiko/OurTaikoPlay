using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>
    /// Applies one AnimationClip at a time chosen by code, through a manually evaluated
    /// Playables graph (AnimationClip.SampleAnimation does not apply sprite keys). Views keep
    /// their own clocks (song time, real time, restarts) and call Sample every frame.
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(Animator))]
    public sealed class ClipSampler : MonoBehaviour
    {
        [Tooltip("The clip Sample plays; Play switches it, for example between variants.")]
        public AnimationClip clip;

        PlayableGraph graph;
        AnimationClipPlayable playable;
        AnimationClip bound;
        /// <summary>SampleOnce has put `bound` on its last frame.</summary>
        bool held;
        double heldFrom;
        /// <summary>The images below and the pack's sprite each is shown; null until a sample with a pack in use.</summary>
        Image[] images;
        Sprite[] shown;

        public static ClipSampler Attach(GameObject target, AnimationClip clip)
        {
            var sampler = target.AddComponent<ClipSampler>();
            sampler.clip = clip;
            return sampler;
        }

        /// <summary>
        /// Applies the clip at `seconds`. The graph is built on first use and the playable replaced
        /// when the clip has changed.
        /// </summary>
        public void Sample(double seconds)
        {
            if (clip == null) return;
            if (!graph.IsValid())
            {
                graph = PlayableGraph.Create(name + " Clip");
                graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                AnimationPlayableOutput.Create(graph, "Clip", GetComponent<Animator>());
                bound = null;
            }
            if (bound != clip)
            {
                if (playable.IsValid()) playable.Destroy();
                playable = AnimationClipPlayable.Create(graph, clip);
                graph.GetOutput(0).SetSourcePlayable(playable);
                bound = clip;
            }
            held = false;
            playable.SetTime(seconds);
            graph.Evaluate();
            if (Application.isPlaying && Skin.Active) ShowSkin();
        }

        /// <summary>
        /// A clip's sprite keys name the game's own sprites and write them on every sample. Each
        /// Image below is shown the pack's sprite for the one it was given, through overrideSprite,
        /// which a clip does not write.
        /// </summary>
        void ShowSkin()
        {
            if (images == null)
            {
                images = GetComponentsInChildren<Image>(true);
                shown = new Sprite[images.Length];
            }
            for (int i = 0; i < images.Length; i++)
            {
                var image = images[i];
                if (image == null) continue;
                var given = image.sprite;
                var skinned = Skin.Resolve(given);
                if (ReferenceEquals(skinned, given)) skinned = null;
                if (ReferenceEquals(skinned, shown[i])) continue;
                image.overrideSprite = skinned;
                shown[i] = skinned;
            }
        }

        /// <summary>Takes back what ShowSkin gave: the images are found again on the next sample.</summary>
        void ForgetSkin()
        {
            if (images == null) return;
            for (int i = 0; i < images.Length; i++)
                if (images[i] != null && shown[i] != null) images[i].overrideSprite = null;
            images = null;
            shown = null;
        }

        void OnTransformChildrenChanged() => ForgetSkin();

        /// <summary>
        /// Plays the clip once: `elapsed` seconds into it, and its last frame from its end on. The last
        /// frame is applied once and not again until the clip restarts or is another one (an effect
        /// that is over costs no graph evaluation), so nothing else may write what the clip writes.
        /// </summary>
        public void SampleOnce(double elapsed)
        {
            if (clip == null) return;
            if (held && ReferenceEquals(bound, clip) && elapsed >= heldFrom)
            {
                // The view may have given its images other sprites meanwhile.
                if (Application.isPlaying && Skin.Active) ShowSkin();
                return;
            }
            double length = clip.length;
            Sample(System.Math.Min(elapsed, length));
            held = elapsed >= length;
            heldFrom = length;
        }

        /// <summary>A looping clip on a clock that may start below zero (held on its first frame until then).</summary>
        public void SampleLoop(double seconds)
        {
            if (clip == null) return;
            double length = clip.length;
            Sample(length > 0 ? System.Math.Max(0, seconds) % length : 0);
        }

        /// <summary>Switches to another clip (a variant) and samples it.</summary>
        public void Play(AnimationClip next, double seconds)
        {
            clip = next;
            Sample(seconds);
        }

        void OnDisable()
        {
            if (graph.IsValid()) graph.Destroy();
            bound = null;
            held = false;
        }
    }
}
