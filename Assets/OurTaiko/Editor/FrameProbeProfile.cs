using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor.Profiling;
using UnityEditorInternal;
using UnityEngine;

namespace OurTaiko.Editor
{
    /// <summary>
    /// Reads a Profiler capture the frame probe wrote (ClearFrameTimeProbe's .raw files) into a
    /// table: every marker of the main thread with its own time and its calls, a frame's median
    /// and its worst, and the frame that took longest marker by marker.
    /// </summary>
    public static class FrameProbeProfile
    {
        /// <summary>
        /// -profile &lt;file.raw&gt; (may be given several times) -profileOut &lt;folder&gt;: writes
        /// &lt;name&gt;.markers.tsv (per marker: frames it is in, median and worst self and total ms, median
        /// calls, median GC bytes), &lt;name&gt;.worst.tsv (the longest frames' markers) and
        /// &lt;name&gt;.frames.tsv (every frame's work, length and allocation).
        /// </summary>
        public static void Dump()
        {
            var args = Environment.GetCommandLineArgs();
            string output = null;
            var files = new List<string>();
            for (int i = 0; i + 1 < args.Length; i++)
            {
                if (args[i] == "-profile") files.Add(args[i + 1]);
                if (args[i] == "-profileOut") output = args[i + 1];
            }
            if (files.Count == 0 || output == null) throw new ArgumentException("-profile <file.raw> and -profileOut <folder> are required");
            Directory.CreateDirectory(output);
            foreach (string file in files) Dump(file, Path.Combine(output, Path.GetFileNameWithoutExtension(file)));
        }

        /// <summary>How many of the longest frames are written out, and how many markers of each.</summary>
        const int WorstFrames = 4, WorstMarkers = 24;

        sealed class Row
        {
            public readonly List<float> Self = new List<float>(), Total = new List<float>(), Calls = new List<float>(), Gc = new List<float>();
        }

        static void Dump(string file, string output)
        {
            ProfilerDriver.ClearAllFrames();
            if (!ProfilerDriver.LoadProfile(file, false)) throw new IOException("cannot read the capture " + file);
            int first = ProfilerDriver.firstFrameIndex, last = ProfilerDriver.lastFrameIndex;
            var rows = new Dictionary<string, Row>();
            var frames = new List<(int Index, float Ms)>();
            var perFrame = new Dictionary<int, Dictionary<string, (float Self, float Total, float Calls, float Gc)>>();
            for (int frame = first; frame <= last; frame++)
            {
                using var view = ProfilerDriver.GetHierarchyFrameDataView(frame, 0, HierarchyFrameDataView.ViewModes.MergeSamplesWithTheSameName,
                    HierarchyFrameDataView.columnSelfTime, false);
                if (view == null || !view.valid) continue;
                var seen = new Dictionary<string, (float, float, float, float)>();
                Walk(view, view.GetRootItemID(), seen);
                frames.Add((frame, view.frameTimeMs));
                perFrame[frame] = seen;
                foreach (var pair in seen)
                {
                    if (!rows.TryGetValue(pair.Key, out var row)) rows[pair.Key] = row = new Row();
                    row.Self.Add(pair.Value.Item1); row.Total.Add(pair.Value.Item2); row.Calls.Add(pair.Value.Item3); row.Gc.Add(pair.Value.Item4);
                }
            }
            if (frames.Count == 0) throw new IOException("the capture " + file + " has no frames");

            var text = new StringBuilder("marker\tframes\tself_p50_ms\tself_max_ms\ttotal_p50_ms\ttotal_max_ms\tcalls_p50\tgc_bytes_p50\tgc_bytes_max\n");
            foreach (var pair in rows.OrderByDescending(r => Median(r.Value.Self) * r.Value.Self.Count))
            {
                var row = pair.Value;
                text.Append(pair.Key).Append('\t').Append(row.Self.Count).Append('\t')
                    .Append(F(Median(row.Self))).Append('\t').Append(F(row.Self.Max())).Append('\t')
                    .Append(F(Median(row.Total))).Append('\t').Append(F(row.Total.Max())).Append('\t')
                    .Append(F(Median(row.Calls))).Append('\t').Append(F(Median(row.Gc))).Append('\t').Append(F(row.Gc.Max())).Append('\n');
            }
            File.WriteAllText(output + ".markers.tsv", text.ToString());

            // The frames whose scripts and drawing took longest, not the ones that waited longest for
            // the display; and every frame's work and allocation, to see where in the capture they are.
            float Work(int frame) => perFrame[frame].Where(m => !Waits(m.Key)).Sum(m => m.Value.Self);
            text = new StringBuilder();
            foreach (int worst in perFrame.Keys.OrderByDescending(Work).Take(WorstFrames))
            {
                float ms = frames[frames.FindIndex(f => f.Index == worst)].Ms;
                text.Append($"# frame {worst - first} of {frames.Count}: {F(Work(worst))} ms of work, {F(ms)} ms with its wait; its markers against their median frame\n"
                    + "marker\tself_ms\tself_p50_ms\ttotal_ms\tcalls\tgc_bytes\n");
                foreach (var pair in perFrame[worst].Where(m => !Waits(m.Key)).OrderByDescending(m => m.Value.Self).Take(WorstMarkers))
                    text.Append(pair.Key).Append('\t').Append(F(pair.Value.Self)).Append('\t').Append(F(Median(rows[pair.Key].Self))).Append('\t')
                        .Append(F(pair.Value.Total)).Append('\t').Append(F(pair.Value.Calls)).Append('\t').Append(F(pair.Value.Gc)).Append('\n');
            }
            File.WriteAllText(output + ".worst.tsv", text.ToString());

            text = new StringBuilder("frame\twork_ms\tframe_ms\tgc_bytes\n");
            foreach (var frame in frames)
                text.Append(frame.Index - first).Append('\t').Append(F(Work(frame.Index))).Append('\t').Append(F(frame.Ms)).Append('\t')
                    .Append(F(perFrame[frame.Index].TryGetValue("PlayerLoop", out var loop) ? loop.Gc : 0)).Append('\n');
            File.WriteAllText(output + ".frames.tsv", text.ToString());
            Debug.Log($"FRAME PROBE PROFILE: {file}: {frames.Count} frames, {rows.Count} markers");
        }

        static void Walk(HierarchyFrameDataView view, int item, Dictionary<string, (float, float, float, float)> seen)
        {
            var children = new List<int>();
            view.GetItemChildren(item, children);
            foreach (int child in children)
            {
                string name = view.GetItemName(child);
                seen.TryGetValue(name, out var sum);
                seen[name] = (sum.Item1 + view.GetItemColumnDataAsFloat(child, HierarchyFrameDataView.columnSelfTime),
                    sum.Item2 + view.GetItemColumnDataAsFloat(child, HierarchyFrameDataView.columnTotalTime),
                    sum.Item3 + view.GetItemColumnDataAsFloat(child, HierarchyFrameDataView.columnCalls),
                    sum.Item4 + view.GetItemColumnDataAsFloat(child, HierarchyFrameDataView.columnGcMemory));
                Walk(view, child, seen);
            }
        }

        /// <summary>A marker that is the main thread waiting (for the display, the render thread, a job), not working.</summary>
        static bool Waits(string marker) => marker.Contains("Wait") || marker == "Idle";

        static float Median(List<float> values)
        {
            var sorted = values.OrderBy(v => v).ToList();
            return sorted[sorted.Count / 2];
        }

        static string F(float value) => value.ToString("0.####", CultureInfo.InvariantCulture);
    }
}
