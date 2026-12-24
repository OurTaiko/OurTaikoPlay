namespace OurTaiko.Remote
{
    /// <summary>
    /// The mode's text, from the Remote string table. At a cabinet of the hall, where there is no room to speak of, a
    /// key's own words ("cabinet." before it) go before the usual ones.
    /// </summary>
    public static class RemoteText
    {
        public const string Table = "Remote";
        const string Cabinet = "cabinet.";
        public static string Get(string key) => L10n.Get(Table, KeyFor(key));
        public static string Format(string key, params object[] args) => L10n.Format(Table, KeyFor(key), args);

        static string KeyFor(string key)
            => SceneSwitcher.Instance != null && SceneSwitcher.Instance.CabinetTurn != null && L10n.Has(Table, Cabinet + key) ? Cabinet + key : key;
        static bool Has(string key) => L10n.Has(Table, KeyFor(key));

        /// <summary>What the end of a session (RemoteSession.ClosedCode) means to the player; empty for their own leaving.</summary>
        public static string Describe(string code)
            => string.IsNullOrEmpty(code) || code == "LEFT" ? "" : Has("error." + code) ? Get("error." + code) : Format("error.unknown", code);

        /// <summary>What the room's notice means: which step failed, and whose machine it was where that is known.</summary>
        public static string Describe(RemoteNotice notice, int localSeat)
        {
            if (notice.Code == "DRAINING") return Get("notice.draining");
            string key = "failed." + notice.Code;
            if (!Has(key)) return Format("error.unknown", notice.Code);
            if (!Has(key + ".nobody")) return Get(key);
            return notice.Seat is int seat ? Format(key, Get(seat == localSeat ? "who.you" : "who.partner")) : Get(key + ".nobody");
        }

        /// <summary>A nickname as shown: the server's, or a placeholder for an empty one.</summary>
        public static string Name(string nickname) => string.IsNullOrWhiteSpace(nickname) ? Get("player.unnamed") : nickname;
    }
}
