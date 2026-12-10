using System;
using UnityEngine;
using Art = OurTaiko.Battle.BattleView.Art;
using Layer = OurTaiko.Battle.BattleView.Layer;

namespace OurTaiko.Battle
{
    /// <summary>
    /// The helpers PyTaikoGreen's battle scripts share (enso_battle.lua, enso_skills.lua, enso_stages.lua),
    /// for a series' figures and story players to time their frames with.
    /// </summary>
    public static class BattleMath
    {
        public const float FrameMs = 1000f / 60;
        public static float Clamp01(float v) => Mathf.Clamp01(v);
        /// <summary>Clamped: q outside [0, 1] stays at an end.</summary>
        public static float Lerp(float a, float b, float q) => a + (b - a) * Clamp01(q);
        /// <summary>How far f is from a to b, clamped to [0, 1].</summary>
        public static float Span(float f, float a, float b) => Clamp01((f - a) / (b - a));
        public static float EaseOut(float q) => 1 - (1 - q) * (1 - q);
        /// <summary>0 -> 1 over [a, b], then 1 -> 0 over [c, d]</summary>
        public static float Window(float f, float a, float b, float c, float d)
            => f < a || f >= d ? 0 : f < b ? (f - a) / (b - a) : f < c ? 1 : 1 - (f - c) / (d - c);
        /// <summary>0 at both ends of a cycle, 1 at `peak`</summary>
        public static float Swell(float u, float peak) => u < peak ? u / peak : (1 - u) / (1 - peak);
        /// <summary>A fixed pseudo-random value in [0, 1) per particle i and property k.</summary>
        public static float Rnd(int i, int k)
        {
            double v = Math.Sin(i * 12.9898 + k * 78.233) * 43758.5453;
            return (float)(v - Math.Floor(v));
        }
    }

    /// <summary>
    /// Draws the scripts' `spr` calls on a layer, and plays a sound once the first time it is due.
    /// Public as what a series' figures (IBattleBoss, IBattleCutin, IBattlePartner) draw with.
    /// </summary>
    public sealed class BattlePainter
    {
        readonly Layer layer;
        readonly Art art;
        readonly Material additive;
        /// <summary>What it draws on and from, for drawing past Spr (Layer.Put).</summary>
        public Layer Layer => layer;
        public Art Art => art;
        public Material Additive => additive;
        /// <summary>Everything drawn is moved by this and faded by Alpha (a boss rig shown away from its own spot).</summary>
        public float Dx, Dy, Alpha = 1;
        readonly PackAudio audio;

        /// <param name="audio">Null where nothing is to be heard (a story's reveal plays its sounds itself).</param>
        internal BattlePainter(Layer layer, Art art, Material additive, PackAudio audio = null)
        {
            this.layer = layer;
            this.art = art;
            this.additive = additive;
            this.audio = audio;
        }

        /// <summary>
        /// spr: a cel about (ax, ay) of its scaled size (the centre unless given), `rot` degrees clockwise.
        /// sx and sy default to s.
        /// </summary>
        public void Spr(string key, float x, float y, float s = 1, float sx = float.NaN, float sy = float.NaN, float rot = 0,
            float fade = 1, int frame = 0, bool add = false, float ax = .5f, float ay = .5f)
            => layer.Sprite(art, key, x + Dx, y + Dy, float.IsNaN(sx) ? s : sx, float.IsNaN(sy) ? s : sy, rot, fade * Alpha, add ? additive : null, ax, ay, frame);

        public void Fill(float x, float y, float width, float height, Color color) => layer.Fill(Texture2D.whiteTexture, x, y, width, height, color);

        public void Play(string sound) => audio?.Effect(sound);

        /// <summary>cue: plays `sound` once into `played`, the first time `ready` holds.</summary>
        public void Cue(System.Collections.Generic.HashSet<string> played, bool ready, string sound)
        {
            if (ready && played.Add(sound)) audio?.Effect(sound);
        }
    }
}
