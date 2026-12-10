using OurTaiko.Chara;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// One of the backdrop's dancers. Its "rig" clip is its whole timeline at DancerTroupe.BeatFrames
    /// frames per second, drawn where it stands on the stage: the way in, the looped dance and the
    /// way out. The troupe picks the frame; this only draws it.
    /// </summary>
    [RequireComponent(typeof(OtanimView))]
    public sealed class DancerView : MonoBehaviour
    {
        public const string RigClip = "rig";

        public int Frame { get; private set; } = int.MinValue;
        /// <summary>How many frames the rig has; 0 without a file.</summary>
        public int Frames => View.File?.Find(RigClip)?.Frames.Length ?? 0;
        OtanimView view;

        public OtanimView View => view != null ? view : view = GetComponent<OtanimView>();

        /// <summary>This dancer's file; null takes it off the stage.</summary>
        public void Use(OtanimAsset file)
        {
            View.Use(file, RigClip);
            Frame = int.MinValue;
            Show(-1);
        }

        /// <summary>Draws a rig frame, or nothing for -1 while off stage.</summary>
        public void Show(int frame)
        {
            if (frame == Frame) return;
            Frame = frame;
            // Mid-frame, clear of float rounding. The rig's frames are pictures, each on a part of
            // its own, so none is eased into the next.
            View.Show(frame < 0 ? null : View.Clip, (frame + 0.5) / DancerTroupe.BeatFrames);
        }
    }
}
