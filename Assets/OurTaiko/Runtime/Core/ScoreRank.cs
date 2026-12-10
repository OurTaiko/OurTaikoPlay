namespace OurTaiko
{
    /// <summary>A score's rank against its chart's kiwami line (ScoreRankUtil), lowest first; None under the first line.</summary>
    public enum ScoreRank
    {
        None = 0, WhiteSui = 1, BronzeSui = 2, SilverSui = 3,
        GoldMiyabi = 4, PinkMiyabi = 5, PurpleMiyabi = 6, Kiwami = 7,
    }
}
