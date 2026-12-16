using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace OurTaiko.Tests
{
    public sealed class ScoreRankTests
    {
        [Test]
        public void UnknownChartNeverGuessesKiwamiAndLocalCoursesCacheSeparately()
        {
            // Every line is a share of the chart's kiwami line: without it there is no rank at all.
            Assert.That(ScoreRankUtil.FromScore(1000000, null), Is.EqualTo(ScoreRank.None));
            Assert.That(ScoreRankUtil.FromScore(950000, null), Is.EqualTo(ScoreRank.None));
            var song = ScriptableObject.CreateInstance<SongDefinition>();
            var first = new TextAsset("BPM:120\nCOURSE:Easy\n#START\n1111,\n#END\nCOURSE:Oni\n#START\n1110,\n5000,\n0080,\n#END");
            var changed = new TextAsset("BPM:120\nCOURSE:Oni\n#START\n1111,\n#END");
            try
            {
                song.chart = first;
                Assert.That(ScoreRankUtil.FromScore(1000000, song.RankThreshold(Difficulty.Easy)), Is.EqualTo(ScoreRank.Kiwami));
                Assert.That(ScoreRankUtil.FromScore(1000000, song.RankThreshold(Difficulty.Oni)), Is.EqualTo(ScoreRank.PurpleMiyabi));
                Assert.That(song.RankThreshold(Difficulty.Oni), Is.EqualTo(1000020));
                Assert.That(new PlaySession(song.Parse("Oni")).BaseScore, Is.EqualTo(331640));
                Assert.That(song.RankThreshold(Difficulty.Oni), Is.EqualTo(new PlaySession(song.Parse("Oni")).KiwamiThreshold));
                song.chart = changed;
                Assert.That(ScoreRankUtil.FromScore(1000000, song.RankThreshold(Difficulty.Oni)), Is.EqualTo(ScoreRank.Kiwami));
            }
            finally { Object.DestroyImmediate(song); Object.DestroyImmediate(first); Object.DestroyImmediate(changed); }
        }

        [TestCase(499999, 0)] [TestCase(500000, 1)] [TestCase(600000, 2)] [TestCase(700000, 3)]
        [TestCase(800000, 4)] [TestCase(900000, 5)] [TestCase(950000, 6)] [TestCase(1000000, 7)]
        public void ScoreThresholds(int score, int rank) => Assert.That((int)ScoreRankUtil.FromScore(score, 1000000), Is.EqualTo(rank));

        /// <summary>
        /// 50, 60, 70, 80, 90 and 95 % of the line, not rounded: of 1234567, 50 % is 617283.5, so
        /// 617283 is short of it. OurTaikoNet's net.score_rank agrees.
        /// </summary>
        [TestCase(1234567, 617284, 1)] [TestCase(1234567, 617283, 0)] [TestCase(1234567, 1111111, 5)] [TestCase(1234567, 1172839, 6)]
        [TestCase(1234567, 1172838, 5)] [TestCase(1234567, 1234567, 7)]
        public void LinesAreSharesOfTheKiwamiLine(int line, int score, int rank)
            => Assert.That((int)ScoreRankUtil.FromScore(score, line), Is.EqualTo(rank));

        [TestCase("1110,", "", 333340, 1000020)]
        [TestCase("1111,", "", 250000, 1000000)]
        [TestCase("1000,\n5000,\n0080,\n1000,", "", 497450, 1000000)]
        [TestCase("1234,\n5008,\n7008,\n9008,", "BALLOON:20,2", 248830, 1000020)]
        [TestCase("0000,", "", 1000000, 1000000)]
        public void KiwamiUsesUnifiedChartBudget(string body, string metadata, int baseScore, int ceiling)
        {
            var chart = TjaParser.Parse("BPM:120\nCOURSE:Oni\nLEVEL:8\n" + metadata + "\n#START\n" + body + "\n#END");
            var session = new PlaySession(chart);
            Assert.That(session.BaseScore, Is.EqualTo(baseScore));
            Assert.That(session.KiwamiThreshold, Is.EqualTo(ceiling));
            Assert.That((int)ScoreRankUtil.FromScore(ceiling - 1, ceiling), Is.EqualTo(6));
            Assert.That((int)ScoreRankUtil.FromScore(ceiling, ceiling), Is.EqualTo(7));
            Assert.That(PlaySession.PracticeAt(chart, 2, session).KiwamiThreshold, Is.EqualTo(ceiling),
                "Seeking must retain the whole-chart ceiling, not just the remaining notes.");
        }

        [Test]
        public void ResultCarriesTheSameDynamicLineAsPlay()
        {
            var chart = TjaParser.Parse("BPM:120\nCOURSE:Oni\n#START\n1110,\n#END");
            var session = new PlaySession(chart);
            session.Advance(3, true);
            var result = PlayResult.From(session, "dynamic-rank", false);
            Assert.That(result.KiwamiThreshold, Is.EqualTo(1000020));
            Assert.That((int)result.Rank, Is.EqualTo(7));
            result.Score = 1000000;
            Assert.That((int)result.Rank, Is.EqualTo(6), "One million alone does not earn Kiwami on this chart.");
            // The lines are shares of this chart's line, 1000020, not of one million.
            foreach (var pair in new[] { (500010, 1), (600012, 2), (700014, 3), (800016, 4), (900018, 5), (950019, 6) })
            {
                Assert.That((int)ScoreRankUtil.FromScore(pair.Item1, result.KiwamiThreshold), Is.EqualTo(pair.Item2));
                Assert.That((int)ScoreRankUtil.FromScore(pair.Item1 - 1, result.KiwamiThreshold), Is.EqualTo(pair.Item2 - 1));
            }
        }

        [TestCase(false)] [TestCase(true)]
        public void RankPrecedesCrownEvenOnFailedGauge(bool clear)
        {
            var sequence = new ResultSequence(new PlayResult { Score = 950000, IsClear = clear });
            sequence.Update(1300); sequence.Update(2300);
            Assert.That(sequence.CrownAtMs - sequence.RankAtMs, Is.EqualTo(ResultSequence.RankDurationMs).Within(.001));
            var cues = sequence.Update(sequence.RankAtMs.Value).Select(c => c.Cue).ToArray();
            Assert.That(cues, Has.Member(ResultCue.ScoreRank));
            Assert.That(cues, Has.No.Member(ResultCue.Crown));
            Assert.That(sequence.Update(sequence.RankAtMs.Value + 1).Select(c => c.Cue), Has.No.Member(ResultCue.ScoreRank));
            cues = sequence.Update(sequence.CrownAtMs.Value).Select(c => c.Cue).ToArray();
            Assert.That(cues.Contains(ResultCue.Crown), Is.EqualTo(clear));
        }

        [TestCase(false)] [TestCase(true)]
        public void SkipSettlesRankWithoutReplayingItsSound(bool duringRank)
        {
            var sequence = new ResultSequence(new PlayResult { Score = 950000, IsClear = true });
            sequence.Update(1300); sequence.Update(2300);
            if (duringRank) sequence.Update(sequence.RankAtMs.Value + 200);
            Assert.That(sequence.Skip(), Is.True);
            var cues = sequence.Update(sequence.Now + 1).Select(c => c.Cue).ToArray();
            Assert.That(cues, Has.No.Member(ResultCue.ScoreRank));
            Assert.That(sequence.RankAtMs, Is.LessThanOrEqualTo(sequence.Now));
            Assert.That(sequence.RevealEndMs, Is.GreaterThan(0));
        }

        /// <summary>
        /// The ray burst behind the plate (shape 36) is pale yellow on a bright board: drawn additively it
        /// washes out to white, so it blends normally, as in YataiDONNijiiro since its "remove additive
        /// blending". Only the plate's own white flash stays additive.
        /// </summary>
        [TestCase("rank_result", 76)] [TestCase("rank_result_kiwami", 86)]
        public void ResultRaysBlendNormallyAndOnlyThePlateFlashIsAdditive(string timeline, int plate)
        {
            var text = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/OurTaiko/Animations/" + timeline + ".txt").text;
            var rows = ScoreRankAnimation.Frames.Parse(text).FramesByIndex.SelectMany(frame => frame).ToArray();
            Assert.That(rows.Count(row => (int)row[0] == 36), Is.GreaterThan(0));
            Assert.That(rows.Where(row => (int)row[0] == 36).All(row => row.Length == 7), Is.True);
            Assert.That(rows.Where(row => row.Length > 7 && row[7] == 8).Select(row => (int)row[0]).Distinct(), Is.EquivalentTo(new[] { plate }));
        }
    }
}
