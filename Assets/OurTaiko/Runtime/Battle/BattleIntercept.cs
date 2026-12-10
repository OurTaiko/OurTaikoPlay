using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Art = OurTaiko.Battle.BattleView.Art;
using Layer = OurTaiko.Battle.BattleView.Layer;

namespace OurTaiko.Battle
{
    /// <summary>
    /// What a boss throws across the lane during its fight: one set of patterns in normal time and
    /// another in GOGO time, on a schedule that loops. The patterns are PyTaikoGreen's
    /// enso_intercepts.lua baked frame by frame (Documentation/bake-enso-intercepts.lua, which
    /// describes the data); the schedule is its enso_battle.lua draw_intercept, GPL-3.0. Frames are
    /// the skin's 60 a second, positions its 1280x720 pixels.
    /// </summary>
    internal sealed class BattleIntercept
    {
        const double Frame = 1000.0 / 60;

        struct Picture
        {
            public string Key;
            public float X, Y, Sx, Sy, Rot, Fade, Ax, Ay;
            public bool Add;
        }

        sealed class Pattern
        {
            public float Len;
            public (int Frame, string Sound)[] Cues;
            public Picture[][] Frames;
        }

        sealed class Mode
        {
            /// <summary>Frames a pattern takes to leave when the time changes or the song ends.</summary>
            public float Fade;
            /// <summary>The frame, since the schedule began, a pattern starts on (0: none; the last event restarts it).</summary>
            public (float At, int Pattern)[] Events;
            public string[][] Sounds;
            public Pattern[] Patterns;
        }

        /// <summary>A pattern on screen: when it started and, once it leaves, since when.</summary>
        sealed class Playing
        {
            public double Start;
            public double? Out;
            public bool Gogo;
            public Pattern Pattern;
            public Mode Mode;
            public int Cued;
        }

        /// <summary>Where a mode's schedule stands: frames since it began and its next event.</summary>
        sealed class Clock { public double T; public int Next; }

        readonly Mode normal, gogoMode;
        readonly Pattern always;
        readonly Art art;
        readonly Material additive;
        readonly PackAudio audio;
        readonly List<Playing> playing = new List<Playing>();
        readonly Clock normalClock = new Clock(), gogoClock = new Clock();
        double start = double.NaN, last;
        double? overAt;
        bool gogo;

        /// <summary>The stage's interceptions; null for a stage whose boss has none.</summary>
        public static BattleIntercept Load(BattleSeries series, int stage, Art art, Material additive, PackAudio audio)
        {
            var data = series.Load<TextAsset>("intercept/intercept_" + stage);
            return data == null ? null : new BattleIntercept(JObject.Parse(data.text), art, additive, audio);
        }

        BattleIntercept(JObject data, Art art, Material additive, PackAudio audio)
        {
            this.art = art;
            this.additive = additive;
            this.audio = audio;
            var keys = data["keys"].ToObject<string[]>();
            normal = ReadMode(data["normal"], keys);
            gogoMode = data["gogo"].Type == JTokenType.String ? normal : ReadMode(data["gogo"], keys);
            if (data["always"] != null) always = ReadPattern(data["always"], keys);
        }

        static Mode ReadMode(JToken data, string[] keys)
        {
            var events = (JArray)data["events"];
            var patterns = (JArray)data["patterns"];
            var mode = new Mode
            {
                Fade = (float)data["fade"],
                Events = new (float, int)[events.Count],
                Sounds = data["sounds"].ToObject<string[][]>(),
                Patterns = new Pattern[patterns.Count],
            };
            for (int i = 0; i < events.Count; i++) mode.Events[i] = ((float)events[i][0], (int)events[i][1]);
            for (int i = 0; i < patterns.Count; i++) mode.Patterns[i] = ReadPattern(patterns[i], keys);
            return mode;
        }

        /// <summary>
        /// One baked pattern: its length, its sound cues and, per frame, the pictures drawn
        /// ([key index, x, y, sx, sy, rot, fade, ax, ay, add]).
        /// </summary>
        static Pattern ReadPattern(JToken data, string[] keys)
        {
            var cues = (JArray)data["cues"];
            var frames = (JArray)data["frames"];
            var pattern = new Pattern { Len = (float)data["len"], Cues = new (int, string)[cues.Count], Frames = new Picture[frames.Count][] };
            for (int i = 0; i < cues.Count; i++) pattern.Cues[i] = ((int)cues[i][0], (string)cues[i][1]);
            for (int i = 0; i < frames.Count; i++)
            {
                var drawn = (JArray)frames[i];
                var pictures = pattern.Frames[i] = new Picture[drawn.Count];
                for (int j = 0; j < drawn.Count; j++)
                {
                    var p = (JArray)drawn[j];
                    pictures[j] = new Picture
                    {
                        Key = keys[(int)p[0]], X = (float)p[1], Y = (float)p[2], Sx = (float)p[3], Sy = (float)p[4],
                        Rot = (float)p[5], Fade = (float)p[6], Ax = (float)p[7], Ay = (float)p[8], Add = (int)p[9] != 0,
                    };
                }
            }
            return pattern;
        }

        /// <summary>GOGO time began or ended: the patterns of the other time leave.</summary>
        public void SetGogo(double ms, bool on)
        {
            if (gogo == on) return;
            gogo = on;
            foreach (var a in playing)
                if (a.Gogo != on && !a.Out.HasValue) a.Out = ms;
        }

        /// <summary>Moves the schedule of the current time on to `ms`, starts what is due and draws what plays.</summary>
        /// <param name="ms">The song's time.</param>
        /// <param name="ended">The song is over, so nothing new starts and what plays leaves.</param>
        public void Draw(Layer layer, double ms, bool ended)
        {
            if (double.IsNaN(start)) start = last = ms;
            if (ended && !overAt.HasValue)
            {
                overAt = ms;
                foreach (var a in playing) a.Out ??= ms;
            }
            if (!overAt.HasValue)
            {
                var clock = gogo ? gogoClock : normalClock;
                var mode = gogo ? gogoMode : normal;
                clock.T += (ms - last) / Frame;
                var next = mode.Events[clock.Next];
                if (clock.T >= next.At)
                {
                    if (next.Pattern > 0)
                        playing.Add(new Playing { Start = ms, Gogo = gogo, Pattern = mode.Patterns[next.Pattern - 1], Mode = mode });
                    if (clock.Next < mode.Sounds.Length)
                        foreach (string sound in mode.Sounds[clock.Next]) audio.Effect(sound);
                    if (++clock.Next >= mode.Events.Length) { clock.T = 0; clock.Next = 0; }
                }
            }
            last = ms;
            if (always != null)
            {
                float fade = overAt.HasValue ? Mathf.Max(0, 1 - (float)((ms - overAt.Value) / Frame / 25)) : 1;
                if (fade > 0) Show(layer, always, (ms - start) / Frame % always.Len, fade);
            }
            for (int i = playing.Count - 1; i >= 0; i--)
            {
                var a = playing[i];
                double f = (ms - a.Start) / Frame;
                float fade = 1;
                if (a.Out.HasValue)
                {
                    float q = (float)((ms - a.Out.Value) / Frame / a.Mode.Fade);
                    fade = a.Gogo ? (1 - q) * (1 - q) : 1 - q;
                    // The squared fade comes back up past its end.
                    if (q >= 1) fade = 0;
                }
                if (f >= a.Pattern.Len || fade <= 0) { playing.RemoveAt(i); continue; }
                while (a.Cued < a.Pattern.Cues.Length && a.Pattern.Cues[a.Cued].Frame <= f) audio.Effect(a.Pattern.Cues[a.Cued++].Sound);
                Show(layer, a.Pattern, f, Mathf.Min(fade, 1));
            }
        }

        /// <summary>The pictures of a pattern's frame `f`, faded by `fade`.</summary>
        void Show(Layer layer, Pattern pattern, double f, float fade)
        {
            int frame = (int)Math.Floor(f);
            if (frame < 0 || frame >= pattern.Frames.Length) return;
            foreach (var p in pattern.Frames[frame])
                layer.Sprite(art, p.Key, p.X, p.Y, p.Sx, p.Sy, p.Rot, p.Fade * fade, p.Add ? additive : null, p.Ax, p.Ay);
        }
    }
}
