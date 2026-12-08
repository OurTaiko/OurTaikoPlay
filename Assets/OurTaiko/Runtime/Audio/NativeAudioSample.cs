using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using ManagedBass;
using ManagedBass.Aac;
using ManagedBass.Opus;
using ManagedBass.Fx;
using ManagedBass.Mix;
using OurTaiko.Offset;

namespace OurTaiko
{
    // Port of TeamMajdata's BassHelper, BassSimpleAudioSample and BassAudioSample.
    // Owns the encoded file, never an AudioClip-derived PCM copy.
    // A file may name the part that repeats when it is played looping, as music with a lead-in does:
    // the Vorbis comments LOOPSTART and LOOPLENGTH, in samples (the convention of RPG Maker and
    // others). Looping then plays the lead-in once and goes round [LOOPSTART, LOOPSTART + LOOPLENGTH)
    // without a gap; a file without them goes round whole.
    public sealed class NativeAudioSample : IPreparedAudio
    {
        static readonly HashSet<NativeAudioSample> samples = new();
        public bool IsDisposed { get; private set; }
        internal static void ReleaseAll()
        {
            lock (AudioEngine.DeviceLock)
                foreach (var sample in new List<NativeAudioSample>(samples)) sample.Dispose();
        }
        static int liveStreams;
        public static int LiveStreams => System.Threading.Volatile.Read(ref liveStreams);
        public int EncodedBytes { get; private set; }
        public double Length { get; private set; }
        // What the decode measured (Unmeasured unless normalize); a caller may put a better
        // measurement of the same song here (an online preview takes its full song's, AudioLevelStore).
        public AudioLevel Level { get; set; } = AudioLevel.Unmeasured;
        // Set from the player's setting (AudioOptions.balanceLoudness) by the bus that plays it.
        public bool BalanceLoudness { get; set; }
        public float Gain => Level.Gain(BalanceLoudness);
        public string Format { get; private set; }
        // The track's onsets (OTOffset), for measuring a chart's OFFSET against it (AutoOffset);
        // null unless the decode was asked for them, or when the track is too short to have any.
        public OnsetEnvelope Onsets { get; private set; }
        GCHandle data;
        int stream, decode, resampler;
        // A song played by BassSimple (speedChange, not mixed) goes through a mixer of its own, in the
        // song's own format, so the track can enter it a set time after it starts: silence before the
        // music in one stream, exact to the sample (Play's lead-in). `lead` and `from` are that
        // silence and the track position it leads to, in seconds, while it plays.
        int output;
        double lead, from, leadSpeed = 1;
        bool Leads => output != 0;
        // Whether Play can put silence before the track.
        public bool CanLeadIn => !disposed && Leads;
        // The repeating part in bytes of `stream` (LoopEnd 0: the whole file) and the sync that turns it.
        long loopStart, loopEnd;
        readonly int[] loopSyncs = new int[2];
        // Whether the file names the part it repeats (LOOPSTART / LOOPLENGTH).
        public bool NamesLoopPart => loopEnd > 0;
        public double LoopStart => disposed || loopEnd == 0 ? 0 : Bass.ChannelBytes2Seconds(stream, loopStart);
        public double LoopEnd => disposed || loopEnd == 0 ? Length : Bass.ChannelBytes2Seconds(stream, loopEnd);
        readonly bool mixed;
        bool disposed => IsDisposed;
        readonly bool speedChange;
        public bool Playing => !disposed && Bass.ChannelIsActive(Leads ? output : stream) == PlaybackState.Playing
            && (!mixed || !BassMix.ChannelHasFlag(stream, BassFlags.MixerChanPause));
        // The track position heard; before the track, in its lead-in, less than where it starts.
        public double Position
        {
            get
            {
                if (disposed) return 0;
                if (!Leads) return Bass.ChannelBytes2Seconds(stream, Bass.ChannelGetPosition(stream));
                double heard = Bass.ChannelBytes2Seconds(output, Bass.ChannelGetPosition(output));
                if (heard < lead) return from - (lead - heard) * leadSpeed;
                long position = BassMix.ChannelGetPosition(stream);
                return position < 0 ? from : Bass.ChannelBytes2Seconds(stream, position);
            }
        }
        static int Open(IntPtr address, long size, BassFlags flags)
        {
            int handle = Bass.CreateStream(address, 0, size, flags);
            if (handle == 0 && Bass.LastError == Errors.FileFormat)
                handle = BassOpus.CreateStream(address, 0, size, flags);
#if UNITY_ANDROID || UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX || UNITY_EDITOR_WIN || UNITY_EDITOR_LINUX
            if (handle == 0 && Bass.LastError == Errors.FileFormat)
                handle = BassAac.CreateStream(address, 0, size, flags);
#endif
            if (handle == 0) throw new InvalidOperationException("BASS decode: " + Bass.LastError);
            System.Threading.Interlocked.Increment(ref liveStreams);
            return handle;
        }
        static void Check(bool success, string action)
        {
            if (!success) throw new InvalidOperationException(action + ": " + Bass.LastError);
        }
        public NativeAudioSample(byte[] encoded, AudioEngine engine, bool normalize = true, bool speedChange = false, int? generation = null,
            bool onsets = false)
        {
            float[] onsetPcm = null;
            int onsetSamples = 0;
            lock (AudioEngine.DeviceLock)
            {
                if ((generation.HasValue && generation != engine.Generation) || !engine.Available)
                    throw new OperationCanceledException("Audio output changed during preparation");
                if (encoded == null || encoded.Length == 0) throw new ArgumentException("Empty audio file");
                mixed = engine.Backend == AudioBackend.BassWASAPI || engine.Backend == AudioBackend.BassASIO;
                this.speedChange = speedChange;
                EncodedBytes = encoded.Length;
                data = GCHandle.Alloc(encoded, GCHandleType.Pinned);
                try
                {
                    decode = Open(data.AddrOfPinnedObject(), encoded.LongLength, BassFlags.Decode | BassFlags.Prescan | BassFlags.AsyncFile);
                    Format = Bass.ChannelGetInfo(decode).ChannelType.ToString();
                    if (normalize) Level = Measure(data.AddrOfPinnedObject(), encoded.LongLength);
                    if (onsets) onsetPcm = DecodeForOnsets(data.AddrOfPinnedObject(), encoded.LongLength, out onsetSamples);
                    if (speedChange)
                    {
                        stream = BassFx.TempoCreate(decode, BassFlags.Decode);
                        if (stream == 0) throw new InvalidOperationException("BASS FX: " + Bass.LastError);
                        System.Threading.Interlocked.Increment(ref liveStreams);
                        if (!mixed)
                        {
                            var info = Bass.ChannelGetInfo(stream);
                            // It ends with the track, as the track played by itself did.
                            output = BassMix.CreateMixerStream(info.Frequency, info.Channels, BassFlags.MixerEnd);
                            if (output == 0) throw new InvalidOperationException("BASS song mixer: " + Bass.LastError);
                            System.Threading.Interlocked.Increment(ref liveStreams);
                            Check(Bass.ChannelSetAttribute(output, ChannelAttribute.Buffer, 0), "Disable stream buffering");
                        }
                    }
                    else stream = mixed ? decode : Open(data.AddrOfPinnedObject(), encoded.LongLength, BassFlags.Prescan | BassFlags.AsyncFile);
                    // Decode-only channels have no playback buffer; BASS may return BASS_ERROR_ILLTYPE.
                    if (mixed || Leads) Bass.ChannelSetAttribute(stream, ChannelAttribute.Buffer, 0);
                    else Check(Bass.ChannelSetAttribute(stream, ChannelAttribute.Buffer, 0), "Disable stream buffering");
                    Length = Bass.ChannelBytes2Seconds(stream, Bass.ChannelGetLength(stream));
                    ReadLoop();
                    if (mixed)
                    {
                        int rate = (int)Bass.ChannelGetAttribute(engine.Mixer, ChannelAttribute.Frequency);
                        // MixerPositionEx: the mixer remembers where its source was, for MixedPosition.
                        resampler = BassMix.CreateMixerStream(rate, 2, BassFlags.Decode | BassFlags.Float | BassFlags.MixerPositionEx);
                        if (resampler == 0) throw new InvalidOperationException("BASS resampler: " + Bass.LastError);
                        System.Threading.Interlocked.Increment(ref liveStreams);
                        Bass.ChannelSetAttribute(resampler, ChannelAttribute.Buffer, 0);
                        Check(BassMix.MixerAddChannel(resampler, stream, BassFlags.MixerChanPause), "Attach sample");
                        Check(BassMix.MixerAddChannel(engine.Mixer, resampler, BassFlags.MixerChanMatrix), "Attach resampler");
                        Check(BassMix.ChannelSetMatrix(resampler, engine.MixingMatrix), "Set output matrix");
                    }
                    else if (!Leads) Bass.ChannelStop(stream);
                }
                catch { Dispose(); throw; }
                samples.Add(this);
            }
            // The spectral work needs no channel, so it runs after the device is let go.
            if (onsetSamples >= OnsetEnvelope.FrameLength * 2)
                Onsets = OnsetEnvelope.Build(new ReadOnlySpan<float>(onsetPcm, 0, onsetSamples));
        }
        // Decodes the whole file once more, apart from the playing channels, as OTOffset reads it:
        // mono at OnsetEnvelope.SampleRate, the channels mixed down and resampled by a mixer of its own.
        static float[] DecodeForOnsets(IntPtr address, long size, out int count)
        {
            int channel = Open(address, size, BassFlags.Decode | BassFlags.Float), mixer = 0;
            try
            {
                mixer = BassMix.CreateMixerStream(OnsetEnvelope.SampleRate, 1, BassFlags.Decode | BassFlags.Float | BassFlags.MixerEnd);
                if (mixer == 0) throw new InvalidOperationException("BASS onset mixer: " + Bass.LastError);
                System.Threading.Interlocked.Increment(ref liveStreams);
                Check(BassMix.MixerAddChannel(mixer, channel, BassFlags.MixerChanDownMix | BassFlags.MixerChanNoRampin), "Attach onset source");
                double seconds = Bass.ChannelBytes2Seconds(channel, Bass.ChannelGetLength(channel));
                var pcm = new float[(int)Math.Ceiling(Math.Max(0, seconds) * OnsetEnvelope.SampleRate) + 16384];
                var buffer = new float[16384];
                count = 0;
                int read;
                while ((read = Bass.ChannelGetData(mixer, buffer, buffer.Length * sizeof(float))) > 0)
                {
                    int samples = read / sizeof(float);
                    if (count + samples > pcm.Length) Array.Resize(ref pcm, Math.Max(pcm.Length * 2, count + samples));
                    Array.Copy(buffer, 0, pcm, count, samples);
                    count += samples;
                }
                return pcm;
            }
            finally { Free(mixer); Free(channel); }
        }
        // Decodes the whole file once more as float, apart from the playing channels, for its
        // loudness and peak; the samples are clamped to full scale as the 16-bit playback decode clips them.
        static AudioLevel Measure(IntPtr address, long size)
        {
            int channel = Open(address, size, BassFlags.Decode | BassFlags.Float);
            try
            {
                var info = Bass.ChannelGetInfo(channel);
                int channels = Math.Max(1, info.Channels);
                var meter = new LoudnessMeter(info.Frequency, channels);
                var buffer = new float[16384 / channels * channels];
                int read;
                while ((read = Bass.ChannelGetData(channel, buffer, buffer.Length * sizeof(float))) > 0)
                {
                    int count = read / sizeof(float);
                    for (int i = 0; i < count; i++) buffer[i] = Math.Clamp(buffer[i], -1f, 1f);
                    meter.Add(buffer, count);
                }
                return new AudioLevel(meter.Peak, meter.Integrated());
            }
            finally { Free(channel); }
        }
        // LOOPSTART / LOOPLENGTH of the file, kept only where they name a part inside it.
        void ReadLoop()
        {
            IntPtr tags = Bass.ChannelGetTags(decode, TagType.OGG);
            if (tags == IntPtr.Zero) return;
            long start = -1, length = -1;
            foreach (string tag in Extensions.ExtractMultiStringUtf8(tags))
            {
                int split = tag.IndexOf('=');
                if (split < 0 || !long.TryParse(tag.Substring(split + 1), System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out long value)) continue;
                string key = tag.Substring(0, split);
                if (key.Equals("LOOPSTART", StringComparison.OrdinalIgnoreCase)) start = value;
                else if (key.Equals("LOOPLENGTH", StringComparison.OrdinalIgnoreCase)) length = value;
            }
            if (start < 0 || length <= 0) return;
            // One second is a whole number of frames, so this is exact.
            long frame = Bass.ChannelSeconds2Bytes(stream, 1) / Bass.ChannelGetInfo(stream).Frequency;
            long total = Bass.ChannelGetLength(stream);
            if (frame <= 0 || start * frame >= total) return;
            loopStart = start * frame;
            loopEnd = Math.Min((start + length) * frame, total);
        }
        // Mixing reached the end of the repeating part: go on from its start, in the same block. A mixer's
        // source is moved the same way (BASS_Mixer_ChannelSetPosition would reset it in the mixer).
        [AOT.MonoPInvokeCallback(typeof(SyncProcedure))]
        static void Repeat(int sync, int channel, int data, IntPtr user) => Bass.ChannelSetPosition(channel, user.ToInt64());
        // One delegate for every sync, kept for as long as the game runs: BASS holds its address.
        static readonly SyncProcedure repeat = Repeat;
        // BASS's own functions, not ManagedBass's ChannelSetSync. That one keeps the callback it is
        // handed and, to drop it with the channel, sets a sync of its own on the first one
        // (ChannelReferences.Callback): a method without MonoPInvokeCallback, which IL2CPP cannot hand
        // to native code. On iOS and Android the first looping play of music that names its part threw
        // NotSupportedException there (the Entry's and the song list's music; the song list never
        // finished starting). The callback here is static and needs no keeping.
#if UNITY_IOS && !UNITY_EDITOR
        const string BassLibrary = "__Internal";
#else
        const string BassLibrary = "bass";
#endif
        [DllImport(BassLibrary)] static extern int BASS_ChannelSetSync(int handle, SyncFlags type, long parameter, SyncProcedure procedure, IntPtr user);
        // Mixed outputs are Windows' (BassWASAPI, BassASIO).
        [DllImport("bassmix")] static extern int BASS_Mixer_ChannelSetSync(int handle, SyncFlags type, long parameter, SyncProcedure procedure, IntPtr user);
        int Sync(SyncFlags type, long position)
        {
            type |= SyncFlags.Mixtime;
            int sync = mixed ? BASS_Mixer_ChannelSetSync(stream, type, position, repeat, new IntPtr(loopStart))
                : BASS_ChannelSetSync(stream, type, position, repeat, new IntPtr(loopStart));
            Check(sync != 0, "Set loop point");
            return sync;
        }
        // Whole-file looping is the channel's own. A named part is turned by a sync at its end, in
        // place of the flag; one at the file's end brings a play started past the part back into it.
        void SetLoop(bool loop)
        {
            foreach (int sync in loopSyncs)
                if (sync != 0) { if (mixed) BassMix.ChannelRemoveSync(stream, sync); else Bass.ChannelRemoveSync(stream, sync); }
            loopSyncs[0] = loopSyncs[1] = 0;
            bool part = loop && loopEnd > 0;
            Bass.ChannelFlags(stream, loop && !part ? BassFlags.Loop : BassFlags.Default, BassFlags.Loop);
            if (!part) return;
            if (loopEnd < Bass.ChannelGetLength(stream)) loopSyncs[0] = Sync(SyncFlags.Position, loopEnd);
            loopSyncs[1] = Sync(SyncFlags.End, 0);
        }
        // On a mixed output (BassWASAPI, BassASIO): the track position `delay` seconds behind what the
        // mixer is handed now, which is the position heard when `delay` is the output's delay, and the
        // position sent to the device when it is 0. After MajdataPlay's BassAudioSample
        // .TryGetHeardPosition: the mixer's own count of its source, which allows for its buffering,
        // looked up `delay` back; where BASS cannot give that, the channel's position less the delay.
        // Null while the track is not being mixed (stopped, ended) or on another output. The pause flag
        // is not asked: MajdataPlay found it could stay set while the track was audible.
        public double? MixedPosition(double delay)
        {
            if (disposed || !mixed || Bass.ChannelIsActive(stream) != PlaybackState.Playing) return null;
            long position = BassMix.ChannelGetPosition(stream);
            if (position < 0)
            {
                position = Bass.ChannelGetPosition(stream);
                if (position < 0) return null;
                if (delay > 0) position -= Bass.ChannelSeconds2Bytes(stream, delay);
            }
            else if (delay > 0)
            {
                var info = Bass.ChannelGetInfo(resampler);
                int back = (int)Math.Min(int.MaxValue, delay * info.Frequency * info.Channels * sizeof(float));
                long delayed = BassMix.ChannelGetPosition(stream, PositionFlags.Bytes, back);
                position = delayed >= 0 ? delayed : position - Bass.ChannelSeconds2Bytes(stream, delay);
            }
            return Bass.ChannelBytes2Seconds(stream, Math.Max(0, position));
        }

        // What is played: the song's own mixer where it has one.
        int Played => Leads ? output : stream;
        public float OutputVolume => disposed ? 0 : (float)Bass.ChannelGetAttribute(Played, ChannelAttribute.Volume);
        public void SetVolume(float volume)
        {
            if (!disposed) Check(Bass.ChannelSetAttribute(Played, ChannelAttribute.Volume, Math.Max(0, volume) * Gain), "Set volume");
        }
        // `leadIn` (CanLeadIn only): seconds of silence played first, so `position` is heard that long
        // after the play starts, to the sample. Position counts up to it through the silence.
        public void Play(float volume, bool loop, double position = 0, float speed = 1, double leadIn = 0)
        {
            if (disposed) throw new ObjectDisposedException(nameof(NativeAudioSample));
            if (leadIn > 0 && !Leads) throw new InvalidOperationException("This sound cannot be led in");
            SetVolume(volume);
            SetLoop(loop);
            if (speedChange) Bass.ChannelSetAttribute(stream, ChannelAttribute.Tempo, (speed - 1) * 100);
            if (Leads)
            {
                Bass.ChannelStop(output);
                BassMix.MixerRemoveChannel(stream);
                Check(Bass.ChannelSetPosition(stream, Bass.ChannelSeconds2Bytes(stream, position)), "Seek sample");
                // The mixer counts from nothing again, and the track joins it `leadIn` on. No ramp: a
                // track played by itself starts at once.
                Bass.ChannelSetPosition(output, 0);
                lead = Math.Max(0, leadIn); from = position; leadSpeed = speed;
                Check(BassMix.MixerAddChannel(output, stream, BassFlags.MixerChanNoRampin, Bass.ChannelSeconds2Bytes(output, lead), 0), "Attach song");
                Check(Bass.ChannelPlay(output, true), "Play sample");
            }
            else if (mixed)
            {
                Check(BassMix.ChannelSetPosition(stream, Bass.ChannelSeconds2Bytes(stream, position)), "Seek sample");
                BassMix.ChannelRemoveFlag(stream, BassFlags.MixerChanPause);
            }
            else
            {
                Check(Bass.ChannelSetPosition(stream, Bass.ChannelSeconds2Bytes(stream, position)), "Seek sample");
                Check(Bass.ChannelPlay(stream), "Play sample");
            }
        }
        public void Stop()
        {
            if (disposed || stream == 0) return;
            if (Leads)
            {
                Bass.ChannelStop(output);
                BassMix.MixerRemoveChannel(stream);
                Bass.ChannelSetPosition(output, 0);
                lead = from = 0;
            }
            else if (mixed) BassMix.ChannelAddFlag(stream, BassFlags.MixerChanPause);
            else Bass.ChannelStop(stream);
            Bass.ChannelSetPosition(stream, 0);
        }
        static void Free(int handle)
        {
            if (handle == 0) return;
            Bass.StreamFree(handle); System.Threading.Interlocked.Decrement(ref liveStreams);
        }
        public void Dispose()
        {
            lock (AudioEngine.DeviceLock)
            {
                if (disposed) return;
                Stop(); IsDisposed = true;
                samples.Remove(this);
                if (resampler != 0) BassMix.MixerRemoveChannel(resampler);
                Free(output); Free(resampler); Free(stream);
                if (decode != stream) Free(decode);
                stream = decode = resampler = output = 0;
                if (data.IsAllocated) data.Free();
            }
        }
    }
}
