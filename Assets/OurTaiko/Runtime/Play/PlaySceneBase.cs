using UnityEngine;

namespace OurTaiko
{
    // What a PlayerLane needs from the scene that drives it: the note and judgment art, the drum
    // and pop sounds, the shared kusudama, and the play clock. PlayScene (single, double, practice)
    // and Play.Dan (段位道場) derive from it; each keeps its own clock, music and flow.
    public abstract class PlaySceneBase : MonoBehaviour
    {
        [Tooltip("1P's lane: the LaneViews on NoteLane. DoublePlayScene's 2P is PlayScene.secondLane.")]
        public LaneViews firstLane;
        public AudioSource music, hitAudio;
        public AudioClip don, ka, balloonPop, kusudamaPop;
        [Tooltip("Played on top of the drum when an Ad-Lib is hit (OpenTaiko's Adlib sound). Left empty until we have our own.")]
        public AudioClip adLibHit;
        [Tooltip("Played on top of the drum when a mine is hit (OpenTaiko's bomb sound). Left empty until we have our own.")]
        public AudioClip mineHit;
        public HitSoundLibrary hitSounds;
        public Sprite[] laneDifficultySprites;
        public Sprite[] noteSprites;
        [Tooltip("Nijiiro second face, indexed by NoteKind like noteSprites: the open mouth of a small note, the closed mouth of a big one. Notes open and close together every eighth note from 10 combo, every sixteenth from 50.")]
        public Sprite[] alternateNoteSprites;
        [Tooltip("Nijiiro angry face, indexed by NoteKind; alternates with the closed face every sixteenth from 100 combo. Empty where the art has none (the open mouth is used).")]
        public Sprite[] angryNoteSprites;
        public Sprite[] rollBodySprites, rollTailSprites;
        public Sprite balloonTailSprite;
        public Sprite[] mojiSprites;
        public Sprite mojiRollSprite;
        public Sprite[] judgmentSprites;
        [Tooltip("手つなぎ (OpenTaiko's A and B, PartnerNotes): the hand-holding big don and big ka, open, closed and missed, and the arm, swinging and letting go (notes_atlas PartnerDon0-2, PartnerKa0-2, PartnerArm0-2). Only Play.Double draws them (two seats); empty elsewhere.")]
        public Sprite[] partnerDonSprites, partnerKaSprites, partnerArmSprites;
        [Tooltip("The kusudama ball over the whole screen, shared by both seats.")]
        public KusudamaView kusudama;

        // The chart time judgments and effects use this frame, in seconds.
        internal abstract double ChartTimeNow { get; }
        // The chart time a press of this frame is judged at: where the chart was at `inputTime`
        // (InputPress.Time, with the input delay it waited).
        internal abstract double ChartTimeAt(double inputTime);
        internal abstract double JudgeOffset { get; }
        internal abstract bool AcceptsHits { get; }
        // Chart seconds per real second (practice speed).
        internal virtual double ClockRate => 1;
        // The lane backgrounds' opacity under the background movie (BackgroundMovieView.LaneAlpha;
        // 1 without one). #LANE_ALPHA is multiplied by it.
        internal virtual float MovieLaneAlpha => 1;
        // A drumroll of this seat was hit (the backdrop throws its drumroll effect).
        internal virtual void StageJudged(int seat, bool missed, double bpm) { }
        internal virtual void DrumrollHit(int seat) { }

        // The song's lyrics over the screen (its LYRICS files; Settings > Display > Lyrics), made
        // with the first song that has some; null before that.
        public LyricsView Lyrics { get; private set; }

        // Reads a song's lyric files; after: the last lane, which the lyrics are drawn above.
        protected void LoadLyrics(SongDefinition song, Transform after)
        {
            var track = SettingManager.EnsureInstance().Settings.display.lyrics ? LyricFile.Load(song.lyrics ?? System.Array.Empty<LyricSource>()) : null;
            if (track == null) { if (Lyrics != null) Lyrics.Clear(); return; }
            if (Lyrics == null) Lyrics = LyricsView.Create(after);
            Lyrics.Load(track);
        }

        // songTime: the music's position (SongTime), which the files' times count on.
        protected void ShowLyrics(double songTime)
        {
            if (Lyrics != null) Lyrics.Show(songTime);
        }
    }
}
