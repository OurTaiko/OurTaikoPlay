using System;
using System.Collections;
using System.Threading;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// Song select's preview: the selected song's audio on its own AudioSource. Play starts loading
    /// in the host's coroutine; Stop (any selection change) cancels a load in flight and stops it.
    /// While the preview sounds, the selection BGM is paused (issue #44); the preview fades out at
    /// its end and fades in again from its start, and the BGM resumes only once the preview stops.
    /// </summary>
    public sealed class SongPreview
    {
        public const double FadeOutSeconds = 1, FadeInSeconds = 1;
        /// <summary>How long an online preview is when its server names no end, in seconds.</summary>
        const double DemoSeconds = 15;
        /// <summary>How close to the end counts as the end, in seconds.</summary>
        const double EndSlack = 0.05;
        readonly MonoBehaviour host;
        readonly AudioSource source, bgm;
        bool bgmPaused;
        int generation;
        CancellationTokenSource cancellation;
        /// <summary>The stand-in that holds an online song's audio.</summary>
        SongDefinition onlineSong;

        /// <summary>Play was asked for the current selection (it may still be loading).</summary>
        public bool Started { get; private set; }

        public SongPreview(MonoBehaviour host, AudioSource source, AudioSource bgm = null)
        {
            this.host = host; this.source = source; this.bgm = bgm;
        }

        /// <summary>Starts loading the song's preview; a local song's starts at `demoStart` seconds, a server's where the server says.</summary>
        public void Play(SongDefinition song, double demoStart)
        {
            Started = true;
            host.StartCoroutine(Load(song, demoStart, ++generation));
        }

        /// <summary>Selection changes stop the preview; the selection BGM resumes where it was paused.</summary>
        public void Stop()
        {
            cancellation?.Cancel();
            generation++;
            ReleaseOnlineSong();
            if (!Started) return;
            Started = false;
            source.StopAudio();
            ResumeBgm();
        }

        void PauseBgm()
        {
            if (bgm == null || bgmPaused || !bgm.IsAudioPlaying()) return;
            bgm.PauseAudio(); bgmPaused = true;
        }

        void ResumeBgm()
        {
            if (!bgmPaused) return;
            bgmPaused = false;
            if (bgm != null && host != null && host.isActiveAndEnabled) bgm.PlayAudio();
        }

        void ReleaseOnlineSong()
        {
            if (onlineSong == null) return;
            if (source != null) source.GetComponent<AudioBus>()?.Release();
            if (source != null) source.clip = null;
            UnityEngine.Object.Destroy(onlineSong); onlineSong = null;
        }

        /// <summary>
        /// Runs while this play is current: fades the preview out over its last second, then
        /// restarts it from its start under a fade-in. The BGM never sounds in between, but takes over
        /// from a preview whose download breaks off.
        /// </summary>
        IEnumerator Loop(double start, double end, int generation)
        {
            double restartedAt = -1;
            while (generation == this.generation)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (end <= start) { yield return null; continue; }
                if (restartedAt >= 0 && now - restartedAt < FadeInSeconds)
                    source.SetAudioFade((float)((now - restartedAt) / FadeInSeconds));
                else
                {
                    double remaining = end - source.AudioPosition();
                    if (remaining <= EndSlack || !source.IsAudioPlaying())
                    {
                        if (source.HasAudioFailed()) { source.StopAudio(); ResumeBgm(); yield break; }
                        source.SetAudioFade(0);
                        source.SeekAudio(start);
                        source.PlayAudio();
                        restartedAt = now;
                    }
                    else source.SetAudioFade((float)Math.Min(1, remaining / FadeOutSeconds));
                }
                yield return null;
            }
        }

        /// <summary>
        /// Loads the preview and plays it in a loop, unless the selection has changed by then.
        /// An online song's audio is played as it is downloaded (OnlineClient.OpenAudioAsync), over the part its
        /// server names, at the level the server gives; a local song decodes and measures its own audio
        /// and plays from DEMOSTART on.
        /// </summary>
        IEnumerator Load(SongDefinition song, double demoStart, int generation)
        {
            var engine = AudioEngine.EnsureInstance();
            var online = Online.OnlineManager.Instance;
            bool remote = online?.IsOnline(song) == true;
            if (!remote && !engine.Available) yield break;
            var cancellation = this.cancellation = new CancellationTokenSource();
            Online.SongAudio audio = null;
            bool Stale() => generation != this.generation || cancellation.IsCancellationRequested;
            try
            {
                Func<BackgroundAudioDecode> open;
                double demoEnd = double.PositiveInfinity;
                if (remote)
                {
                    var chart = online.ChartOf(song);
                    demoStart = chart.DemoStart;
                    demoEnd = chart.DemoEnd > demoStart ? chart.DemoEnd : demoStart + DemoSeconds;
                    var download = online.Client.OpenAudioAsync(chart, demoStart, cancellation.Token);
                    while (!download.IsCompleted) yield return null;
                    if (download.IsCompletedSuccessfully) audio = download.Result;
                    if (Stale()) yield break;
                    if (!download.IsCompletedSuccessfully)
                    {
                        Log.Warn("Preview", "Online preview: " + download.Exception?.GetBaseException().Message);
                        yield break;
                    }
                    open = () => audio.Open(engine);
                }
                else
                {
                    byte[] bytes = null;
                    Exception readError = null;
                    try { if (string.IsNullOrEmpty(song.audioPath)) bytes = AudioAssetCatalog.Read(song.music); }
                    catch (Exception error) { readError = error; }
                    if (readError != null) { Log.Warn("Preview", "Preview audio: " + readError.Message); Stop(); yield break; }
                    string path = song.audioPath;
                    open = () => new BackgroundAudioDecode(() => bytes ?? System.IO.File.ReadAllBytes(path), engine, false, cancellation.Token);
                }
                if (!engine.Available) yield break;
                using (var decode = open())
                {
                    while (!decode.IsDone) yield return null;
                    if (Stale()) yield break;
                    if (!decode.Succeeded)
                    {
                        Log.Warn("Preview", "Preview audio: " + decode.Error?.Message);
                        if (!remote) Stop();
                        yield break;
                    }
                    if (remote && engine.Generation != decode.Generation) yield break;
                    var target = song;
                    if (remote)
                    {
                        ReleaseOnlineSong();
                        target = onlineSong = ScriptableObject.CreateInstance<SongDefinition>();
                        onlineSong.hideFlags = HideFlags.DontSave;
                    }
                    target.SetPreparedAudio(decode.Take());
                    source.SetAudioSong(target, false);
                    double start = Math.Clamp(demoStart, 0, Math.Max(0, source.AudioLength() - 0.1));
                    while (!source.IsAudioReady(start))
                    {
                        yield return null;
                        if (Stale()) yield break;
                    }
                    source.SeekAudio(start);
                    source.PlayAudio();
                    PauseBgm();
                    yield return Loop(start, Math.Min(demoEnd, source.AudioLength()), generation);
                }
            }
            finally
            {
                cancellation.Cancel();
                audio?.Dispose();
                if (this.cancellation == cancellation) this.cancellation = null;
                cancellation.Dispose();
            }
        }
    }
}
