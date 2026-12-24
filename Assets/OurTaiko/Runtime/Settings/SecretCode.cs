namespace OurTaiko
{
    /// <summary>
    /// ↑↑↓↓←→←→ABAB on the settings overlay's sidebar, where left and right do nothing else: shows or hides what is
    /// in the game but not announced (GeneralSettings.remoteTwoPlayer).
    /// </summary>
    public sealed class SecretCode
    {
        public enum Press { Up, Down, Left, Right, A, B }

        static readonly Press[] Steps =
        {
            Press.Up, Press.Up, Press.Down, Press.Down, Press.Left, Press.Right, Press.Left, Press.Right,
            Press.A, Press.B, Press.A, Press.B,
        };
        int next;

        /// <summary>The arrows are in: the next A or B is the code's, whatever else the key does.</summary>
        public bool TakesLetters => Steps[next] is Press.A or Press.B;

        /// <summary>One more press; true when it was the last of the code, which then begins anew.</summary>
        public bool Enter(Press press)
        {
            // A wrong press may itself begin the code; a third ↑ leaves two of them.
            if (press == Steps[next]) next++;
            else if (press != Press.Up) next = 0;
            else if (next != 2) next = 1;
            if (next < Steps.Length) return false;
            next = 0;
            return true;
        }

        public void Reset() => next = 0;
    }
}
