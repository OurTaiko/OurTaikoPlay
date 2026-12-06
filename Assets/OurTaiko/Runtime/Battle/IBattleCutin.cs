namespace OurTaiko.Battle
{
    // The cut-in a special move plays on the battle field, made by its series
    // (BattleSeries.CreateCutin): what each move looks and sounds like is the series' own.
    public interface IBattleCutin
    {
        // Milliseconds from a special firing to its blow landing, when its chest drops. The damage
        // lands at BattleRound.SkillImpact, so a cut-in should strike then too.
        float LandsAt { get; }

        // A special of `move` (BattleMoves) has fired.
        void Start(int move);
        // t: milliseconds since the special fired.
        void Draw(float t);
    }
}
