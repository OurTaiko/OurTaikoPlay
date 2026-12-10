using System;
using System.Collections.Generic;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>Plays encoded audio directly from a bundle or other packed text asset.</summary>
    internal sealed class PackAudio : IDisposable
    {
        readonly Func<string, TextAsset> find;
        readonly Dictionary<string, NativeAudioSample> samples = new();
        NativeAudioSample music;
        string track;

        public PackAudio(Func<string, TextAsset> find) => this.find = find;

        NativeAudioSample Resolve(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            if (samples.TryGetValue(key, out var sample) && sample?.IsDisposed != true) return sample;
            var asset = find(key);
            if (asset == null) return null;
            var engine = AudioEngine.EnsureInstance();
            if (!engine.Available) return null;
            try { return samples[key] = new NativeAudioSample(asset.bytes, engine, false); }
            catch (Exception error)
            {
                Log.Warn("PackAudio", key + ": " + error.Message);
                samples[key] = null;
                return null;
            }
        }

        static float Volume(AudioGroup group) => SettingManager.EnsureInstance().Settings.audio.volume.Gain(group);

        public void Music(string key)
        {
            if (track == key && music?.IsDisposed == false) return;
            music?.Stop();
            track = key;
            music = Resolve(key);
            music?.Play(Volume(AudioGroup.Bgm), true);
        }

        public void StopMusic()
        {
            music?.Stop();
            music = null; track = null;
        }

        /// <summary>A jingle takes the music's place: once through, or round the part it names if it names one.</summary>
        public void Jingle(string key)
        {
            music?.Stop();
            track = key;
            music = Resolve(key);
            music?.Play(Volume(AudioGroup.Bgm), music.NamesLoopPart);
        }

        public void Effect(string key) => Resolve(key)?.Play(Volume(key.StartsWith("vo_", StringComparison.Ordinal) ? AudioGroup.Voice : AudioGroup.Effects), false);
        public void Dispose()
        {
            foreach (var sample in samples.Values) sample?.Dispose();
            samples.Clear();
            music = null;
        }
    }
}
