using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.Rendering;

namespace OurTaiko.Online
{
    /// <summary>
    /// Pictures the servers send, as textures: WebP (playlist covers, account pictures), which
    /// unity.webp decodes, or anything Unity reads itself (PNG, JPEG).
    /// </summary>
    public static class Pictures
    {
        /// <summary>A WebP file by its RIFF header.</summary>
        public static bool IsWebP(byte[] bytes) => bytes != null && bytes.Length >= 16
            && bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == 'F'
            && bytes[8] == 'W' && bytes[9] == 'E' && bytes[10] == 'B' && bytes[11] == 'P';

        /// <summary>
        /// How large the picture is by its header, a WebP, a PNG or a JPEG; (0, 0) when it is none of them.
        /// Any thread.
        /// </summary>
        public static (int Width, int Height) SizeOf(byte[] bytes)
        {
            if (IsWebP(bytes))
            {
                WebP.Texture2DExt.GetWebPDimensions(bytes, out int width, out int height);
                return (width, height);
            }
            if (bytes == null || bytes.Length < 24) return default;
            int Two(int at) => bytes[at] << 8 | bytes[at + 1];
            // The first chunk of a PNG is its IHDR: width, height, four bytes each, the highest first.
            if (bytes[0] == 0x89 && bytes[1] == 'P' && bytes[2] == 'N' && bytes[3] == 'G')
                return Two(16) != 0 || Two(20) != 0 ? (int.MaxValue, int.MaxValue) : (Two(18), Two(22));
            if (bytes[0] != 0xFF || bytes[1] != 0xD8) return default;
            // A JPEG's segments, each FF, its kind and its length; the size is in the frame's (C0-CF but for C4, C8, CC).
            for (int at = 2; at + 9 < bytes.Length;)
            {
                if (bytes[at] != 0xFF) return default;
                int kind = bytes[at + 1];
                if (kind == 0xFF) { at++; continue; }
                if (kind >= 0xC0 && kind <= 0xCF && kind != 0xC4 && kind != 0xC8 && kind != 0xCC) return (Two(at + 7), Two(at + 5));
                at += 2 + (kind == 0x01 || kind >= 0xD0 && kind <= 0xD8 ? 0 : Two(at + 2));
            }
            return default;
        }

        /// <summary>
        /// `bytes` decoded, or null when they are not a picture or one wider or taller than `limit`
        /// (a broken WebP throws). A picture longer than `longest` on a side (0: any length) is scaled
        /// down to it, its proportions kept: a WebP as it is decoded, another once it is a texture.
        /// `readable` keeps the pixels for GetPixels; otherwise they are only on the GPU.
        /// </summary>
        public static Texture2D Decode(byte[] bytes, int limit, int longest = 0, bool readable = true)
        {
            if (bytes == null || bytes.Length < 16) return null;
            if (IsWebP(bytes)) return ReadWebP(bytes, limit, longest).ToTexture(readable);
            var other = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            Texture2D result = null;
            if (other.LoadImage(bytes, false) && other.width <= limit && other.height <= limit)
            {
                if (longest > 0 && Math.Max(other.width, other.height) > longest) result = Shrunk(other, longest, readable);
                else
                {
                    if (!readable) other.Apply(false, true);
                    return other;
                }
            }
            Discard(other);
            return result;
        }

        /// <summary>The size a picture of width x height has once its longer side is `longest`.</summary>
        static (int Width, int Height) Fit(int width, int height, int longest)
        {
            bool wide = width >= height;
            return (wide ? longest : Math.Max(1, (int)Math.Round((double)width * longest / height)),
                wide ? Math.Max(1, (int)Math.Round((double)height * longest / width)) : longest);
        }

        /// <summary>
        /// `source` with its longer side `longest`, drawn on the GPU, to be released (ReleaseTemporary). It is
        /// halved until one more step reaches the size: a single bilinear step from far above would skip pixels.
        /// </summary>
        static RenderTexture Drawn(Texture2D source, int longest)
        {
            var (width, height) = Fit(source.width, source.height, longest);
            Texture from = source;
            RenderTexture held = null;
            int w = source.width, h = source.height;
            while (true)
            {
                bool last = w <= 2 * width && h <= 2 * height;
                w = last ? width : Math.Max(width, w / 2); h = last ? height : Math.Max(height, h / 2);
                var step = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
                Graphics.Blit(from, step);
                if (held != null) RenderTexture.ReleaseTemporary(held);
                from = held = step;
                if (last) return held;
            }
        }

        /// <summary>A copy of `source` with its longer side `longest`.</summary>
        static Texture2D Shrunk(Texture2D source, int longest, bool readable)
        {
            var held = Drawn(source, longest);
            var active = RenderTexture.active;
            RenderTexture.active = held;
            var result = new Texture2D(held.width, held.height, TextureFormat.RGBA32, false);
            result.ReadPixels(new Rect(0, 0, held.width, held.height), 0, 0);
            result.Apply(false, !readable);
            RenderTexture.active = active;
            RenderTexture.ReleaseTemporary(held);
            return result;
        }

        /// <summary>
        /// A picture's pixels under Decode's rules, the main thread hardly held up by a large one: a WebP is
        /// decoded on a worker, another by Unity's own download thread, which wants it in a file, and made
        /// smaller and read back by the GPU. Called on the main thread; default when it is not a picture.
        /// </summary>
        public static async Task<Pixels> ReadAsync(byte[] bytes, int limit, int longest, CancellationToken cancel)
        {
            if (IsWebP(bytes)) return await Task.Run(() => ReadWebP(bytes, limit, longest), cancel);
            var (width, height) = SizeOf(bytes);
            if (width <= 0 || height <= 0 || width > limit || height > limit) return default;
            string file = Path.Combine(Application.temporaryCachePath, "picture-" + Guid.NewGuid().ToString("N"));
            Texture2D whole = null;
            RenderTexture small = null;
            try
            {
                await Task.Run(() => File.WriteAllBytes(file, bytes), cancel);
                using (var request = UnityWebRequestTexture.GetTexture(new Uri(file).AbsoluteUri, true))
                {
                    var sent = request.SendWebRequest();
                    while (!sent.isDone) { cancel.ThrowIfCancellationRequested(); await Task.Yield(); }
                    if (request.result != UnityWebRequest.Result.Success) return default;
                    whole = DownloadHandlerTexture.GetContent(request);
                }
                if (whole == null) return default;
                small = Drawn(whole, longest > 0 ? Math.Min(longest, Math.Max(whole.width, whole.height)) : Math.Max(whole.width, whole.height));
                var read = AsyncGPUReadback.Request(small, 0, TextureFormat.RGBA32);
                while (!read.done) { cancel.ThrowIfCancellationRequested(); await Task.Yield(); }
                if (read.hasError) return default;
                return new Pixels(read.GetData<byte>().ToArray(), small.width, small.height);
            }
            finally
            {
                if (small != null) RenderTexture.ReleaseTemporary(small);
                Discard(whole);
                File.Delete(file);
            }
        }

        static void Discard(Texture2D texture)
        {
            if (Application.isPlaying) UnityEngine.Object.Destroy(texture);
            else UnityEngine.Object.DestroyImmediate(texture);
        }

        /// <summary>
        /// A decoded picture before it is a texture: RGBA32 rows from the bottom up. Bytes is null
        /// when there is no picture.
        /// </summary>
        public readonly struct Pixels
        {
            public readonly byte[] Bytes;
            public readonly int Width, Height;
            public Pixels(byte[] bytes, int width, int height) { Bytes = bytes; Width = width; Height = height; }

            /// <summary>The picture as a texture; null without one. Main thread only, like any texture.</summary>
            public Texture2D ToTexture(bool readable)
            {
                if (Bytes == null) return null;
                var texture = new Texture2D(Width, Height, TextureFormat.RGBA32, false);
                texture.LoadRawTextureData(Bytes);
                texture.Apply(false, !readable);
                return texture;
            }
        }

        /// <summary>
        /// A WebP's pixels under Decode's rules (limit, longest). It touches nothing of Unity's, so a
        /// large picture can be decoded on a worker thread and made a texture afterwards.
        /// </summary>
        public static Pixels ReadWebP(byte[] bytes, int limit, int longest = 0)
        {
            if (!IsWebP(bytes)) return default;
            WebP.Texture2DExt.GetWebPDimensions(bytes, out int width, out int height);
            if (width <= 0 || height <= 0 || width > limit || height > limit) return default;
            WebP.Texture2DExt.ScalingFunction scale = null;
            if (longest > 0 && Math.Max(width, height) > longest)
            {
                var (w, h) = Fit(width, height, longest);
                scale = WebP.Texture2DExt.ScaleToSize(w, h);
            }
            byte[] pixels = WebP.Texture2DExt.LoadRGBAFromWebP(bytes, ref width, ref height, false, out WebP.Error error, scale);
            return error != WebP.Error.Success || pixels == null ? default : new Pixels(pixels, width, height);
        }
    }
}
