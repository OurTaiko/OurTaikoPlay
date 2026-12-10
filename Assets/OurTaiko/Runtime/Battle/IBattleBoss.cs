namespace OurTaiko.Battle
{
    /// <summary>
    /// A boss stage's boss on the battle field, made by its series (BattleSeries.CreateBoss). The
    /// engine tells it what happens to it on the song's clock (milliseconds); how it looks and sounds
    /// is the series' own.
    /// </summary>
    public interface IBattleBoss
    {
        /// <summary>The strikes on it burst in sparks rather than flash (upstream's major bosses).</summary>
        bool Sparks { get; }
        /// <summary>The sound it laughs with when the song ends and it still stands; null: it does not.</summary>
        string Laugh { get; }
        /// <summary>A special is throwing it about, as of its last Draw: the strikes on it are not drawn meanwhile.</summary>
        bool Knocked { get; }

        /// <summary>A note struck it.</summary>
        void Hit(double ms);
        /// <summary>A special fired; it lands a moment later, as the series' cut-in shows.</summary>
        void Special(double ms);
        /// <summary>Beaten, it dies from `ms` on.</summary>
        void Die(double ms);
        void Draw(double ms);
    }
}
