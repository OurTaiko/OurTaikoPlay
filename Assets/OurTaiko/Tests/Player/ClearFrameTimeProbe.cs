#if OURTAIKO_FRAME_PROBE
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using OurTaiko.Chara;
using Unity.Profiling;
using Unity.Profiling.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Debug = UnityEngine.Debug;

namespace OurTaiko.Tests
{
    /// <summary>
    /// Measures a play's frame times against the soul gauge (ClearFrameTime.md). Only in a Player
    /// built by OurTaiko.Editor.FrameProbeBuild, and only when it is started with
    /// <c>-frameProbe &lt;config.json&gt;</c>: it plays a generated, even chart on auto, holds the gauge at one
    /// tier after another and writes every frame's times to the config's output folder.
    /// </summary>
    /// <remarks>
    /// What is held is only what is shown. The HUD and the Don read a gauge of the probe's
    /// (PlayerLane.SharedGauge) that no judgment moves; the backdrop is taken from the scene and
    /// told each frame what its player is doing (StageView.Show), part by part, so that one part
    /// can follow the tier while the rest stay as they are at the base tier. The song's clock,
    /// notes and judgments run as in any play.
    /// </remarks>
    [DefaultExecutionOrder(32000)]
    public sealed class ClearFrameTimeProbe : MonoBehaviour
    {
        [Serializable]
        public sealed class Case
        {
            public string name;
            [Tooltip("The backdrop's sets by name; an empty one leaves that part out.")]
            public string header, scene, clear, troupe, footer, crowd, renda;
            [Tooltip("What follows the tier: all, stage, hud, dancers, header, scene, crowd, none.")]
            public string[] modes = { "all" };
            [Tooltip("The gauge against the clear line (0.99, 1.01...), or full.")]
            public string[] tiers = { "0.24", "0.26", "0.49", "0.51", "0.74", "0.76", "0.90", "0.99", "1.01", "full" };
            public int reps = 3;
            public float settle = 3, measure = 10;
            [Tooltip("Before the steady windows: times the clear line is crossed and dropped again, each recorded on its own.")]
            public int crossings;
            [Tooltip("The first crossing's frames, from half a second before it, go to a Profiler capture (<name>-crossing.raw); its times are then the profiler's too.")]
            public bool profileCrossing;
            [Tooltip("After the steady windows: seconds held at holdTier, recorded in windows of `measure` (a whole song at one gauge).")]
            public float hold;
            public string holdTier = "1.01";
            [Tooltip("After everything else: tiers whose frames go to a Profiler capture (<name>-<tier>.raw).")]
            public string[] profile = Array.Empty<string>();
            public int profileFrames = 600;
            [Tooltip("After the profiles: tiers at which the graphics uGUI rebuilds are counted, over rebuildFrames frames (<name>-<tier>.rebuilds.tsv).")]
            public string[] rebuilds = Array.Empty<string>();
            public int rebuildFrames = 480;
        }

        [Serializable]
        public sealed class Config
        {
            public int width = 1920, height = 1080;
            [Tooltip("Application.targetFrameRate; -1 is uncapped.")]
            public int frameRate = -1;
            public string output;
            [Tooltip("What the parts that do not follow the tier are held at.")]
            public string baseTier = "0.24";
            [Tooltip("Profiler markers and counters recorded each frame, by name.")]
            public string[] markers = Array.Empty<string>();
            public Case[] cases = Array.Empty<Case>();
        }

        /// <summary>A tier: the gauge against the clear line, and whether it is full.</summary>
        readonly struct Tier
        {
            public readonly string Name;
            public readonly double Ratio;
            public readonly bool Full;
            public bool Clear => Full || Ratio >= 1;
            public Tier(string name)
            {
                Name = name;
                Full = name == "full";
                Ratio = Full ? double.NaN : double.Parse(name, CultureInfo.InvariantCulture);
            }
        }

        [Flags] enum Parts { None = 0, Hud = 1, Dancers = 2, Header = 4, Scene = 8, Crowd = 16, Stage = Dancers | Header | Scene | Crowd, All = Hud | Stage }

        const string Argument = "-frameProbe";
        const int Capacity = 1 << 17;
        /// <summary>The chart: a bar of 12 notes, 1.5 s long at 160 BPM, over and over for half an hour.</summary>
        const int Bars = 1200;
        const string Bar = "1011201110112011,";
        static readonly string[] Timings = { "dt", "cpu", "main", "render", "gpu", "presentWait" };

        Config config;
        PlayScene play;
        StageView stage;
        PlayerLane lane;
        SoulGauge gauge;
        StagePlayer[] shown = new StagePlayer[1];
        Tier baseTier, stageTier;
        Parts follow = Parts.All;
        bool leadFirst;
        bool driving;
        PropertyInfo chartTime;
        FieldInfo gaugePercent;

        readonly List<ProfilerRecorder> recorders = new List<ProfilerRecorder>();
        readonly List<bool> counters = new List<bool>();
        readonly List<string> columns = new List<string>();
        float[][] frames;
        int count;
        bool recording, spoiled;
        long lastTicks;
        readonly FrameTiming[] timing = new FrameTiming[1];
        FileStream raw;
        StreamWriter windows;
        byte[] bytes;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void StartProbe()
        {
            string path = Value(Argument);
            if (path == null) return;
            var probe = new GameObject(nameof(ClearFrameTimeProbe)).AddComponent<ClearFrameTimeProbe>();
            probe.config = JsonUtility.FromJson<Config>(File.ReadAllText(path));
            DontDestroyOnLoad(probe.gameObject);
        }

        static string Value(string name)
        {
            var args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, name);
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
        }

        IEnumerator Start()
        {
            Directory.CreateDirectory(config.output);
            baseTier = new Tier(config.baseTier);
            Silence();
            var song = InstallSong();
            var switcher = SceneSwitcher.EnsureInstance();
            switcher.Select(new PlayRequest(song, autoPlay: true));
            if (config.cases.Length > 0) switcher.SetPreparedStage(song, Choice(config.cases[0]));
            yield return SceneManager.LoadSceneAsync(switcher.SelectedPlayScene);
            while ((play = FindAnyObjectByType<PlayScene>()) == null || play.Session == null || play.SongTime < 1) yield return null;
            Screen.SetResolution(config.width, config.height, FullScreenMode.Windowed);
            yield return null;

            lane = play.Lane1;
            chartTime = typeof(PlayScene).GetProperty("ChartTime", BindingFlags.Instance | BindingFlags.NonPublic);
            gaugePercent = typeof(SoulGauge).GetField("percent", BindingFlags.Instance | BindingFlags.NonPublic);
            // No judgment moves a gauge of this many notes: it stays where it is put.
            gauge = new SoulGauge(100_000_000, play.Session.Chart.Course, play.Session.Chart.Level);
            lane.SharedGauge = gauge;
            stage = play.stage;
            play.stage = null;
            driving = stage != null;
            Open();
            Log($"{SystemInfo.deviceModel}, {SystemInfo.processorType}, {SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsDeviceType}), "
                + $"{SystemInfo.operatingSystem}; Unity {Application.unityVersion}, {Application.version}; development {Debug.isDebugBuild}");
            yield return null;
            Log($"{Screen.width}x{Screen.height} {Screen.fullScreenMode}, display {Screen.currentResolution}; targetFrameRate {Application.targetFrameRate}, "
                + $"vSyncCount {QualitySettings.vSyncCount}; skin {(Skin.Active ? "a pack of the player" : "the game's own")}");

            foreach (var item in config.cases)
            {
                yield return Run(item);
            }
            Close();
            Application.Quit(0);
        }

        IEnumerator Run(Case item)
        {
            var choice = Choice(item);
            stage.Use(choice);
            leadFirst = stage.Catalog.Troupe(choice.Troupe)?.leadFirst ?? false;
            Log($"case {item.name}: header {choice.Header}, scene {choice.Scene}, clear {choice.Clear}, troupe {choice.Troupe}, "
                + $"footer {choice.Footer}, crowd {choice.Crowd}, renda {choice.Renda}; leadFirst {leadFirst}");

            if (item.crossings > 0)
            {
                var below = new Tier("0.99");
                var above = new Tier("1.01");
                Apply(below, Parts.All);
                yield return Settle(Math.Max(item.settle, 4));
                for (int i = 0; i < item.crossings; i++)
                {
                    bool profiled = i == 0 && item.profileCrossing;
                    if (profiled)
                    {
                        StartProfile(item.name + "-crossing");
                        for (int frame = 0; frame < 60; frame++) yield return null;
                    }
                    Apply(above, Parts.All);
                    yield return Measure(item, "all", above, i, "cross-up", 2);
                    if (profiled) StopProfile();
                    yield return Settle(item.settle);
                    Apply(below, Parts.All);
                    yield return Measure(item, "all", below, i, "cross-down", 2);
                    yield return Settle(item.settle);
                }
            }

            for (int rep = 0; rep < item.reps; rep++)
            {
                foreach (var (mode, tier) in Order(item, rep))
                {
                    do
                    {
                        Apply(tier, Following(mode));
                        yield return Settle(item.settle);
                        yield return Measure(item, mode, tier, rep, "steady", item.measure);
                    }
                    while (spoiled);
                }
            }

            if (item.hold > 0)
            {
                var tier = new Tier(item.holdTier);
                Apply(tier, Parts.All);
                yield return Settle(item.settle);
                for (int i = 0; i * item.measure < item.hold; i++) yield return Measure(item, "all", tier, i, "hold", item.measure);
            }

            foreach (string name in item.profile)
            {
                var tier = new Tier(name);
                Apply(tier, Parts.All);
                yield return Settle(item.settle);
                StartProfile(item.name + "-" + name);
                for (int i = 0; i < item.profileFrames; i++) yield return null;
                StopProfile();
                Log($"profile {item.name} {name}: {item.profileFrames} frames");
            }

            foreach (string name in item.rebuilds)
            {
                Apply(new Tier(name), Parts.All);
                yield return Settle(item.settle);
                yield return CountRebuilds(item, name);
            }
        }

        /// <summary>
        /// Which graphics uGUI makes again, and in how many of the frames: what is waiting in
        /// CanvasUpdateRegistry's queues when the canvases are about to be drawn.
        /// </summary>
        IEnumerator CountRebuilds(Case item, string tier)
        {
            const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            var registry = CanvasUpdateRegistry.instance;
            var graphics = (IList<ICanvasElement>)typeof(CanvasUpdateRegistry).GetField("m_GraphicRebuildQueue", Hidden).GetValue(registry);
            var layouts = (IList<ICanvasElement>)typeof(CanvasUpdateRegistry).GetField("m_LayoutRebuildQueue", Hidden).GetValue(registry);
            var counts = new Dictionary<(string, ICanvasElement), int>();
            void Count(string queue, IList<ICanvasElement> elements)
            {
                for (int i = 0; i < elements.Count; i++)
                {
                    var key = (queue, elements[i]);
                    counts[key] = counts.TryGetValue(key, out int seen) ? seen + 1 : 1;
                }
            }
            void Before() { Count("graphic", graphics); Count("layout", layouts); }
            Canvas.preWillRenderCanvases += Before;
            for (int i = 0; i < item.rebuildFrames; i++) yield return null;
            Canvas.preWillRenderCanvases -= Before;
            var lines = counts.OrderByDescending(pair => pair.Value)
                .Select(pair => $"{pair.Value / (float)item.rebuildFrames:F3}\t{pair.Key.Item1}\t{(pair.Key.Item2.IsDestroyed() ? "(destroyed)" : PathOf(pair.Key.Item2.transform))}");
            File.WriteAllLines(Path.Combine(config.output, $"{item.name}-{tier}.rebuilds.tsv"), lines.Prepend("per_frame\tqueue\telement"));
            Log($"rebuilds {item.name} {tier}: {counts.Values.Sum() / (float)item.rebuildFrames:F1} a frame");
        }

        static string PathOf(Transform at) => at.parent == null ? at.name : PathOf(at.parent) + "/" + at.name;

        void StartProfile(string name)
        {
            Profiler.logFile = Path.Combine(config.output, name + ".raw");
            Profiler.enableBinaryLog = true;
            Profiler.maxUsedMemory = 512 << 20;
            Profiler.enabled = true;
        }

        static void StopProfile()
        {
            Profiler.enabled = false;
            Profiler.logFile = "";
        }

        /// <summary>
        /// The windows of one repetition, each mode at each tier, in an order of its own: up the
        /// tiers, down them, then shuffled, so that no tier is always measured after the same one.
        /// </summary>
        static List<(string, Tier)> Order(Case item, int rep)
        {
            var order = new List<(string, Tier)>();
            foreach (string mode in item.modes)
                foreach (string tier in item.tiers)
                    order.Add((mode, new Tier(tier)));
            if (rep % 3 == 1) order.Reverse();
            else if (rep % 3 == 2)
            {
                var random = new System.Random(rep);
                for (int i = order.Count - 1; i > 0; i--)
                {
                    int j = random.Next(i + 1);
                    (order[i], order[j]) = (order[j], order[i]);
                }
            }
            return order;
        }

        static Parts Following(string mode) => mode switch
        {
            "all" => Parts.All,
            "stage" => Parts.Stage,
            "hud" => Parts.Hud,
            "dancers" => Parts.Dancers,
            "header" => Parts.Header,
            "scene" => Parts.Scene,
            "crowd" => Parts.Crowd,
            "none" => Parts.None,
            _ => throw new ArgumentException("no such mode: " + mode),
        };

        static StageChoice Choice(Case item) => new StageChoice
        {
            Header = Name(item.header), Scene = Name(item.scene), Clear = string.IsNullOrEmpty(item.clear) ? StagePack.None : item.clear,
            Troupe = Name(item.troupe), Footer = Name(item.footer), Crowd = Name(item.crowd), Renda = Name(item.renda),
        };

        static string Name(string set) => string.IsNullOrEmpty(set) ? null : set;

        /// <summary>Holds the gauge at a tier for the parts that follow it, and at the base tier for the rest.</summary>
        void Apply(Tier tier, Parts parts)
        {
            follow = parts;
            stageTier = tier;
            var hud = (parts & Parts.Hud) != 0 ? tier : baseTier;
            double points = hud.Full ? SoulGauge.MaximumPoints : hud.Ratio * gauge.ClearPoints;
            gaugePercent.SetValue(gauge, points / 100);
        }

        /// <summary>After the play has drawn its frame: the backdrop as the tier has it, and the frame's times.</summary>
        void Update()
        {
            if (!driving) return;
            if (play == null) { Fail("the play scene went away"); return; }
            if (play.IsPaused)
            {
                // The window lost the focus and the play stopped: this window does not count, and the
                // play goes on whether the focus is back or not.
                spoiled = true;
                play.Resume();
            }
            Silence();
            if (Application.targetFrameRate != config.frameRate) Application.targetFrameRate = config.frameRate;
            if (QualitySettings.vSyncCount != 0) QualitySettings.vSyncCount = 0;
            Drive();
            Record();
        }

        void Drive()
        {
            double time = (double)chartTime.GetValue(play);
            double bpm = play.Session.BpmAt(time);
            bool clear = stageTier.Clear;
            double ratio = stageTier.Full ? (double)SoulGauge.MaximumPoints / gauge.ClearPoints : stageTier.Ratio;
            if (stage.dancers != null)
                stage.dancers.Pinned = (follow & Parts.Dancers) != 0 ? (int?)null : DancerTroupe.CountFor(baseTier.Ratio, baseTier.Clear, leadFirst);
            shown[0] = new StagePlayer { Gauge = ratio, Clear = clear, GaugeFull = stageTier.Full };
            stage.Show(time, bpm, shown);
            if ((follow & Parts.Header) == 0) foreach (var header in stage.headers) header.Cleared = baseTier.Clear;
            if ((follow & Parts.Scene) == 0 && stage.scene != null) stage.scene.Cleared = baseTier.Clear;
            if ((follow & Parts.Crowd) == 0 && stage.crowd != null) stage.crowd.Cleared = baseTier.Full;
        }

        void Record()
        {
            long ticks = Stopwatch.GetTimestamp();
            double dt = (ticks - lastTicks) * 1000.0 / Stopwatch.Frequency;
            lastTicks = ticks;
            FrameTimingManager.CaptureFrameTimings();
            if (!recording || count >= Capacity) return;
            bool timed = FrameTimingManager.GetLatestTimings(1, timing) > 0;
            frames[0][count] = (float)dt;
            frames[1][count] = timed ? (float)timing[0].cpuFrameTime : float.NaN;
            frames[2][count] = timed ? (float)timing[0].cpuMainThreadFrameTime : float.NaN;
            frames[3][count] = timed ? (float)timing[0].cpuRenderThreadFrameTime : float.NaN;
            frames[4][count] = timed ? (float)timing[0].gpuFrameTime : float.NaN;
            frames[5][count] = timed ? (float)timing[0].cpuMainThreadPresentWaitTime : float.NaN;
            // A counter is read as it stands now (this frame's drawing is counted after the scripts,
            // so it is the frame before's); a marker's time is the last whole frame's.
            for (int i = 0; i < recorders.Count; i++)
                frames[Timings.Length + i][count] = !recorders[i].Valid ? float.NaN : counters[i] ? recorders[i].CurrentValue : recorders[i].LastValue;
            count++;
        }

        IEnumerator Settle(float seconds)
        {
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < until) yield return null;
        }

        /// <summary>Records every frame for `seconds`, then writes them out with what the backdrop was drawing.</summary>
        IEnumerator Measure(Case item, string mode, Tier tier, int rep, string kind, float seconds)
        {
            count = 0;
            spoiled = play.IsPaused;
            recording = true;
            double started = Time.realtimeSinceStartupAsDouble;
            while (Time.realtimeSinceStartupAsDouble - started < seconds) yield return null;
            recording = false;
            double took = Time.realtimeSinceStartupAsDouble - started;
            // Behind another window the system all but stops drawing: those frames say nothing either.
            if (config.frameRate > 0 && count < took * config.frameRate / 2) spoiled = true;

            long offset = raw.Position;
            int size = count * sizeof(float);
            foreach (var column in frames)
            {
                Buffer.BlockCopy(column, 0, bytes, 0, size);
                raw.Write(bytes, 0, size);
            }
            raw.Flush();
            Counts(out int dancers, out int layers, out int runs, out int vertices, out int triangles);
            windows.WriteLine("{" + string.Join(",", new[]
            {
                Field("case", item.name), Field("mode", mode), Field("tier", tier.Name), Field("kind", kind),
                $"\"rep\":{rep}", $"\"spoiled\":{(spoiled ? "true" : "false")}", $"\"frames\":{count}", $"\"offset\":{offset}",
                $"\"seconds\":{took.ToString("F3", CultureInfo.InvariantCulture)}",
                $"\"songTime\":{play.SongTime.ToString("F2", CultureInfo.InvariantCulture)}",
                $"\"dancers\":{dancers}", $"\"layers\":{layers}", $"\"runs\":{runs}", $"\"vertices\":{vertices}", $"\"triangles\":{triangles}",
                $"\"gaugePoints\":{gauge.Points.ToString(CultureInfo.InvariantCulture)}", $"\"hudClear\":{(gauge.IsClear ? "true" : "false")}",
            }) + "}");
            windows.Flush();
        }

        static string Field(string name, string value) => $"\"{name}\":\"{value}\"";

        /// <summary>What the backdrop draws now: the dancers on stage, and its clips' graphics and their meshes.</summary>
        void Counts(out int dancers, out int layers, out int runs, out int vertices, out int triangles)
        {
            dancers = stage.dancers != null && stage.dancers.Troupe != null ? stage.dancers.Troupe.Active : 0;
            layers = runs = vertices = triangles = 0;
            var field = typeof(OtanimView).GetField("runs", BindingFlags.Instance | BindingFlags.NonPublic);
            foreach (var view in Views())
            {
                if (view.RunCount == 0 || !view.isActiveAndEnabled) continue;
                layers++;
                runs += view.RunCount;
                var list = (IList)field.GetValue(view);
                for (int i = 0; i < view.RunCount && i < list.Count; i++)
                {
                    var run = list[i];
                    vertices += ((ICollection)run.GetType().GetField("vertices").GetValue(run)).Count;
                    triangles += ((ICollection)run.GetType().GetField("indices").GetValue(run)).Count / 3;
                }
            }
        }

        /// <summary>Every clip view of the backdrop's parts, the dancers' among them.</summary>
        IEnumerable<OtanimView> Views()
        {
            var parts = new List<Component>(stage.headers);
            parts.Add(stage.scene); parts.Add(stage.footer); parts.Add(stage.crowd);
            if (stage.renda != null) parts.AddRange(stage.renda);
            if (stage.dancers != null) parts.AddRange(stage.dancers.dancers);
            var seen = new HashSet<OtanimView>();
            foreach (var part in parts)
            {
                if (part == null) continue;
                foreach (var view in part.GetComponentsInChildren<OtanimView>(true))
                    if (seen.Add(view)) yield return view;
            }
        }

        void Open()
        {
            var available = new List<ProfilerRecorderHandle>();
            ProfilerRecorderHandle.GetAvailable(available);
            var byName = new Dictionary<string, ProfilerRecorderHandle>();
            var names = new List<string>();
            foreach (var handle in available)
            {
                var description = ProfilerRecorderHandle.GetDescription(handle);
                names.Add(description.Category.Name + "\t" + description.Name + "\t" + description.UnitType);
                if (!byName.ContainsKey(description.Name)) byName[description.Name] = handle;
            }
            names.Sort(StringComparer.Ordinal);
            File.WriteAllLines(Path.Combine(config.output, "available-markers.txt"), names);

            columns.AddRange(Timings);
            foreach (string name in config.markers)
            {
                if (!byName.TryGetValue(name, out var handle)) { UnityEngine.Debug.LogWarning("FRAME PROBE: no marker named " + name); continue; }
                var recorder = new ProfilerRecorder(handle, 1, ProfilerRecorderOptions.Default);
                recorder.Start();
                recorders.Add(recorder);
                counters.Add(ProfilerRecorderHandle.GetDescription(handle).Category.Name == "Render");
                columns.Add(name);
            }
            frames = new float[columns.Count][];
            for (int i = 0; i < frames.Length; i++) frames[i] = new float[Capacity];
            bytes = new byte[Capacity * sizeof(float)];
            raw = new FileStream(Path.Combine(config.output, "frames.bin"), FileMode.Create, FileAccess.Write);
            windows = new StreamWriter(Path.Combine(config.output, "windows.jsonl"), false, new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(config.output, "columns.txt"), string.Join("\n", columns) + "\n");
            lastTicks = Stopwatch.GetTimestamp();
        }

        void Log(string line)
        {
            Debug.Log("FRAME PROBE: " + line);
            File.AppendAllText(Path.Combine(config.output, "run.log"), line + "\n");
        }

        void Fail(string why)
        {
            driving = false;
            Debug.LogError("FRAME PROBE: " + why);
            Close();
            Application.Quit(2);
        }

        void Close()
        {
            driving = false;
            foreach (var recorder in recorders) recorder.Dispose();
            recorders.Clear();
            windows?.Dispose();
            raw?.Dispose();
            windows = null;
            raw = null;
        }

        void OnDestroy() => Close();

        /// <summary>The game plays through BASS, past Unity's mixer: nothing is to be heard while measuring.</summary>
        static void Silence()
        {
            if (ManagedBass.Bass.GlobalStreamVolume == 0 && ManagedBass.Bass.GlobalSampleVolume == 0) return;
            ManagedBass.Bass.GlobalStreamVolume = 0;
            ManagedBass.Bass.GlobalSampleVolume = 0;
            ManagedBass.Bass.GlobalMusicVolume = 0;
        }

        /// <summary>Writes the chart to a songs folder of the probe's own and has the library read it.</summary>
        static SongDefinition InstallSong()
        {
            string root = Path.Combine(Application.temporaryCachePath, "frame-probe-songs");
            if (Directory.Exists(root)) Directory.Delete(root, true);
            Directory.CreateDirectory(root);
            var chart = new StringBuilder("TITLE:Frame Probe\nBPM:160\nOFFSET:0\n\nCOURSE:Oni\nLEVEL:8\n#START\n");
            for (int i = 0; i < Bars; i++) chart.Append(Bar).Append('\n');
            chart.Append("#END\n");
            File.WriteAllText(Path.Combine(root, "FrameProbe.tja"), chart.ToString());
            var library = LocalSongLibrary.EnsureInstance();
            library.UseRoot(root);
            return library.Songs.First(song => song.name == "FrameProbe");
        }
    }
}
#endif
