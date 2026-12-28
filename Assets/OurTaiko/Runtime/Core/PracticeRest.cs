namespace OurTaiko
{
    /// <summary>
    /// Whether the player of a repeating practice has put the sticks down, so that the repeat stops by
    /// itself: no strike for Seconds of real playing time with Misses notes or more missed meanwhile, or
    /// none in a whole pass. Counted on across passes; one strike starts it over. The lead-ins do not count.
    /// Not used while オート strikes (the player's own strike stops that at once).
    /// </summary>
    public sealed class PracticeRest
    {
        public const double Seconds = 5;
        public const int Misses = 8;

        /// <summary>The practice is started from the menu, or by the retry key: a player is there.</summary>
        public void Reset() { }
        /// <summary>A pass begins (its lead-in too).</summary>
        public void BeginPass() { }
        /// <summary>The player struck the drum, at a note or not, in the lead-in too.</summary>
        public void Strike() { }
        /// <summary>Real seconds went by past the lead-in, and `missed` more notes were missed. True: stop now.</summary>
        public bool Play(double seconds, int missed) => false;
        /// <summary>The pass ended. True: stop, nobody struck in it.</summary>
        public bool EndPass() => false;
    }
}
