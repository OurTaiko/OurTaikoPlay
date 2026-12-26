using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OurTaiko.Online;

namespace OurTaiko.Tests
{
    /// <summary>A song listened to as it is downloaded: OnlineClient.OpenAudioAsync and RangedDownload.</summary>
    public sealed class SongAudioTests
    {
        const int Size = 2500000;
        OnlineFixture api;
        OnlineClient client;
        OnlineFixture.Chart chart;
        string cache;
        readonly List<string> ranges = new List<string>();
        int forbidden;
        /// <summary>How the files are answered: null as they are asked for.</summary>
        Func<System.Net.HttpListenerContext, bool> answer;

        [SetUp]
        public void Setup()
        {
            ranges.Clear(); forbidden = 0; answer = null;
            var audio = new byte[Size];
            new Random(1).NextBytes(audio);
            api = new OnlineFixture();
            api.Charts.Add(chart = new OnlineFixture.Chart { Tja = Encoding.UTF8.GetBytes(OnlineFixture.SimpleTja()), Audio = audio, Duration = 100 });
            api.CustomRequest = context =>
            {
                var request = context.Request;
                if (!request.Url.AbsolutePath.EndsWith("/audio", StringComparison.Ordinal)) return false;
                lock (ranges) ranges.Add(request.Headers["Range"]);
                if (request.Headers["Authorization"] != null || request.Headers["Cookie"] != null) Interlocked.Increment(ref forbidden);
                if (answer != null) return answer(context);
                OnlineFixture.SendFile(context, audio);
                return true;
            };
            cache = Path.Combine(Path.GetTempPath(), "song-audio-test-" + Guid.NewGuid().ToString("N"));
            client = new OnlineClient(cache);
            var endpoint = client.Add(api.Server());
            Run(() => api.ConnectAsync(client, endpoint, "don"));
        }

        [TearDown]
        public void Cleanup() { client.Dispose(); api.Dispose(); if (Directory.Exists(cache)) Directory.Delete(cache, true); }

        static T Run<T>(Func<Task<T>> work) => Task.Run(work).GetAwaiter().GetResult();
        static void Run(Func<Task> work) => Task.Run(work).GetAwaiter().GetResult();
        SongAudio Open(double from) => Run(() => client.OpenAudioAsync(client.Charts[0], from));

        static byte[] Read(IEncodedAudio file, long at, int count)
        {
            var bytes = new byte[count];
            var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try { return bytes.Take(file.Read(at, pin.AddrOfPinnedObject(), count)).ToArray(); }
            finally { pin.Free(); }
        }

        [Test]
        public void OnlyWhatIsHeardIsDownloadedAndASongHeardToTheEndIsKept()
        {
            using var audio = Open(50);
            Assert.That(audio.Path, Is.Null);
            Assert.That(Read(audio.Coming, Size / 2, 200000), Is.EqualTo(chart.Audio.Skip(Size / 2).Take(200000)));
            Assert.That(Read(audio.Coming, Size - 100, 4096), Is.EqualTo(chart.Audio.Skip(Size - 100)), "It ends where the file does.");
            lock (ranges)
            {
                Assert.That(ranges, Has.None.Null);
                long asked = ranges.Select(range => range.Substring(6).Split('-').Select(long.Parse).ToArray()).Sum(ends => ends[1] - ends[0] + 1);
                Assert.That(asked, Is.LessThan(Size / 2));
            }
            Assert.That(Read(audio.Coming, 0, Size), Is.EqualTo(chart.Audio));
            lock (ranges)
                Assert.That(ranges.Select(range => range.Substring(6).Split('-').Select(long.Parse).ToArray()).Sum(ends => ends[1] - ends[0] + 1), Is.EqualTo(Size), "Nothing comes twice.");
            Assert.That(() => Open(50).Path, Is.Not.Null.After(5000, 50));
            Assert.That(File.ReadAllBytes(Open(0).Path), Is.EqualTo(chart.Audio));
            Assert.That(forbidden, Is.Zero, "The files' server is not sent the account.");
        }

        [Test]
        public void AServerWithoutRangesSendsTheWholeFile()
        {
            answer = context =>
            {
                context.Response.ContentLength64 = Size;
                try { context.Response.OutputStream.Write(chart.Audio, 0, Size); context.Response.Close(); } catch (Exception) { }
                return true;
            };
            using var audio = Open(50);
            Assert.That(Read(audio.Coming, Size / 2, 100000), Is.EqualTo(chart.Audio.Skip(Size / 2).Take(100000)));
            Assert.That(Read(audio.Coming, 0, Size), Is.EqualTo(chart.Audio));
        }

        [Test]
        public void AReadThatWaitsIsLetGoByAFailureAndByDispose()
        {
            using var held = new ManualResetEventSlim();
            answer = context => { held.Wait(10000); context.Response.StatusCode = 503; context.Response.Close(); return true; };
            var audio = Open(0);
            var reading = Task.Run(() => Read(audio.Coming, 0, 1000));
            Assert.That(reading.Wait(200), Is.False);
            audio.Dispose();
            Assert.That(reading.Wait(2000), Is.True);
            Assert.That(reading.Result, Is.Empty);
            held.Set();
            using var refused = Open(0);
            Assert.That(Read(refused.Coming, 0, 1000), Is.Empty);
            Assert.That(refused.Coming.HasFailed, Is.True);
        }
    }
}
