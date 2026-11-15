namespace OurTaiko.Battle
{
    internal sealed class BattleResultSummary
    {
        public readonly BattleRound Round;
        public readonly BattleProgress Before, After;
        public readonly int Seat, SongNumber;

        public BattleResultSummary(BattleRound round, BattleProgress before, BattleProgress after, int seat, int songNumber)
        {
            Round = round;
            Before = before;
            After = after.Snapshot();
            Seat = seat;
            SongNumber = songNumber;
        }
    }
}
