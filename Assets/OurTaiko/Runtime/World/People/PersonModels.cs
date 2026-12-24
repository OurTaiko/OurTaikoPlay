using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using OurTaiko.Online;
using UnityEngine;

namespace OurTaiko.World
{
    /// <summary>
    /// The models people chose on the site (GET /api/v2/users/{id}/player-model), as WorldPerson wears them.
    /// The files are in the shared object cache on disk; the models read from them are kept here while
    /// somebody wears them, and a few more after that, the last asked for the longest. Whoever chose none,
    /// or has one that cannot be had, or a private one that is not this machine's player's, is
    /// PersonModel.Default. All of it is the main thread's.
    /// </summary>
    public static class PersonModels
    {
        /// <summary>How many models are held besides those that are worn; the hall shows eight at once (maxTexture 1024).</summary>
        const int Spare = 2;
        const long MostBytes = 8 << 20;
        /// <summary>Minutes for which the site is not asked again who somebody is.</summary>
        const double Asked = 5;

        sealed class Held
        {
            public Task<PersonModel> Reading;
            public long Used;
        }

        /// <summary>By the file's hash.</summary>
        static readonly Dictionary<string, Held> held = new Dictionary<string, Held>();
        static readonly Dictionary<string, (DateTime At, JObject Model)> chosen = new Dictionary<string, (DateTime, JObject)>();
        /// <summary>Files that are no person here, whatever the site took them for.</summary>
        static readonly HashSet<string> refused = new HashSet<string>();
        static long uses;
        static CancellationTokenSource open = new CancellationTokenSource();
        /// <summary>One model is read at a time: a file with many pictures takes a lot of memory for a moment.</summary>
        static SemaphoreSlim reading = new SemaphoreSlim(1);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Unload();

        /// <summary>
        /// Who `userId` is, downloaded and read when it is not here yet. Give it to WorldPerson.SetModel, which
        /// holds it from then on; nobody disposes it. Never fails: PersonModel.Default when there is nothing
        /// else to wear. Throws only when cancelled.
        /// </summary>
        public static Task<PersonModel> OfAsync(string userId, CancellationToken cancel)
        {
            var online = OnlineManager.EnsureInstance();
            bool mine = false;
            foreach (var seat in online.Accounts.Seats) mine |= seat.IsSignedIn && seat.UserId == userId;
            return OfAsync(userId, mine, online.Profiles?.Base ?? ProfileCenter.DefaultBase, online.Client.CacheRoot, cancel);
        }

        /// <summary>The same from a given site, into a given cache.</summary>
        /// <param name="mine">Whether the player is this machine's: they see their private model, nobody else does.</param>
        public static async Task<PersonModel> OfAsync(string userId, bool mine, string siteBase, string cacheRoot, CancellationToken cancel)
        {
            string hash = null;
            try
            {
                var model = await ChosenAsync(userId, siteBase, cancel);
                if (model == null || (string)model["visibility"] != "public" && !mine) return PersonModel.Default;
                hash = (string)model["hash"];
                if (!ObjectCache.ValidHash(hash)) throw new InvalidDataException("bad hash");
                if (refused.Contains(hash)) return PersonModel.Default;
                if (!held.TryGetValue(hash, out var one))
                    held[hash] = one = new Held { Reading = ReadAsync(hash, (string)model["path"], (long)model["size"], siteBase, cacheRoot, open.Token) };
                one.Used = ++uses;
                Trim();
                // Others may wait for the same one: a caller who no longer does leaves it to them.
                while (!one.Reading.IsCompleted) { cancel.ThrowIfCancellationRequested(); await Task.Yield(); }
                return await one.Reading;
            }
            catch (Exception) when (cancel.IsCancellationRequested) { throw new OperationCanceledException(cancel); }
            catch (Exception error)
            {
                if (hash != null && held.TryGetValue(hash, out var failed) && failed.Reading.IsCompleted && !failed.Reading.IsCompletedSuccessfully) held.Remove(hash);
                if (error is FormatException) refused.Add(hash ?? "");
                Log.Warn("World", "The model of " + userId + " cannot be shown: " + error.Message);
                return PersonModel.Default;
            }
        }

        /// <summary>What the site says of the player's model; null for the person who comes with the game.</summary>
        static async Task<JObject> ChosenAsync(string userId, string siteBase, CancellationToken cancel)
        {
            if (chosen.TryGetValue(userId, out var known) && (DateTime.UtcNow - known.At).TotalMinutes < Asked) return known.Model;
            using var response = await OurTaikoHttpClient.GetAsync(SiteLines.Address(siteBase.TrimEnd('/') + "/api/v2/users/" + Uri.EscapeDataString(userId) + "/player-model"),
                TimeSpan.FromSeconds(30), cancel);
            if (!response.IsSuccessStatusCode) throw new HttpRequestException("HTTP " + (int)response.StatusCode);
            var model = JObject.Parse(await response.Content.ReadAsStringAsync())["model"] as JObject;
            chosen[userId] = (DateTime.UtcNow, model);
            return model;
        }

        static async Task<PersonModel> ReadAsync(string hash, string path, long size, string siteBase, string cacheRoot, CancellationToken cancel)
        {
            if (size <= 0 || size > MostBytes) throw new FormatException("a file of " + size + " bytes");
            string file = ObjectCache.PathOf(cacheRoot, hash);
            var bytes = await Task.Run(() => ObjectCache.Matches(file, size, hash) ? File.ReadAllBytes(file) : null, cancel);
            if (bytes == null)
            {
                var root = await Distribution.RootAsync(siteBase, cancel);
                bytes = await Distribution.FetchAsync(root.Locate(path), url => ObjectCache.FetchAsync(url, size, hash, null, cancel), cancel);
                await Task.Run(() => ObjectCache.Store(file, bytes), cancel);
            }
            var turn = reading;
            await turn.WaitAsync(cancel);
            try { return await PersonModel.ReadAsync(bytes, PersonModel.HallTexture, cancel); }
            finally { turn.Release(); }
        }

        /// <summary>
        /// Lets go of what was asked for the longest ago and nobody wears, down to Spare. What is still being
        /// read stays, and so does the one just asked for, which nobody has had the time to put on.
        /// </summary>
        static void Trim()
        {
            while (true)
            {
                string oldest = null;
                int idle = 0;
                foreach (var each in held)
                {
                    if (!each.Value.Reading.IsCompletedSuccessfully || each.Value.Reading.Result.Worn) continue;
                    idle++;
                    if (oldest == null || each.Value.Used < held[oldest].Used) oldest = each.Key;
                }
                if (idle <= Spare) return;
                held[oldest].Reading.Result.Dispose();
                held.Remove(oldest);
            }
        }

        /// <summary>
        /// Lets go of everything, the two default models too: the hall has closed. What somebody still wears
        /// goes as they do. The files stay on disk.
        /// </summary>
        public static void Unload()
        {
            open.Cancel();
            open = new CancellationTokenSource();
            reading = new SemaphoreSlim(1);
            foreach (var each in held.Values) if (each.Reading.IsCompletedSuccessfully) each.Reading.Result.Dispose();
            held.Clear();
            chosen.Clear();
            refused.Clear();
            PersonModel.UnloadDefaults();
        }
    }
}
