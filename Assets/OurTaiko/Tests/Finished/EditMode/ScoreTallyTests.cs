using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace OurTaiko.Tests
{
    /// <summary>Song select's score table: what it counts (ScoreTally, FolderScoreTally) and the setting that picks the courses.</summary>
    public sealed class ScoreTallyTests
    {
        readonly List<Object> made = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (var item in made) Object.DestroyImmediate(item);
            made.Clear();
        }

        SongDefinition Song(string name)
        {
            var song = ScriptableObject.CreateInstance<SongDefinition>();
            song.name = name;
            made.Add(song);
            return song;
        }

        [Test]
        public void AChartCountsOnceUnderItsRankAndOnceUnderItsCrown()
        {
            var tally = new ScoreTally();
            tally.Add(ScoreRank.Kiwami, Crown.DonderfulCombo);
            tally.Add(ScoreRank.GoldMiyabi, Crown.FullCombo);
            tally.Add(ScoreRank.GoldMiyabi, Crown.Clear);
            tally.Add(ScoreRank.None, Crown.Clear);
            tally.Add(ScoreRank.WhiteSui, Crown.None);

            Assert.That(tally[ScoreRank.Kiwami], Is.EqualTo(1));
            Assert.That(tally[ScoreRank.GoldMiyabi], Is.EqualTo(2));
            Assert.That(tally[ScoreRank.WhiteSui], Is.EqualTo(1));
            Assert.That(tally[ScoreRank.PinkMiyabi], Is.Zero);
            Assert.That(tally[ScoreRank.None], Is.Zero, "A best without a rank is not a rank to count.");
            Assert.That(tally[Crown.Clear], Is.EqualTo(2), "A full combo is counted as a full combo, not as a clear too.");
            Assert.That(tally[Crown.FullCombo], Is.EqualTo(1));
            Assert.That(tally[Crown.DonderfulCombo], Is.EqualTo(1));
            Assert.That(tally[Crown.None], Is.Zero);
            // The table's ten numbers: Kiwami, three Miyabi, three Sui, three crowns.
            Assert.That(Enumerable.Range(0, ScoreTableView.Numbers).Select(i => ScoreTableView.Count(tally, i)),
                Is.EqualTo(new[] { 1, 2, 0, 0, 1, 0, 0, 2, 1, 1 }));
            // The level board's three rows are the crowns, out of every chart counted.
            tally.Add();
            Assert.That(tally[Crown.None], Is.Zero);
            Assert.That(tally.Total, Is.EqualTo(6), "A chart never played is one of the charts.");
            Assert.That(Enumerable.Range(0, ScoreTableView.LevelRows).Select(row => ScoreTableView.LevelCount(tally, row)), Is.EqualTo(new[] { 2, 1, 1 }));
        }

        /// <summary>
        /// Asked for a level, a folder's count takes every chart of that level on the chosen
        /// courses, played or not: the crowns' counts and how many charts there are.
        /// </summary>
        [Test]
        public void ALevelCountsEveryChartOfItPlayedOrNot()
        {
            SongDefinition a = Song("a"), b = Song("b"), c = Song("c"), d = Song("d");
            var written = new Dictionary<SongDefinition, (Difficulty, int)[]>
            {
                // Ura is written for each side: still one chart.
                [a] = new[] { (Difficulty.Oni, 9), (Difficulty.Ura, 10), (Difficulty.Ura, 10), (Difficulty.Hard, 9) },
                [b] = new[] { (Difficulty.Oni, 9), (Difficulty.Easy, 3) },
                [c] = new[] { (Difficulty.Oni, 8), (Difficulty.Ura, 9) },
                [d] = new[] { (Difficulty.Oni, 9) },
            };
            var bests = new Dictionary<(SongDefinition, Difficulty), (ScoreRank, Crown)>
            {
                [(a, Difficulty.Oni)] = (ScoreRank.Kiwami, Crown.DonderfulCombo),
                [(a, Difficulty.Ura)] = (ScoreRank.None, Crown.Clear),
                [(a, Difficulty.Hard)] = (ScoreRank.GoldMiyabi, Crown.FullCombo),
                [(b, Difficulty.Oni)] = (ScoreRank.SilverSui, Crown.Clear),
                [(c, Difficulty.Oni)] = (ScoreRank.SilverSui, Crown.Clear),
                [(c, Difficulty.Ura)] = (ScoreRank.None, Crown.None),
            };
            bool Best(SongDefinition song, Difficulty difficulty, out ScoreRank rank, out Crown crown)
            {
                bool has = bests.TryGetValue((song, difficulty), out var best);
                (rank, crown) = best;
                return has;
            }
            var folder = new SongFolder { Songs = new[] { a, b }, Folders = new[] { new SongFolder { Songs = new[] { b, c, d } } } };
            FolderScoreTally Count(ScoreTallyCourses courses, int level)
            {
                var count = new FolderScoreTally(folder, courses, Best, level, song => written[song]);
                Assert.That(count.Level, Is.EqualTo(level));
                while (!count.Step(0)) { }
                return count;
            }

            // Level 9 on Oni and Ura: a's, b's and d's Oni and c's Ura. c's was played without a
            // crown and d's never; a's Hard is not one of the courses.
            var nine = Count(ScoreTallyCourses.OniAndUra, 9).Tally;
            Assert.That(nine.Total, Is.EqualTo(4));
            Assert.That(nine[Crown.Clear], Is.EqualTo(1));
            Assert.That(nine[Crown.FullCombo], Is.Zero);
            Assert.That(nine[Crown.DonderfulCombo], Is.EqualTo(1));
            Assert.That(nine[ScoreRank.Kiwami], Is.EqualTo(1));

            var ten = Count(ScoreTallyCourses.OniAndUra, 10).Tally;
            Assert.That(ten.Total, Is.EqualTo(1));
            Assert.That(ten[Crown.Clear], Is.EqualTo(1));

            var hard = Count(ScoreTallyCourses.Hard, 9).Tally;
            Assert.That(hard.Total, Is.EqualTo(1));
            Assert.That(hard[Crown.FullCombo], Is.EqualTo(1));

            Assert.That(Count(ScoreTallyCourses.Oni, 3).Tally.Total, Is.Zero, "No Oni chart is a 3.");

            // The courses a search's difficulty stands for: that difficulty alone.
            foreach (var difficulty in new[] { Difficulty.Easy, Difficulty.Normal, Difficulty.Hard, Difficulty.Oni, Difficulty.Ura })
                Assert.That(ScoreTally.Difficulties(ScoreTally.CoursesOf(difficulty)), Is.EqualTo(new[] { difficulty }));
        }

        [Test]
        public void EachChoiceCountsItsCoursesAndTheDefaultIsOniWithUra()
        {
            Assert.That(ScoreTally.Difficulties(ScoreTallyCourses.OniAndUra), Is.EqualTo(new[] { Difficulty.Oni, Difficulty.Ura }));
            Assert.That(ScoreTally.Difficulties(ScoreTallyCourses.Easy), Is.EqualTo(new[] { Difficulty.Easy }));
            Assert.That(ScoreTally.Difficulties(ScoreTallyCourses.Normal), Is.EqualTo(new[] { Difficulty.Normal }));
            Assert.That(ScoreTally.Difficulties(ScoreTallyCourses.Hard), Is.EqualTo(new[] { Difficulty.Hard }));
            Assert.That(ScoreTally.Difficulties(ScoreTallyCourses.Oni), Is.EqualTo(new[] { Difficulty.Oni }));
            Assert.That(ScoreTally.Difficulties(ScoreTallyCourses.Ura), Is.EqualTo(new[] { Difficulty.Ura }));
            Assert.That(ScoreTally.Difficulties((ScoreTallyCourses)99), Is.EqualTo(new[] { Difficulty.Oni, Difficulty.Ura }));

            Assert.That(new GameSettings().statistics.ScoreTableCourses, Is.EqualTo(ScoreTallyCourses.OniAndUra));
            Assert.That(GameSettings.FromJson("{}").statistics.ScoreTableCourses, Is.EqualTo(ScoreTallyCourses.OniAndUra));
            Assert.That(GameSettings.FromJson("{\"statistics\":{\"scoreTableCourses\":99}}").statistics.scoreTableCourses, Is.EqualTo(ScoreTallyCourses.OniAndUra));
            Assert.That(GameSettings.FromJson("{\"statistics\":{\"scoreTableCourses\":3}}").statistics.ScoreTableCourses, Is.EqualTo(ScoreTallyCourses.Hard));

            Assert.That(new GameSettings().statistics.ScoreTableScope, Is.EqualTo(ScoreTallyScope.Folder));
            Assert.That(GameSettings.FromJson("{}").statistics.ScoreTableScope, Is.EqualTo(ScoreTallyScope.Folder));
            Assert.That(GameSettings.FromJson("{\"statistics\":{\"scoreTableScope\":99}}").statistics.scoreTableScope, Is.EqualTo(ScoreTallyScope.Folder));
            Assert.That(GameSettings.FromJson("{\"statistics\":{\"scoreTableScope\":1}}").statistics.ScoreTableScope, Is.EqualTo(ScoreTallyScope.All));
        }

        [Test]
        public void AFolderCountsItsSongsAndThoseOfTheFoldersInsideOnTheChosenCourses()
        {
            SongDefinition a = Song("a"), b = Song("b"), c = Song("c"), unplayed = Song("unplayed");
            var bests = new Dictionary<(SongDefinition, Difficulty), (ScoreRank, Crown)>
            {
                [(a, Difficulty.Oni)] = (ScoreRank.Kiwami, Crown.DonderfulCombo),
                [(a, Difficulty.Ura)] = (ScoreRank.PurpleMiyabi, Crown.FullCombo),
                [(a, Difficulty.Hard)] = (ScoreRank.GoldMiyabi, Crown.FullCombo),
                [(b, Difficulty.Oni)] = (ScoreRank.SilverSui, Crown.Clear),
                [(c, Difficulty.Oni)] = (ScoreRank.None, Crown.None),
            };
            var asked = new List<SongDefinition>();
            bool Best(SongDefinition song, Difficulty difficulty, out ScoreRank rank, out Crown crown)
            {
                if (difficulty == Difficulty.Oni) asked.Add(song);
                bool has = bests.TryGetValue((song, difficulty), out var best);
                (rank, crown) = best;
                return has;
            }
            // b is filed under both folders inside: it counts once.
            var inner = new SongFolder { Songs = new[] { b, c } };
            var other = new SongFolder { Songs = new[] { b } };
            var folder = new SongFolder { Songs = new[] { a, unplayed }, Folders = new[] { inner, other } };

            var count = new FolderScoreTally(folder, ScoreTallyCourses.OniAndUra, Best);
            Assert.That(count.Done, Is.False);
            // No time to spend still counts one song a step, so a folder is always finished.
            int steps = 1;
            while (!count.Step(0)) steps++;
            Assert.That(steps, Is.EqualTo(5), "Four songs, then the step that finds no more.");
            Assert.That(asked, Is.EqualTo(new[] { a, unplayed, b, c }));
            Assert.That(count.Step(0), Is.True);
            var tally = count.Tally;
            Assert.That(tally[ScoreRank.Kiwami], Is.EqualTo(1));
            Assert.That(tally[ScoreRank.PurpleMiyabi], Is.EqualTo(1), "Ura counts beside Oni.");
            Assert.That(tally[ScoreRank.GoldMiyabi], Is.Zero, "Hard is not counted.");
            Assert.That(tally[ScoreRank.SilverSui], Is.EqualTo(1));
            Assert.That(tally[Crown.DonderfulCombo], Is.EqualTo(1));
            Assert.That(tally[Crown.FullCombo], Is.EqualTo(1));
            Assert.That(tally[Crown.Clear], Is.EqualTo(1));

            var hard = new FolderScoreTally(folder, ScoreTallyCourses.Hard, Best);
            Assert.That(hard.Step(double.PositiveInfinity), Is.True, "With time to spare the folder is counted in one step.");
            Assert.That(hard.Tally[ScoreRank.GoldMiyabi], Is.EqualTo(1));
            Assert.That(hard.Tally[Crown.FullCombo], Is.EqualTo(1));
            Assert.That(hard.Tally[ScoreRank.Kiwami], Is.Zero);
        }

        [Test]
        public void ThePersonalPageChoosesTheCountedCourses()
        {
            var pages = SettingsCatalog.Pages(SoundPlatform.Desktop);
            var nav = new SettingsNavigator(pages, new GameSettings());
            nav.Move(nav.Pages.ToList().FindIndex(p => p.Id == SettingsCatalog.Personal));
            nav.Confirm();
            Assert.That(nav.Page.Title, Is.EqualTo(L10n.Get("Settings", "personal.title")));
            int courses = nav.Page.Rows.ToList().FindIndex(r => r.Id == "score-table-courses");
            Assert.That(nav.Page.Groups[nav.Page.GroupOf(courses)].Title, Is.EqualTo(L10n.Get("Settings", "personal.group.scoreTable")));
            nav.Move(courses);
            Assert.That(nav.Row.Id, Is.EqualTo("score-table-courses"));
            Assert.That(nav.Row.Options, Is.EqualTo(SettingsCatalog.ScoreTableCourseNames()));
            Assert.That(nav.Row.Options.Count, Is.EqualTo(System.Enum.GetValues(typeof(ScoreTallyCourses)).Length));
            Assert.That(nav.Row.Options[0], Is.EqualTo(L10n.Get("Settings", "personal.scoreTableCourses.oniAndUra")));
            Assert.That(nav.Row.Options[(int)ScoreTallyCourses.Ura], Is.EqualTo(L10n.Get("Common", "difficulty.ura")));

            Assert.That(nav.SetRow(courses, (int)ScoreTallyCourses.Hard), Is.EqualTo(SettingsNavigator.Result.Changed));
            Assert.That(nav.Settings.statistics.ScoreTableCourses, Is.EqualTo(ScoreTallyCourses.Hard));
            Assert.That(GameSettings.FromJson(nav.Settings.ToJson()).statistics.ScoreTableCourses, Is.EqualTo(ScoreTallyCourses.Hard));
        }

        [Test]
        public void ThePersonalPageChoosesWhetherTheFolderOrEverySongIsCounted()
        {
            var nav = new SettingsNavigator(SettingsCatalog.Pages(SoundPlatform.Desktop), new GameSettings());
            nav.Move(nav.Pages.ToList().FindIndex(p => p.Id == SettingsCatalog.Personal));
            nav.Confirm();
            int scope = nav.Page.Rows.ToList().FindIndex(r => r.Id == "score-table-scope");
            Assert.That(scope, Is.EqualTo(nav.Page.Rows.ToList().FindIndex(r => r.Id == "score-table-courses") + 1), "Right under the counted difficulty.");
            Assert.That(nav.Page.Groups[nav.Page.GroupOf(scope)].Title, Is.EqualTo(L10n.Get("Settings", "personal.group.scoreTable")));
            nav.Move(scope);
            Assert.That(nav.Row.Label, Is.EqualTo(L10n.Get("Settings", "personal.scoreTableScope")));
            Assert.That(nav.Row.Options, Is.EqualTo(SettingsCatalog.ScoreTableScopeNames()));
            Assert.That(nav.Row.Options.Count, Is.EqualTo(System.Enum.GetValues(typeof(ScoreTallyScope)).Length));
            Assert.That(nav.Row.Options[(int)ScoreTallyScope.Folder], Is.EqualTo(L10n.Get("Settings", "personal.scoreTableScope.folder")));
            Assert.That(nav.Row.Options[(int)ScoreTallyScope.All], Is.EqualTo(L10n.Get("Settings", "personal.scoreTableScope.all")));
            Assert.That(nav.Row.Options, Is.Unique);

            Assert.That(nav.SetRow(scope, (int)ScoreTallyScope.All), Is.EqualTo(SettingsNavigator.Result.Changed));
            Assert.That(nav.Settings.statistics.ScoreTableScope, Is.EqualTo(ScoreTallyScope.All));
            Assert.That(GameSettings.FromJson(nav.Settings.ToJson()).statistics.ScoreTableScope, Is.EqualTo(ScoreTallyScope.All));
            Assert.That(nav.Settings.statistics.ScoreTableCourses, Is.EqualTo(ScoreTallyCourses.OniAndUra), "The counted difficulty is its own setting.");
        }
    }
}
