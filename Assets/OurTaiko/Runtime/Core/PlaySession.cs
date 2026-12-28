using System;
using System.Collections.Generic;
using System.Linq;

namespace OurTaiko
{
    /// <summary>The half widths of the 良, 可 and 不可 windows in real seconds, Good &lt;= Ok &lt;= Bad.</summary>
    public readonly struct JudgeWindows
    {
        public readonly double Good, Ok, Bad;
        public JudgeWindows(double good, double ok, double bad) { Good = good; Ok = ok; Bad = bad; }

        /// <summary>The course's own windows: かんたん and ふつう are wider.</summary>
        public static JudgeWindows Standard(string course) => course == "Easy" || course == "Normal"
            ? new JudgeWindows(0.0417083358764648, 0.108441665649414, 0.125125)
            : new JudgeWindows(PlaySession.GoodWindow, PlaySession.OkWindow, PlaySession.BadWindow);

        /// <summary>Windows from whole milliseconds as the settings keep them, kept in range and in order.</summary>
        public static JudgeWindows FromMs(int good, int ok, int bad)
        {
            bad = Math.Max(PlaySettings.JudgeWindowMinMs, Math.Min(PlaySettings.JudgeWindowMaxMs, bad));
            ok = Math.Max(PlaySettings.JudgeWindowMinMs, Math.Min(bad, ok));
            good = Math.Max(PlaySettings.JudgeWindowMinMs, Math.Min(ok, good));
            return new JudgeWindows(good / 1000.0, ok / 1000.0, bad / 1000.0);
        }
    }

    /// <summary>
    /// One play of a chart: judges the presses and keeps the score, combo, gauge and branch route.
    /// Pure C#: independent of frame rate, rendering and audio, and testable without a scene.
    /// </summary>
    public sealed class PlaySession
    {
        /// <summary>The standard 良, 可 and 不可 half widths in real seconds (JudgeWindows.Standard).</summary>
        public const double GoodWindow = 0.0250250015258789, OkWindow = 0.0750750045776367, BadWindow = 0.108441665649414;
        /// <summary>OpenTaiko's BigNotesWaitTime (default 50 ms): a Kadon's second colour must follow the first within it.</summary>
        public const double KadonWait = 0.05;
        public readonly TaikoChart Chart;
        public int KiwamiThreshold => scoring.CeilingScore;
        /// <summary>
        /// Playback rate (practice speed). Chart time runs this much faster than real time, so every
        /// window and the judge offset are scaled by it to stay the same number of real milliseconds.
        /// </summary>
        public double Rate { get; }
        /// <summary>The judge offset in chart seconds; the configured offset is real seconds.</summary>
        public double JudgeOffset => realJudgeOffset * Rate;
        readonly double realJudgeOffset;
        /// <summary>
        /// The player's own windows for every course (PlaySettings.customJudgeWindow), or null for the
        /// course's standard ones. A play with them is not a real result: it is never saved or uploaded.
        /// </summary>
        public JudgeWindows? CustomWindows { get; }
        public bool CustomJudge => CustomWindows.HasValue;
        public BranchRoute? ForcedBranch { get; }
        /// <summary>Whether each note has its result. Results are written only here, so every change also moves Version.</summary>
        public IReadOnlyList<bool> Resolved => resolved;
        /// <summary>Normal notes judged 不可 because the window passed without a hit.</summary>
        public IReadOnlyList<bool> Missed => missed;
        /// <summary>Notes that ended before the practice cursor, or that come at a practice range's end or later: never judged, and hidden once the attempt starts.</summary>
        public IReadOnlyList<bool> Skipped => skipped;
        /// <summary>Mines that were hit. A mine left alone is resolved once its window passes and scrolls on.</summary>
        public IReadOnlyList<bool> Exploded => exploded;
        /// <summary>The hits made on each long note.</summary>
        public IReadOnlyList<int> LongHits => longHits;
        readonly bool[] resolved, missed, skipped, exploded;
        readonly int[] longHits;
        /// <summary>
        /// Each kusudama note's ball: its own, or shared with the other seat (Kusudama.Share); none where the
        /// seats share nothing (Kusudama.Separate).
        /// </summary>
        readonly Kusudama[] kusudamas;
        public Kusudama KusudamaOf(int index) => kusudamas[index];
        /// <summary>What a note is to the eye and the ear: its Kind, but a balloon for a kusudama without a ball.</summary>
        public NoteKind KindOf(int index)
        {
            var kind = Chart.Notes[index].Kind;
            return kind == NoteKind.Kusudama && kusudamas[index] == null ? NoteKind.Balloon : kind;
        }
        /// <summary>Each partner note's partners on the other seat (PartnerNotes.Link); null where it has none.</summary>
        readonly int[][] handPartners;
        PlaySession handSeat;
        /// <summary>Whether partner note `index` holds hands: the other seat shows a partner note at its time.</summary>
        public bool HoldsHands(int index)
        {
            var partners = handPartners[index];
            if (partners == null) return false;
            foreach (int j in partners)
                if (handSeat.IsShown(handSeat.Chart.Notes[j])) return true;
            return false;
        }
        readonly double?[] timingOffsets;
        readonly List<HitTiming> hitTimings = new List<HitTiming>();
        public IReadOnlyList<HitTiming> HitTimings => hitTimings;
        /// <summary>
        /// How late (positive) or early a note was hit, in chart milliseconds; null for one not hit. An
        /// autoplay strike is on its note: 0. HitTimings, the result's statistics, has the player's hits only.
        /// </summary>
        public double? TimingOffsetMs(int index) => timingOffsets[index];
        /// <summary>
        /// The windows in chart milliseconds, like TimingOffsetMs, so the histogram bands match the offsets
        /// at any rate.
        /// </summary>
        public double GoodWindowMs => goodWindow * 1000;
        public double OkWindowMs => okWindow * 1000;
        public double BadWindowMs => badWindow * 1000;
        public int Score => scoring.Total;
        public int BaseScore => scoring.BaseScore;
        public int Combo { get; private set; }
        public int MaxCombo { get; private set; }
        double expressionOpenStart = double.PositiveInfinity, expressionFastStart = double.PositiveInfinity, expressionAngryStart = double.PositiveInfinity;
        public int Good { get; private set; }
        public int Ok { get; private set; }
        public int Bad { get; private set; }
        public int Rolls { get; private set; }
        /// <summary>
        /// Ad-Libs hit 良 and 可: they score, combo and fill the gauge as small notes but are counted
        /// apart from Good and Ok (OpenTaiko nADLIB), so the judge counts are the chart's notes only.
        /// </summary>
        public int AdLibGood { get; private set; }
        public int AdLibOk { get; private set; }
        /// <summary>
        /// Mines hit (OpenTaiko nMine): each breaks the combo, costs gauge and loses a full combo,
        /// but is not a 不可.
        /// </summary>
        public int MinesHit { get; private set; }
        public double Gauge => gauge.Value;
        public double GaugePoints => gauge.Points;
        public int GaugePercent => gauge.Percent;
        public double ClearThreshold => gauge.ClearThreshold;
        public bool IsClear => gauge.IsClear;
        public bool IsGaugeFull => gauge.IsFull;
        public BranchRoute CurrentBranch { get; private set; } = BranchRoute.Normal;
        public IReadOnlyList<BranchRoute> BranchHistory => branchHistory;
        /// <summary>What the last branch judgement measured against its thresholds (0 on a fixed route).</summary>
        public double LastBranchValue { get; private set; }
        /// <summary>A #LEVELHOLD took effect: every later branch keeps the current route.</summary>
        public bool IsLevelHeld { get; private set; }
        /// <summary>Changes whenever a note's result or a branch choice changes, so a frame can skip an unchanged redraw.</summary>
        public int Version { get; private set; }
        public event Action<int, Judgment> Judged;
        public event Action<ChartBranch, BranchRoute> BranchSelected;
        readonly ShinuchiScore scoring;
        readonly SoulGauge gauge;
        readonly double goodWindow, okWindow, badWindow, kadonWait;
        readonly int[] selectedRoutes;
        readonly List<BranchRoute> branchHistory = new List<BranchRoute>();
        readonly List<TimelineEvent> timeline = new List<TimelineEvent>();
        int nextEvent;
        /// <summary>
        /// Whether the notes are in time order, as TjaParser's are. Then only two groups can still owe a
        /// result: the unresolved notes already reached (pending, ascending index) and the notes from head on.
        /// Every note before head and not pending is resolved or on a decided unselected route.
        /// </summary>
        readonly bool timeSorted;
        int head;
        List<int> pending = new List<int>(), revisit = new List<int>();
        readonly BranchFeed branchFeed = new BranchFeed();
        readonly BranchCounter branchCounter;
        double practiceStart = double.NegativeInfinity, practiceEnd = double.PositiveInfinity;
        /// <summary>The Kadon waiting for its second colour (-1 for none), and its first hit.</summary>
        int kadonWaiting = -1;
        double kadonFirstHit;
        bool kadonFirstKa;

        /// <summary>A branch judgement, a #SECTION or a #LEVELHOLD, at its time.</summary>
        sealed class TimelineEvent
        {
            public double Time;
            public ChartBranch Branch;
            public ChartSection Section;
            public bool LevelHold;
            /// <summary>OpenTaiko's chip order at one time: notes, #LEVELHOLD, the branch judgement, #SECTION.</summary>
            public int Priority => LevelHold ? 0 : Branch != null ? 1 : 2;
        }

        /// <summary>
        /// A play of a chart from its start; `judgeOffset` is in real seconds.
        /// A fixed route (practice) plays every branch on ResolveRoute(route) and evaluates no
        /// condition. Without one, branches are judged by their #BRANCHSTART condition; the reference
        /// player does not define omitted routes, so such charts are refused, not guessed.
        /// </summary>
        public PlaySession(TaikoChart chart, double judgeOffset = 0, BranchRoute? forcedBranch = null, double rate = 1,
            JudgeWindows? judgeWindows = null)
        {
            if (double.IsNaN(rate) || double.IsInfinity(rate) || rate <= 0) throw new ArgumentOutOfRangeException(nameof(rate));
            if (!forcedBranch.HasValue)
                foreach (var branch in chart.Branches)
                    if (!branch.HasAllRoutes)
                        throw new NotSupportedException("A branch without #E or #M can only be played on a fixed route, as in practice.");
            ForcedBranch = forcedBranch;
            realJudgeOffset = judgeOffset;
            Rate = rate;
            CustomWindows = judgeWindows;
            Chart = chart; resolved = new bool[chart.Notes.Count]; missed = new bool[chart.Notes.Count]; skipped = new bool[chart.Notes.Count]; exploded = new bool[chart.Notes.Count]; longHits = new int[chart.Notes.Count];
            timingOffsets = new double?[chart.Notes.Count];
            kusudamas = new Kusudama[chart.Notes.Count];
            handPartners = new int[chart.Notes.Count][];
            for (int i = 0; i < chart.Notes.Count; i++)
                if (chart.Notes[i].Kind == NoteKind.Kusudama) kusudamas[i] = new Kusudama(this, i);
            var statistics = ShinuchiScoring.Of(chart);
            scoring = new ShinuchiScore(statistics);
            gauge = new SoulGauge(statistics.RouteNotes, chart.Course, chart.Level);
            branchCounter = new BranchCounter(branchFeed);
            var windows = judgeWindows ?? JudgeWindows.Standard(chart.Course);
            goodWindow = windows.Good * rate;
            okWindow = windows.Ok * rate;
            badWindow = windows.Bad * rate;
            kadonWait = KadonWait * rate;
            selectedRoutes = Enumerable.Repeat(-1, chart.Branches.Count).ToArray();
            timeSorted = true;
            for (int i = 0; i < chart.Notes.Count; i++)
                if (double.IsNaN(chart.Notes[i].Time) || i > 0 && chart.Notes[i].Time < chart.Notes[i - 1].Time) timeSorted = false;
            foreach (var branch in chart.Branches) timeline.Add(new TimelineEvent { Time = branch.DecisionTime, Branch = branch });
            foreach (var section in chart.Sections) timeline.Add(new TimelineEvent { Time = section.Time, Section = section });
            foreach (double hold in chart.LevelHolds) timeline.Add(new TimelineEvent { Time = hold, LevelHold = true });
            // Stable order preserves authored checkpoint order when several become ready together.
            timeline = timeline.OrderBy(e => e.Time).ThenBy(e => e.Priority).ToList();
        }

        /// <summary>Whether a note is played: outside any branch, or on the route its branch was decided for.</summary>
        public bool IsActive(ChartNote note) => IsActive(note.BranchId, note.Route);

        /// <summary>
        /// Drawn in normal play: the active route, and before a branch is judged the route played
        /// so far (Normal at first), which OpenTaiko shows until the judgement swaps it.
        /// </summary>
        public bool IsShown(ChartNote note) => note.BranchId < 0 || note.Route == (SelectedRoute(note.BranchId)
            ?? Chart.Branches[note.BranchId].ResolveRoute(ForcedBranch ?? CurrentBranch));

        /// <summary>
        /// The route the lane label shows at a time.
        /// Decisions can happen before the authored branch starts so its notes can load.
        /// The lane label follows the actual section: common measures always show Normal.
        /// </summary>
        public BranchRoute DisplayBranchAt(double time)
        {
            for (int i = Chart.Branches.Count - 1; i >= 0; i--)
            {
                var branch = Chart.Branches[i];
                if (time < branch.Time || time >= branch.EndTime) continue;
                return SelectedRoute(branch.Id) ?? branch.ResolveRoute(ForcedBranch ?? BranchRoute.Normal);
            }
            return BranchRoute.Normal;
        }

        /// <summary>
        /// Start a fresh practice attempt without replaying judgments, sounds or missed-note penalties.
        /// Preserve already chosen branches before the cursor, and recalculate future checkpoints.
        /// The rate, the judge windows and the judge offset default to the previous attempt's.
        /// </summary>
        /// <param name="end">Where a practice range ends: the notes from there on are skipped too, and a long note is hittable up to it.</param>
        public static PlaySession PracticeAt(TaikoChart chart, double time, PlaySession previous = null, BranchRoute? forcedBranch = null,
            double? rate = null, JudgeWindows? judgeWindows = null, double? judgeOffset = null, double? end = null)
        {
            var session = new PlaySession(chart, judgeOffset ?? previous?.realJudgeOffset ?? 0, forcedBranch, rate ?? previous?.Rate ?? 1,
                judgeWindows ?? previous?.CustomWindows) { practiceStart = time, practiceEnd = end ?? double.PositiveInfinity };
            while (session.nextEvent < session.timeline.Count && session.timeline[session.nextEvent].Time <= time)
            {
                var item = session.timeline[session.nextEvent++];
                if (item.Branch == null) continue;
                var route = forcedBranch.HasValue ? item.Branch.ResolveRoute(forcedBranch.Value)
                    : previous?.SelectedRoute(item.Branch.Id) ?? BranchRoute.Normal;
                session.selectedRoutes[item.Branch.Id] = (int)route;
                session.CurrentBranch = route;
                session.branchHistory.Add(route);
            }
            for (int i = 0; i < chart.Notes.Count; i++)
            {
                var note = chart.Notes[i];
                // Where the note is in the chart: the judge offset moves the presses, not the notes.
                bool past = (note.IsLong ? note.EndTime : note.Time) < time - PracticeRange.Tolerance;
                bool beyond = note.Time >= session.practiceEnd - PracticeRange.Tolerance;
                session.resolved[i] = session.skipped[i] = past || beyond;
                // Past notes still scroll out naturally when browsing backwards/forwards. Those beyond
                // the range are not missed: nothing of them is to be seen in the attempt.
                session.missed[i] = past && !note.IsLong;
            }
            return session;
        }

        /// <summary>
        /// Whether a note is on the route a practice preview reads: the fixed route, else the one chosen
        /// for its branch, Normal while that is undecided.
        /// </summary>
        public bool IsPracticePreviewActive(ChartNote note) => IsPracticePreviewActive(note.BranchId, note.Route);
        bool IsPracticePreviewActive(int branchId, BranchRoute route) => branchId < 0
            || route == (ForcedBranch.HasValue ? Chart.Branches[branchId].ResolveRoute(ForcedBranch.Value)
                : SelectedRoute(branchId) ?? BranchRoute.Normal);

        /// <summary>
        /// Whether GOGO is on at a time.
        /// Like handle_gogotime: the latest #GOGOSTART / #GOGOEND reached on the played route,
        /// independent of notes, so GOGO starts and ends exactly at its commands.
        /// </summary>
        public bool IsGogo(double time, bool preview = false)
            => GogoStateAt(time, preview).Active;

        /// <summary>
        /// Whether GOGO is on at a time, and when it last started.
        /// Retain the latest start even after END: its half-second fireworks finish independently.
        /// Deriving age from the timeline also makes seeking and paused practice deterministic.
        /// </summary>
        public (bool Active, double StartedAt) GogoStateAt(double time, bool preview = false)
        {
            bool on = false;
            double startedAt = double.NegativeInfinity;
            foreach (var gogo in Chart.Gogos)
            {
                if (gogo.Time > time) break;
                if (!(preview ? IsPracticePreviewActive(gogo.BranchId, gogo.Route) : IsActive(gogo.BranchId, gogo.Route))) continue;
                on = gogo.On;
                if (on) startedAt = gogo.Time;
            }
            return (on, startedAt);
        }
        /// <summary>
        /// #LANE_ALPHA: the lane background's opacity (0–1) on the played route, as GOGO is read:
        /// a route's commands count once its branch is decided, the common ones always.
        /// </summary>
        public double LaneAlphaAt(double time, bool preview = false)
            => Chart.LaneAlphas.Count == 0 ? LaneAlpha.Initial : LaneAlpha.At(Chart.LaneAlphas, time,
                preview ? laneAlphaPreviewed ??= a => IsPracticePreviewActive(a.BranchId, a.Route) : laneAlphaPlays ??= a => IsActive(a.BranchId, a.Route));
        /// <summary>LaneAlphaAt's filters, made once: it is asked every frame.</summary>
        Func<ChartLaneAlpha, bool> laneAlphaPlays, laneAlphaPreviewed;

        /// <summary>
        /// Latest reached tempo on this route. Querying by chart time also supports practice
        /// seeking backwards; neither future notes' BPM nor their SCROLL affects expressions.
        /// </summary>
        public double BpmAt(double time, bool preview = false) => TempoAt(time, preview)?.Bpm ?? Chart.Bpm;

        ChartTempo TempoAt(double time, bool preview)
        {
            int low = 0, high = Chart.Tempos.Count;
            while (low < high)
            {
                int mid = low + (high - low) / 2;
                if (Chart.Tempos[mid].Time <= time) low = mid + 1;
                else high = mid;
            }
            for (int i = low - 1; i >= 0; i--)
            {
                var tempo = Chart.Tempos[i];
                if (preview ? IsPracticePreviewActive(tempo.BranchId, tempo.Route) : IsActive(tempo.BranchId, tempo.Route))
                    return tempo;
            }
            return null;
        }

        /// <summary>The beat at a chart time. Authored beat anchors preserve phase through OFFSET, tempo changes and delays.</summary>
        public double BeatAt(double time, bool preview = false)
        {
            var tempo = TempoAt(time, preview);
            if (tempo != null) return tempo.Beat + Math.Max(0, time - tempo.ResumeTime) * tempo.Bpm / 60;
            return (time + Chart.Offset) * Chart.Bpm / 60;
        }

        /// <summary>The face the notes show at a time (NoteExpression.Frame) with the combo as it stands.</summary>
        public int NoteExpressionFrame(double time, bool preview = false) => NoteExpression.Frame(
            BeatAt(time, preview), Combo, expressionOpenStart, expressionFastStart, expressionAngryStart);

        bool IsActive(int branchId, BranchRoute route) => branchId < 0 || selectedRoutes[branchId] == (int)route;
        /// <summary>
        /// The route whose soul gauge increments a note uses (OpenTaiko UpdateGauge): its own inside
        /// a branch section, the route being played elsewhere.
        /// </summary>
        public BranchRoute GaugeRoute(int note)
        {
            var n = Chart.Notes[note];
            return n.BranchId >= 0 ? n.Route : CurrentBranch;
        }
        /// <summary>The route decided for a branch; null while it is undecided.</summary>
        public BranchRoute? SelectedRoute(int branchId) => selectedRoutes[branchId] < 0 ? (BranchRoute?)null : (BranchRoute)selectedRoutes[branchId];

        /// <summary>
        /// Brings the play up to a chart time: #LEVELHOLD, branch judgements and #SECTION resets in
        /// order, the notes whose window passed judged, and with `auto` the notes struck by autoplay.
        /// </summary>
        public void Advance(double time, bool auto)
        {
            // Split a long frame at each reset/decision. Future hits must not affect an
            // earlier checkpoint, and inactive routes must never enter its statistics.
            // Notes due at the same time come first, as in OpenTaiko.
            while (nextEvent < timeline.Count && timeline[nextEvent].Time <= time)
            {
                var item = timeline[nextEvent++];
                AdvanceNotes(item.Time, auto);
                if (item.LevelHold) IsLevelHeld = true;
                else if (item.Branch != null) SelectBranch(item.Branch);
                // Like OpenTaiko, a #SECTION on any route of a branch resets the counts.
                else branchFeed.Clear();
            }
            AdvanceNotes(time, auto);
        }

        void SelectBranch(ChartBranch branch)
        {
            double value = ForcedBranch.HasValue ? 0 : branchCounter.Value(branch);
            BranchRoute chosen;
            // A #LEVELHOLD reached, or an empty or unreadable condition, keeps the route played so
            // far (Normal at first).
            if (IsLevelHeld || branch.Condition == BranchCondition.None) chosen = CurrentBranch;
            // The thresholds of the route being played (fumen keeps a pair per route; TJA gives
            // every route the same). 達人 first, then 玄人, or below them with `l`.
            else chosen = branch.Choose(value, CurrentBranch);
            chosen = branch.ResolveRoute(ForcedBranch ?? chosen);
            if (branch.HoldRoutes[(int)chosen]) IsLevelHeld = true;
            selectedRoutes[branch.Id] = (int)chosen;
            // Counts carry on into the next branch; only #SECTION resets them (OpenTaiko).
            CurrentBranch = chosen; LastBranchValue = value; branchHistory.Add(chosen); Version++;
            BranchSelected?.Invoke(branch, chosen);
        }

        void AdvanceNotes(double time, bool auto)
        {
            // B changes manual judgment and timeout together; chart events and autoplay stay on A.
            if (!auto) time -= JudgeOffset;
            if (!timeSorted)
            {
                for (int i = 0; i < Chart.Notes.Count; i++) AdvanceNote(i, time, auto);
                return;
            }
            // Same index order as a full scan: every pending note is before head.
            revisit.Clear();
            foreach (int i in pending) if (AdvanceNote(i, time, auto)) revisit.Add(i);
            for (; head < Chart.Notes.Count && Chart.Notes[head].Time <= time; head++)
                if (AdvanceNote(head, time, auto)) revisit.Add(head);
            (pending, revisit) = (revisit, pending);
        }

        /// <summary>Brings note `i` up to a time: autoplay strikes it, and a window that passed resolves it.</summary>
        /// <returns>
        /// Whether the note may still need a later visit: unresolved and active, or on
        /// a branch not decided yet (it may become active once the branch is chosen).
        /// </returns>
        bool AdvanceNote(int i, double time, bool auto)
        {
            var note = Chart.Notes[i];
            if (resolved[i]) return false;
            if (!IsActive(note)) return selectedRoutes[note.BranchId] < 0;
            if (note.Time > time) return true;
            if (note.IsLong)
            {
                if (auto && time >= practiceStart)
                {
                    int expected = AutoLongHits(note, time, practiceStart, practiceEnd);
                    while (!resolved[i] && longHits[i] < expected) HitLong(i, time);
                }
                if (time > Tail(note) && !resolved[i]) { resolved[i] = true; Version++; }
            }
            // Autoplay leaves a mine alone (OpenTaiko CanAutoplayHitMine is off by default).
            else if (auto && !note.IsMine) { timingOffsets[i] = 0; Resolve(i, Judgment.Good); }
            // An Ad-Lib or mine nobody hit past its 可 window just goes: never 不可, never a miss.
            else if (note.IsAdLib || note.IsMine) { if (time - note.Time > okWindow) { resolved[i] = true; Version++; } }
            else if (time - note.Time > badWindow) { missed[i] = true; Resolve(i, Judgment.Bad); }
            return !resolved[i];
        }

        /// <summary>Until when a long note takes hits: its own tail, or the practice range's end that cuts it.</summary>
        double Tail(ChartNote note) => Math.Min(note.EndTime, practiceEnd);

        /// <summary>
        /// How many hits Advance(time, true) will have made on long note `i` by `time`, counted from
        /// its start (a balloon stops at its count).
        /// </summary>
        public int AutoLongHitsBy(int i, double time)
        {
            var note = Chart.Notes[i];
            if (!note.IsLong || skipped[i] || note.Time > time || time < practiceStart) return 0;
            int hits = AutoLongHits(note, time, practiceStart, practiceEnd);
            return note.IsBalloon && kusudamas[i] == null ? Math.Min(hits, note.BalloonHits) : hits;
        }

        public const double AutoRollRate = 30, AutoBalloonMaxRate = 60;

        /// <summary>
        /// Autoplay strikes a drumroll AutoRollRate times a second from its start (or the practice
        /// start), the first hit on the start. A balloon or kusudama is struck evenly so that its last
        /// needed hit lands on the tail, however slow that is, but never faster than AutoBalloonMaxRate
        /// (a denser one stays unbroken). A kusudama paces on its own count: two autoplay seats sharing
        /// one break it together on the tail. A count of 1 breaks on the first hit; 0 never breaks.
        /// The end of a practice range does not change the pace: a balloon it cuts is struck as in the whole
        /// song and stays unbroken, instead of being rushed to break within the range.
        /// </summary>
        public static double AutoLongRate(ChartNote note, double start)
        {
            if (!note.IsBalloon || note.BalloonHits <= 1) return AutoRollRate;
            double length = note.EndTime - start;
            if (length <= 0) return AutoBalloonMaxRate;
            return Math.Min(AutoBalloonMaxRate, (note.BalloonHits - 1) / length);
        }

        /// <summary>
        /// How many hits autoplay has made on a long note by a time, at AutoLongRate from its start (or the
        /// practice start) until its tail or the practice range's end; not stopped at a balloon's count.
        /// </summary>
        public static int AutoLongHits(ChartNote note, double time, double practiceStart, double practiceEnd = double.PositiveInfinity)
        {
            double start = Math.Max(note.Time, practiceStart);
            // The epsilon keeps a hit due exactly on a time (the tail above all) from rounding away.
            return (int)(Math.Max(0, Math.Min(time, Math.Min(note.EndTime, practiceEnd)) - start) * AutoLongRate(note, start) + 1e-9) + 1;
        }

        /// <summary>A press of don or ka at a chart time, after advancing the play to it.</summary>
        /// <returns>
        /// The judgment of the note it went to (a mine hit is Bad), Roll for a hit on a long note, None
        /// for an empty hit or a Kadon's first colour.
        /// </returns>
        public Judgment Hit(bool ka, double time)
        {
            Advance(time, false);
            time -= JudgeOffset;
            // check_note: don and ka are separate lanes, so a press judges the front of
            // its own colour's lane regardless of a pending note of the other colour.
            // A Kadon (G) is in both lanes.
            int target = NextInLane(ka, 0);
            if (target >= 0 && time > Chart.Notes[target].Time + okWindow)
            {
                // A front note already past 可 yields to the next note of its lane once that
                // one is within 可, unless any other pending note lies between them.
                int next = NextInLane(ka, target + 1);
                if (next >= 0 && time > Chart.Notes[next].Time - okWindow && !PendingBetween(target, next)) target = next;
            }
            bool kadonCompletes = target >= 0 && KadonWaits(target, time) && kadonFirstKa != ka;
            int nearest = kadonCompletes ? -1 : NearestTarget(target, time);
            // A mine hit is shown as 不可 (OpenTaiko sets the bomb's result to Bad).
            if (nearest >= 0 && Chart.Notes[nearest].IsMine) { Explode(nearest); return Judgment.Bad; }
            if (nearest >= 0)
            {
                double nearestDelta = Math.Abs(Chart.Notes[nearest].Time - time);
                Judgment nearestResult = nearestDelta <= goodWindow ? Judgment.Good : Judgment.Ok;
                double nearestOffsetMs = (time - Chart.Notes[nearest].Time) * 1000;
                timingOffsets[nearest] = nearestOffsetMs;
                hitTimings.Add(new HitTiming(nearest, nearestOffsetMs, nearestResult));
                Resolve(nearest, nearestResult); return nearestResult;
            }
            if (target >= 0)
            {
                // OpenTaiko's swap note: the other colour within KadonWait completes it, judged at the first hit.
                bool completes = KadonWaits(target, time) && kadonFirstKa != ka;
                double at = completes ? kadonFirstHit : time;
                double delta = Math.Abs(Chart.Notes[target].Time - at);
                if (delta <= badWindow)
                {
                    Judgment result = delta <= goodWindow ? Judgment.Good : delta <= okWindow ? Judgment.Ok : Judgment.Bad;
                    if (Chart.Notes[target].IsKadon && !completes && (result != Judgment.Bad || KadonWaits(target, time)))
                    {
                        // A good or ok first hit waits; the same colour again is an empty hit. A wait that
                        // ran out starts over, and the note is missed once its window passes (OpenTaiko).
                        if (!KadonWaits(target, time)) { kadonWaiting = target; kadonFirstHit = time; kadonFirstKa = ka; }
                        return Judgment.None;
                    }
                    if (kadonWaiting == target) kadonWaiting = -1;
                    double offsetMs = (at - Chart.Notes[target].Time) * 1000;
                    timingOffsets[target] = offsetMs;
                    hitTimings.Add(new HitTiming(target, offsetMs, result));
                    Resolve(target, result); return result;
                }
            }
            int roll = HittableLong(ka, time);
            if (roll >= 0) { HitLong(roll, time + JudgeOffset); return Judgment.Roll; }
            return Judgment.None;
        }

        /// <summary>
        /// OpenTaiko's judged-from-nearest notes, the Ad-Lib and the mine: either colour, taken only
        /// within 可 (a press in their 不可 range goes on as if they were not there). As
        /// GetChipToJudgeIgnoringRollBody: the latest past one hides the older notes; a past note
        /// after it within 可 comes first; past and future then go to the nearer when the past one is
        /// an Ad-Lib or mine, else to the past note unless only it is 不可.
        /// </summary>
        /// <returns>The Ad-Lib or mine to judge, or -1 when the press goes to `target` as before.</returns>
        int NearestTarget(int target, double time)
        {
            int past = -1, future = -1;
            int from = 0;
            if (timeSorted)
            {
                foreach (int i in pending) Consider(i);
                from = head;
            }
            for (int i = from; i < Chart.Notes.Count && (!timeSorted || Chart.Notes[i].Time <= time + okWindow); i++) Consider(i);
            if (past < 0 && future < 0) return -1;

            double offset = target >= 0 ? Chart.Notes[target].Time - time : double.PositiveInfinity;
            bool note = Math.Abs(offset) <= badWindow, noteBad = Math.Abs(offset) > okWindow;
            bool notePast = note && offset <= 0 && (past < 0 || Chart.Notes[target].Time > Chart.Notes[past].Time);
            if (notePast && !noteBad) return -1;
            // The note is the first future one: future = -2.
            if (note && offset > 0 && (future < 0 || Chart.Notes[target].Time < Chart.Notes[future].Time)) future = -2;
            // Only a 不可 past note, or none: the first future one (-2, the note itself, gives -1).
            if (past < 0) return Math.Max(future, -1);
            if (future == -1) return past;
            double futureOffset = future == -2 ? offset : Chart.Notes[future].Time - time;
            return futureOffset < time - Chart.Notes[past].Time ? (future == -2 ? -1 : future) : past;

            void Consider(int i)
            {
                if (!Pending(i) || !(Chart.Notes[i].IsAdLib || Chart.Notes[i].IsMine)) return;
                double d = Chart.Notes[i].Time - time;
                if (Math.Abs(d) > okWindow) return;
                if (d <= 0) past = i;
                else if (future < 0) future = i;
            }
        }

        bool KadonWaits(int i, double time) => kadonWaiting == i && Pending(i) && time - kadonFirstHit < kadonWait;

        /// <summary>A Kadon waits for this colour: a press of it in the same frame as the first is judged too.</summary>
        public bool AwaitsKadon(bool ka, double time) => kadonWaiting >= 0 && kadonFirstKa != ka && KadonWaits(kadonWaiting, time - JudgeOffset);

        bool Pending(int i) => !resolved[i] && IsActive(Chart.Notes[i]);
        bool CanHitLong(int i, bool ka, double time)
        {
            var n = Chart.Notes[i];
            return Pending(i) && n.IsLong && time >= Math.Max(n.Time, practiceStart) && time <= Tail(n) && (!n.IsBalloon || !ka);
        }

        /// <summary>
        /// Earliest long note this press can count for. A hittable one has started, so it is
        /// pending or among the started notes from head.
        /// </summary>
        int HittableLong(bool ka, double time)
        {
            int from = 0;
            if (timeSorted)
            {
                foreach (int i in pending) if (CanHitLong(i, ka, time)) return i;
                from = head;
            }
            for (int i = from; i < Chart.Notes.Count && (!timeSorted || Chart.Notes[i].Time <= time); i++)
                if (CanHitLong(i, ka, time)) return i;
            return -1;
        }

        /// <summary>
        /// Earliest pending don (ka = false) or ka note from index start; big notes share the lane, Kadon both.
        /// Ad-Libs and mines are left to NearestTarget.
        /// </summary>
        int NextInLane(bool ka, int start)
        {
            if (timeSorted)
            {
                foreach (int i in pending) if (i >= start && IsLaneNote(i, ka)) return i;
                start = Math.Max(start, head);
            }
            for (int i = start; i < Chart.Notes.Count; i++)
                if (IsLaneNote(i, ka)) return i;
            return -1;
        }
        bool IsLaneNote(int i, bool ka) => Pending(i) && !Chart.Notes[i].IsLong && !Chart.Notes[i].IsAdLib && !Chart.Notes[i].IsMine
            && (Chart.Notes[i].IsKa == ka || Chart.Notes[i].IsKadon);

        bool PendingBetween(int first, int last)
        {
            for (int i = first + 1; i < last; i++)
                if (Pending(i)) return true;
            return false;
        }

        /// <summary>One hit on long note `i`.</summary>
        /// <param name="time">The chart time of the press (autoplay strikes on the unshifted clock).</param>
        void HitLong(int i, double time)
        {
            var n = Chart.Notes[i]; longHits[i]++; Rolls++; Version++;
            branchFeed.Hit(n, scoring.AddLongHit());
            if (kusudamas[i] != null) kusudamas[i].Hit(this, time);
            else if (n.IsBalloon && longHits[i] == n.BalloonHits) resolved[i] = true;
            Judged?.Invoke(i, Judgment.Roll);
        }

        internal void SetKusudama(int index, Kusudama ball) => kusudamas[index] = ball;
        internal void SetHandPartners(int index, PlaySession seat, int[] partners)
        {
            handSeat = seat;
            handPartners[index] = partners;
        }
        /// <summary>The ball broke: the member still in play is done (a route not played stays as it is).</summary>
        internal void Break(int index)
        {
            if (!Pending(index)) return;
            resolved[index] = true; Version++;
        }
        /// <summary>Another seat hit a ball shared with this session.</summary>
        internal void Touch() => Version++;

        /// <summary>
        /// OpenTaiko's bomb hit: the combo breaks and the gauge takes MineDamage, but it scores
        /// nothing and is not counted as 不可 (nor by branch conditions). Shown as 不可.
        /// </summary>
        void Explode(int i)
        {
            resolved[i] = exploded[i] = true; Version++;
            MinesHit++; Combo = 0;
            expressionOpenStart = expressionFastStart = expressionAngryStart = double.PositiveInfinity;
            gauge.ApplyMine();
            Judged?.Invoke(i, Judgment.Bad);
        }

        /// <summary>Gives note `i` its result: the counts, combo, score, gauge and branch statistics follow.</summary>
        void Resolve(int i, Judgment result)
        {
            resolved[i] = true; Version++;
            if (result == Judgment.Bad)
            {
                Bad++; Combo = 0;
                expressionOpenStart = expressionFastStart = expressionAngryStart = double.PositiveInfinity;
            }
            else
            {
                if (Chart.Notes[i].IsAdLib) { if (result == Judgment.Good) AdLibGood++; else AdLibOk++; }
                else if (result == Judgment.Good) Good++; else Ok++;
                Combo++; MaxCombo = Math.Max(MaxCombo, Combo);
                if (Combo == NoteExpression.OpenCombo) expressionOpenStart = NoteExpression.StartBeat(Chart.Notes[i].Beat);
                if (Combo == NoteExpression.FastCombo) expressionFastStart = NoteExpression.StartBeat(Chart.Notes[i].Beat);
                if (Combo == NoteExpression.AngryCombo) expressionAngryStart = NoteExpression.StartBeat(Chart.Notes[i].Beat);
            }
            int points = scoring.ApplyJudgment(result);
            gauge.ApplyJudgment(result, GaugeRoute(i));
            branchFeed.Judge(Chart.Notes[i], result, points);
            Judged?.Invoke(i, result);
        }
    }
}
