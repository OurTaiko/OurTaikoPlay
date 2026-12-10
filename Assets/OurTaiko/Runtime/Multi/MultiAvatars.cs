using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace OurTaiko.Multi
{
    /// <summary>
    /// Players' account pictures for マルチ演奏: fetched once by address, decoded (the account center
    /// serves WebP; unity.webp reads it) and kept in two shapes: a disc for the room's cards and
    /// ranking, and the whole square for the play scene's scoreboard, which lays it behind a card.
    /// Get and GetSquare answer at once, with the picture when it is here and null while it is on
    /// its way or when there is none; Loaded says when one arrived, for whoever drew a placeholder
    /// meanwhile.
    /// </summary>
    public static class MultiAvatars
    {
        /// <summary>
        /// The sides of a kept picture's disc and square; the two below are the most bytes a
        /// picture may have and how many pictures are kept.
        /// </summary>
        public const int Size = 128, SquareSize = 256;
        public const long ByteLimit = 2 * 1024 * 1024;
        public const int Kept = 96;
        const int SourceLimit = 2048;

        public static event Action Loaded;
        /// <summary>Fetches a picture's bytes (DownloadAsync). Tests may put their own here.</summary>
        public static Func<string, CancellationToken, Task<byte[]>> Fetch { get; set; } = DownloadAsync;

        static readonly Dictionary<string, (Sprite Disc, Sprite Square)> ready = new Dictionary<string, (Sprite, Sprite)>();
        static readonly List<string> order = new List<string>();
        /// <summary>Asked for, and either still coming or not to be had.</summary>
        static readonly HashSet<string> asked = new HashSet<string>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            ready.Clear(); order.Clear(); asked.Clear();
            Loaded = null; Fetch = DownloadAsync;
        }

        /// <summary>The picture at an address as a disc, or null: not here yet, none to be had, or no address.</summary>
        public static Sprite Get(string url) => Find(url).Disc;
        /// <summary>The same picture uncut: its middle square.</summary>
        public static Sprite GetSquare(string url) => Find(url).Square;

        static (Sprite Disc, Sprite Square) Find(string url)
        {
            if (string.IsNullOrEmpty(url)) return default;
            if (ready.TryGetValue(url, out var kept) && kept.Disc != null) return kept;
            if (asked.Add(url)) _ = LoadAsync(url);
            return default;
        }

        /// <summary>
        /// Whether a picture may be fetched from an address. Only what a browser would call secure,
        /// or this machine (a development server).
        /// </summary>
        public static bool IsAllowed(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
            return uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback;
        }

        static async Task LoadAsync(string url)
        {
            try
            {
                if (!IsAllowed(url)) return;
                byte[] bytes = await Fetch(url, CancellationToken.None);
                var source = Online.Pictures.Decode(bytes, SourceLimit);
                if (source == null) return;
                var pixels = source.GetPixels32();
                int width = source.width, height = source.height;
                UnityEngine.Object.Destroy(source);
                ready[url] = (Shape(pixels, width, height, Size, true), Shape(pixels, width, height, SquareSize, false));
                order.Add(url);
                // The oldest make room; a screen still showing one draws its placeholder next time.
                while (order.Count > Kept)
                {
                    if (ready.TryGetValue(order[0], out var old))
                        foreach (var sprite in new[] { old.Disc, old.Square })
                            if (sprite != null) { UnityEngine.Object.Destroy(sprite.texture); UnityEngine.Object.Destroy(sprite); }
                    ready.Remove(order[0]); asked.Remove(order[0]);
                    order.RemoveAt(0);
                }
                Loaded?.Invoke();
            }
            catch (Exception error)
            {
                // A player without a picture that can be shown keeps the placeholder.
                Log.Debug("Multi", "Avatar not shown: " + error.Message);
            }
        }

        /// <summary>
        /// A picture's bytes. The account center gives full addresses; one on the canonical
        /// distribution root (https://distrib.ourtaiko.org/sso/avatars/...) is read from the same
        /// path on the player's root (the mirror in mainland China), and from the canonical address
        /// when that fails (Online.Distribution). Any other address is read as it is.
        /// </summary>
        public static async Task<byte[]> DownloadAsync(string url, CancellationToken cancel)
        {
            string path = Online.Distribution.PathOf(url);
            if (path == null) return await ReadAsync(url, cancel);
            var address = await Online.Distribution.LocateAsync(path, cancel: cancel);
            return await Online.Distribution.FetchAsync(address, u => ReadAsync(u, cancel), cancel);
        }

        static async Task<byte[]> ReadAsync(string url, CancellationToken cancel)
        {
            using var response = await Online.OurTaikoHttpClient.GetAsync(url, TimeSpan.FromSeconds(15), cancel, HttpCompletionOption.ResponseHeadersRead);
            if (!response.IsSuccessStatusCode) throw new IOException("HTTP " + (int)response.StatusCode);
            if ((response.Content.Headers.ContentLength ?? 0) > ByteLimit) throw new IOException("too large");
            using var stream = await response.Content.ReadAsStreamAsync();
            var buffer = new byte[32768];
            var output = new MemoryStream();
            while (true)
            {
                int read = await stream.ReadAsync(buffer, 0, buffer.Length, cancel);
                if (read == 0) break;
                if (output.Length + read > ByteLimit) throw new IOException("too large");
                output.Write(buffer, 0, read);
            }
            return output.ToArray();
        }

        /// <summary>The middle square of a picture, scaled.</summary>
        /// <param name="size">The side of the result, in pixels.</param>
        /// <param name="disc">Cuts it to a disc with a soft edge.</param>
        static Sprite Shape(Color32[] from, int width, int height, int size, bool disc)
        {
            int side = Math.Min(width, height);
            int left = (width - side) / 2, bottom = (height - side) / 2;
            var to = new Color32[size * size];
            float step = (float)side / size, radius = size / 2f;
            // Shrinking averages the source pixels under each new one; enlarging takes the nearest.
            int span = Math.Max(1, Mathf.CeilToInt(step));
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - radius, dy = y + 0.5f - radius;
                    float cover = disc ? Mathf.Clamp01(radius - Mathf.Sqrt(dx * dx + dy * dy)) : 1;
                    if (cover <= 0) continue;
                    int sx = Math.Min(side - 1, (int)(x * step)), sy = Math.Min(side - 1, (int)(y * step));
                    int r = 0, g = 0, b = 0, a = 0, n = 0;
                    for (int v = sy; v < Math.Min(side, sy + span); v++)
                        for (int u = sx; u < Math.Min(side, sx + span); u++)
                        {
                            var c = from[(bottom + v) * width + left + u];
                            r += c.r; g += c.g; b += c.b; a += c.a; n++;
                        }
                    to[y * size + x] = new Color32((byte)(r / n), (byte)(g / n), (byte)(b / n), (byte)(a / n * cover));
                }
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
            texture.SetPixels32(to);
            texture.Apply(false, true);
            var sprite = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100, 0, SpriteMeshType.FullRect);
            sprite.hideFlags = HideFlags.DontSave;
            return sprite;
        }
    }
}
