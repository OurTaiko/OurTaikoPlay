using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using NUnit.Framework;
using OurTaiko.Online;
using OurTaiko.World;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    /// <summary>
    /// What world mode's hall costs with everybody in it, on this machine: the time of a frame, triangles, draw calls
    /// and memory, from where most of it is seen, and what is left after going in and out ten times. It writes
    /// TestResults/world-cost.txt.
    ///
    /// Not in Finished/: it measures, and takes minutes.
    /// </summary>
    public sealed class WorldHallCostTests
    {
        /// <summary>The most the hall is to have on screen.</summary>
        const long MostTriangles = 300000;
        const int Frames = 240;

        readonly StringBuilder report = new StringBuilder();
        FakeHall hall;
        OnlineFixture fixture;
        GameSettings saved;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            saved = SettingManager.EnsureInstance().Settings.Clone();
            var settings = new GameSettings();
            settings.general.worldMode = settings.general.worldTold = true;
            settings.display.targetFrameRate = DisplaySettings.Unlimited;
            SettingManager.EnsureInstance().UseUnsaved(settings);
            fixture = new OnlineFixture();
            TestData.UseServers();
            var online = OnlineManager.Instance;
            online.UseUnsavedSite(TestData.OnlineCache, fixture.BaseUrl, ("Fanmade", "https://fanmade.example", "fanmade"));
            online.UseAccounts(new AccountStore(null, "test"), new AccountCenter(fixture.BaseUrl));
            online.UseProfiles(new ProfileCenter(fixture.BaseUrl));
            yield return TestData.Connect("don");
            WorldSession.Services = new WorldServices
            {
                Find = _ => Task.FromResult(new WorldPlace { Url = "http://world.test" }), GameSession = (_, _) => Task.FromResult("session"),
                Open = _ => hall, Blocked = _ => Task.FromResult(Enumerable.Empty<string>()),
            };
        }

        [TearDown]
        public void TearDown()
        {
            WorldSession.Current?.Dispose();
            WorldSession.Forget();
            WorldSession.Services = new WorldServices();
            CabinetScreen.Source = new SiteWatchSource();
            fixture.Dispose();
            TestData.UseServers();
            SettingManager.EnsureInstance().UseUnsaved(saved);
            Directory.CreateDirectory("TestResults");
            File.WriteAllText("TestResults/world-cost.txt", report.ToString());
        }

        static double Mega(long bytes) => bytes / 1048576.0;
        static WorldLobbyScene Lobby => UnityEngine.Object.FindAnyObjectByType<WorldLobbyScene>();

        IEnumerator GoIn()
        {
            hall = new FakeHall();
            hall.Fill();
            CabinetScreen.Source = hall;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.WorldScene);
            yield return Waits.Until(() => Lobby != null && Lobby.Shown == HallPanel.None && Lobby.people.Me != null, "Never got in", 20);
        }

        IEnumerator GoOut()
        {
            WorldSession.Current.Dispose();
            WorldSession.Forget();
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene);
            yield return null;
            yield return Resources.UnloadUnusedAssets();
            GC.Collect();
        }

        [UnityTest, Timeout(400000)]
        public IEnumerator WhatAFullHallCosts()
        {
            yield return GoIn();
            yield return Measure();
            yield return GoOut();
            var held = new List<(long Unity, long Graphics, long Managed, int Objects)>();
            for (int i = 0; i < 10; i++)
            {
                yield return GoIn();
                for (int frame = 0; frame < 20; frame++) { hall.Walk(); yield return null; }
                yield return GoOut();
                held.Add((Profiler.GetTotalAllocatedMemoryLong() - Profiler.GetMonoHeapSizeLong(), Profiler.GetAllocatedMemoryForGraphicsDriver(), Profiler.GetMonoUsedSizeLong(),
                    Resources.FindObjectsOfTypeAll<Texture>().Length + Resources.FindObjectsOfTypeAll<Mesh>().Length + Resources.FindObjectsOfTypeAll<Material>().Length + Resources.FindObjectsOfTypeAll<GameObject>().Length));
            }
            string All(Func<(long Unity, long Graphics, long Managed, int Objects), string> part) => string.Join(" ", held.Select(part));
            report.AppendLine("On Entry after each of ten visits, MB: Unity's " + All(now => Mega(now.Unity).ToString("0.0")) + "; graphics " + All(now => Mega(now.Graphics).ToString("0.0")) + "; managed "
                + All(now => Mega(now.Managed).ToString("0.0")) + "; pictures, meshes, materials and objects " + All(now => now.Objects.ToString()));
            Assert.That(held[^1].Objects - held[2].Objects, Is.LessThan(5), "Something of every visit stays.");
            Assert.That(Mega(held[^1].Unity + held[^1].Graphics + held[^1].Managed - held[2].Unity - held[2].Graphics - held[2].Managed), Is.LessThan(20), "It grows with every visit.");
        }

        IEnumerator Measure()
        {
            var lobby = Lobby;
            var views = new (string Name, Vector3 At, float Yaw)[]
            {
                ("From the door", new Vector3(0, 0, -4.2f), 0), ("Before the cabinets", new Vector3(-2.4f, 0, 0.8f), 0), ("From the corner", new Vector3(7, 0, -4.5f), -55),
            };
            // Drawn as on a full screen, also where the Editor has no window.
            var target = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            Camera.main.targetTexture = target;
            using var triangles = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count");
            using var draws = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count");
            using var passes = ProfilerRecorder.StartNew(ProfilerCategory.Render, "SetPass Calls Count");
            foreach (var (name, at, yaw) in views)
            {
                lobby.walker.Place(at, yaw);
                lobby.eye.Follow(lobby.walker.transform, yaw);
                for (int i = 0; i < 30; i++) { hall.Walk(); yield return new WaitForSecondsRealtime(0.1f); }
                var times = new List<double>();
                long most = 0, calls = 0, sets = 0;
                var watch = Stopwatch.StartNew();
                double walked = 0;
                for (int i = 0; i < Frames; i++)
                {
                    double before = watch.Elapsed.TotalMilliseconds;
                    if (before - walked > 100) { walked = before; hall.Walk(); }
                    yield return null;
                    times.Add(watch.Elapsed.TotalMilliseconds - before);
                    most = Math.Max(most, triangles.LastValue); calls = Math.Max(calls, draws.LastValue); sets = Math.Max(sets, passes.LastValue);
                }
                times.Sort();
                report.AppendLine($"{name}: {hall.Welcome.Players.Count} people, a frame {times[Frames / 2]:0.0} ms (one of twenty over {times[Frames * 19 / 20]:0.0}), {most} triangles, {calls} draw calls, {sets} set passes");
                Assert.That(most, Is.LessThanOrEqualTo(MostTriangles), name);
            }
            Camera.main.targetTexture = null;
            target.Release();
            report.AppendLine($"Memory in the hall: {Mega(Profiler.GetTotalAllocatedMemoryLong()):0} MB, graphics {Mega(Profiler.GetAllocatedMemoryForGraphicsDriver()):0} MB, managed {Mega(Profiler.GetMonoUsedSizeLong()):0} MB");
        }
    }
}
