using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Threading;
using AOT;
using ManagedBass;

namespace OurTaiko
{
    /// <summary>
    /// Decodes a file whose bytes are still coming (IEncodedAudio) on a thread of its own, some seconds ahead,
    /// and hands what it decodes to a push stream of BASS's (NativeAudioSample). So only this thread waits for
    /// the network: an output that has run out of sound is silent, and nothing else in it stands still.
    /// Positions are in bytes of the decoded track.
    /// </summary>
    internal sealed class AudioFeed : IDisposable
    {
        /// <summary>In seconds: what one read decodes, how far ahead of what is handed over, what is kept behind it, and what the output holds.</summary>
        const double Step = 0.1, Ahead = 4, Behind = 4, Handed = 0.5;
        /// <summary>Decoded sound enough to start on.</summary>
        const double Enough = 0.5;
        /// <summary>A place this little past what is decoded is decoded up to; one farther on is sought.</summary>
        const double Near = 4;

        static int lastId;
        static readonly ConcurrentDictionary<int, AudioFeed> feeds = new();

        internal static int Live => feeds.Count;
        /// <summary>Before the device goes: BASS frees its streams with it, and none may be in use then.</summary>
        internal static void ReleaseAll() { foreach (var feed in feeds.Values) feed.Dispose(); }

        readonly IEncodedAudio file;
        readonly int id;
        /// <summary>`native` is held while BASS decodes, which may wait for the file; `state`, never for long, guards the rest.</summary>
        readonly object native = new(), state = new();
        long readAt;
        int decode, output;
        volatile bool disposed;
        /// <summary>The decoded part [start, end) in a ring, and the next byte of it to hand over.</summary>
        readonly byte[] ring;
        long start, end, next;
        /// <summary>Where to decode from next, or -1 to go on; `turn` counts these, so what was decoded for the last one is dropped.</summary>
        long seek = -1;
        int turn;
        /// <summary>It is known where to begin; the track has no more after `end`; the output has been told; it is being played.</summary>
        bool placed, ended, endHanded, playing;

        public int Frequency { get; }
        public int Channels { get; }
        public string Format { get; }
        /// <summary>In bytes, and of a second.</summary>
        public long Length { get; }
        public int Second { get; }
        /// <summary>Where the output's position 0 is on the track.</summary>
        public long Origin { get; private set; }
        public bool HasFailed => file.HasFailed;

        /// <summary>
        /// Opens the file, which waits for its first bytes: not for the main thread, and not under
        /// AudioEngine.DeviceLock. The file is the feed's from here on, also when this throws.
        /// </summary>
        public AudioFeed(IEncodedAudio file)
        {
            this.file = file;
            feeds[id = Interlocked.Increment(ref lastId)] = this;
            try
            {
                lock (native)
                {
                    if (disposed) throw new OperationCanceledException("Audio output changed during preparation");
                    decode = Open();
                    if (decode == 0) throw new InvalidOperationException("BASS stream: " + Bass.LastError);
                    var info = Bass.ChannelGetInfo(decode);
                    Frequency = info.Frequency; Channels = info.Channels; Format = info.ChannelType.ToString();
                    Length = Bass.ChannelGetLength(decode);
                    Second = Frequency * Channels * sizeof(short);
                }
                ring = new byte[Bytes(Ahead + Behind + 2 * Step)];
                new Thread(Decode) { IsBackground = true, Name = "Audio feed" }.Start();
            }
            catch { Dispose(); throw; }
        }

        int Open()
        {
            const BassFlags flags = BassFlags.Decode;
            readAt = 0;
            int handle = BASS_StreamCreateFileUser(StreamSystem.NoBuffer, flags, procedures, new IntPtr(id));
            if (handle != 0 || Bass.LastError != Errors.FileFormat) return handle;
            readAt = 0;
            return BASS_OPUS_StreamCreateFileUser(StreamSystem.NoBuffer, flags, procedures, new IntPtr(id));
        }

        int Bytes(double seconds) => (int)(seconds * Frequency) * Channels * sizeof(short);
        long PositionOf(double seconds) => Math.Max(0, (long)(seconds * Frequency)) * Channels * sizeof(short);

        /// <summary>The push stream what is decoded is handed to.</summary>
        public void Attach(int stream) { lock (state) output = stream; }

        /// <summary>Gets the track ready to start at a place, in seconds. Asked again until it is: the place may move on meanwhile.</summary>
        /// <returns>It would sound at once.</returns>
        public bool Prepare(double position)
        {
            lock (state)
            {
                if (playing) return IsDecodedAt(PositionOf(position));
                Place(PositionOf(position));
                return IsDecodedAt(next);
            }
        }

        bool IsDecodedAt(long position) => start <= position && (end >= position + Bytes(Enough) || ended);

        void Place(long position)
        {
            next = position;
            if (!placed || position < start || position > end + Bytes(Near))
            {
                placed = true;
                start = end = seek = position;
                ended = false;
                turn++;
            }
            Monitor.PulseAll(state);
        }

        /// <summary>Hands the track over from a place on, as it is decoded. The output has been emptied (Halt).</summary>
        public void Play(double position)
        {
            lock (state)
            {
                Place(PositionOf(position));
                Origin = next;
                playing = true;
                endHanded = false;
                Hand();
            }
        }

        /// <summary>It is played, and the output has used up all it was handed. (BASS calls a stream stalled only outside a mixer.)</summary>
        public bool IsDry { get { lock (state) return playing && !endHanded && Bass.StreamPutData(output, IntPtr.Zero, 0) == 0; } }

        /// <summary>Nothing more is handed over; what is decoded stays.</summary>
        public void Halt() { lock (state) playing = false; }

        /// <summary>Fills the output up; under `state`.</summary>
        void Hand()
        {
            if (!playing || output == 0) return;
            int room = Bytes(Handed) - Bass.StreamPutData(output, IntPtr.Zero, 0);
            while (room > 0 && next >= start && next < end)
            {
                int at = (int)(next % ring.Length), count = (int)Math.Min(Math.Min(end - next, ring.Length - at), room);
                var pin = GCHandle.Alloc(ring, GCHandleType.Pinned);
                try { if (Bass.StreamPutData(output, pin.AddrOfPinnedObject() + at, count) < 0) return; }
                finally { pin.Free(); }
                next += count; room -= count;
            }
            if (!ended || next < end || endHanded) return;
            Bass.StreamPutData(output, IntPtr.Zero, (int)StreamProcedureType.End);
            endHanded = true;
        }

        void Decode()
        {
            var step = new byte[Bytes(Step)];
            while (true)
            {
                long from; int mine;
                lock (state)
                {
                    while (true)
                    {
                        if (disposed) return;
                        Hand();
                        if (seek >= 0 || placed && !ended && end - Math.Max(next, start) < Bytes(Ahead)) break;
                        Monitor.Wait(state, playing ? (int)(Handed * 1000 / 5) : Timeout.Infinite);
                    }
                    from = seek; seek = -1; mine = turn;
                }
                int count;
                lock (native)
                {
                    if (disposed) return;
                    count = from >= 0 && !Bass.ChannelSetPosition(decode, from) ? 0 : Bass.ChannelGetData(decode, step, step.Length);
                }
                lock (state)
                {
                    if (mine != turn) continue;
                    if (count <= 0) ended = true; else Keep(step, count);
                }
            }
        }

        void Keep(byte[] data, int count)
        {
            int at = (int)(end % ring.Length), first = Math.Min(count, ring.Length - at);
            Buffer.BlockCopy(data, 0, ring, at, first);
            Buffer.BlockCopy(data, first, ring, 0, count - first);
            end += count;
            start = Math.Max(start, end - ring.Length);
        }

        public void Dispose()
        {
            lock (state)
            {
                if (disposed) return;
                disposed = true;
                playing = false; output = 0;
                Monitor.PulseAll(state);
            }
            // Lets a decode that waits for the file go, and with it `native`.
            file.Dispose();
            lock (native)
            {
                if (decode != 0) Bass.StreamFree(decode);
                decode = 0;
            }
            feeds.TryRemove(id, out _);
        }

        // ---------------------------------------------------------------- the file as BASS reads it

        // Static callbacks and BASS's own functions, for IL2CPP: see NativeAudioSample's syncs. BASS copies the table.
#if UNITY_IOS && !UNITY_EDITOR
        const string BassLibrary = "__Internal", OpusLibrary = "__Internal";
#else
        const string BassLibrary = "bass", OpusLibrary = "bassopus";
#endif
        [DllImport(BassLibrary)] static extern int BASS_StreamCreateFileUser(StreamSystem system, BassFlags flags, [In] FileProcedures procedures, IntPtr user);
        [DllImport(OpusLibrary)] static extern int BASS_OPUS_StreamCreateFileUser(StreamSystem system, BassFlags flags, [In] FileProcedures procedures, IntPtr user);

        static readonly FileProcedures procedures = new FileProcedures { Close = Close, Length = SizeOf, Read = Read, Seek = Seek };

        [MonoPInvokeCallback(typeof(FileCloseProcedure))]
        static void Close(IntPtr user) { }

        [MonoPInvokeCallback(typeof(FileLengthProcedure))]
        static long SizeOf(IntPtr user) => feeds.TryGetValue(user.ToInt32(), out var feed) ? feed.file.Size : 0;

        [MonoPInvokeCallback(typeof(FileReadProcedure))]
        static int Read(IntPtr buffer, int length, IntPtr user)
        {
            if (!feeds.TryGetValue(user.ToInt32(), out var feed)) return 0;
            int count = feed.file.Read(feed.readAt, buffer, length);
            feed.readAt += count;
            return count;
        }

        [MonoPInvokeCallback(typeof(FileSeekProcedure))]
        static bool Seek(long offset, IntPtr user)
        {
            if (!feeds.TryGetValue(user.ToInt32(), out var feed)) return false;
            feed.readAt = offset;
            return true;
        }
    }
}
