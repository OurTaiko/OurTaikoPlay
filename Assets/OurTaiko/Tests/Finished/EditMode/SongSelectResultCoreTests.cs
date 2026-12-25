using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace OurTaiko.Tests
{
    public sealed class SongSelectResultCoreTests
    {
        [Test]
        public void SongInfoListsCoursesLevelsAndBranches()
        {
            var pulse = SongInfo.Read(File.ReadAllText("Assets/OurTaiko/Tests/Shared/Songs~/1 TestPulse.tja"));
            Assert.That(pulse.Title, Is.EqualTo("TEST PULSE"));
            Assert.That(pulse.Subtitle, Is.EqualTo("OurTaiko"));
            Assert.That(pulse.DemoStart, Is.EqualTo(12));
            Assert.That(pulse.Courses().Select(c => (c.Difficulty, c.Level)),
                Is.EqualTo(new[] { (Difficulty.Easy, 2), (Difficulty.Normal, 4), (Difficulty.Hard, 6), (Difficulty.Oni, 9), (Difficulty.Ura, 10) }));
            Assert.That(pulse.Course(Difficulty.Ura).Course, Is.EqualTo("Edit"));
            var branch = SongInfo.Read(File.ReadAllText("Assets/OurTaiko/Tests/Shared/Songs~/3 BranchTraining.tja"));
            Assert.That(branch.Course(Difficulty.Oni).IsBranching, Is.True);
            Assert.That(SongInfo.Read("TITLE:x\nCOURSE:3\nLEVEL:7\n#START\n1,\n#END").Course(Difficulty.Oni).Level, Is.EqualTo(7));
        }

        [Test]
        public void DifficultyCursorFollowsTheOriginalSongSelectRules()
        {
            var all = new[] { Difficulty.Easy, Difficulty.Normal, Difficulty.Hard, Difficulty.Oni, Difficulty.Ura };
            Assert.That(new DifficultyCursor(all, false, -1).Selected, Is.EqualTo(Difficulty.Back));
            Assert.That(new DifficultyCursor(all, false, (int)Difficulty.Ura).Selected, Is.EqualTo(Difficulty.Oni));
            Assert.That(new DifficultyCursor(new[] { Difficulty.Hard }, false, 0).Selected, Is.EqualTo(Difficulty.Hard), "Nothing at or below the last course falls back to the first.");
            Assert.That(new DifficultyCursor(new[] { Difficulty.Ura }, false, 3).IsUra, Is.True, "A standalone Edit is always visible.");

            var cursor = new DifficultyCursor(all, false, (int)Difficulty.Easy);
            cursor.Left(); Assert.That(cursor.Selected, Is.EqualTo(Difficulty.Modifier));
            cursor.Left(); Assert.That(cursor.Selected, Is.EqualTo(Difficulty.Back));
            cursor.Left(); Assert.That(cursor.Selected, Is.EqualTo(Difficulty.Back));
            cursor.Right(); cursor.Right(); cursor.Right(); cursor.Right(); cursor.Right();
            Assert.That(cursor.Selected, Is.EqualTo(Difficulty.Oni));
            for (int i = 0; i < 9; i++) Assert.That(cursor.Right(), Is.False);
            Assert.That(cursor.Right(), Is.True, "The tenth press flips Oni to Edit.");
            Assert.That((cursor.Selected, cursor.IsUra), Is.EqualTo((Difficulty.Ura, true)));
            Assert.That(cursor.Visible, Is.EqualTo(new[] { Difficulty.Easy, Difficulty.Normal, Difficulty.Hard, Difficulty.Ura }));

            var hardOnly = new DifficultyCursor(new[] { Difficulty.Easy, Difficulty.Hard }, false, 1);
            Assert.That(hardOnly.Selected, Is.EqualTo(Difficulty.Easy));
            hardOnly.Right(); hardOnly.Right();
            Assert.That(hardOnly.Selected, Is.EqualTo(Difficulty.Hard), "The last course does not wrap.");
        }

        [Test]
        public void ResultCrownGaugeAndMessageFollowTheResultScreen()
        {
            var result = new PlayResult { Good = 10, GaugePoints = 10000, IsClear = true, IsGaugeFull = true };
            Assert.That((result.ResultCrown, result.StoredCrown, result.Message, result.Cells),
                Is.EqualTo((Crown.DonderfulCombo, Crown.DonderfulCombo, ResultMessage.Perfect, 50)));
            result = new PlayResult { Good = 10, Ok = 2, GaugePoints = 4000 };
            Assert.That((result.ResultCrown, result.StoredCrown, result.Message), Is.EqualTo((Crown.None, Crown.FullCombo, ResultMessage.Near)));
            result = new PlayResult { Bad = 1, GaugePoints = 8100, IsClear = true };
            Assert.That((result.ResultCrown, result.GaugeState, result.Message, result.Cells), Is.EqualTo((Crown.Clear, GaugeState.Cleared, ResultMessage.Success, 40)));
            Assert.That(new PlayResult { GaugePoints = 3000 }.Message, Is.EqualTo(ResultMessage.Miss));
        }

        [Test]
        public void ResultSequenceSkipLandsEverythingAtOnce()
        {
            var result = new PlayResult { Good = 9, GaugePoints = 10000, IsClear = true, IsGaugeFull = true, Score = 1000, PreviousBest = 10 };
            var sequence = new ResultSequence(result);
            sequence.Update(ResultSequence.FadeInEndMs - 10);
            Assert.That(sequence.Skip(), Is.False, "The fade-in still blocks input.");
            double now = ResultSequence.FadeInEndMs + ResultSequence.EnableSkipMs + 1;
            sequence.Update(now);
            Assert.That(sequence.Skip(), Is.True);
            var cues = sequence.Update(now + 1).Select(c => c.Cue).ToList();
            Assert.That(sequence.GaugeShown, Is.EqualTo(50));
            Assert.That(cues.Contains(ResultCue.HighScore) && !cues.Contains(ResultCue.RowLanded), Is.True);
            cues.AddRange(sequence.Update(now + 2).Select(c => c.Cue));
            Assert.That(cues.Contains(ResultCue.Crown) && cues.Contains(ResultCue.Message) && cues.Contains(ResultCue.SuccessBackground), Is.True);
            Assert.That(sequence.RainbowStartMs.HasValue && sequence.RevealEndMs > 0, Is.True);
        }

        [Test]
        public void ScoreStoreKeepsBestScoreAndCrownButNotAutoPlay()
        {
            string path = Path.Combine(Application.temporaryCachePath, "editmode-scores.sqlite3");
            if (File.Exists(path)) File.Delete(path);
            try
            {
                var store = new ScoreStore(path);
                var first = new PlayResult { ChartKey = "Song", Difficulty = Difficulty.Hard, Score = 500, Bad = 0, Ok = 3 };
                store.Save(first);
                Assert.That(first.PreviousBest, Is.Zero);
                var second = new PlayResult { ChartKey = "Song", Difficulty = Difficulty.Hard, Score = 400, Bad = 2, IsClear = true };
                store.Save(second);
                Assert.That(second.PreviousBest, Is.EqualTo(500));
                store.Save(new PlayResult { ChartKey = "Song", Difficulty = Difficulty.Hard, Score = 999999, AutoPlay = true });
                var reloaded = new ScoreStore(path).Get("Song", Difficulty.Hard);
                Assert.That((reloaded.score, reloaded.crown), Is.EqualTo((500, Crown.FullCombo)));
                Assert.That(new ScoreStore(path).Get("Song", Difficulty.Oni), Is.Null);
            }
            finally { if (File.Exists(path)) File.Delete(path); }
        }
    }
}
