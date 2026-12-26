using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace OurTaiko.Online
{
    /// <summary>
    /// A song's audio downloaded in parts, as it is listened to. What is needed to start at a place (the file's
    /// head and tail, and the part the place should be in) is asked for at once, side by side: a part the
    /// distribution network does not hold yet takes a second to begin. Then a little ahead of what is read. Kept in
    /// memory; a file of which every part came is checked against its hash and handed over (`whole`). Until then nothing
    /// but its server vouches for it.
    /// </summary>
    public sealed class RangedDownload : IEncodedAudio
    {
        const int Block = 64 * 1024;
        /// <summary>In blocks: what one request asks for, and how far past what is read all is asked for.</summary>
        const int Run = 4, Ahead = 2;
        /// <summary>How long a server may take to begin or to go on.</summary>
        static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);

        readonly FileAddress address;
        readonly OnlineResource resource;
        readonly Action<byte[]> whole;
        readonly CancellationTokenSource gone = new CancellationTokenSource();
        readonly CancellationToken cancel;
        /// <summary>Guards what follows; pulsed when a part has come, or none will.</summary>
        readonly object sync = new object();
        /// <summary>By block, its bytes (null until it is asked for) and whether they are here.</summary>
        readonly byte[][] parts;
        readonly bool[] here;
        int missing, lastRead = -2;
        bool isDisposed, sendsWhole;

        public long Size => resource.Size;
        public bool HasFailed { get; private set; }

        /// <param name="around">How far into the file it will be read from, from 0 to 1.</param>
        /// <param name="whole">Given the file once all of it has come and is right, on a worker thread.</param>
        public RangedDownload(FileAddress address, OnlineResource resource, double around, Action<byte[]> whole = null)
        {
            this.address = address; this.resource = resource; this.whole = whole;
            cancel = gone.Token;
            missing = (int)((resource.Size + Block - 1) / Block);
            parts = new byte[missing][];
            here = new bool[missing];
            // A constant bitrate would put it right there; the bytes per second of real songs are off by a block or two.
            int start = (int)(Math.Max(0, Math.Min(1, around)) * parts.Length);
            lock (sync)
            {
                Ask(start - 2, Run + 2);
                Ask(0, 1);
                Ask(parts.Length - 2, 2);
            }
        }

        public int Read(long at, IntPtr buffer, int count)
        {
            int done = 0;
            while (done < count && at + done < Size)
            {
                int block = (int)((at + done) / Block), offset = (int)((at + done) % Block);
                byte[] part;
                lock (sync)
                {
                    if (isDisposed) return done;
                    if (parts[block] == null) Ask(block, Run);
                    else if (block == lastRead + 1 && IsUnasked(block + 1, Ahead)) Ask(block + 1, Run);
                    lastRead = block;
                    while (!here[block] && !HasFailed && !isDisposed) Monitor.Wait(sync);
                    if (!here[block]) return done;
                    part = parts[block];
                }
                int length = Math.Min(count - done, part.Length - offset);
                Marshal.Copy(part, offset, buffer + done, length);
                done += length;
            }
            return done;
        }

        bool IsUnasked(int first, int count)
        {
            for (int block = first; block < Math.Min(first + count, parts.Length); block++) if (parts[block] == null) return true;
            return false;
        }

        /// <summary>Asks for the blocks of a run nobody has asked for, neighbours in one request.</summary>
        void Ask(int first, int count)
        {
            int to = Math.Min(first + count, parts.Length);
            for (int block = Math.Max(0, first); block < to; block++)
            {
                if (parts[block] != null) continue;
                int from = block;
                for (; block < to && parts[block] == null; block++) parts[block] = new byte[Math.Min(Block, Size - (long)block * Block)];
                int last = block - 1;
                if (!sendsWhole) _ = Task.Run(() => FetchAsync(from, last));
            }
        }

        async Task FetchAsync(int first, int last)
        {
            long at = (long)first * Block, to = Math.Min(Size, (long)(last + 1) * Block);
            bool isWhole = false;
            for (int attempt = 0; ; attempt++)
            {
                // The mirror's failure is the canonical root's turn (Distribution.FetchAsync); without one it is asked again.
                string url = attempt == 0 ? address.Url : address.Fallback ?? address.Url;
                try
                {
                    using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                    limit.CancelAfter(Patience);
                    using var request = new HttpRequestMessage(HttpMethod.Get, url);
                    request.Headers.Range = new RangeHeaderValue(at, to - 1);
                    using var response = await OurTaikoHttpClient.Shared.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
                    int status = (int)response.StatusCode;
                    if (status == 200)
                    {
                        // A server that knows no ranges sends the file from its start: once is enough.
                        lock (sync)
                        {
                            if (sendsWhole && !isWhole) return;
                            sendsWhole = isWhole = true;
                            for (int block = 0; block < parts.Length; block++) parts[block] ??= new byte[Math.Min(Block, Size - (long)block * Block)];
                        }
                        at = 0; to = Size;
                    }
                    else if (status != 206) throw new HttpStatusException(status);
                    else if (response.Content.Headers.ContentRange?.From != at || (response.Content.Headers.ContentRange.Length ?? Size) != Size)
                        throw new OnlineException("DOWNLOAD_SIZE_MISMATCH");
                    using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
                    while (at < to)
                    {
                        limit.CancelAfter(Patience);
                        var part = parts[(int)(at / Block)];
                        int offset = (int)(at % Block);
                        int read = await stream.ReadAsync(part, offset, (int)Math.Min(part.Length - offset, to - at), limit.Token).ConfigureAwait(false);
                        if (read == 0) throw new OnlineException("DOWNLOAD_SIZE_MISMATCH");
                        at += read;
                        if (offset + read == part.Length) Come((int)((at - 1) / Block));
                    }
                    return;
                }
                catch (Exception) when (cancel.IsCancellationRequested) { return; }
                catch (Exception error)
                {
                    if (attempt == 0) { Log.Info("Online", "A part of a song did not come (" + error.Message + "); asking again"); continue; }
                    lock (sync) { HasFailed = true; Monitor.PulseAll(sync); }
                    Log.Warn("Online", "A song's download broke off: " + error.Message);
                    return;
                }
            }
        }

        void Come(int block)
        {
            lock (sync)
            {
                if (here[block]) return;
                here[block] = true;
                missing--;
                Monitor.PulseAll(sync);
                if (missing > 0 || whole == null) return;
            }
            Finish();
        }

        void Finish()
        {
            var bytes = new byte[Size];
            for (int block = 0; block < parts.Length; block++) Buffer.BlockCopy(parts[block], 0, bytes, block * Block, parts[block].Length);
            if (ObjectCache.Sha256(bytes) != resource.Hash) { Log.Warn("Online", "A song's parts do not match its hash; it is not kept."); return; }
            try { whole(bytes); }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { Log.Warn("Online", "A song could not be kept: " + error.Message); }
        }

        public void Dispose()
        {
            lock (sync)
            {
                if (isDisposed) return;
                isDisposed = true;
                Monitor.PulseAll(sync);
            }
            gone.Cancel();
        }
    }
}
