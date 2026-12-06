namespace OurTaiko.Battle
{
    internal sealed class BattleResultSummary
    {
        public readonly BattleRound Round;
        public readonly BattleProgress Before, After;
        public readonly int Seat, SongNumber;
        // The song counted towards the campaign (a played one, not オート): the board shows what it earned.
        public readonly bool Tracked;
        // What the song's boss gave on its first defeat, null for nothing.
        public readonly BattlePrize Prize;

        public BattleResultSummary(BattleRound round, BattleProgress before, BattleProgress after, int seat, int songNumber, bool tracked, BattlePrize prize = null)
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
