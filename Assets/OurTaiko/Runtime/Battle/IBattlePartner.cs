namespace OurTaiko.Battle
{
    /// <summary>
    /// The partner who fights beside the player, as her series draws her (BattleSeries.Partner): on
    /// the battle field, on the song select and in its move picker. The engine says where; she says
    /// what she looks like.
    /// </summary>
    public interface IBattlePartner
    {
        /// <summary>The key of her name in the song select's labels.</summary>
        string NameLabel { get; }
        /// <summary>
        /// How far from her, in 1280x720 pixels, the player's Don stands on the song select, towards
        /// the wheel.
        /// </summary>
        float DonGap { get; }

        /// <summary>
        /// On the battle field at the song's `time` (seconds).
        /// </summary>
        /// <param name="skillAge">Seconds since the last special fired, large before the first.</param>
        void DrawInBattle(BattlePainter field, float time, float skillAge);
        /// <summary>
        /// On the song select about (x, y), turned round on the second player's side.
        /// </summary>
        /// <param name="time">
        /// Seconds since the screen opened; null where she stands still (the move picker).
        /// </param>
        void DrawOnSelect(BattlePainter select, float x, float y, float? time, bool mirror);
    }
}
