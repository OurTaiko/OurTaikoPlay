using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using OurTaiko.Online;

namespace OurTaiko.World
{
    /// <summary>One hall as the site tells of it before it is entered.</summary>
    public sealed class WorldHall
    {
        public string Id = "", Name = "";
        /// <summary>How many it holds, and how many are in it.</summary>
        public int Capacity, Online;
    }

    /// <summary>Where the world server is, and its halls (GET /api/v2/game/world).</summary>
    public sealed class WorldPlace
    {
        public string Url = "";
        /// <summary>The version of the protocol to speak.</summary>
        public int Protocol = WorldSession.Protocol;
        /// <summary>
        /// The halls, the one entered without naming any first. Empty when the site does not know yet, which does
        /// not mean that there is none to enter.
        /// </summary>
        public IReadOnlyList<WorldHall> Halls = Array.Empty<WorldHall>();
    }

    /// <summary>
    /// What a WorldSession reaches the outside with. The defaults ask the site and use the leading player's
    /// account; tests give a session others, and WorldSession.Services replaces them for the one the game opens.
    /// </summary>
    public sealed class WorldServices
    {
        /// <summary>Development override of the server, e.g. http://127.0.0.1:50064 (plain h2c).</summary>
        public const string ServerEnvironmentVariable = "OURTAIKO_WORLD_URL";
        const string Route = "/api/v2/game/world";

        /// <summary>The server and its halls. Called on the main thread.</summary>
        public Func<CancellationToken, Task<WorldPlace>> Find = FindSiteServerAsync;
        /// <summary>The game session the streams sign in with (true: trade for a new one first). Called on the main thread.</summary>
        public Func<bool, CancellationToken, Task<string>> GameSession = (renew, cancel) => SiteRooms.SessionAsync(renew, WorldException.Of, cancel);
        /// <summary>The way to the server at an address.</summary>
        public Func<string, IWorldLine> Open = address => new WorldTransport(address);
        /// <summary>The user ids of those the player has blocked. Called on the main thread.</summary>
        public Func<CancellationToken, Task<IEnumerable<string>>> Blocked = async cancel => (await WorldModeration.BlockedAsync(cancel)).Select(player => player.UserId);
        /// <summary>The clock everything is timed with, in seconds; called on any thread.</summary>
        public Func<double> Now = () => GameTimeline.AudioNow;

        /// <summary>
        /// The environment override, else what the site says: NOT_AVAILABLE when it runs no world mode,
        /// UPDATE_REQUIRED, SERVER_UNREACHABLE (SiteRooms.AskAsync).
        /// </summary>
        static async Task<WorldPlace> FindSiteServerAsync(CancellationToken cancel)
        {
            string fromEnvironment = Environment.GetEnvironmentVariable(ServerEnvironmentVariable);
            if (!string.IsNullOrWhiteSpace(fromEnvironment)) return new WorldPlace { Url = fromEnvironment.Trim().TrimEnd('/') };
            var (url, protocol, reply) = await SiteRooms.AskAsync(Route, WorldSession.Protocol, WorldException.Of, cancel);
            return new WorldPlace { Url = url, Protocol = protocol, Halls = HallsOf(reply) };
        }

        /// <summary>The halls the site's answer names; an entry without an id is passed over.</summary>
        public static IReadOnlyList<WorldHall> HallsOf(JObject reply)
            => (reply["lobbies"] as JArray ?? new JArray()).Where(hall => Json.Optional(hall, "id").Length > 0).Select(hall => new WorldHall
            {
                Id = Json.Optional(hall, "id"), Name = Json.Optional(hall, "name"),
                Capacity = Count(hall["capacity"]), Online = Count(hall["online"]),
            }).ToList();

        static int Count(JToken value) => value?.Type == JTokenType.Integer ? (int)Math.Max(0, Math.Min(int.MaxValue, (long)value)) : 0;
    }
}
