namespace OurTaiko.Remote
{
    /// <summary>
    /// The player's turn at a drum cabinet of the hall (SceneSwitcher.PlayAtCabinet), as the screens of a remote room
    /// show it. The hall's server counts it; whoever holds the connection to the hall answers with what it last said.
    /// </summary>
    public interface ICabinetTurn
    {
        /// <summary>Milliseconds left for what the cabinet waits for now (a second player, the song, the setups, the result); negative while there is no limit.</summary>
        double RemainingMs { get; }
        /// <summary>Songs played in this turn so far.</summary>
        int SongsThisTurn { get; }
        /// <summary>The most a turn has; 0 while nobody queues, when there is no limit.</summary>
        int SongsPerTurn { get; }
        /// <summary>Whether another song may follow the one just played, or somebody else is next.</summary>
        bool MayPlayAgain { get; }
    }
}
