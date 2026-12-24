using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using OurTaiko.Online;

namespace OurTaiko.World
{
    /// <summary>A player the one here has blocked.</summary>
    public sealed class BlockedPlayer
    {
        public string UserId = "", Nickname = "";
        /// <summary>Their account picture (MultiAvatars.DownloadAsync); empty without one.</summary>
        public string AvatarUrl = "";
    }

    /// <summary>
    /// Blocking and reporting a player, at the site and as the leading player (OurTaikoNet's internal/moderation).
    /// A block holds everywhere: in a hall neither sees the other nor sits down with them. What fails is a
    /// WorldException with SiteRooms.RequestAsync's code. Main thread only.
    /// </summary>
    public static class WorldModeration
    {
        /// <summary>What a report is of: how they behave, their name, their model or picture, cheating, something else.</summary>
        public const string Behavior = "behavior", Name = "name", Appearance = "appearance", Cheating = "cheating", Other = "other";
        /// <summary>The most characters a report's own words may have.</summary>
        public const int MaxDetail = 500;

        const string Blocks = "/api/v2/game/blocks", Reports = "/api/v2/game/player-reports";

        public static Task BlockAsync(string userId, CancellationToken cancel = default) => SetAsync(userId, true, cancel);
        public static Task UnblockAsync(string userId, CancellationToken cancel = default) => SetAsync(userId, false, cancel);

        /// <summary>Tells the site, and the open hall once the site has it.</summary>
        static async Task SetAsync(string userId, bool blocked, CancellationToken cancel)
        {
            await SiteRooms.RequestAsync(Blocks + "/" + Uri.EscapeDataString(userId), "", blocked ? HttpMethod.Put : HttpMethod.Delete, WorldException.Of, cancel);
            WorldSession.Current?.SetBlocked(userId, blocked);
        }

        /// <summary>Whom the player has blocked, the latest first.</summary>
        public static async Task<IReadOnlyList<BlockedPlayer>> BlockedAsync(CancellationToken cancel = default)
            => Read(await SiteRooms.RequestAsync(Blocks, "", HttpMethod.Get, WorldException.Of, cancel));

        internal static IReadOnlyList<BlockedPlayer> Read(JObject answer)
            => (answer["players"] as JArray ?? new JArray()).Where(player => Json.Optional(player, "id").Length > 0).Select(player =>
            {
                string path = Json.Optional(player, "avatarPath");
                return new BlockedPlayer
                {
                    UserId = Json.Optional(player, "id"), Nickname = Json.Optional(player, "nickname"),
                    AvatarUrl = Distribution.ValidPath(path) ? Distribution.CanonicalBase + path : "",
                };
            }).ToList();

        /// <summary>
        /// Reports a player of the hall for what happened there. A second report of the same player replaces the
        /// first while nobody has looked at it.
        /// </summary>
        /// <param name="reason">One of the constants above.</param>
        /// <param name="detail">The player's own words; may be empty.</param>
        public static Task ReportAsync(string userId, string reason, string detail = "", CancellationToken cancel = default)
            => SiteRooms.RequestAsync(Reports, ReportBody(userId, reason, detail, WorldSession.Current), HttpMethod.Post, WorldException.Of, cancel);

        /// <summary>The report, with where it is made: the hall, the cabinet the player is at and the play there.</summary>
        internal static string ReportBody(string userId, string reason, string detail, WorldSession hall)
        {
            detail = (detail ?? "").Trim();
            if (detail.Length > MaxDetail) detail = detail.Substring(0, MaxDetail);
            var context = new JObject { ["place"] = "world" };
            if (!string.IsNullOrEmpty(hall?.Lobby?.Id)) context["lobbyId"] = hall.Lobby.Id;
            if (hall != null && hall.Players.TryGetValue(userId, out var player) && player.CabinetId != 0)
            {
                context["cabinetId"] = player.CabinetId;
                string match = hall.Cabinet(player.CabinetId)?.Room?.MatchId;
                if (!string.IsNullOrEmpty(match)) context["matchId"] = match;
            }
            var body = new JObject { ["userId"] = userId, ["reason"] = reason, ["context"] = context };
            if (detail.Length > 0) body["detail"] = detail;
            return body.ToString(Newtonsoft.Json.Formatting.None);
        }
    }
}
