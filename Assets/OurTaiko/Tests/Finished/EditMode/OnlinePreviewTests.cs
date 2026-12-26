using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OurTaiko.Online;

namespace OurTaiko.Tests
{
    public sealed class OnlinePreviewTests
    {
        OnlineFixture api, origin;
        OnlineClient client;
        byte[] preview;
        string cache;
        int gets, forbidden;
        bool missing;
        [SetUp] public void Setup()
        {
            gets = forbidden = 0; missing = false;
            api = new OnlineFixture();
            origin = new OnlineFixture();
            preview = Enumerable.Range(0, 4096).Select(i => (byte)(i % 251)).ToArray();
            api.Charts.Add(new OnlineFixture.Chart { Tja = Encoding.UTF8.GetBytes(OnlineFixture.SimpleTja()), Audio = new byte[10000] });
            api.Manifest = c => {
                JObject R(byte[] bytes, string type) => new JObject { ["path"] = "preview", ["sha256"] = OnlineFixture.Sha(bytes), ["size"] = bytes.Length, ["contentType"] = type };
                var resources = new JObject { ["tja"] = R(c.Tja,"application/octet-stream"), ["audio"] = R(c.Audio,"audio/ogg") };
                if (!missing) resources["preview"] = R(preview,"audio/ogg");
                return new JObject { ["chartId"] = c.Id, ["resources"] = resources,
                    ["audioLevel"] = new JObject { ["meterVersion"] = AudioLevel.MeterVersion, ["peak"] = 1, ["loudness"] = -8.5 } };
            };
            origin.CustomRequest = ctx => {
                gets++;
                if (ctx.Request.HttpMethod != "GET" || ctx.Request.Headers["Range"] != null || ctx.Request.Headers["Authorization"] != null || ctx.Request.Headers["Cookie"] != null || ctx.Request.RawUrl != "/preview") forbidden++;
                ctx.Response.ContentLength64 = preview.Length; ctx.Response.OutputStream.Write(preview,0,preview.Length); ctx.Response.Close(); return true;
            };
            api.FilesRoot = api.CanonicalRoot = origin.BaseUrl + "/";
            cache = Path.Combine(Path.GetTempPath(), "preview-test-" + Guid.NewGuid().ToString("N"));
            client = new OnlineClient(cache);
            var endpoint = client.Add(api.Server());
            Run(() => api.ConnectAsync(client, endpoint, "don"));
        }
        static T Run<T>(Func<Task<T>> work) => Task.Run(work).GetAwaiter().GetResult();
        static void Run(Func<Task> work) => Task.Run(work).GetAwaiter().GetResult();
        string Download() => Prepare().Path;
        (string Path, AudioLevel Level) Prepare() => Run(() => client.PreparePreviewAsync(client.Charts[0]));
        [TearDown] public void Cleanup() { client.Dispose(); api.Dispose(); origin.Dispose(); if (Directory.Exists(cache)) Directory.Delete(cache,true); }
        [Test] public void ManifestWithoutExpiryDownloadsOnlyPreviewAndReusesVerifiedCache() {
            string path=Download(); Assert.That(File.ReadAllBytes(path),Is.EqualTo(preview));
            Assert.That(Download(),Is.EqualTo(path)); Assert.That(gets,Is.EqualTo(1)); Assert.That(forbidden,Is.Zero);
            Assert.That(Prepare().Level.Loudness, Is.EqualTo(-8.5), "The excerpt plays at the whole song's level.");
        }
        [Test] public void MissingPreviewDoesNotDownloadFullSong() { missing=true; Assert.That(Assert.Throws<OnlineException>(()=>Download()).Message,Is.EqualTo("PREVIEW_UNAVAILABLE")); Assert.That(gets,Is.Zero); }
    }
}
