using System.Collections.Generic;
using System.Linq;

namespace OurTaiko
{
    /// <summary>
    /// A row of presses on the settings overlay's sidebar, where left and right do nothing else: shows or hides what
    /// is in the game but not announced. A and B are a keyboard's; where there is none, a click on Entry's stars pill
    /// shows both (EntryScene.ShowUnannounced).
    /// </summary>
    public sealed class SecretCode
    {
        public enum Press { Up, Down, Left, Right, A, B }

        /// <summary>↑↑↓↓←→←→ABAB: GeneralSettings.remoteTwoPlayer.</summary>
        public static SecretCode RemoteTwoPlayer => new SecretCode(Press.Up, Press.Up, Press.Down, Press.Down, Press.Left, Press.Right, Press.Left, Press.Right,
            Press.A, Press.B, Press.A, Press.B);
        /// <summary>↓↓↑↑→←→←BABA: GeneralSettings.worldMode.</summary>
        public static SecretCode WorldMode => new SecretCode(Press.Down, Press.Down, Press.Up, Press.Up, Press.Right, Press.Left, Press.Right, Press.Left,
            Press.B, Press.A, Press.B, Press.A);

        readonly Press[] steps;
        /// <summary>The presses so far that begin the code.</summary>
        readonly List<Press> entered = new List<Press>();

        SecretCode(params Press[] steps) => this.steps = steps;

        /// <summary>The arrows are in: the next A or B is the code's, whatever else the key does.</summary>
        public bool TakesLetters => steps[entered.Count] is Press.A or Press.B;

        /// <summary>One more press; true when it was the last of the code, which then begins anew.</summary>
        public bool Enter(Press press)
        {
            entered.Add(press);
            // After a wrong press the last ones may themselves begin the code: a third ↑ leaves two of them.
            while (!steps.Take(entered.Count).SequenceEqual(entered)) entered.RemoveAt(0);
            if (entered.Count < steps.Length) return false;
            entered.Clear();
            return true;
        }

        public void Reset() => entered.Clear();
    }
}
