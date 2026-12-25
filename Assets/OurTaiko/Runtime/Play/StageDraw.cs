namespace OurTaiko
{
    /// <summary>
    /// What the parts of a play's backdrop that nothing names are drawn with. Every choice made with it begins its
    /// draw anew, so the same seed on the same catalog comes to the same backdrop, however often it is asked.
    /// </summary>
    public readonly struct StageDraw
    {
        readonly int? seed;
        /// <summary>
        /// Others draw the same (the seats of a room and those who watch them): out of the sets everybody has, without
        /// the player's own.
        /// </summary>
        public bool IsShared { get; }

        StageDraw(int? seed, bool isShared) { this.seed = seed; IsShared = isShared; }

        /// <summary>A room's draw by its stage_seed; 0, from a server that sends none, is anybody's own.</summary>
        public static StageDraw Of(uint stageSeed) => stageSeed == 0 ? default : new StageDraw(unchecked((int)stageSeed), true);
        /// <summary>A draw that is the same again on this machine only.</summary>
        public static StageDraw Own(int seed) => new StageDraw(seed, false);

        /// <summary>From the beginning of the draw; without a seed, another one each time.</summary>
        public System.Random Random() => seed.HasValue ? new System.Random(seed.Value) : new System.Random();
    }
}
