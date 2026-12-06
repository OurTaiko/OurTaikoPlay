namespace OurTaiko.Battle
{
    // The partner who fights beside the player, as her series draws her (BattleSeries.Partner): on
    // the battle field, on the song select and in its move picker. The engine says where; she says
    // what she looks like.
    public interface IBattlePartner
    {
        // The key of her name in the song select's labels.
        string NameLabel { get; }
        // How far from her, in 1280x720 pixels, the player's Don stands on the song select, towards
        // the wheel.
        float DonGap { get; }

        // On the battle field at the song's `time` (seconds); skillAge: seconds since the last
        // special fired, large before the first.
        void DrawInBattle(BattlePainter field, float time, float skillAge);
        // On the song select about (x, y), turned round on the second player's side. time: seconds
        // since the screen opened; null where she stands still (the move picker).
        void DrawOnSelect(BattlePainter select, float x, float y, float? time, bool mirror);
    }
}
