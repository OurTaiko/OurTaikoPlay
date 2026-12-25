using System.Linq;
using NUnit.Framework;

namespace OurTaiko.Tests
{
    /// <summary>Text frames under the notes: ドン0 ド1 コ2 カッ3 カ4 ドン(大)5 カッ(大)6 連打7 連打(大)8 ふうせん9 くすだま11.</summary>
    public sealed class NoteMojiTests
    {
        static TaikoChart Parse(string body) => TjaParser.Parse("TITLE:Test\nBPM:120\nCOURSE:Oni\n#START\n" + body + "\n#END");
        static int[] Moji(TaikoChart chart) => chart.Notes.Select(n => n.Moji).ToArray();

        [TestCase("11101110,", new[] { 1, 2, 0, 1, 2, 0 })]                 // an eighth triple is ドコドン…
        [TestCase("1111111111115008,", new[] { 1, 2, 1, 2, 1, 2, 1, 2, 1, 2, 1, 2, 7 })]   // ドコ… 連打
        // The examples of the rule document, in sixteenths. Their eighth triples touch both neighbours: ドドドン.
        [TestCase("1022102212221010,\n1010221110101010,\n1000,",
            new[] { 0, 4, 4, 0, 4, 4, 1, 4, 4, 4, 0, 1, 1, 0, 4, 4, 1, 1, 0, 1, 1, 1, 0 })]
        public void AssignsFrames(string body, int[] expected)
        {
            Assert.That(Moji(Parse(body)), Is.EqualTo(expected));
        }

        [Test] public void ModifiersReassignAfterSwappingColours()
        {
            var chart = Parse("1110000000000000,");
            ChartModifiers.Apply(chart, new PlayOptions { inverse = true }, new System.Random(1));
            Assert.That(Moji(chart), Is.EqualTo(new[] { 4, 4, 3 }));
        }
    }
}
