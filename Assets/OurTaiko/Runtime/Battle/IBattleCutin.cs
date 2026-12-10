namespace OurTaiko.Battle
{
    /// <summary>
    /// The cut-in a special move plays on the battle field, made by its series
    /// (BattleSeries.CreateCutin): what each move looks and sounds like is the series' own.
    /// </summary>
    public interface IBattleCutin
    {
        /// <summary>
        /// Milliseconds from a special firing to its blow landing, when its chest drops. The damage
        /// lands at BattleRound.SkillImpact, so a cut-in should strike then too.
        /// </summary>
        float LandsAt { get; }

        /// <summary>A special of `move` (BattleMoves) has fired.</summary>
        void Start(int move);
        /// <param name="t">Milliseconds since the special fired.</param>
        void Draw(float t);
    }
}
