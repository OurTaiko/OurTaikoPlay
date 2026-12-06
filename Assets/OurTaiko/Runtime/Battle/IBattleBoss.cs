namespace OurTaiko.Battle
{
    // A boss stage's boss on the battle field, made by its series (BattleSeries.CreateBoss). The
    // engine tells it what happens to it on the song's clock (milliseconds); how it looks and sounds
    // is the series' own.
    public interface IBattleBoss
    {
        // The strikes on it burst in sparks rather than flash (upstream's major bosses).
        bool Sparks { get; }
        // The sound it laughs with when the song ends and it still stands; null: it does not.
        string Laugh { get; }
        // A special is throwing it about, as of its last Draw: the strikes on it are not drawn meanwhile.
        bool Knocked { get; }

        // A note struck it.
        void Hit(double ms);
        // A special fired; it lands a moment later, as the series' cut-in shows.
        void Special(double ms);
        // Beaten, it dies from `ms` on.
        void Die(double ms);
        void Draw(double ms);
    }
}
