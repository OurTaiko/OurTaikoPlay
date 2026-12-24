using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OurTaiko.World;
using UnityEngine;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    /// <summary>
    /// The models players chose on the site: who gets which, downloaded once and kept on disk, and let go of
    /// once nobody wears them and others have come.
    /// </summary>
    public sealed class PersonModelsTests
    {
        OnlineFixture site;
        string cache;
        readonly Dictionary<string, JObject> chosen = new Dictionary<string, JObject>();
        readonly Dictionary<string, byte[]> files = new Dictionary<string, byte[]>();
        int served;

        [SetUp]
        public void SetUp()
        {
            PersonModels.Unload();
            cache = Path.Combine(Path.GetTempPath(), "OurTaikoPersonModels", Guid.NewGuid().ToString("N"));
            site = new OnlineFixture();
            site.CustomRequest = context =>
            {
                string path = context.Request.Url.AbsolutePath;
                if (path.StartsWith("/api/v2/users/") && path.EndsWith("/player-model"))
                    return Reply(context, Encoding.UTF8.GetBytes(new JObject { ["model"] = chosen[path.Split('/')[4]] }.ToString()));
                if (!files.TryGetValue(path.TrimStart('/'), out var file)) return false;
                Interlocked.Increment(ref served);
                return Reply(context, file);
            };
            chosen.Clear();
            files.Clear();
            served = 0;
        }

        [TearDown]
        public void TearDown()
        {
            PersonModels.Unload();
            site.Dispose();
            try { Directory.Delete(cache, true); } catch (IOException) { }
        }

        static bool Reply(HttpListenerContext context, byte[] body)
        {
            context.Response.ContentLength64 = body.Length;
            context.Response.OutputStream.Write(body, 0, body.Length);
            context.Response.Close();
            return true;
        }

        void Choose(string player, byte[] file, string visibility = "public")
        {
            using var sha = System.Security.Cryptography.SHA256.Create();
            string hash = BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "").ToLowerInvariant(), path = "player-models/" + hash + ".glb";
            files[path] = file;
            chosen[player] = new JObject { ["hash"] = hash, ["path"] = path, ["size"] = file.Length, ["visibility"] = visibility };
        }

        /// <summary>A model unlike the others by its size.</summary>
        static byte[] Person(float size) => new PersonGlb { Size = size }.Make();

        Task<PersonModel> Of(string player, bool mine = false) => PersonModels.OfAsync(player, mine, site.BaseUrl, cache, CancellationToken.None);

        static IEnumerator Until(Task task) => Waits.Until(() => task.IsCompleted, "The model did not come.");

        [UnityTest]
        public IEnumerator EverybodyGetsTheModelTheyMaySee()
        {
            chosen["none"] = null;
            Choose("open", Person(1));
            Choose("same", Person(1));
            Choose("hidden", Person(0.9f), "private");
            Choose("broken", Encoding.UTF8.GetBytes("no model at all"));
            LogAssert.ignoreFailingMessages = true;
            Task<PersonModel> none = Of("none"), open = Of("open"), same = Of("same"), hidden = Of("hidden"), own = Of("hidden", true), broken = Of("broken"), away = Of("nobody");
            yield return Until(Task.WhenAll(none, open, same, hidden, own, broken, away));
            LogAssert.ignoreFailingMessages = false;
            foreach (var plain in new[] { none, hidden, broken, away }) Assert.That(plain.Result, Is.SameAs(PersonModel.Default));
            Assert.That(open.Result.RestPosition("head").y, Is.EqualTo(1.48f).Within(0.001f));
            Assert.That(same.Result, Is.SameAs(open.Result), "One file is one model.");
            Assert.That(own.Result.RestPosition("head").y, Is.EqualTo(1.48f * 0.9f).Within(0.001f), "A private model is its player's to see.");
        }

        [UnityTest]
        public IEnumerator WhatNobodyWearsIsLetGo()
        {
            for (int i = 0; i < 5; i++) Choose("p" + i, Person(0.8f + i * 0.05f));
            var worn = Of("p0");
            yield return Until(worn);
            var person = WorldPerson.Create(null, worn.Result);
            try
            {
                var others = new List<PersonModel>();
                for (int i = 1; i < 5; i++)
                {
                    var next = Of("p" + i);
                    yield return Until(next);
                    others.Add(next.Result);
                }
                Assert.That(worn.Result.Alive, Is.True, "Somebody wears it.");
                Assert.That(others[0].Alive, Is.False, "The longest ago of the others.");
                Assert.That(others[3].Alive, Is.True, "The last one, which nobody has put on yet.");
                Assert.That(served, Is.EqualTo(5));

                PersonModels.Unload();
                Assert.That(worn.Result.Alive, Is.True);
                Assert.That(others[3].Alive, Is.False);
                UnityEngine.Object.DestroyImmediate(person.gameObject);
                Assert.That(worn.Result.Alive, Is.False, "It goes with the last who wore it.");

                var again = Of("p1");
                yield return Until(again);
                Assert.That(again.Result.Alive, Is.True);
                Assert.That(served, Is.EqualTo(5), "Its file was still on disk.");
            }
            finally { if (person != null) UnityEngine.Object.DestroyImmediate(person.gameObject); }
        }
    }
}
