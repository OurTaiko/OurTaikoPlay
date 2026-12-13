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
        public void AMenuThatDoesNotOfferAutoGreysItsRowAndLeavesTheOptionAlone()
        {
            var options = new PlayOptions { auto = true };
            var menu = new OptionMenu(options, 1, autoOffered: false);
            Assert.That(menu.Current, Is.EqualTo(OptionRow.Auto));
            Assert.That(menu.IsGreyed(OptionRow.Auto), Is.True);
            Assert.That(menu.IsChanged(OptionRow.Auto), Is.False, "Shown as off");
            Assert.That(menu.Right(), Is.False);
            Assert.That(options.auto, Is.True, "The player's own setting is kept for other modes");
            Assert.That(new OptionMenu(options, 1).IsGreyed(OptionRow.Auto), Is.False);
        }

        [Test]
        public void SpeedStepsMatchModifierCpp()
        {
            Assert.That(PlayOptions.StepSpeed(10, +1), Is.EqualTo(11));
            Assert.That(PlayOptions.StepSpeed(19, +1), Is.EqualTo(20));
            Assert.That(PlayOptions.StepSpeed(20, +1), Is.EqualTo(30));
            Assert.That(PlayOptions.StepSpeed(30, +1), Is.EqualTo(40));
            Assert.That(PlayOptions.StepSpeed(40, +1), Is.EqualTo(1), "Wraps to 0.1.");
            Assert.That(PlayOptions.StepSpeed(1, -1), Is.EqualTo(40));
            Assert.That(PlayOptions.StepSpeed(40, -1), Is.EqualTo(30));
            Assert.That(PlayOptions.StepSpeed(30, -1), Is.EqualTo(20));
            Assert.That(PlayOptions.StepSpeed(20, -1), Is.EqualTo(19));
            Assert.That(PlayOptions.SpeedBadge(10), Is.EqualTo(-1));
            Assert.That(PlayOptions.SpeedBadge(5), Is.EqualTo(-1));
            Assert.That(PlayOptions.SpeedBadgeValues[PlayOptions.SpeedBadge(11)], Is.EqualTo(11));
            Assert.That(PlayOptions.SpeedBadgeValues[PlayOptions.SpeedBadge(30)], Is.EqualTo(30));
            Assert.That(PlayOptions.SpeedBadgeValues[PlayOptions.SpeedBadge(40)], Is.EqualTo(40));
        }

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
        [TestCase(RandomMode.Detarame, ChartModifiers.DetarameChance)]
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
        public void BadgesFollowTheCabinetOrder()
        {
            Assert.That(new PlayOptions().Badges(), Is.Empty);
            Assert.That(new PlayOptions { auto = true, speed = 5, neiro = PlayOptions.Mute }.Badges(), Is.Empty,
                "Auto, x1.0 and below, and the hit sound have no badge.");
            Assert.That(new PlayOptions { random = RandomMode.Detarame, inverse = true, display = true, speed = 11 }.Badges(),
                Is.EqualTo(new[] { OptionBadge.Speed, OptionBadge.Doron, OptionBadge.Abekobe, OptionBadge.Detarame }));
            Assert.That(new PlayOptions { random = RandomMode.Kimagure }.Badges(), Is.EqualTo(new[] { OptionBadge.Kimagure }));
        }

        [Test]
        public void AResultKeepsACopyOfItsPlaysOptions()
        {
            var options = new PlayOptions { speed = 20, inverse = true };
            var result = PlayResult.From(new PlaySession(Parse("1,")), "test", false, options: options);
            options.speed = 30; options.inverse = false;
            Assert.That((result.Options.speed, result.Options.inverse), Is.EqualTo((20, true)), "Later changes leave the result be.");
            Assert.That(PlayResult.From(new PlaySession(Parse("1,")), "test", false).Options.Badges(), Is.Empty);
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

        [Test]
        public void NormalizedPutsOutOfRangeValuesRight()
        {
            var options = new PlayOptions { speed = 99, random = (RandomMode)7, neiro = -5, display = true }.Normalized();
            Assert.That((options.speed, options.random, options.neiro, options.display), Is.EqualTo((PlayOptions.MaxSpeed, RandomMode.Off, 0, true)));
            Assert.That(new PlayOptions { speed = 0 }.Normalized().speed, Is.EqualTo(PlayOptions.MinSpeed));
            Assert.That(new PlayOptions { neiro = PlayOptions.Mute }.Normalized().neiro, Is.EqualTo(PlayOptions.Mute));
            Assert.That(new PlayOptions { speed = 20, auto = true }.SameDefaults(new PlayOptions { speed = 20 }), Is.True, "オート is no part of a default.");
            Assert.That(new PlayOptions { speed = 20 }.SameDefaults(new PlayOptions { speed = 21 }), Is.False);
        }

        [Test]
        public void EachSeatHasItsOwnOptionsForTheSongAtHand()
        {
            var first = PlayOptions.Shared; var second = PlayOptions.Second;
            try
            {
                PlayOptions.Shared = new PlayOptions { speed = 20 };
                PlayOptions.Second = null;
                Assert.That((PlayOptions.ForSeat(0).speed, PlayOptions.ForSeat(1).speed), Is.EqualTo((20, PlayOptions.DefaultSpeed)));
                Assert.That(PlayOptions.Second, Is.Not.Null.And.Not.SameAs(PlayOptions.Shared));
            }
            finally { PlayOptions.Shared = first; PlayOptions.Second = second; }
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
