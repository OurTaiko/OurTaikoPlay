using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace OurTaiko.Tests
{
    public sealed class PlayOptionsTests
    {
        static TaikoChart Parse(string body) => TjaParser.Parse("TITLE:Test\nBPM:120\nCOURSE:Oni\n#START\n" + body + "\n#END");

        [Test]
        public void MenuWalksRowsAndChangesValues()
        {
            var options = new PlayOptions();
            var menu = new OptionMenu(options, 21);
            Assert.That(menu.Current, Is.EqualTo(OptionRow.Auto));
            Assert.That(menu.Right(), Is.True);
            Assert.That(options.auto && menu.IsChanged(OptionRow.Auto), Is.True);
            menu.Confirm();
            menu.Left();
            Assert.That(options.speed, Is.EqualTo(9));
            menu.Confirm(); menu.Right();
            menu.Confirm(); menu.Right();
            Assert.That(options.display && options.inverse, Is.True);
            menu.Confirm(); menu.Left();
            Assert.That(options.random, Is.EqualTo(RandomMode.Detarame), "Left wraps off -> でたらめ.");
            menu.Right(); menu.Right();
            Assert.That(options.random, Is.EqualTo(RandomMode.Kimagure));
            menu.Confirm();
            Assert.That(menu.Current, Is.EqualTo(OptionRow.Skip));
            Assert.That(menu.Right() || menu.Left(), Is.False, "演奏スキップ is greyed in single play.");
            menu.Confirm();
            menu.Left();
            Assert.That(options.neiro, Is.EqualTo(PlayOptions.Mute), "Left from set 0 reaches 無音.");
            Assert.That(menu.NeiroSlot, Is.EqualTo(21));
            menu.Right();
            Assert.That(options.neiro, Is.EqualTo(0));
            menu.Left(); menu.Left();
            Assert.That(options.neiro, Is.EqualTo(20));
            menu.Confirm();
            Assert.That(menu.IsConfirmed, Is.True);
            Assert.That(menu.Left(), Is.False);
            menu.Select(0);
            Assert.That(menu.Index, Is.EqualTo(OptionMenu.Rows.Length), "A confirmed menu keeps its cursor.");
        }

        [Test]
        public void ModifiersChangeTheChart()
        {
            var plain = Parse("1234,\n5000000000000008,");
            var chart = Parse("1234,\n5000000000000008,");
            var options = new PlayOptions { inverse = true, display = true, speed = 30 };
            ChartModifiers.Apply(chart, options, new System.Random(1));
            Assert.That(chart.Notes.Select(n => n.Kind).Take(4),
                Is.EqualTo(new[] { NoteKind.Ka, NoteKind.Don, NoteKind.BigKa, NoteKind.BigDon }));
            Assert.That(chart.Notes.Last().Kind, Is.EqualTo(NoteKind.Roll));
            Assert.That(chart.Notes.All(n => !n.Display), Is.True);
            Assert.That(chart.Bars.All(b => b.Display), Is.True, "ドロン keeps the bar lines.");
            for (int i = 0; i < chart.Notes.Count; i++)
                Assert.That(chart.Notes[i].ScrollX, Is.EqualTo(plain.Notes[i].ScrollX * 3).Within(1e-12));
            Assert.That(chart.Bars[0].ScrollX, Is.EqualTo(plain.Bars[0].ScrollX * 3).Within(1e-12));
        }

        [TestCase(RandomMode.Kimagure, ChartModifiers.KimagureChance)]
        public void RandomSwapsEachNoteWithItsChance(RandomMode mode, double chance)
        {
            var body = string.Join(",\n", Enumerable.Repeat("1111", 1000)) + ",";
            var chart = Parse(body);
            ChartModifiers.Apply(chart, new PlayOptions { random = mode }, new System.Random(7));
            double swapped = chart.Notes.Count(n => n.Kind == NoteKind.Ka) / (double)chart.Notes.Count;
            Assert.That(chart.Notes.Count, Is.EqualTo(4000));
            Assert.That(swapped, Is.EqualTo(chance).Within(0.03));
        }

        [Test]
        public void AutoIsNeverWritten()
        {
            var options = new PlayOptions { speed = 25, random = RandomMode.Detarame, neiro = PlayOptions.Mute, auto = true };
            string json = JsonUtility.ToJson(options);
            Assert.That(json, Does.Not.Contain("auto"));
            var read = JsonUtility.FromJson<PlayOptions>(json);
            Assert.That((read.speed, read.random, read.neiro, read.auto), Is.EqualTo((25, RandomMode.Detarame, -1, false)));
            Assert.That(JsonUtility.FromJson<PlayOptions>("{\"auto\":true,\"speed\":12}").auto, Is.False, "Nor read.");
            Assert.That(options.Copy().auto, Is.True, "The play at hand keeps it.");
            Assert.That(options.Normalized().auto, Is.False, "A default never has it.");
        }

        /// <summary>The games before kept 1P's last options in options.json, オート too.</summary>
        [Test]
        public void TheOptionsFileOfTheGamesBeforeIsReadWithoutItsAuto()
        {
            string path = Path.Combine(Application.temporaryCachePath, "editmode-options.json");
            try
            {
                if (File.Exists(path)) File.Delete(path);
                Assert.That(PlayOptions.ReadLegacy(path), Is.Null, "No file, no options.");
                File.WriteAllText(path, "{\"auto\":true,\"speed\":25,\"display\":true,\"inverse\":false,\"random\":2,\"neiro\":-1}");
                var read = PlayOptions.ReadLegacy(path);
                Assert.That((read.speed, read.display, read.inverse, read.random, read.neiro, read.auto),
                    Is.EqualTo((25, true, false, RandomMode.Detarame, -1, false)));
                File.WriteAllText(path, "{\"speed\": 99, \"random\": 7}");
                read = PlayOptions.ReadLegacy(path);
                Assert.That((read.speed, read.random), Is.EqualTo((PlayOptions.MaxSpeed, RandomMode.Off)));
                File.WriteAllText(path, "not json");
                UnityEngine.TestTools.LogAssert.ignoreFailingMessages = true;
                Assert.That(PlayOptions.ReadLegacy(path), Is.Null, "An unreadable file is no options.");
            }
            finally
            {
                UnityEngine.TestTools.LogAssert.ignoreFailingMessages = false;
                if (File.Exists(path)) File.Delete(path);
            }
        }
    }
}
