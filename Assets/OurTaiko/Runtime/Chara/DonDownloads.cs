using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OurTaiko.Chara
{
    /// <summary>
    /// Each signed-in seat's Don as the player chose it on the website (net.ourtaiko.org,
    /// GET /api/v2/users/{id}/don): the look, and its files (costume, or head and body, the
    /// puchichara and the makeup), each named by its path under the distribution root
    /// ("3dCharaPath"), downloaded from the player's root (or, when that fails, the canonical one;
    /// Online.Distribution) into the shared object cache (objects/&lt;sha256>, checked by size and
    /// hash). The game itself carries only the plain Don (costume 0); a guest, or a seat whose look
    /// cannot be had, wears it. The last look of each account is remembered with its files' hashes
    /// (don-looks.json in the cache), so a player offline keeps theirs; a look remembered from
    /// version 1 of the API (files by "url") is read by its hashes alone, the same.
    /// </summary>
    public static class DonDownloads
    {
        public const string StateFile = "don-looks.json";

        sealed class Seat
        {
            public string UserId = "";
            /// <summary>The site's look (LookFrom); null: the seat wears the default one.</summary>
            public JObject Look;
        }

        static readonly Seat[] seats = { new Seat(), new Seat() };

        /// <summary>
        /// Each Play session starts with no looks, as a player does (the Editor here keeps statics
        /// between Play sessions, and DonLibrary forgets the downloaded files then too); the sign-in
        /// fetches them again.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            seats[0] = new Seat();
            seats[1] = new Seat();
            Received = 0;
            Expected = 0;
        }
        static readonly object gate = new object();

        /// <summary>A seat's look changed (signed in, signed out, downloaded): its Dons redress.</summary>
        public static event Action<int> Changed;

        /// <summary>Bytes received and expected of the download running now (0, 0 when none).</summary>
        public static long Received { get; private set; }
        public static long Expected { get; private set; }
        public static bool Downloading => Expected > 0;

        /// <summary>
        /// What the seat's player wears standing at `side`: the look their account chose, else the plain Don; in
        /// the side's colours where the account has chosen none.
        /// </summary>
        public static DonLook For(int seat, int side) => LookFrom(seats[Math.Clamp(seat, 0, 1)].Look, Math.Clamp(side, 0, 1));

        /// <summary>The seat signed out (or was never in): the plain Don.</summary>
        public static void Forget(int seat)
        {
            seat = Math.Clamp(seat, 0, 1);
            if (seats[seat].Look == null && seats[seat].UserId.Length == 0) return;
            seats[seat] = new Seat();
            Changed?.Invoke(seat);
        }

        /// <summary>
        /// Reads the seat's look from the site and downloads what it needs, reporting progress; on
        /// failure the account's last remembered look is worn when its files are cached, else the
        /// plain Don. Never throws but for cancellation.
        /// </summary>
        public static async Task FetchAsync(int seat, string userId, string siteBase, string cacheRoot, CancellationToken cancel = default)
        {
            seat = Math.Clamp(seat, 0, 1);
            try
            {
                var answer = await AnswerAsync(userId, siteBase, cacheRoot, (received, expected) => { Received = received; Expected = expected; }, cancel);
                Remember(cacheRoot, userId, answer);
                Wear(seat, userId, (JObject)answer["look"]);
                return;
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { throw; }
            catch (Exception error) { Log.Warn("Don", "Could not fetch the Don of " + userId + ": " + error.Message); }
            finally { Received = 0; Expected = 0; }
            // Offline, or the download failed: the last look this account had, if its files are here.
            var remembered = await RecallCachedAsync(cacheRoot, userId, cancel);
            cancel.ThrowIfCancellationRequested();
            Wear(seat, userId, (JObject)remembered?["look"]);
        }

        /// <summary>
        /// The look of an account that need not be anybody's here (the partner of a remote room), as it is worn at
        /// `side`, its files downloaded and given to the library: a Don may be dressed in it at once. No seat wears
        /// it by this, and nothing of it is remembered. Throws when it cannot be had whole.
        /// </summary>
        public static async Task<DonLook> LookOfAsync(string userId, int side, string siteBase, string cacheRoot, CancellationToken cancel = default)
            => LookFrom((JObject)(await AnswerAsync(userId, siteBase, cacheRoot, null, cancel))["look"], side);

        /// <summary>What the site says an account wears, once every file it needs is in the cache and the library has it.</summary>
        /// <param name="progress">Told of the bytes received and expected while files are downloaded; may be null.</param>
        static async Task<JObject> AnswerAsync(string userId, string siteBase, string cacheRoot, Action<long, long> progress, CancellationToken cancel)
        {
            JObject answer;
            using (var response = await Online.OurTaikoHttpClient.GetAsync(Online.SiteLines.Address(siteBase.TrimEnd('/') + "/api/v2/users/" + Uri.EscapeDataString(userId) + "/don"),
                TimeSpan.FromSeconds(30), cancel))
            {
                if (!response.IsSuccessStatusCode) throw new HttpRequestException("HTTP " + (int)response.StatusCode);
                answer = JObject.Parse(await response.Content.ReadAsStringAsync());
            }
            LookFrom((JObject)answer["look"], 0); // One that cannot be read is none, whatever its files.
            var files = new List<(string kind, int id, string path, long size, string hash)>();
            foreach (JObject f in (JArray)answer["files"] ?? new JArray())
                files.Add(((string)f["kind"], (int)f["id"], (string)f["3dCharaPath"], (long)f["size"], (string)f["sha256"]));
            await DownloadAsync(files, siteBase, cacheRoot, progress, cancel);
            foreach (var f in files) DonLibrary.UseFile(f.kind, f.id, Online.ObjectCache.PathOf(cacheRoot, f.hash));
            return answer;
        }

        static void Wear(int seat, string userId, JObject look)
        {
            seats[seat] = new Seat { UserId = userId, Look = look };
            Changed?.Invoke(seat);
        }

        /// <summary>The server's look: colours "#RRGGBB" or null (the seat's), the face of the sheet 0.</summary>
        public static DonLook LookFrom(JObject look, int seat)
        {
            var result = DonLook.Default(seat);
            if (look == null) return result;
            result.costume = (bool?)look["costume"] ?? true;
            result.cos = (int?)look["cos"] ?? 0;
            result.head = (int?)look["head"] ?? 0;
            result.body = (int?)look["body"] ?? 0;
            result.puchi = (int?)look["puchi"] ?? 0;
            result.paint = (int?)look["paint"] ?? 0;
            result.background = (int?)look["background"] ?? 0;
            if (look["colors"] is JArray colors && colors.Count == 3)
            {
                Color32[] parsed = new Color32[3];
                for (int i = 0; i < 3; i++)
                {
                    if (!ColorUtility.TryParseHtmlString((string)colors[i], out var c)) return result;
                    parsed[i] = c;
                }
                result.color1 = parsed[0]; result.color2 = parsed[1]; result.color3 = parsed[2];
            }
            return result;
        }

        /// <summary>The files the cache lacks, from the root the site names (asked only when one is missing).</summary>
        static async Task DownloadAsync(List<(string kind, int id, string path, long size, string hash)> files, string siteBase, string cacheRoot, Action<long, long> progress, CancellationToken cancel)
        {
            var lacking = new List<(string path, long size, string hash)>();
            foreach (var f in files)
            {
                if (f.hash == null || f.hash.Length != 64) throw new InvalidDataException("bad hash for " + f.kind + " " + f.id);
                if (!Online.Distribution.ValidPath(f.path)) throw new InvalidDataException("bad path for " + f.kind + " " + f.id);
                string path = Online.ObjectCache.PathOf(cacheRoot, f.hash);
                if (!await Task.Run(() => Online.ObjectCache.Matches(path, f.size, f.hash), cancel)) lacking.Add((f.path, f.size, f.hash));
            }
            if (lacking.Count == 0) return;
            var root = await Online.Distribution.RootAsync(siteBase, cancel);
            var missing = lacking.Select(f => (address: root.Locate(f.path), f.size, f.hash)).ToList();
            long total = 0, received = 0;
            foreach (var m in missing) total += m.size;
            progress?.Invoke(0, total);
            foreach (var (address, size, hash) in missing)
            {
                long before = received;
                var data = await Online.Distribution.FetchAsync(address, url => Online.ObjectCache.FetchAsync(url, size, hash, got => progress?.Invoke(before + got, total), cancel), cancel);
                await Task.Run(() => Online.ObjectCache.Store(Online.ObjectCache.PathOf(cacheRoot, hash), data), cancel);
                received = before + size;
                progress?.Invoke(received, total);
            }
        }

        // ---- the remembered looks: {userId: <the site's answer>} ----

        /// <summary>The remembered looks as the file has them; none when there is no file or it cannot be read.</summary>
        static JObject ReadState(string cacheRoot)
        {
            try
            {
                string path = Path.Combine(cacheRoot, StateFile);
                return File.Exists(path) ? JObject.Parse(File.ReadAllText(path)) : new JObject();
            }
            catch (Exception error)
            {
                Log.Warn("Don", "Remembered looks unreadable: " + error.Message);
                return new JObject();
            }
        }

        static void Remember(string cacheRoot, string userId, JObject answer)
        {
            lock (gate)
            {
                try
                {
                    var state = ReadState(cacheRoot);
                    state[userId] = answer;
                    Directory.CreateDirectory(cacheRoot);
                    File.WriteAllText(Path.Combine(cacheRoot, StateFile), state.ToString(Newtonsoft.Json.Formatting.None));
                }
                catch (Exception error) { Log.Warn("Don", "Could not remember the look: " + error.Message); }
            }
        }

        /// <summary>
        /// The look an account had when it last signed in on this device, as `seat` would wear it,
        /// for showing it before it signs in (the login panel); null when none is remembered or
        /// its files are no longer in the cache. Nobody's seat wears it by this. Never throws.
        /// </summary>
        public static async Task<DonLook?> RememberedAsync(string cacheRoot, string userId, int seat)
        {
            try
            {
                var remembered = await RecallCachedAsync(cacheRoot, userId, CancellationToken.None);
                if (remembered == null) return null;
                return LookFrom(remembered["look"] as JObject, Math.Clamp(seat, 0, 1));
            }
            catch (Exception error)
            {
                Log.Warn("Don", "Remembered look of " + userId + " unreadable: " + error.Message);
                return null;
            }
        }

        /// <summary>
        /// What is remembered of an account, once the library has been given its files
        /// (DonLibrary.UseFile); null when nothing is, or a file of it is no longer in the cache by
        /// size and hash. The files are read and hashed on another thread: a costume is most of a
        /// megabyte.
        /// </summary>
        static async Task<JObject> RecallCachedAsync(string cacheRoot, string userId, CancellationToken cancel)
        {
            var remembered = await Task.Run(() =>
            {
                JObject answer;
                lock (gate) answer = ReadState(cacheRoot)[userId] as JObject;
                return answer != null && AllCached(answer, cacheRoot) ? answer : null;
            }, cancel);
            if (remembered == null) return null;
            foreach (JObject f in Files(remembered)) DonLibrary.UseFile((string)f["kind"], (int)f["id"], Online.ObjectCache.PathOf(cacheRoot, (string)f["sha256"]));
            return remembered;
        }

        static JArray Files(JObject answer) => (JArray)answer["files"] ?? new JArray();

        /// <summary>Whether every file of a remembered answer is in the cache, by size and hash.</summary>
        static bool AllCached(JObject answer, string cacheRoot)
        {
            foreach (JObject f in Files(answer))
            {
                string hash = (string)f["sha256"];
                if (hash == null || hash.Length != 64 || !Online.ObjectCache.Matches(Online.ObjectCache.PathOf(cacheRoot, hash), (long?)f["size"] ?? -1, hash)) return false;
            }
            return true;
        }
    }
}
