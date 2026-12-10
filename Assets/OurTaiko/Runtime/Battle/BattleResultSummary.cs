namespace OurTaiko.Battle
{
    /// <summary>
    /// What the result board is given of one seat's song: the round, and the player's progress
    /// before it and after (a copy, as it stood then).
    /// </summary>
    internal sealed class BattleResultSummary
    {
        public readonly BattleRound Round;
        public readonly BattleProgress Before, After;
        public readonly int Seat, SongNumber;
        /// <summary>The song counted towards the campaign (a played one, not オート): the board shows what it earned.</summary>
        public readonly bool Tracked;
        /// <summary>
        /// What the song's boss may give on its first defeat, once the site says so; null when
        /// nothing can come (not a first defeat, a guest).
        /// </summary>
        public readonly BattlePrizeClaim Prize;

        public BattleResultSummary(BattleRound round, BattleProgress before, BattleProgress after, int seat, int songNumber, bool tracked, BattlePrizeClaim prize = null)
        {
            Round = round;
            Before = before;
            After = after.Snapshot();
            Seat = seat;
            SongNumber = songNumber;
            Tracked = tracked;
            Prize = prize;
        }
    }
}
