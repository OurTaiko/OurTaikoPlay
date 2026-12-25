using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OurTaiko.Online;
using UnityEngine;

namespace OurTaiko.Tests
{
    /// <summary>
    /// The game's one HttpClient (OurTaikoHttpClient): what it says it is, that its requests say so,
    /// and the timeout each request is given.
    /// </summary>
    public sealed class OurTaikoHttpClientTests
    {
        OnlineFixture site;

        static T Run<T>(Func<Task<T>> body) => Task.Run(body).GetAwaiter().GetResult();

        [SetUp] public void SetUp() => site = new OnlineFixture();

        [TearDown]
        public void TearDown()
        {
            site.Dispose();
            Distribution.Forget();
        }

        [Test]
        public void WhatASystemCallsItselfCannotBreakTheHeader()
        {
            string agent = OurTaikoHttpClient.Describe("1.0 beta(2)", RuntimePlatform.LinuxPlayer, "Linux 6.8 (Ubuntu; 专业版) \\x\r\n", "", false);
            Assert.That(agent, Is.EqualTo("OurTaikoPlay/1.0beta2 (Linux; Linux 6.8 Ubuntu x)"));
            using var request = new HttpRequestMessage();
            Assert.That(request.Headers.UserAgent.TryParseAdd(agent), Is.True);
        }

        [Test]
        public void EveryRequestSaysWhatAsks()
        {
            string heard = null;
            site.CustomRequest = context => { heard = context.Request.UserAgent; return false; };
            Assert.That(OurTaikoHttpClient.UserAgent, Does.StartWith("OurTaikoPlay/" + GameVersion.Full + " ("));
            Run(() => Distribution.RootAsync(site.BaseUrl));
            Assert.That(heard, Is.EqualTo(OurTaikoHttpClient.UserAgent));
            heard = null;
            Run(() => new ProfileCenter(site.BaseUrl).NameplateAsync(new string('a', 32), "en"));
            Assert.That(heard, Is.EqualTo(OurTaikoHttpClient.UserAgent));
        }

        [Test]
        public void ARequestThatRunsOutOfTimeIsNotTakenForTheCallersCancellation()
        {
            site.CustomRequest = context =>
            {
                if (context.Request.Url.AbsolutePath != "/slow") return false;
                Thread.Sleep(1500);
                // The first asker has gone by now; writing to it may fail, and that is the point.
                try { site.Reply(context, 200, new Newtonsoft.Json.Linq.JObject()); }
                catch (Exception) { }
                return true;
            };
            using var cancel = new CancellationTokenSource();
            Assert.That(() => Run(() => OurTaikoHttpClient.GetAsync(site.BaseUrl + "/slow", TimeSpan.FromMilliseconds(200), cancel.Token)),
                Throws.InstanceOf<OperationCanceledException>());
            Assert.That(cancel.IsCancellationRequested, Is.False);
            using var answer = Run(() => OurTaikoHttpClient.GetAsync(site.BaseUrl + "/slow", TimeSpan.FromSeconds(10)));
            Assert.That((int)answer.StatusCode, Is.EqualTo(200));
        }
    }
}
