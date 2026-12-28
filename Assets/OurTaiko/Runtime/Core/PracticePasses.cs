namespace OurTaiko
{
    /// <summary>The passes of a range played to its end under the same conditions, and the last of them. Only a pass that ends by itself counts.</summary>
    public sealed class PracticePasses
    {
        public int Completed { get; private set; }
        /// <summary>The last completed pass, for its counts and its timing; null before the first.</summary>
        public PlaySession Last { get; private set; }
        public void Complete(PlaySession pass) { Completed++; Last = pass; }
        public void Clear() { Completed = 0; Last = null; }
        public PracticePasses Copy() => (PracticePasses)MemberwiseClone();
    }
}
