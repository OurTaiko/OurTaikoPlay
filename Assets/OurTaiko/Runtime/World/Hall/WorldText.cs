using System.Linq;
using OurTaiko.World.Proto;

namespace OurTaiko.World
{
    /// <summary>World mode's text, from the World string table.</summary>
    public static class WorldText
    {
        public const string Table = "World";
        public static string Get(string key) => L10n.Get(Table, key);
        public static string Format(string key, params object[] args) => L10n.Format(Table, key, args);

        /// <summary>What the end of a session (WorldSession.ClosedCode) or a failed search for halls means; empty for the player's own leaving.</summary>
        public static string Describe(string code)
            => string.IsNullOrEmpty(code) || code == "LEFT" ? "" : L10n.Has(Table, "error." + code) ? Get("error." + code) : Format("error.unknown", code);

        /// <summary>What a notice says; a code of the end of a seat (SEAT_LOST's reason) is for the log.</summary>
        public static string Describe(WorldNotice notice)
            => L10n.Has(Table, "notice." + notice.Code) ? Get("notice." + notice.Code) : Format("error.unknown", notice.Code);

        /// <summary>A nickname as shown: the server's, or a placeholder for an empty one.</summary>
        public static string Name(string nickname) => string.IsNullOrWhiteSpace(nickname) ? Get("player.unnamed") : nickname;

        /// <summary>The name of somebody in the hall, by their id.</summary>
        public static string NameOf(WorldSession session, string userId)
            => Name(session != null && session.Players.TryGetValue(userId, out var player) ? player.Nickname : null);

        /// <summary>The name of a player at a cabinet, who need not be shown in the hall.</summary>
        public static string NameOf(WorldSession session, Remote.Proto.Member member) => Name(session.IsBlocked(member.UserId) ? null : member.Nickname);

        /// <summary>One entry of a queue: one name, or two.</summary>
        public static string Names(WorldSession session, QueueEntry entry)
            => entry.UserIds.Count == 2 ? Format("who.two", NameOf(session, entry.UserIds[0]), NameOf(session, entry.UserIds[1])) : string.Join(" ", entry.UserIds.Select(id => NameOf(session, id)));

        public static string CabinetName(uint id) => Format("cabinet.name", id);

        public static string State(Cabinet cabinet, bool isDraining) => Get(cabinet.State switch
        {
            CabinetState.Idle => isDraining ? "state.restart" : "state.idle",
            CabinetState.Handover => "state.next",
            CabinetState.Waiting2P => "state.waiting",
            CabinetState.Playing => "state.playing",
            CabinetState.Result => "state.result",
            _ => "state.choosing",
        });

        /// <summary>A hall's name as the server gives it.</summary>
        public static string Hall(string name) => string.IsNullOrWhiteSpace(name) ? Get("hall.arcade") : name;
    }
}
