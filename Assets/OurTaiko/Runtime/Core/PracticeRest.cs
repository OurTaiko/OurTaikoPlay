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

        /// <summary>Real playing seconds and missed notes since the last strike, whichever pass it was in.</summary>
        double seconds;
        int misses;
        /// <summary>Whether the drum was struck in this pass or its lead-in.</summary>
        bool struck;

        /// <summary>The practice is started from the menu, or by the retry key: a player is there.</summary>
        public void Reset() { seconds = 0; misses = 0; }
        /// <summary>A pass begins (its lead-in too).</summary>
        public void BeginPass() => struck = false;
        /// <summary>The player struck the drum, at a note or not, in the lead-in too.</summary>
        public void Strike() { Reset(); struck = true; }
        /// <summary>Real seconds went by past the lead-in, and `missed` more notes were missed. True: stop now.</summary>
        public bool Play(double seconds, int missed)
        {
            this.seconds += seconds;
            misses += missed;
            // Both: a rest in the chart is not the player's, and a hard burst missed at once is no rest.
            return this.seconds >= Seconds && misses >= Misses;
        }
        /// <summary>The pass ended. True: stop, nobody struck in it.</summary>
        public bool EndPass() => !struck;
    }
}
