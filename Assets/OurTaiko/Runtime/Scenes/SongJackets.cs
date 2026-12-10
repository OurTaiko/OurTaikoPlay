using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using OurTaiko.Online;
using UnityEngine;

namespace OurTaiko
{
    // Songs' jackets (cover pictures) for song select. A server song's is the cover its chart
    // was uploaded with, read through the chart's resource manifest into the shared object
    // cache; a local song's is the PREIMAGE picture beside its TJA. Either is read and (a WebP)
    // decoded off the main thread and kept as a sprite; the Kept most lately shown stay. Get
    // answers at once, with the picture when it is here and null while it is on its way or when
    // the song has none; whoever draws it asks again each frame.
    public static class SongJackets
    {
        // The longest side a jacket is kept at (the server keeps up to 1600 px; the screen shows
        // 288 design pixels), and how many are kept.
        public const int Side = 512, Kept = 24;
        // The widest or tallest picture read, and the most bytes a local file may have (a
        // server's is limited by its manifest).
        const int SourceLimit = 4096;
        public const long FileLimit = 16L * 1024 * 1024;

        // Reads a server chart's jacket bytes, null when it has none (FromServer). Tests may put their own here.
        public static Func<OnlineChart, CancellationToken, Task<byte[]>> Fetch { get; set; } = FromServer;

        static readonly Dictionary<string, Sprite> ready = new Dictionary<string, Sprite>();
        // Keys of `ready`, the most lately shown last.
        static readonly List<string> order = new List<string>();
        // Asked for, and either still coming or not to be had.
        static readonly HashSet<string> asked = new HashSet<string>();
        static int generation;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Forget();
            Fetch = FromServer;
        }

        // Drops every jacket, the ones on their way too.
        public static void Forget()
        {
            generation++;
            foreach (var sprite in ready.Values) Release(sprite);
            ready.Clear(); order.Clear(); asked.Clear();
        }

        // The song's jacket, or null: not here yet, none to be had, or no song.
        public static Sprite Get(SongDefinition song)
        {
            if (song == null) return null;
            var chart = OnlineManager.Instance?.ChartOf(song);
            string file = chart == null ? song.jacketPath : null;
            if (chart == null && string.IsNullOrEmpty(file)) return null;
            string key = chart != null ? chart.Server + "/" + chart.Id : "file:" + file;
            if (ready.TryGetValue(key, out var kept))
            {
                if (order[order.Count - 1] != key) { order.Remove(key); order.Add(key); }
                return kept;
            }
            if (asked.Add(key)) _ = LoadAsync(key, chart != null ? () => Fetch(chart, CancellationToken.None) : () => Task.Run(() => ReadFile(file)));
            return null;
        }

        static Task<byte[]> FromServer(OnlineChart chart, CancellationToken cancel)
        {
            var online = OnlineManager.Instance;
            if (online == null) throw new OnlineException("SERVER_NOT_CONNECTED");
            return online.Client.SongCoverAsync(chart, cancel);
        }

        static byte[] ReadFile(string file)
        {
            if (new FileInfo(file).Length > FileLimit) throw new IOException("too large");
            return File.ReadAllBytes(file);
        }

        static async Task LoadAsync(string key, Func<Task<byte[]>> read)
        {
            int started = generation;
            try
            {
                byte[] bytes = await read();
                if (started != generation) return;
                // A song without a jacket stays asked: it is not asked about again.
                if (bytes == null) return;
                Texture2D texture;
                if (Pictures.IsWebP(bytes))
                {
                    var pixels = await Task.Run(() => Pictures.ReadWebP(bytes, SourceLimit, Side));
                    if (started != generation) return;
                    texture = pixels.ToTexture(false);
                }
                // PNG and JPEG are Unity's to read, on this thread.
                else texture = Pictures.Decode(bytes, SourceLimit, Side, readable: false);
                if (texture == null) { Log.Warn("Songs", "Jacket of " + key + " is not a picture this game shows."); return; }
                texture.name = "Jacket " + key; texture.hideFlags = HideFlags.DontSave; texture.wrapMode = TextureWrapMode.Clamp;
                var sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100, 0, SpriteMeshType.FullRect);
                sprite.name = texture.name; sprite.hideFlags = HideFlags.DontSave;
                ready[key] = sprite; order.Add(key);
                // The ones shown longest ago make room; shown again, they are read from the cache or the file.
                while (order.Count > Kept)
                {
                    Release(ready[order[0]]);
                    ready.Remove(order[0]); asked.Remove(order[0]);
                    order.RemoveAt(0);
                }
            }
            catch (Exception error)
            {
                // Without its server or its file the song shows no jacket; the next time it is
                // shown it is asked for again.
                if (started == generation) asked.Remove(key);
                Log.Debug("Songs", "Jacket of " + key + " not shown: " + error.Message);
            }
        }

        static void Release(Sprite sprite)
        {
            if (sprite == null) return;
            var texture = sprite.texture;
            if (Application.isPlaying) { UnityEngine.Object.Destroy(sprite); UnityEngine.Object.Destroy(texture); }
            else { UnityEngine.Object.DestroyImmediate(sprite); UnityEngine.Object.DestroyImmediate(texture); }
        }
    }
}
