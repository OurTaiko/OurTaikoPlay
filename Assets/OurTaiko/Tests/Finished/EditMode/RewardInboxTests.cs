using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OurTaiko.Online;

namespace OurTaiko.Tests
{
    /// <summary>
    /// RewardInbox without a server: what answers said is waiting, what it fetches, what it queues,
    /// what it marks seen, and what a scene claims or holds.
    /// </summary>
    public sealed class RewardInboxTests
    {
        /// <summary>A player's rewards as a site keeps them; it answers at once.</summary>
        sealed class Site : IRewardSite
        {
            public readonly List<JObject> Waiting = new List<JObject>();
            public readonly List<long> Seen = new List<long>();
            public int Fetches;
            public bool Fail;
            public bool Current { get; set; } = true;

            public JObject Give(long id, string kind, JObject data)
            {
                var reward = new JObject { ["id"] = id, ["kind"] = kind, ["data"] = data };
                Waiting.Add(reward);
                return reward;
            }

            public Task<string> FetchAsync(CancellationToken cancel)
            {
                Fetches++;
                if (Fail) return Task.FromException<string>(new OnlineException("NETWORK_ERROR"));
                return Task.FromResult(new JObject { ["rewards"] = new JArray(Waiting.Select(r => r.DeepClone())) }.ToString());
            }

            public Task MarkSeenAsync(IReadOnlyList<long> ids, CancellationToken cancel)
            {
                Seen.AddRange(ids);
                Waiting.RemoveAll(r => ids.Contains((long)r["id"]));
                return Task.CompletedTask;
            }
        }

        static JObject Title(string name, string style = "gold") => new JObject
        {
            ["title"] = new JObject { ["id"] = "t", ["name"] = name, ["style"] = style, ["nameTranslations"] = new JObject { ["zh-Hans"] = name + "（中文）" } },
            ["service"] = "rule",
        };

        static JObject Dan(int index, int verdict) => new JObject { ["index"] = index, ["verdict"] = verdict, ["gold"] = verdict >= 4, ["combo"] = (verdict - 1) % 3 };

        [Test]
        public void FetchesOnlyWhenSomethingWaitsAndQueuesIt()
        {
            var inbox = new RewardInbox();
            var site = new Site();
            site.Give(1, Reward.TitleKind, Title("はじめまして"));
            site.Give(2, Reward.DanKind, Dan(20, 5));

            inbox.Heard("site\nplayer", 0, 0, site);
            inbox.Pump();
            Assert.That(site.Fetches, Is.Zero, "Nothing waits: nothing is fetched.");

            inbox.Heard("site\nplayer", 0, 2, site);
            inbox.Pump();
            Assert.That(site.Fetches, Is.EqualTo(1));
            Assert.That(inbox.Queue.Select(r => r.Id), Is.EqualTo(new long[] { 1, 2 }));
            var title = inbox.Queue[0];
            Assert.That(title.Site, Is.EqualTo("site"), "Its files are under the root of the site it came from.");
            Assert.That(title.TitleName("ja"), Is.EqualTo("はじめまして"));
            Assert.That(title.TitleName("zh"), Is.EqualTo("はじめまして（中文）"), "The song language zh is the title's zh-Hans.");
            Assert.That(title.TitleStyle, Is.EqualTo("gold"));
            Assert.That(title.TitleLayers, Is.Null, "Given before titles had layers: it looks as its style.");
            var layered = new Reward { Kind = Reward.TitleKind, Data = Newtonsoft.Json.Linq.JObject.Parse(
                "{\"title\":{\"name\":\"x\",\"style\":\"gold\",\"layers\":{\"band\":\"band/lumen-title-gold\",\"effect\":\"effect/lumen-title-gold\",\"icon\":null}}}") };
            Assert.That(layered.TitleLayers, Is.EqualTo(new TitleParts("band/lumen-title-gold", "effect/lumen-title-gold", null)));
            Assert.That(title.Service, Is.EqualTo("rule"));
            var dan = inbox.Queue[1];
            Assert.That((dan.DanIndex, dan.DanGold, dan.DanCombo), Is.EqualTo((20, true, 1)));

            // While they are queued, more answers fetch nothing more.
            inbox.Heard("site\nplayer", 0, 2, site);
            inbox.Pump();
            Assert.That(site.Fetches, Is.EqualTo(1));
        }

        /// <summary>
        /// The overlay pumps on every frame of the whole game, a play included, and nearly every one
        /// of those finds nothing to fetch: looking must not leave garbage behind.
        /// </summary>
        [Test]
        public void AFrameWithNothingToFetchAllocatesNothing()
        {
            var inbox = new RewardInbox();
            var site = new Site();
            site.Give(1, Reward.TitleKind, Title("one"));

            inbox.Heard("site\nplayer", 0, 0, site);
            inbox.Pump();
            Assert.That(() => inbox.Pump(), UnityEngine.TestTools.Constraints.ConstraintExtensions.AllocatingGCMemory(Is.Not), "A signed-in player with nothing waiting.");

            // Queued and told of again: still nothing to fetch until the overlay has shown it.
            inbox.Heard("site\nplayer", 0, 1, site);
            inbox.Pump();
            inbox.Heard("site\nplayer", 0, 1, site);
            Assert.That(() => inbox.Pump(), UnityEngine.TestTools.Constraints.ConstraintExtensions.AllocatingGCMemory(Is.Not), "A reward waiting in the queue.");
            Assert.That(site.Fetches, Is.EqualTo(1));
        }

        [Test]
        public void ShownRewardsAreMarkedSeenForTheirOwnerOnly()
        {
            var inbox = new RewardInbox();
            Site first = new Site(), second = new Site();
            first.Give(1, Reward.TitleKind, Title("one"));
            second.Give(7, Reward.TitleKind, Title("seven"));
            inbox.Heard("site\na", 0, 1, first);
            inbox.Heard("site\nb", 1, 1, second);
            inbox.Pump();
            Assert.That(inbox.Queue.Select(r => (r.Id, r.Seat)), Is.EqualTo(new[] { (1L, 0), (7L, 1) }));

            inbox.Shown(new[] { inbox.Queue[0] });
            Assert.That(first.Seen, Is.EqualTo(new long[] { 1 }));
            Assert.That(second.Seen, Is.Empty);
            Assert.That(inbox.Queue.Select(r => r.Id), Is.EqualTo(new long[] { 7 }));

            // The marking's own answer says nothing is left: nothing is fetched again.
            inbox.Heard("site\na", 0, 0, first);
            inbox.Pump();
            Assert.That(first.Fetches, Is.EqualTo(1));
        }

        [Test]
        public void AClaimTakesWhatAScreenShowsItself()
        {
            var inbox = new RewardInbox();
            var site = new Site();
            site.Give(1, Reward.DanKind, Dan(20, 4));
            site.Give(2, Reward.TitleKind, Title("十段の証"));

            // Claimed before it comes: it is marked seen and never queued; the title still is.
            inbox.Claim(r => r.Kind == Reward.DanKind && r.DanIndex == 20);
            inbox.Heard("site\nplayer", 0, 2, site);
            inbox.Pump();
            Assert.That(inbox.Queue.Select(r => r.Id), Is.EqualTo(new long[] { 2 }));
            Assert.That(site.Seen, Is.EqualTo(new long[] { 1 }));

            // Claimed after it came: it leaves the queue.
            var other = new RewardInbox();
            var later = new Site();
            later.Give(3, Reward.DanKind, Dan(21, 1));
            other.Heard("site\nplayer", 0, 1, later);
            other.Pump();
            Assert.That(other.Queue, Has.Count.EqualTo(1));
            other.Claim(r => r.Kind == Reward.DanKind && r.DanIndex == 21);
            Assert.That(other.Queue, Is.Empty);
            Assert.That(later.Seen, Is.EqualTo(new long[] { 3 }));

            // A claim on another rank takes nothing.
            var third = new RewardInbox();
            var rank = new Site();
            rank.Give(4, Reward.DanKind, Dan(19, 1));
            third.Claim(r => r.Kind == Reward.DanKind && r.DanIndex == 20);
            third.Heard("site\nplayer", 0, 1, rank);
            third.Pump();
            Assert.That(third.Queue.Select(r => r.Id), Is.EqualTo(new long[] { 4 }));
        }

        [Test]
        public void AHoldKeepsWhatAScreenMayShowAndGivesBackWhatItDidNot()
        {
            var inbox = new RewardInbox();
            var site = new Site();
            site.Give(1, Reward.TitleKind, Title("ボスの証"));
            site.Give(2, Reward.TitleKind, Title("other"));
            var taken = new List<Reward>();
            // The screen wants one: it is handed over, neither queued nor marked seen.
            var held = inbox.Hold(r => taken.Count == 0 && r.TitleName("ja") == "ボスの証", taken.Add);
            inbox.Heard("site\nplayer", 0, 2, site);
            inbox.Pump();
            Assert.That(taken.Select(r => r.Id), Is.EqualTo(new long[] { 1 }));
            Assert.That(inbox.Queue.Select(r => r.Id), Is.EqualTo(new long[] { 2 }));
            Assert.That(site.Seen, Is.Empty);

            // Still unseen at the site, it comes with the next fetch: it is not handed over again, nor queued.
            inbox.Shown(inbox.Queue.ToList());
            inbox.Heard("site\nplayer", 0, 1, site);
            inbox.Pump();
            Assert.That(site.Fetches, Is.EqualTo(2));
            Assert.That(taken, Has.Count.EqualTo(1));
            Assert.That(inbox.Queue, Is.Empty);

            // Shown by the screen: marked seen.
            held.Shown(taken[0]);
            held.Release();
            Assert.That(site.Seen, Is.EqualTo(new long[] { 2, 1 }));
            Assert.That(inbox.Queue, Is.Empty);

            // Let go without being shown: it is queued like any other, and nothing more is taken.
            var other = new RewardInbox();
            var later = new Site();
            later.Give(3, Reward.TitleKind, Title("late"));
            var got = new List<Reward>();
            var hold = other.Hold(r => true, got.Add);
            other.Heard("site\nplayer", 0, 1, later);
            other.Pump();
            Assert.That(got, Has.Count.EqualTo(1));
            Assert.That(other.Queue, Is.Empty);
            hold.Release();
            Assert.That(other.Queue.Select(r => r.Id), Is.EqualTo(new long[] { 3 }));
            Assert.That(later.Seen, Is.Empty);
            later.Give(4, Reward.TitleKind, Title("after"));
            other.Shown(other.Queue.ToList());
            other.Heard("site\nplayer", 0, 1, later);
            other.Pump();
            Assert.That(got, Has.Count.EqualTo(1));
            Assert.That(other.Queue.Select(r => r.Id), Is.EqualTo(new long[] { 4 }));

            // One that was queued before the hold is taken out of the queue.
            var third = new RewardInbox();
            var early = new Site();
            early.Give(5, Reward.TitleKind, Title("early"));
            third.Heard("site\nplayer", 0, 1, early);
            third.Pump();
            var mine = new List<Reward>();
            third.Hold(r => true, mine.Add);
            Assert.That(mine.Select(r => r.Id), Is.EqualTo(new long[] { 5 }));
            Assert.That(third.Queue, Is.Empty);
        }

        [Test]
        public void ABosssPrizeIsKnownByWhatEarnedIt()
        {
            Reward Earned(JObject earned)
            {
                var data = Title("ボスの証");
                if (earned != null) data["earned"] = earned;
                return Reward.From(new JObject { ["id"] = 1, ["kind"] = Reward.TitleKind, ["data"] = data });
            }
            var prize = Earned(new JObject { ["rule"] = 12, ["kind"] = "battle_boss", ["series"] = "enso_battle", ["stage"] = 2 });
            Assert.That(BossPrizes.EarnedBy(prize, "enso_battle", 2), Is.True);
            Assert.That(BossPrizes.EarnedBy(prize, "enso_battle", 4), Is.False, "Another stage's boss");
            Assert.That(BossPrizes.EarnedBy(prize, "pocket", 2), Is.False, "Another series");
            Assert.That(BossPrizes.EarnedBy(Earned(new JObject { ["rule"] = 3, ["kind"] = "game_login" }), "enso_battle", 2), Is.False);
            Assert.That(BossPrizes.EarnedBy(Earned(null), "enso_battle", 2), Is.False, "Given by hand, or before rewards said what earned them");
        }

        [Test]
        public void AFailedFetchIsTriedAgainOnTheNextAnswer()
        {
            var inbox = new RewardInbox();
            var site = new Site { Fail = true };
            site.Give(1, Reward.TitleKind, Title("one"));
            inbox.Heard("site\nplayer", 0, 1, site);
            inbox.Pump();
            Assert.That(inbox.Queue, Is.Empty);
            site.Fail = false;
            inbox.Heard("site\nplayer", 0, 1, site);
            inbox.Pump();
            Assert.That(site.Fetches, Is.EqualTo(2));
            Assert.That(inbox.Queue, Has.Count.EqualTo(1));
        }

        [Test]
        public void ASignedOutPlayersRewardsGoUnmarked()
        {
            var inbox = new RewardInbox();
            Site first = new Site(), second = new Site();
            first.Give(1, Reward.TitleKind, Title("one"));
            second.Give(2, Reward.TitleKind, Title("two"));
            inbox.Heard("site\na", 0, 1, first);
            inbox.Heard("site\nb", 1, 1, second);
            inbox.Pump();
            Assert.That(inbox.Queue, Has.Count.EqualTo(2));

            // 1P signs out (or another player takes the seat): theirs leave the queue, unmarked,
            // and are not fetched again for whoever is there now.
            first.Current = false;
            inbox.Pump();
            Assert.That(inbox.Queue.Select(r => r.Id), Is.EqualTo(new long[] { 2 }));
            Assert.That(first.Seen, Is.Empty, "Not marked: they are still that player's to see.");
            Assert.That(first.Fetches, Is.EqualTo(1));

            // Shown while its player went away meanwhile: not marked either.
            var shown = inbox.Queue[0];
            second.Current = false;
            inbox.Shown(new[] { shown });
            Assert.That(second.Seen, Is.Empty);
        }

        [Test]
        public void APartOfTheDonIsReadAsTheSiteDescribesIt()
        {
            var part = Reward.From(JObject.Parse(@"{""id"":9,""kind"":""don_item"",""data"":{""part"":""cos"",""itemId"":30,
                ""name"":{""ja"":""鏡もち"",""en"":""Kagami Mochi""},""3dCharaPath"":""3dchara/icons/cos/30.png""}}"));
            Assert.That((part.Kind, part.DonPart, part.DonItemId, part.DonPicture), Is.EqualTo((Reward.DonItemKind, "cos", 30, "3dchara/icons/cos/30.png")));
            Assert.That(part.DonName("en"), Is.EqualTo("Kagami Mochi"));
            Assert.That(part.DonName("zh"), Is.EqualTo("鏡もち"), "No Chinese name: the Japanese one.");
            var bare = Reward.From(JObject.Parse(@"{""id"":10,""kind"":""don_item"",""data"":{""part"":""paint"",""itemId"":2}}"));
            Assert.That((bare.DonName("ja"), bare.DonPicture), Is.EqualTo(("#2", "")));
            // Version 1's full address ("picture") is not read, nor a path that leaves the root.
            foreach (string data in new[] { @"""picture"":""https://distrib.ourtaiko.org/3dchara/icons/cos/30.png""", @"""3dCharaPath"":""../secret.png""",
                @"""3dCharaPath"":""https://example.test/a.png""" })
                Assert.That(Reward.From(JObject.Parse(@"{""id"":11,""kind"":""don_item"",""data"":{""part"":""cos"",""itemId"":30," + data + "}}")).DonPicture, Is.Empty, data);
        }

        [Test]
        public void ARewardTheSiteDescribesBadlyIsLeftOut()
        {
            Assert.That(Reward.From(JObject.Parse("{\"kind\":\"title\"}")), Is.Null, "No id.");
            Assert.That(Reward.From(JObject.Parse("{\"id\":\"x\",\"kind\":\"title\"}")), Is.Null);
            var bare = Reward.From(JObject.Parse("{\"id\":3,\"kind\":\"dan\"}"));
            Assert.That((bare.DanIndex, bare.DanGold, bare.DanCombo, bare.TitleName("en")), Is.EqualTo((-1, false, 0, "")));
        }

        /// <summary>
        /// The overlay names the kind of a part of the Don it shows (RewardOverlay.DrawDonItem): every
        /// kind the site gives has its words, a background included.
        /// </summary>
        [Test]
        public void EveryKindOfPartOfTheDonHasItsWords()
        {
            foreach (string part in new[] { "cos", "head", "body", "puchi", "paint", "background" })
            {
                Assert.That(OurTaiko.L10n.Has("Online", "rewards.donPart." + part), Is.True, part);
            }
        }
    }
}
