using System;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace OurTaiko.Online
{
    /// <summary>
    /// The cache's files by what is in them: &lt;cache>/objects/&lt;first two of the hash>/&lt;SHA-256>.
    /// Whatever is downloaded from the distribution root by size and hash is kept here (a Don's
    /// files, the play backdrops), so one copy serves every thing that names it.
    /// </summary>
    public static class ObjectCache
    {
        public static string PathOf(string cacheRoot, string hash) => Path.Combine(cacheRoot, "objects", hash.Substring(0, 2), hash);

        /// <summary>Whether the text is a SHA-256 as the cache names files: 64 lowercase hex digits.</summary>
        public static bool ValidHash(string hash)
        {
            if (hash == null || hash.Length != 64) return false;
            foreach (char c in hash)
                if (!(c >= '0' && c <= '9' || c >= 'a' && c <= 'f')) return false;
            return true;
        }

        /// <summary>The bytes' SHA-256 in lowercase hex.</summary>
        public static string Sha256(byte[] data)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
        }

        /// <summary>The file at path is the one of that size and hash.</summary>
        public static bool Matches(string path, long size, string hash) =>
            File.Exists(path) && new FileInfo(path).Length == size && Matches(path, hash);

        /// <summary>
        /// The file at path is the one of that hash, whatever its size: for a file told by its hash
        /// alone.
        /// </summary>
        public static bool Matches(string path, string hash)
        {
            if (!File.Exists(path)) return false;
            using var stream = File.OpenRead(path);
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant() == hash;
        }

        /// <summary>
        /// How long a file's answer may take to begin; the body, however large, is bounded by the
        /// caller's token only.
        /// </summary>
        static readonly TimeSpan HeadersTimeout = TimeSpan.FromSeconds(30);

        /// <summary>
        /// One file's bytes from one address, checked against its size and hash.
        /// </summary>
        /// <param name="received">Told how many bytes have come, as they come.</param>
        public static async Task<byte[]> FetchAsync(string url, long size, string hash, Action<long> received, CancellationToken cancel)
        {
            var data = await FetchAsync(url, hash, size, received, cancel);
            if (data.LongLength != size) throw new InvalidDataException("the download of " + url + " does not match its size");
            return data;
        }

        /// <summary>
        /// One file's bytes from one address, checked against its hash: a file told by its hash alone.
        /// </summary>
        /// <param name="most">The most bytes the file may have.</param>
        public static async Task<byte[]> FetchAsync(string url, string hash, long most, Action<long> received, CancellationToken cancel)
        {
            long size = most;
            received?.Invoke(0);
            using var response = await OurTaikoHttpClient.GetAsync(url, HeadersTimeout, cancel, HttpCompletionOption.ResponseHeadersRead);
            if (!response.IsSuccessStatusCode) throw new HttpRequestException("HTTP " + (int)response.StatusCode + " for " + url);
            using var stream = await response.Content.ReadAsStreamAsync();
            var bytes = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(buffer, 0, buffer.Length, cancel)) > 0)
            {
                if (bytes.Length + read > size) throw new InvalidDataException("the download of " + url + " is larger than it may be");
                bytes.Write(buffer, 0, read);
                received?.Invoke(bytes.Length);
            }
            var data = bytes.ToArray();
            string got = await Task.Run(() => Sha256(data), cancel);
            if (got != hash) throw new InvalidDataException("the download of " + url + " does not match its hash");
            return data;
        }

        /// <summary>
        /// Puts the bytes in the file at path. Written beside its place and moved in, so a reader
        /// never sees half a file.
        /// </summary>
        public static void Store(string path, byte[] data)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".part";
            try
            {
                File.WriteAllBytes(temporary, data);
                if (File.Exists(path)) File.Replace(temporary, path, null); else File.Move(temporary, path);
            }
            catch (IOException) when (File.Exists(path)) { }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
    }
}
