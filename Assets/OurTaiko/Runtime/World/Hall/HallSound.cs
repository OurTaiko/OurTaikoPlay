using UnityEngine;

namespace OurTaiko.World
{
    /// <summary>What is heard in the hall: the room, low and all the time, and the cues of what happens to the player.</summary>
    public sealed class HallSound : MonoBehaviour
    {
        /// <summary>Up to the drums and down again, the player's turn, and somebody asking them along.</summary>
        public enum Cue { Seat, Stand, Turn, Invite }

        public AudioSource room, cues;
        public AudioClip ambience, seat, stand, turn, invite;
        /// <summary>The sound played last, for tests.</summary>
        public AudioClip Last { get; private set; }

        public void Open(params AudioClip[] others)
        {
            cues.SetAudioGroup(AudioGroup.Effects);
            cues.PrepareAudioEffects(seat, stand, turn, invite);
            cues.PrepareAudioEffects(others);
            room.SetAudioGroup(AudioGroup.Bgm);
            room.clip = ambience; room.loop = true;
            room.PlayAudio();
        }

        public void Play(Cue cue) => Play(cue switch { Cue.Seat => seat, Cue.Stand => stand, Cue.Turn => turn, _ => invite });

        public void Play(AudioClip clip)
        {
            if (clip == null) return;
            Last = clip;
            cues.PlayAudioOneShot(clip);
        }

        /// <summary>How much of the room is heard: less of it while a play is watched, whose music it would be in the way of.</summary>
        public void SetRoom(float share) => room.volume = share;

        /// <summary>The hall is left: the room is no longer heard.</summary>
        public void Hush() => room.StopAudio();
    }
}
