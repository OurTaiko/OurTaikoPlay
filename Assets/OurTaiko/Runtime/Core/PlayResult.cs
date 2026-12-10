using System;

namespace OurTaiko
{
    /// <summary>Song-select crown kinds (yellow_box crown_*); None is never stored for a failed run.</summary>
    public enum Crown { None, Clear, FullCombo, DonderfulCombo }

    /// <summary>Result-screen gauge states of result_player.lua: failed, cleared (norma reached), full.</summary>
    public enum GaugeState { Failed, Cleared, Full }

    /// <summary>Result screen bubble frames: miss, near, success, perfect.</summary>
    public enum ResultMessage { Miss, Near, Success, Perfect }

    /// <summary>Everything the result scene needs from one finished play (src/libs/global_data.h ResultData).</summary>
    public sealed class PlayResult
    {
        public const int GaugeCells = 50;

        public string ChartKey = "", Title = "", Subtitle = "", Course = "Oni";
        /// <summary>The side played (ChartSide), decided before the play; online scores upload to its block.</summary>
        public string Side = "single";
        public Difficulty Difficulty = Difficulty.Oni;
        public int Level, Score, Good, Ok, Bad, MaxCombo, Rolls, PreviousBest;
        /// <summary>Ad-Libs hit 良 and 可 and mines hit, counted apart from Good/Ok/Bad (PlaySession).</summary>
        public int AdLibGood, AdLibOk, Mines;
        public int KiwamiThreshold = 1000000;
        public ScoreRank Rank => ScoreRankUtil.FromScore(Score, KiwamiThreshold);
        public double GaugePoints;
        public bool IsClear, IsGaugeFull, AutoPlay;
        /// <summary>Played with the player's own judge windows (PlaySession.CustomWindows): never saved or uploaded.</summary>
        public bool CustomJudge;
        /// <summary>Only a manual play at the standard windows is saved, uploaded or celebrated as a high score.</summary>
        public bool IsRecordable => !AutoPlay && !CustomJudge;
        /// <summary>The 演奏オプション the play ran with (the result board's option icons): a copy, never saved.</summary>
        public PlayOptions Options = new PlayOptions();
        public TimingStatistics Timing;
        public TimingCalibration Calibration;

        public GaugeState GaugeState => IsGaugeFull ? GaugeState.Full : IsClear ? GaugeState.Cleared : GaugeState.Failed;

        /// <summary>
        /// Gauge cells lit on the result screen, of GaugeCells. result_player.lua:
        /// floor(gauge_length * 50 / 87), gauge_length = points / max * 87.
        /// </summary>
        public int Cells => Math.Min(GaugeCells, (int)Math.Floor(GaugePoints * GaugeCells / SoulGauge.MaximumPoints + 1e-4));

        /// <summary>
        /// A full combo has no bad and no mine hit (OpenTaiko nMiss == 0 &amp;&amp; nMine == 0); a donderful one no ok either.
        /// Ad-Libs never matter.
        /// </summary>
        bool FullCombo => Bad == 0 && Mines == 0;

        /// <summary>
        /// The crown saved with the score. GameScreen::save_score: DFC with no ok/bad and FC with no bad
        /// are stored even for a failed gauge.
        /// </summary>
        public Crown StoredCrown => FullCombo && Ok == 0 ? Crown.DonderfulCombo : FullCombo ? Crown.FullCombo : IsClear ? Crown.Clear : Crown.None;

        /// <summary>
        /// The crown the result screen shows. ResultPlayer ctor picks the same kind, but the result crown
        /// only appears for a cleared gauge.
        /// </summary>
        public Crown ResultCrown => !IsClear ? Crown.None : FullCombo && Ok == 0 ? Crown.DonderfulCombo : FullCombo ? Crown.FullCombo : Crown.Clear;

        /// <summary>The result screen's bubble. ResultMain.DisplayMessage: chosen from the soul gauge, not the crown.</summary>
        public ResultMessage Message => GaugeState == GaugeState.Full ? ResultMessage.Perfect
            : GaugeState == GaugeState.Cleared ? ResultMessage.Success
            : GaugePoints > SoulGauge.MaximumPoints * 0.3 ? ResultMessage.Near : ResultMessage.Miss;

        public int ScoreDifference => Math.Max(0, Score - PreviousBest);

        /// <summary>
        /// The result of a finished session. Calibration is made only for a manual play whose audio offset
        /// is given.
        /// </summary>
        public static PlayResult From(PlaySession session, string chartKey, bool autoPlay, int? audioOffsetMs = null, PlayOptions options = null)
        {
            var chart = session.Chart;
            var timing = TimingStatistics.From(session);
            return new PlayResult
            {
                ChartKey = chartKey, Title = chart.Title, Subtitle = chart.Subtitle, Course = chart.Course,
                Difficulty = SongInfo.DifficultyOf(chart.Course) ?? Difficulty.Oni, Level = chart.Level,
                Score = session.Score, KiwamiThreshold = session.KiwamiThreshold,
                Good = session.Good, Ok = session.Ok, Bad = session.Bad,
                AdLibGood = session.AdLibGood, AdLibOk = session.AdLibOk, Mines = session.MinesHit,
                MaxCombo = session.MaxCombo, Rolls = session.Rolls, GaugePoints = session.GaugePoints,
                IsClear = session.IsClear, IsGaugeFull = session.IsGaugeFull, AutoPlay = autoPlay,
                CustomJudge = session.CustomJudge, Options = options?.Copy() ?? new PlayOptions(),
                Timing = timing,
                Calibration = !autoPlay && audioOffsetMs.HasValue
                    ? new TimingCalibration(timing, audioOffsetMs.Value, (int)Math.Round(session.JudgeOffset * 1000)) : null,
            };
        }
    }
}
