using System;
using System.Threading;
using System.Threading.Tasks;

namespace OurTaiko
{
    /// <summary>
    /// Decodes a song off the main thread for a coroutine to wait on. Whoever calls Take owns the
    /// sample; Dispose releases a decode nobody took, now or once it completes, so a cancelled
    /// scene or a stale preview never leaks native audio.
    /// </summary>
    public sealed class BackgroundAudioDecode : IDisposable
    {
        readonly Task<NativeAudioSample> task;
        readonly IEncodedAudio file;
        bool taken;

        /// <summary>The engine generation the decode belongs to; a device change since makes it stale.</summary>
        public int Generation { get; }
        public bool IsDone => task.IsCompleted;
        public bool Succeeded => task.IsCompletedSuccessfully;
        public Exception Error => task.Exception?.GetBaseException();

        /// <summary>
        /// `read` runs on the worker too, so a file read does not block the frame. `onsets`: the
        /// sample carries its onsets for AutoOffset (NativeAudioSample.Onsets). `level`: the song's
        /// level as its server gives it; null measures the file.
        /// </summary>
        public BackgroundAudioDecode(Func<byte[]> read, AudioEngine engine, bool speedChange, CancellationToken cancel = default, bool onsets = false,
            AudioLevel? level = null)
        {
            int generation = Generation = engine.Generation;
            task = Task.Run(() => new NativeAudioSample(read(), engine, true, speedChange, generation, onsets, level), cancel);
        }

        /// <summary>Opens a song as it is downloaded, on a thread that may wait for its first bytes. The file goes with the sample.</summary>
        public BackgroundAudioDecode(IEncodedAudio file, AudioEngine engine, AudioLevel level)
        {
            this.file = file;
            int generation = Generation = engine.Generation;
            task = Task.Factory.StartNew(() => new NativeAudioSample(file, engine, level, generation), CancellationToken.None,
                TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }

        public NativeAudioSample Take()
        {
            taken = true;
            return task.Result;
        }

        public void Dispose()
        {
            if (taken) return;
            taken = true;
            file?.Dispose();
            _ = task.ContinueWith(t => { if (t.IsCompletedSuccessfully) t.Result.Dispose(); });
        }
    }
}
