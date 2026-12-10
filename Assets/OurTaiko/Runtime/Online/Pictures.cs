using System;
using UnityEngine;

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
            if (Application.isPlaying) UnityEngine.Object.Destroy(other);
            else UnityEngine.Object.DestroyImmediate(other);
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
        /// A copy of `source` with its longer side `longest`, drawn on the GPU. It is halved until
        /// one more step reaches the size: a single bilinear step from far above would skip pixels.
        /// </summary>
        static Texture2D Shrunk(Texture2D source, int longest, bool readable)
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
                if (last) break;
            }
            var active = RenderTexture.active;
            RenderTexture.active = held;
            var result = new Texture2D(width, height, TextureFormat.RGBA32, false);
            result.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            result.Apply(false, !readable);
            RenderTexture.active = active;
            RenderTexture.ReleaseTemporary(held);
            return result;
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
