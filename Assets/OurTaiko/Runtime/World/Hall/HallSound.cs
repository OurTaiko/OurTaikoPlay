using UnityEngine;

namespace OurTaiko.World
{
    /// <summary>The cues of what happens to the player in the hall.</summary>
    public sealed class HallSound : MonoBehaviour
    {
        /// <summary>Up to the drums and down again, the player's turn, and somebody asking them along.</summary>
        public enum Cue { Seat, Stand, Turn, Invite }

        public AudioSource cues;
        public AudioClip seat, stand, turn, invite;
        /// <summary>The sound played last, for tests.</summary>
        public AudioClip Last { get; private set; }

        public void Open(params AudioClip[] others)
        {
            cues.SetAudioGroup(AudioGroup.Effects);
            cues.PrepareAudioEffects(seat, stand, turn, invite);
            cues.PrepareAudioEffects(others);
        }

        public void Play(Cue cue) => Play(cue switch { Cue.Seat => seat, Cue.Stand => stand, Cue.Turn => turn, _ => invite });

        public void Play(AudioClip clip)
        {
            if (clip == null) return;
            Last = clip;
            cues.PlayAudioOneShot(clip);
        }
    }
}
