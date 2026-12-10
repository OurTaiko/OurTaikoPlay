using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OurTaiko.Online
{
    /// <summary>
    /// One thing a player was given (OurTaikoNet's internal/rewards): a title, a 段位 badge, whatever
    /// the site gives later. Kind names it; Data is the site's description of it, as it was when given.
    /// </summary>
    public sealed class Reward
    {
        public const string TitleKind = "title", DanKind = "dan";

        public long Id;
        public string Kind = "";
        public JObject Data = new JObject();
        /// <summary>Whose it is: the seat it was heard for, and the player behind it (RewardInbox's owner key).</summary>
        public int Seat;
        public string Owner = "";
        /// <summary>
        /// The site it was fetched from (the owner key's place): its files (DonPicture) are under
        /// that site's distribution root. Empty: net.ourtaiko.org.
        /// </summary>
        public string Site = "";

        /// <summary>title: the title's name in a song language (en, ja, zh), else its own name.</summary>
        public string TitleName(string language)
        {
            string key = language == "zh" ? "zh-Hans" : language ?? "";
            var title = Data["title"] as JObject;
            var translated = title?["nameTranslations"]?[key];
            if (translated?.Type == JTokenType.String && ((string)translated).Length > 0) return (string)translated;
            return title?["name"]?.Type == JTokenType.String ? (string)title["name"] : "";
        }
        public string TitleStyle => Data["title"]?["style"]?.Type == JTokenType.String ? (string)Data["title"]["style"] : "";
        /// <summary>The title's layers; null for a title given before titles had them (it looks as its style).</summary>
        public TitleParts? TitleLayers => ProfileNameplate.ReadLayers(Data["title"]?["layers"]);
        public string TitleDescription => Data["title"]?["description"]?.Type == JTokenType.String ? (string)Data["title"]["description"] : "";
        /// <summary>What gave it: a 段位 course's name, or the site's service ("rule", "admin", a source).</summary>
        public string CourseTitle => Data["courseTitle"]?.Type == JTokenType.String ? (string)Data["courseTitle"] : "";
        public string Service => Data["service"]?.Type == JTokenType.String ? (string)Data["service"] : "";

        /// <summary>
        /// dan: the badge as the emblem is drawn (PlayerInfo's dan, gold, DanComboTier), this and
        /// the two below; -1 without one.
        /// </summary>
        public int DanIndex => Data["index"]?.Type == JTokenType.Integer ? (int)Data["index"] : -1;
        public bool DanGold => Data["gold"]?.Type == JTokenType.Boolean && (bool)Data["gold"];
        public int DanCombo => Data["combo"]?.Type == JTokenType.Integer ? Math.Max(0, Math.Min(2, (int)Data["combo"])) : 0;

        /// <summary>
        /// don_item: a part of the 3D Don, as the site describes it when fetched (its name in each
        /// language and its picture's path under the distribution root, "3dCharaPath", when the
        /// catalog has them).
        /// </summary>
        public const string DonItemKind = "don_item";
        public string DonPart => Data["part"]?.Type == JTokenType.String ? (string)Data["part"] : "";
        public int DonItemId => Data["itemId"]?.Type == JTokenType.Integer ? (int)Data["itemId"] : 0;
        public string DonPicture => Data["3dCharaPath"]?.Type == JTokenType.String && Distribution.ValidPath((string)Data["3dCharaPath"]) ? (string)Data["3dCharaPath"] : "";
        /// <summary>The part's name in a song language (en, ja, zh), else Japanese, else its number.</summary>
        public string DonName(string language)
        {
            var names = Data["name"] as JObject;
            foreach (string key in new[] { language == "zh" ? "zh-Hans" : language ?? "", language ?? "", "ja" })
                if (names?[key]?.Type == JTokenType.String && ((string)names[key]).Length > 0) return (string)names[key];
            return "#" + DonItemId;
        }

        /// <summary>
        /// One reward of a site's answer; null for an entry without a whole-number id and a kind.
        /// Seat, Owner and Site are the inbox's to fill in.
        /// </summary>
        public static Reward From(JToken value)
        {
            if (!(value is JObject o) || o["id"]?.Type != JTokenType.Integer || o["kind"]?.Type != JTokenType.String) return null;
            return new Reward { Id = (long)o["id"], Kind = (string)o["kind"], Data = o["data"] as JObject ?? new JObject() };
        }
    }

    /// <summary>
    /// Where one player's rewards are fetched and marked seen: the site of a server, as a seat
    /// signed in there (EndpointRewardSite). Tests give their own.
    /// </summary>
    public interface IRewardSite
    {
        /// <summary>The site's answer with the player's unseen rewards ({"rewards": [...]}), as text.</summary>
        Task<string> FetchAsync(CancellationToken cancel);
        Task MarkSeenAsync(IReadOnlyList<long> ids, CancellationToken cancel);
        /// <summary>The seat still holds the player the rewards are for: not signed out, not someone else.</summary>
        bool Current { get; }
    }

    /// <summary>
    /// A seat's player on a server: through the site the server is a source of, or, for a server
    /// that names no site (an old domain, another server), through the server's own address.
    /// </summary>
    sealed class EndpointRewardSite : IRewardSite
    {
        public const string Path = "/api/v2/game/rewards";
        readonly OnlineEndpoint endpoint;
        readonly int seat;
        readonly string user;
        public EndpointRewardSite(OnlineEndpoint endpoint, int seat)
        {
            this.endpoint = endpoint; this.seat = seat; user = endpoint.Seats[seat].UserId;
        }
        public bool Current => endpoint.Seats[seat].IsAuthenticated && endpoint.Seats[seat].UserId == user;
        bool Site => endpoint.Config.site.Length > 0;
        public Task<string> FetchAsync(CancellationToken cancel) => Site
            ? endpoint.AuthorizedSiteAsync(Path, seat, cancel)
            : endpoint.AuthorizedAsync(Path, cancel: cancel, seat: seat);
        public Task MarkSeenAsync(IReadOnlyList<long> ids, CancellationToken cancel)
        {
            string body = new JObject { ["ids"] = new JArray(ids) }.ToString(Newtonsoft.Json.Formatting.None);
            return Site ? endpoint.AuthorizedSiteAsync(Path + "/seen", seat, cancel, body)
                : endpoint.AuthorizedAsync(Path + "/seen", body, cancel: cancel, seat: seat);
        }
    }

    /// <summary>
    /// What the players at this game were given and have not been shown yet. Every answer of a site
    /// says how many each player has waiting (OnlineEndpoint.PendingRewardsHeard); the inbox fetches
    /// a player's when there are some and none of theirs are queued already, keeps them for whoever
    /// shows them (RewardOverlay), and marks them seen when that one says they were shown.
    ///
    /// It knows nothing of drawing or scenes. A scene that shows something itself (the 段位 result's
    /// 昇段) claims it (Claim): what the claim matches is marked seen without being queued. A scene
    /// that may show something itself, if it comes in time (a beaten boss's prize on the battle's
    /// result board), holds it instead (Hold): what the hold matches is handed to the scene, and is
    /// marked seen when the scene says it showed it, or queued like any other when the scene lets go.
    ///
    /// Heard may come on any thread; everything else runs on the main thread (Pump from an Update).
    /// </summary>
    public sealed class RewardInbox
    {
        public static RewardInbox Shared { get; private set; } = new RewardInbox();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            OnlineEndpoint.PendingRewardsHeard -= Listen;
            Shared = new RewardInbox();
            OnlineEndpoint.PendingRewardsHeard += Listen;
        }

        /// <summary>
        /// Passes what an endpoint's answer said to the inbox under the owner key: the place, a
        /// line break, the player's user id.
        /// A site's player is one owner however many of the site's servers (sources) told of them; a
        /// server without a site is a place of its own.
        /// </summary>
        static void Listen(OnlineEndpoint endpoint, int seat, int count)
        {
            string place = endpoint.Config.site.Length > 0 ? endpoint.Config.site : endpoint.Config.baseUrl;
            string user = endpoint.Seats[seat].UserId;
            if (place.Length == 0 || user.Length == 0) return;
            Shared.Heard(place + "\n" + user, seat, count, new EndpointRewardSite(endpoint, seat));
        }

        sealed class Owner
        {
            public int Seat, Waiting;
            public IRewardSite Site;
            public bool Fetching, Marking;
        }

        sealed class Claimed
        {
            public Func<Reward, bool> Match;
            public float Until;
        }

        /// <summary>Rewards a scene keeps for itself while it can still show them (Hold).</summary>
        public sealed class Held
        {
            readonly RewardInbox inbox;
            internal readonly Func<Reward, bool> Match;
            internal readonly Action<Reward> Taken;
            internal readonly List<Reward> Kept = new List<Reward>();
            internal Held(RewardInbox inbox, Func<Reward, bool> match, Action<Reward> taken)
            {
                this.inbox = inbox; Match = match; Taken = taken;
            }

            /// <summary>The scene showed this one: it is marked seen.</summary>
            public void Shown(Reward reward)
            {
                if (Kept.Remove(reward)) inbox.Shown(new[] { reward });
            }

            /// <summary>The scene takes no more, and what it took without showing is queued for the overlay.</summary>
            public void Release() => inbox.Release(this);
        }

        readonly object gate = new object();
        readonly Dictionary<string, Owner> owners = new Dictionary<string, Owner>();
        readonly List<Reward> queue = new List<Reward>();
        readonly List<Claimed> claims = new List<Claimed>();
        readonly List<Held> holds = new List<Held>();

        /// <summary>What is waiting to be shown, oldest first.</summary>
        public IReadOnlyList<Reward> Queue => queue;
        public event Action Changed;

        /// <summary>An answer said an owner has count rewards waiting; site is where to fetch them.</summary>
        public void Heard(string owner, int seat, int count, IRewardSite site)
        {
            lock (gate)
            {
                if (!owners.TryGetValue(owner, out var o)) owners[owner] = o = new Owner();
                o.Seat = seat; o.Site = site; o.Waiting = Math.Max(0, count);
            }
        }

        /// <summary>
        /// Fetches for every owner that has rewards waiting and none queued, fetched or being marked.
        /// The overlay calls this on every frame of the whole game and nearly every one finds nothing
        /// to do, so looking allocates nothing: the lists are made only when there is work.
        /// </summary>
        public void Pump()
        {
            ForgetGone();
            List<(string key, Owner owner)> due = null;
            lock (gate)
                foreach (var p in owners)
                    if (p.Value.Waiting > 0 && !p.Value.Fetching && !p.Value.Marking && !IsQueued(p.Key))
                        (due ??= new List<(string key, Owner owner)>()).Add((p.Key, p.Value));
            if (due == null) return;
            foreach (var (key, owner) in due) _ = FetchAsync(key, owner);
        }

        /// <summary>Whether any of an owner's rewards are in the queue. Under gate.</summary>
        bool IsQueued(string owner)
        {
            foreach (var reward in queue) if (reward.Owner == owner) return true;
            return false;
        }

        /// <summary>
        /// Fetches one owner's rewards: what a claim matches is marked seen, what a hold has or
        /// wants stays with its scene, and the rest is queued unless it already is. A failure is
        /// only logged.
        /// </summary>
        async Task FetchAsync(string key, Owner owner)
        {
            IRewardSite site;
            int seat;
            lock (gate) { owner.Fetching = true; site = owner.Site; seat = owner.Seat; }
            try
            {
                string text = await site.FetchAsync(CancellationToken.None);
                var list = (JObject.Parse(text)["rewards"] as JArray ?? new JArray()).Select(Reward.From).Where(r => r != null).ToList();
                // The owner key is the place (a site, or a server without one), then the player.
                string place = key.IndexOf('\n') >= 0 ? key.Substring(0, key.IndexOf('\n')) : "";
                foreach (var r in list) { r.Seat = seat; r.Owner = key; r.Site = place; }
                var claimed = list.Where(IsClaimed).ToList();
                // A held reward is still unseen at the site, so it comes with every fetch.
                var kept = list.Except(claimed).Where(r => IsKept(r) || Keep(r)).ToList();
                int queued;
                lock (gate)
                {
                    owner.Waiting = 0;
                    var fresh = list.Except(claimed).Except(kept).Where(r => !queue.Any(q => q.Owner == key && q.Id == r.Id)).ToList();
                    queue.AddRange(fresh);
                    queued = fresh.Count;
                }
                if (claimed.Count > 0) _ = MarkAsync(key, owner, claimed.Select(r => r.Id).ToList());
                if (queued > 0) Changed?.Invoke();
            }
            catch (Exception error)
            {
                // Told again by the next answer.
                Log.Info("Rewards", "Fetching failed: " + error.Message);
            }
            finally { lock (gate) owner.Fetching = false; }
        }

        /// <summary>The overlay has shown these: they leave the queue and are marked seen.</summary>
        public void Shown(IEnumerable<Reward> shown)
        {
            var list = shown.ToList();
            lock (gate) queue.RemoveAll(r => list.Contains(r));
            foreach (var group in list.GroupBy(r => r.Owner))
            {
                Owner owner;
                lock (gate) owners.TryGetValue(group.Key, out owner);
                // Only for the player still there: someone else's are not theirs to mark.
                if (owner != null && owner.Site.Current) _ = MarkAsync(group.Key, owner, group.Select(r => r.Id).ToList());
            }
            Changed?.Invoke();
        }

        async Task MarkAsync(string key, Owner owner, List<long> ids)
        {
            IRewardSite site;
            lock (gate) { owner.Marking = true; site = owner.Site; }
            try { await site.MarkSeenAsync(ids, CancellationToken.None); }
            catch (Exception error) { Log.Info("Rewards", "Marking seen failed (they come again): " + error.Message); }
            finally { lock (gate) owner.Marking = false; }
        }

        /// <summary>
        /// Forgets the owners who are gone (signed out, someone else on the seat now) and what of
        /// theirs is queued, without marking anything: it is still theirs to see.
        /// </summary>
        void ForgetGone()
        {
            List<string> gone = null;
            bool changed = false;
            lock (gate)
            {
                foreach (var p in owners)
                    if (!p.Value.Site.Current) (gone ??= new List<string>()).Add(p.Key);
                if (gone == null) return;
                foreach (string key in gone)
                {
                    owners.Remove(key);
                    changed |= queue.RemoveAll(r => r.Owner == key) > 0;
                }
            }
            DropHeld(gone);
            if (changed) Changed?.Invoke();
        }

        /// <summary>
        /// What a scene holds of the gone owners' and has not shown is no longer the scene's to show.
        /// Apart from ForgetGone, which runs on every frame and must allocate nothing when nobody
        /// is gone: this one's lambda captures.
        /// </summary>
        void DropHeld(List<string> gone)
        {
            foreach (var held in holds) held.Kept.RemoveAll(r => gone.Contains(r.Owner));
        }

        /// <summary>Forgets everything: who has what waiting, the queue, the claims and the holds (a test's end).</summary>
        public void Clear()
        {
            lock (gate) { owners.Clear(); queue.Clear(); }
            claims.Clear();
            foreach (var held in holds) held.Kept.Clear();
            holds.Clear();
            Changed?.Invoke();
        }

        /// <summary>
        /// Something a scene shows by itself: rewards that match, queued now or fetched in the next
        /// `seconds`, are marked seen and not shown.
        /// </summary>
        public void Claim(Func<Reward, bool> match, float seconds = 300)
        {
            claims.Add(new Claimed { Match = match, Until = Time.realtimeSinceStartup + seconds });
            List<Reward> taken;
            lock (gate) { taken = queue.Where(r => Safe(match, r)).ToList(); }
            if (taken.Count > 0) Shown(taken);
        }

        /// <summary>
        /// Something a scene shows by itself when it comes in time: rewards that match, queued now
        /// or fetched until the scene lets go (Held.Release), are neither queued nor marked seen
        /// but handed to `taken`. The scene says which it showed (Held.Shown).
        /// </summary>
        public Held Hold(Func<Reward, bool> match, Action<Reward> taken)
        {
            var held = new Held(this, match, taken);
            holds.Add(held);
            List<Reward> waiting;
            lock (gate) { waiting = queue.Where(r => Safe(match, r)).ToList(); }
            foreach (var reward in waiting)
            {
                // Each is asked again: taking one may be all the scene wants.
                if (!Safe(match, reward)) continue;
                lock (gate) queue.Remove(reward);
                held.Kept.Add(reward);
                taken(reward);
            }
            if (waiting.Count > 0) Changed?.Invoke();
            return held;
        }

        void Release(Held held)
        {
            if (!holds.Remove(held) || held.Kept.Count == 0) return;
            lock (gate) queue.AddRange(held.Kept.Where(r => !queue.Any(q => q.Owner == r.Owner && q.Id == r.Id)));
            held.Kept.Clear();
            Changed?.Invoke();
        }

        bool IsKept(Reward reward) => holds.Any(h => h.Kept.Any(k => k.Owner == reward.Owner && k.Id == reward.Id));

        /// <summary>Hands a fetched reward to the first hold that wants it.</summary>
        bool Keep(Reward reward)
        {
            foreach (var held in holds)
            {
                if (!Safe(held.Match, reward)) continue;
                held.Kept.Add(reward);
                held.Taken(reward);
                return true;
            }
            return false;
        }

        /// <summary>Whether a claim matches the reward; the claims that ran out are dropped first.</summary>
        bool IsClaimed(Reward reward)
        {
            float now = Time.realtimeSinceStartup;
            claims.RemoveAll(c => c.Until < now);
            return claims.Any(c => Safe(c.Match, reward));
        }

        /// <summary>What a scene's match says of a reward; one that throws does not match.</summary>
        static bool Safe(Func<Reward, bool> match, Reward reward)
        {
            try { return match(reward); }
            catch (Exception) { return false; }
        }
    }
}
