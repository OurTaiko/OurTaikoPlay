using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// The native playback of one AudioSource: a main sound (a song, or the source's clip), prepared
    /// tracks and one-shot effects, at the source's authored volume under the player's volume settings.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AudioBus : MonoBehaviour
    {
        AudioSource source;
        AudioEngine engine;
        SettingManager settings;
        float authoredVolume, fade = 1, level = 1;
        public AudioGroup Group { get; private set; } = AudioGroup.Effects;
        readonly Dictionary<AudioClip, AudioGroup> effectGroups = new();
        public float MainOutputVolume => main?.OutputVolume ?? 0;
        float Volume(AudioGroup group) => source.mute ? 0 : authoredVolume * level * settings.Settings.audio.volume.Gain(group);
        /// <summary>The main sound's own fade (a play's music under its ending), over its group's volume.</summary>
        float MainVolume => Volume(Group) * fade;
        public float Fade => fade;
        public void SetFade(float value) { fade = Math.Max(0, Math.Min(1, value)); main?.SetVolume(MainVolume); }
        /// <summary>How loud all of this bus is, over its authored volume: the share of it that is heard from where the player is.</summary>
        public float Level => level;
        public void SetLevel(float value)
        {
            value = Math.Max(0, Math.Min(1, value));
            if (value == level) return;
            level = value;
            ApplyVolumes(settings.Settings);
        }
        public void SetGroup(AudioGroup group) { Group = group; ApplyVolumes(settings.Settings); }
        void ApplyVolumes(GameSettings unused)
        {
            if (engine == null || source == null) return;
            Balance();
            main?.SetVolume(MainVolume);
            foreach (var pair in tracks) pair.Value.SetVolume(Volume(Group));
            foreach (var pair in effects) pair.Value.SetVolume(Volume(effectGroups.TryGetValue(pair.Key, out var group) ? group : Group));
        }
        /// <summary>
        /// Applies the loudness setting to the main sound. Song audio is measured when decoded; whether
        /// its gain balances loudness is the player's choice.
        /// </summary>
        void Balance() { if (main != null) main.BalanceLoudness = settings.Settings.audio.balanceLoudness; }
        readonly Dictionary<AudioClip, NativeAudioSample> tracks = new();
        readonly Dictionary<AudioClip, NativeAudioSample> effects = new();
        NativeAudioSample main;
        AudioClip mainClip;
        SongDefinition song;
        double seek, scheduledAt;
        bool pending;
        public int PreparedEffects => effects.Count;
        /// <summary>One-shots that started playing on this bus (tests count these instead of racing a short clip's end).</summary>
        public int EffectPlays { get; private set; }
        public static int LiveNativeStreams => NativeAudioSample.LiveStreams;
        public double Length => main?.Length ?? 0;
        /// <summary>
        /// The part of the main sound that repeats when it loops (NativeAudioSample); the whole of it
        /// where the file names none.
        /// </summary>
        public double LoopStart => main?.LoopStart ?? 0;
        public double LoopEnd => main?.LoopEnd ?? Length;
        public int ActiveVoices
        {
            get { int n = pending || main?.Playing == true ? 1 : 0; foreach (var sample in effects.Values) if (sample.Playing) n++; return n; }
        }
        public bool IsPlaying => ActiveVoices > 0;
        public double Position => pending ? seek : main?.Position ?? seek;
        /// <summary>
        /// The main sound's position for a clock to follow while it plays: the one heard, or the one sent
        /// to the device, as the player's clock setting says (AudioOptions.clock); null while nothing
        /// plays, or while its download is behind. BassSimple gives the heard position, and the sent one is a
        /// latency on; a mixed output is asked for either (NativeAudioSample.MixedPosition).
        /// </summary>
        /// <param name="rate">Track seconds a real second, for the latency added on BassSimple.</param>
        public double? ClockPosition(double rate)
        {
            if (pending || main == null || main.IsWaiting) return null;
            if (engine.Backend != AudioBackend.BassSimple)
                return main.MixedPosition(settings.Settings.audio.HeardClock(engine.Backend) ? engine.MixerDelay : 0);
            return main.Playing ? main.Position + engine.Timing.PositionLead * rate : (double?)null;
        }
        internal static AudioBus Get(AudioSource source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            var bus = source.GetComponent<AudioBus>() ?? source.gameObject.AddComponent<AudioBus>();
            if (bus.source == null)
            {
                bus.source = source; bus.authoredVolume = source.volume;
                bus.settings = SettingManager.EnsureInstance();
                bus.settings.Changed += bus.ApplyVolumes;
            }
            bus.engine = AudioEngine.EnsureInstance();
            source.playOnAwake = false;
            return bus;
        }
        void ReleaseMain()
        {
            pending = false;
            main?.Stop();
            if (main != null && (mainClip == null || !tracks.ContainsKey(mainClip))) main.Dispose();
            main = null; mainClip = null; song = null;
        }
        /// <summary>
        /// Makes a song the main sound, in the Track group at full fade: the audio the song already
        /// prepared, else decoded here from its file or its clip.
        /// </summary>
        public void SetSong(SongDefinition value, bool gameplay = true)
        {
            ReleaseMain(); song = value; source.clip = value.music; fade = 1; SetGroup(AudioGroup.Track);
            if (!engine.Available) return;
            // Only this layer prepares a song's audio, so what the song holds is a NativeAudioSample.
            main = (NativeAudioSample)value.TakePreparedAudio();
            if (main == null)
            {
                byte[] bytes = !string.IsNullOrEmpty(value.audioPath) ? File.ReadAllBytes(value.audioPath)
                    : value.music != null ? AudioAssetCatalog.Read(value.music) : null;
                if (bytes != null) main = new NativeAudioSample(bytes, engine, true, gameplay, level: value.ServedLevel);
            }
            Balance();
        }
        public void PrepareMain()
        {
            if (!engine.Available || song != null || source.clip == null || mainClip == source.clip) return;
            ReleaseMain(); mainClip = source.clip;
            if (!tracks.TryGetValue(mainClip, out main)) main = new NativeAudioSample(AudioAssetCatalog.Read(mainClip), engine, false);
        }
        public void PrepareTracks(params AudioClip[] clips)
        {
            if (!engine.Available || clips == null) return;
            foreach (var clip in clips)
                if (clip != null && !tracks.ContainsKey(clip)) tracks.Add(clip, new NativeAudioSample(AudioAssetCatalog.Read(clip), engine, false));
        }
        public void PrepareEffects(params AudioClip[] clips)
        {
            if (!engine.Available || clips == null) return;
            foreach (var clip in clips)
                if (clip != null && !effects.ContainsKey(clip)) effects.Add(clip, new NativeAudioSample(AudioAssetCatalog.Read(clip), engine, false));
        }
        /// <summary>Starts the main sound once the audio clock (GameTimeline.AudioNow) reaches `at`; now without one.</summary>
        public void Play(double? at = null)
        {
            PrepareMain();
            if (main == null) return;
            scheduledAt = at ?? GameTimeline.AudioNow; pending = true;
            Update();
        }
        /// <summary>
        /// Starts the main sound now with `seconds` of silence before it, in one stream: the position
        /// set by Seek is heard exactly that long from now, and Position counts up to it meanwhile, so
        /// a clock can be set on the audio before the music is heard. False (and nothing played) where
        /// the sound cannot do that: only a song played by BassSimple can.
        /// </summary>
        public bool PlayAfter(double seconds)
        {
            PrepareMain();
            if (main == null || !main.CanLeadIn || seconds <= 0) return false;
            pending = false;
            main.Play(MainVolume, source.loop, seek, source.pitch, seconds);
            return true;
        }
        void Update()
        {
            // Like MajdataPlay's game clock, trigger native playback when the countdown expires.
            if (!pending || GameTimeline.AudioNow < scheduledAt) return;
            pending = false;
            main.Play(MainVolume, source.loop, seek, source.pitch);
        }
        public void OneShot(AudioClip clip, AudioGroup? group = null)
        {
            if (clip == null) return;
            var selected = group ?? Group;
            PrepareEffects(clip);
            if (!effects.ContainsKey(clip)) return;
            // MajdataPlay rewinds the existing sample; it does not allocate overlapping voices.
            effectGroups[clip] = selected;
            effects[clip].Play(Volume(selected), false);
            if (effects[clip].Playing) EffectPlays++;
        }
        public void Seek(double seconds)
        {
            seek = Math.Max(0, seconds);
        }
        /// <summary>
        /// Whether the main sound would be heard at once if it were played from a place: one that is still being
        /// downloaded is got ready there, and this is to be asked again.
        /// </summary>
        public bool IsReady(double seconds) => main == null || main.Prepare(Math.Max(0, seconds));
        /// <summary>The main sound's download has broken off.</summary>
        public bool HasFailed => main?.HasFailed == true;
        public void Stop()
        {
            pending = false; seek = 0; source?.Stop(); main?.Stop();
            foreach (var sample in effects.Values) sample.Stop();
        }
        /// <summary>Stops the main sound where it is, so the next Play resumes from there.</summary>
        public void Pause()
        {
            double at = Math.Max(0, Position); Stop(); seek = at;
        }
        public void Release()
        {
            ReleaseMain();
            foreach (var sample in effects.Values) sample.Dispose();
            foreach (var sample in tracks.Values) sample.Dispose();
            effects.Clear(); tracks.Clear(); effectGroups.Clear();
        }
        void OnDisable() => Stop();
        void OnDestroy()
        {
            if (settings != null) settings.Changed -= ApplyVolumes;
            Release();
        }
    }

    /// <summary>AudioSource extensions that play through the source's AudioBus.</summary>
    public static class AudioPlayback
    {
        public static void SetAudioGroup(this AudioSource source, AudioGroup group) { if (source != null) AudioBus.Get(source).SetGroup(group); }
        public static void SetAudioSong(this AudioSource source, SongDefinition song, bool gameplay = true) => AudioBus.Get(source).SetSong(song, gameplay);
        public static double AudioLength(this AudioSource source) => AudioBus.Get(source).Length;
        public static void PlayAudio(this AudioSource source) => AudioBus.Get(source).Play();
        public static bool PlayAudioAfter(this AudioSource source, double seconds) => AudioBus.Get(source).PlayAfter(seconds);
        public static void SetAudioFade(this AudioSource source, float fade) => AudioBus.Get(source).SetFade(fade);
        public static void SetAudioLevel(this AudioSource source, float level) => AudioBus.Get(source).SetLevel(level);
        public static float AudioFade(this AudioSource source) => AudioBus.Get(source).Fade;
        public static void PlayAudioScheduled(this AudioSource source, double clockTime) => AudioBus.Get(source).Play(clockTime);
        public static void PlayAudioOneShot(this AudioSource source, AudioClip clip, AudioGroup? group = null) => AudioBus.Get(source).OneShot(clip, group);
        public static void StopAudio(this AudioSource source)
        {
            if (source == null) return;
            var bus = source.GetComponent<AudioBus>();
            if (bus != null) bus.Stop(); else source.Stop();
        }
        /// <summary>Stops the source and lets go of every sound decoded for it; what is played next is decoded again. One that is destroyed has let go already.</summary>
        public static void ReleaseAudio(this AudioSource source)
        {
            if (source == null) return;
            source.StopAudio();
            source.GetComponent<AudioBus>()?.Release();
        }
        public static void PauseAudio(this AudioSource source) { if (source != null) AudioBus.Get(source).Pause(); }
        public static bool IsAudioPlaying(this AudioSource source) => source != null && AudioBus.Get(source).IsPlaying;
        public static double AudioPosition(this AudioSource source) => AudioBus.Get(source).Position;
        public static double? AudioClockPosition(this AudioSource source, double rate) => AudioBus.Get(source).ClockPosition(rate);
        public static void SeekAudio(this AudioSource source, double seconds) => AudioBus.Get(source).Seek(seconds);
        public static bool IsAudioReady(this AudioSource source, double seconds) => AudioBus.Get(source).IsReady(seconds);
        public static bool HasAudioFailed(this AudioSource source) => AudioBus.Get(source).HasFailed;
        public static void PrepareAudio(this AudioSource source) => AudioBus.Get(source).PrepareMain();
        public static void PrepareAudioTracks(this AudioSource source, params AudioClip[] clips) => AudioBus.Get(source).PrepareTracks(clips);
        public static void PrepareAudioEffects(this AudioSource source, params AudioClip[] clips) => AudioBus.Get(source).PrepareEffects(clips);
    }
}
