namespace OurTaiko.Battle
{
    internal sealed class BattleResultSummary
    {
        public readonly BattleRound Round;
        public readonly BattleProgress Before, After;
        public readonly int Seat, SongNumber;
        // The song counted towards the campaign (a played one, not オート): the board shows what it earned.
        public readonly bool Tracked;
        // What the song's boss may give on its first defeat, once the site says so; null when
        // nothing can come (not a first defeat, a guest).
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
