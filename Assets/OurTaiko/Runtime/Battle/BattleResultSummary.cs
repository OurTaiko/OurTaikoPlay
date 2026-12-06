namespace OurTaiko.Battle
{
    internal sealed class BattleResultSummary
    {
        public readonly BattleRound Round;
        public readonly BattleProgress Before, After;
        public readonly int Seat, SongNumber;
        // The song counted towards the campaign (a played one, not オート): the board shows what it earned.
        public readonly bool Tracked;

        public BattleResultSummary(BattleRound round, BattleProgress before, BattleProgress after, int seat, int songNumber, bool tracked)
        {
            Round = round;
            Before = before;
            After = after.Snapshot();
            Seat = seat;
            SongNumber = songNumber;
            Tracked = tracked;
        }
    }
}
