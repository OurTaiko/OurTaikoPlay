using System;
using System.Threading;
using Newtonsoft.Json.Linq;
using OurTaiko.Battle;

namespace OurTaiko.Online
{
    /// <summary>
    /// What a boss of the 演奏バトル gives a signed-in player who beats it for the first time. The
    /// site gives it: a manager's reward rule of kind "battle_boss" (OurTaikoNet's
    /// internal/rewards/rules) names a series, a stage and a title or a part of the 3D Don, and is
    /// judged when the player's save comes to the site with that boss beaten. The site says what it
    /// gave as it does for anything else, among the player's unseen rewards, never in the save's
    /// own answer.
    ///
    /// So asking is: send the save now (BattleSaves), and hold the reward that boss's rule gives
    /// when it comes (RewardInbox.Hold) for the result board's window. Should it come too late for
    /// the board, it is let go and shown as any other reward, on a later screen; and a save that
    /// could not be sent gives the prize whenever it does get there.
    /// </summary>
    public static class BossPrizes
    {
        /// <summary>The reward rule's kind, and so the kind in what a reward says earned it (Data "earned").</summary>
        const string RuleKind = "battle_boss";

        /// <summary>
        /// Asks for what the boss of a stage gives the side's player (AskSite). A field, so a test
        /// can stand in for the site. Null: nothing can be given (a guest).
        /// </summary>
        public static Func<Side, BattleSeries, int, BattlePrizeClaim> Ask = AskSite;
        public static void Reset() => Ask = AskSite;

        /// <summary>
        /// Sends the save now and holds the reward that boss's rule gives until the claim is shown
        /// or closed; null for a guest.
        /// </summary>
        static BattlePrizeClaim AskSite(Side side, BattleSeries series, int stage)
        {
            if (series == null) throw new ArgumentNullException(nameof(series));
            if (!BattleSaves.SignedIn(side)) return null;
            int seat = side.Index();
            RewardInbox.Held held = null;
            Reward got = null;
            BattlePrizeClaim claim = null;
            claim = new BattlePrizeClaim(
                shown: () => { held.Shown(got); held.Release(); },
                closed: () => held.Release());
            held = RewardInbox.Shared.Hold(
                reward => claim.Waits && reward.Seat == seat && EarnedBy(reward, series.Id, stage) && PrizeOf(reward) != null,
                reward => { got = reward; claim.Give(PrizeOf(reward)); });
            _ = BattleSaves.Sync(side, series, CancellationToken.None);
            return claim;
        }

        /// <summary>Whether the reward is what a rule gave for beating that stage's boss in that series.</summary>
        public static bool EarnedBy(Reward reward, string series, int stage)
        {
            var earned = reward.Data["earned"] as JObject;
            return earned != null && earned["kind"]?.Type == JTokenType.String && (string)earned["kind"] == RuleKind
                && earned["series"]?.Type == JTokenType.String && (string)earned["series"] == series
                && earned["stage"]?.Type == JTokenType.Integer && (int)earned["stage"] == stage;
        }

        /// <summary>The reward as the board's window names it; null for a kind the window has no words for.</summary>
        static BattlePrize PrizeOf(Reward reward)
        {
            string language = SettingManager.EnsureInstance().Settings.general.Language;
            if (reward.Kind == Reward.TitleKind && reward.TitleName(language).Length > 0) return new BattlePrize(BattlePrize.Title, reward.TitleName(language));
            if (reward.Kind == Reward.DonItemKind && reward.DonItemId > 0) return new BattlePrize(BattlePrize.Costume, reward.DonName(language));
            return null;
        }
    }
}
