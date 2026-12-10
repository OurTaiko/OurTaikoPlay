namespace OurTaiko.Battle
{
    /// <summary>
    /// A boss as a boss's reveal shows it (Story's StoryBossReveal), made by its series
    /// (BattleSeries.CreateBossEntrance): it makes its entrance, then stands idle. How it comes in is
    /// the boss's own; the reveal says where it stands (the painter's Dx, Dy) and plays the sounds.
    /// </summary>
    public interface IBattleBossEntrance
    {
        /// <summary>
        /// Draws it as it is `frame` frames (60 a second) into the reveal, on the painter it was made
        /// with, moved by that painter's Dx and Dy; nothing before it has appeared.
        /// </summary>
        void Draw(float frame);
    }
}
