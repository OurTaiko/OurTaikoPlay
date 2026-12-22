using System.Linq;
using NUnit.Framework;

namespace OurTaiko.Tests
{
    public sealed class OffsetSettingsTests
    {
        static SettingsNavigator OnPage(string id)
        {
            var nav = new SettingsNavigator(SettingsCatalog.Pages(SoundPlatform.Desktop), new GameSettings());
            nav.Move(nav.Pages.ToList().FindIndex(p => p.Id == id));
            nav.Confirm();
            return nav;
        }

        [Test]
        public void TheAccountsPageSignsSeatsOutAndAsksForNoPassword()
        {
            var nav = OnPage("accounts");
            Assert.That(nav.Page.Groups.Select(g => g.Title), Is.EqualTo(new[] { "1P", "2P", L10n.Get("Settings", "accounts.group.servers") }));
            // Players sign in when they join (the login panel): the page has nothing to type.
            Assert.That(nav.Page.Rows.Select(r => r.Label), Is.EqualTo(new[] { "signOut", "signOut", "serverLine", "refreshSongList", "refreshLogin" }
                .Select(key => L10n.Get("Settings", "accounts." + key))));
            Assert.That(nav.Page.Rows.Where(r => r.Id != "server-line").Select(r => r.Kind), Is.All.EqualTo(SettingKind.Action));
            Assert.That(nav.Row.ActionId, Is.EqualTo(SettingsCatalog.SignOut + "0"));
            nav.Move(1);
            Assert.That(nav.Row.ActionId, Is.EqualTo(SettingsCatalog.SignOut + "1"));

            // Which of the site's addresses is asked: by the player's region unless they pick one.
            nav.Move(1);
            Assert.That(nav.Row.Id, Is.EqualTo("server-line"));
            Assert.That(nav.Row.Display(nav.Settings), Is.EqualTo(L10n.Get("Settings", "accounts.serverLine.automatic")));
            nav.Row.Set(nav.Settings, 2);
            Assert.That(GameSettings.FromJson(nav.Settings.ToJson()).general.ServerLine, Is.EqualTo(ServerLine.MainlandChina));
            Assert.That(GameSettings.FromJson("{\"general\":{\"serverLine\":9}}").general.serverLine, Is.EqualTo(ServerLine.Automatic));

            // The buttons open nothing: the overlay runs them and writes their status.
            nav.Move(1);
            Assert.That(nav.Row.ActionId, Is.EqualTo(SettingsCatalog.RefreshSongList));
            Assert.That(nav.Confirm(), Is.EqualTo(SettingsNavigator.Result.Action));
            Assert.That(nav.Zone, Is.EqualTo(SettingsZone.Rows));
            nav.Row.Status = "Done";
            Assert.That(nav.Row.Display(nav.Settings), Is.EqualTo("Done"));

            // What an older version saved is still read, for the one sign-in that erases the password.
            var old = GameSettings.FromJson("{\"accounts\":{\"p1Username\":\"don\",\"p1Password\":\"old\"}}");
            Assert.That(old.accounts.p1Username, Is.EqualTo("don"));
            Assert.That(old.accounts.p1Password, Is.EqualTo("old"));
            Assert.That(GameSettings.FromJson("{}").accounts.p1Username, Is.Empty);
        }

        [Test]
        public void NumbersStageSignedStepsAndOnlyConfirmPersists()
        {
            var nav = OnPage("play");
            Assert.That(nav.Row.Kind, Is.EqualTo(SettingKind.Number));
            Assert.That(nav.Row.Default, Is.Zero);
            Assert.That(nav.Row.Step, Is.EqualTo(1));
            nav.Confirm();
            nav.Move(-1); nav.Move(-1);
            Assert.That(nav.AdjustValue, Is.EqualTo(-2));
            Assert.That(nav.Row.Format(nav.AdjustValue), Is.EqualTo("-2 ms"));
            Assert.That(nav.Row.Format(3), Is.EqualTo("+3 ms"));
            Assert.That(nav.Settings.play.audioOffsetMs, Is.Zero);
            nav.Back(); nav.Confirm();
            Assert.That(nav.AdjustValue, Is.Zero);
            nav.Move(1); nav.Confirm();
            Assert.That(nav.Settings.play.audioOffsetMs, Is.EqualTo(1));
            nav.Move(2);
            nav.Side(-1);
            var restored = GameSettings.FromJson(nav.Settings.ToJson());
            Assert.That(restored.play.audioOffsetMs, Is.EqualTo(1));
            Assert.That(restored.play.judgeOffsetMs, Is.EqualTo(-1));
            Assert.That(GameSettings.FromJson("{\"play\":{\"singlePlayerDrumPad\":false}}").play.audioOffsetMs, Is.Zero);
            Assert.That(GameSettings.FromJson("{}").play.judgeOffsetMs, Is.Zero);
        }

        [Test]
        public void PracticeTimingReviewDefaultsOnAndPersistsInItsOwnGroup()
        {
            Assert.That(new GameSettings().play.practiceTimingReview, Is.True);
            Assert.That(GameSettings.FromJson("{}").play.practiceTimingReview, Is.True);
            Assert.That(GameSettings.FromJson("{\"play\":{\"audioOffsetMs\":3}}").play.practiceTimingReview, Is.True,
                "Existing settings files without this field keep the feature enabled.");
            var nav = OnPage(SettingsCatalog.Personal);
            var group = nav.Page.Groups.Single(g => g.Title == L10n.Get("Settings", "play.group.practice"));
            Assert.That(group.Rows.Single().Id, Is.EqualTo("practice-timing-review"));
            nav.Move(nav.Page.Rows.ToList().FindIndex(r => r.Id == "practice-timing-review"));
            Assert.That(nav.Row.Kind, Is.EqualTo(SettingKind.Toggle));
            Assert.That(nav.Row.Display(nav.Settings), Is.EqualTo(L10n.Get("Settings", "value.on")));
            nav.Confirm();
            Assert.That(nav.Settings.play.practiceTimingReview, Is.False);
            Assert.That(GameSettings.FromJson(nav.Settings.ToJson()).play.practiceTimingReview, Is.False);
            Assert.That(nav.Settings.play.CustomJudgeWindows, Is.Null, "The display toggle does not change judgment settings.");
            nav.Confirm();
            Assert.That(GameSettings.FromJson(nav.Settings.ToJson()).play.practiceTimingReview, Is.True);
        }

        [Test]
        public void JudgeCounterDefaultsOnAndPersistsBesideTheTimingDisplay()
        {
            Assert.That(new GameSettings().play.judgeCounter, Is.True);
            Assert.That(GameSettings.FromJson("{\"play\":{\"audioOffsetMs\":3}}").play.judgeCounter, Is.True,
                "Settings files without this field keep showing the panel as before.");
            var nav = OnPage(SettingsCatalog.Personal);
            nav.Move(nav.Page.Rows.ToList().FindIndex(r => r.Id == "judge-counter"));
            Assert.That(nav.Row.Kind, Is.EqualTo(SettingKind.Toggle));
            Assert.That(nav.Row.Label, Is.EqualTo(L10n.Get("Settings", "play.judgeCounter")));
            Assert.That(nav.Row.Display(nav.Settings), Is.EqualTo(L10n.Get("Settings", "value.on")));
            nav.Confirm();
            Assert.That(nav.Settings.play.judgeCounter, Is.False);
            Assert.That(GameSettings.FromJson(nav.Settings.ToJson()).play.judgeCounter, Is.False);
            Assert.That(nav.Settings.play.CustomJudgeWindows, Is.Null, "The display toggle does not change judgment settings.");
            nav.Confirm();
            Assert.That(GameSettings.FromJson(nav.Settings.ToJson()).play.judgeCounter, Is.True);
        }

        [Test]
        public void TimingDisplayDefaultsToGoodAndOkAndCyclesThroughItsOptions()
        {
            Assert.That(new GameSettings().play.TimingDisplay, Is.EqualTo(TimingDisplay.GoodAndOk));
            Assert.That(GameSettings.FromJson("{\"play\":{\"audioOffsetMs\":3}}").play.TimingDisplay, Is.EqualTo(TimingDisplay.GoodAndOk),
                "Settings files without this field keep showing the offset as before.");
            Assert.That(GameSettings.FromJson("{\"play\":{\"timingDisplay\":9}}").play.timingDisplay, Is.EqualTo(TimingDisplay.GoodAndOk),
                "An unknown value falls back to the default.");
            var nav = OnPage(SettingsCatalog.Personal);
            var group = nav.Page.Groups.Single(g => g.Title == L10n.Get("Settings", "play.group.hitFeedback"));
            Assert.That(group.Rows.Select(r => r.Id), Is.EqualTo(new[] { "timing-display", "judge-counter" }));
            Assert.That(OnPage("play").Page.Rows.Select(r => r.Id).Intersect(new[] { "timing-display", "judge-counter", "practice-timing-review" }), Is.Empty,
                "An account carries them: they are on the Personal page, not the Play page.");
            nav.Move(nav.Page.Rows.ToList().FindIndex(r => r.Id == "timing-display"));
            Assert.That(nav.Row.Kind, Is.EqualTo(SettingKind.Choice));
            var names = new[] { L10n.Get("Settings", "play.timingDisplay.goodAndOk"), L10n.Get("Common", "judge.ok"), L10n.Get("Settings", "value.off") };
            Assert.That(nav.Row.Options, Is.EqualTo(names));
            Assert.That(SettingsCatalog.TimingDisplayNames(), Is.EqualTo(names));
            Assert.That(nav.Row.Display(nav.Settings), Is.EqualTo(names[0]));
            nav.Side(1);
            Assert.That(nav.Settings.play.TimingDisplay, Is.EqualTo(TimingDisplay.Ok));
            nav.Side(1);
            Assert.That(nav.Settings.play.TimingDisplay, Is.EqualTo(TimingDisplay.Off));
            Assert.That(GameSettings.FromJson(nav.Settings.ToJson()).play.TimingDisplay, Is.EqualTo(TimingDisplay.Off));
        }

        [Test]
        public void TimingDisplayChoosesWhichJudgmentsShowTheirOffset()
        {
            Assert.That(new[] { Judgment.Good, Judgment.Ok, Judgment.Bad, Judgment.Roll }.Select(j => TimingDisplay.GoodAndOk.Shows(j)),
                Is.EqualTo(new[] { true, true, false, false }));
            Assert.That(new[] { Judgment.Good, Judgment.Ok, Judgment.Bad, Judgment.Roll }.Select(j => TimingDisplay.Ok.Shows(j)),
                Is.EqualTo(new[] { false, true, false, false }));
            Assert.That(new[] { Judgment.Good, Judgment.Ok, Judgment.Bad, Judgment.Roll }.Select(j => TimingDisplay.Off.Shows(j)),
                Is.EqualTo(new[] { false, false, false, false }));
        }

        [Test]
        public void InputDelayDefaultsToZeroAndStaysInRange()
        {
            Assert.That(new GameSettings().play.inputDelayMs, Is.Zero);
            Assert.That(GameSettings.FromJson("{\"play\":{\"judgeOffsetMs\":3}}").play.inputDelayMs, Is.Zero, "Older files get the default.");
            var nav = OnPage("play");
            nav.Move(4); nav.Confirm();
            Assert.That(nav.Row.Label, Is.EqualTo(L10n.Get("Settings", "play.inputDelay")));
            Assert.That(nav.AdjustValue, Is.Zero);
            for (int i = 0; i < 5; i++) nav.Move(1);
            Assert.That(nav.AdjustValue, Is.EqualTo(5));
            for (int i = 0; i < 8; i++) nav.Move(-1);
            Assert.That(nav.AdjustValue, Is.Zero, "A delay cannot be negative.");
            nav.Confirm();
            Assert.That(GameSettings.FromJson(nav.Settings.ToJson()).play.inputDelayMs, Is.Zero);
            Assert.That(nav.Row.Move(PlaySettings.InputDelayMaxMs, 1), Is.EqualTo(PlaySettings.InputDelayMaxMs));
        }

        [Test]
        public void CustomJudgeWindowSitsUnderOffsetBAndKeepsItsOrder()
        {
            var play = new GameSettings().play;
            Assert.That(play.customJudgeWindow, Is.False);
            Assert.That(play.CustomJudgeWindows, Is.Null, "Off: every course keeps its own standard windows.");
            Assert.That(GameSettings.FromJson("{\"play\":{\"judgeOffsetMs\":3}}").play.judgeBadMs, Is.EqualTo(108), "Older files get the default.");
            var nav = OnPage("play");
            Assert.That(nav.Page.Rows.Select(r => r.Id).Take(5), Is.EqualTo(new[] { "audio-offset", "auto-offset", "judge-offset", SettingsCatalog.JudgeCustom, "input-delay" }),
                "The three window rows exist only while the custom windows are on.");
            nav.Move(3);
            Assert.That(nav.Row.Id, Is.EqualTo(SettingsCatalog.JudgeCustom));
            nav.Confirm();
            Assert.That(nav.Settings.play.customJudgeWindow, Is.True);
            Assert.That(nav.Page.Rows.Select(r => r.Id).Skip(2).Take(5),
                Is.EqualTo(new[] { "judge-offset", SettingsCatalog.JudgeCustom, "judge-good", "judge-ok", "judge-bad" }));
            nav.Move(1); nav.Confirm();
            Assert.That(nav.Row.Id, Is.EqualTo("judge-good"));
            Assert.That(nav.Row.Format(nav.AdjustValue), Is.EqualTo("25 ms"));
            nav.Move(60);
            Assert.That(JudgeDiagramState.Previewed(nav).Good, Is.EqualTo(85).Within(1e-9), "The diagram follows the value before it is kept.");
            Assert.That(JudgeDiagramState.Previewed(nav).Ok, Is.EqualTo(85).Within(1e-9), "GOOD past OK pushes OK along.");
            Assert.That(nav.Settings.play.judgeGoodMs, Is.EqualTo(25));
            nav.Confirm();
            var saved = GameSettings.FromJson(nav.Settings.ToJson()).play;
            Assert.That((saved.judgeGoodMs, saved.judgeOkMs, saved.judgeBadMs), Is.EqualTo((85, 85, 108)));
            saved.SetJudgeMs(2, 50);
            Assert.That((saved.judgeGoodMs, saved.judgeOkMs, saved.judgeBadMs), Is.EqualTo((50, 50, 50)), "BAD below them pulls both down.");
            saved.SetJudgeMs(1, 1000);
            Assert.That((saved.judgeGoodMs, saved.judgeOkMs, saved.judgeBadMs), Is.EqualTo((50, PlaySettings.JudgeWindowMaxMs, PlaySettings.JudgeWindowMaxMs)));
            var edited = GameSettings.FromJson("{\"play\":{\"customJudgeWindow\":true,\"judgeGoodMs\":90,\"judgeOkMs\":40,\"judgeBadMs\":5000}}").play;
            var windows = edited.CustomJudgeWindows.Value;
            Assert.That((windows.Good, windows.Ok, windows.Bad), Is.EqualTo((.04, .04, .3)), "A hand-edited file is clamped and ordered.");
        }

        [Test]
        public void JudgeDiagramShowsStandardWindowsAndOffsetB()
        {
            var standard = JudgeDiagramState.Of(new PlaySettings());
            Assert.That(standard.Custom, Is.False);
            Assert.That(standard.Good, Is.EqualTo(PlaySession.GoodWindow * 1000).Within(1e-9));
            Assert.That(standard.Range, Is.EqualTo(JudgeDiagramState.MinimumRange));
            Assert.That(standard.X(0), Is.EqualTo(.5f));
            var late = JudgeDiagramState.Of(new PlaySettings { judgeOffsetMs = 100, customJudgeWindow = true, judgeBadMs = 200 });
            Assert.That(late.Range, Is.EqualTo(350), "The axis grows to hold the shifted BAD window.");
            Assert.That(late.X(late.Offset + late.Bad), Is.LessThan(1f));
            Assert.That(late.X(-10000), Is.Zero);
        }

        /// <summary>Custom windows mark the result, and it is neither saved, uploaded nor celebrated.</summary>
        [Test]
        public void CustomJudgeWindowResultIsNotRecordable()
        {
            var chart = TjaParser.Parse("BPM:120\nCOURSE:Oni\nLEVEL:1\n#START\n1000,\n#END");
            var standard = PlayResult.From(new PlaySession(chart), "test", false);
            Assert.That(standard.CustomJudge, Is.False);
            Assert.That(standard.IsRecordable, Is.True);
            var custom = PlayResult.From(new PlaySession(chart, judgeWindows: JudgeWindows.FromMs(25, 75, 108)), "test", false);
            Assert.That(custom.CustomJudge, Is.True, "Even the standard values count as custom while the setting is on.");
            Assert.That(custom.IsRecordable, Is.False);
            Assert.That(custom.Timing.BadWindowMs, Is.EqualTo(108).Within(1e-8));
            Assert.That(new DanPlayResult { CustomJudge = true }.IsRecordable, Is.False);
        }

        [Test]
        public void NumericMetadataWorksForOtherDefaultsAndStepsWithoutWrapping()
        {
            var row = SettingRow.Number("test", "Test", "", 10, 5, s => s.play.audioOffsetMs,
                (s, value) => s.play.audioOffsetMs = value, v => v + " ms");
            Assert.That(row.Move(row.Default, -3), Is.EqualTo(-5));
            Assert.That(row.Move(int.MaxValue, 1), Is.EqualTo(int.MaxValue));
            Assert.That(row.Move(int.MinValue, -1), Is.EqualTo(int.MinValue));
        }

        [TestCase(-0.2)] [TestCase(0.2)]
        public void BMovesJudgmentAndMissWindowButAutoplayStaysOnTheChart(double offset)
        {
            var chart = TjaParser.Parse("BPM:120\nCOURSE:Oni\nLEVEL:1\n#START\n0010,\n#END");
            var play = new PlaySession(chart, offset);
            Assert.That(play.Hit(false, 1 + offset), Is.EqualTo(Judgment.Good));
            play = new PlaySession(chart, offset);
            play.Advance(1 + offset + PlaySession.BadWindow - .001, false);
            Assert.That(play.Bad, Is.Zero);
            play.Advance(1 + offset + PlaySession.BadWindow + .001, false);
            Assert.That(play.Bad, Is.EqualTo(1));
            play = new PlaySession(chart, offset);
            play.Advance(.999, true);
            Assert.That(play.Good, Is.Zero);
            play.Advance(1, true);
            Assert.That(play.Good, Is.EqualTo(1));
        }

        /// <summary>Practice switches オート between attempts: the offset is the presses' alone, so each attempt is given its own.</summary>
        [Test]
        public void APracticeAttemptCanTakeAnotherJudgeOffsetThanTheLast()
        {
            var chart = TjaParser.Parse("BPM:120\nCOURSE:Oni\nLEVEL:1\n#START\n1010,\n#END");
            var auto = PlaySession.PracticeAt(chart, 0, new PlaySession(chart, -.05), judgeOffset: 0);
            Assert.That(auto.JudgeOffset, Is.Zero);
            auto.Advance(1, true);
            Assert.That(auto.Good, Is.EqualTo(2));
            Assert.That(new[] { auto.TimingOffsetMs(0), auto.TimingOffsetMs(1) }, Is.EqualTo(new double?[] { 0, 0 }), "An autoplay strike is on its note.");
            Assert.That(auto.HitTimings, Is.Empty, "The statistics have the player's hits only.");
            Assert.That(PlaySession.PracticeAt(chart, 0, auto, judgeOffset: .05).JudgeOffset, Is.EqualTo(.05));
        }

        /// <summary>The bar an attempt starts on is a place in the chart: the judge offset moves the presses, not which notes come before it.</summary>
        [TestCase(0)] [TestCase(-0.03)] [TestCase(0.03)]
        public void PracticeStartsOnTheChosenBarWhateverTheJudgeOffset(double offset)
        {
            // The second measure starts at 2 s; the last note before it is 15.625 ms away.
            var chart = TjaParser.Parse("BPM:120\nCOURSE:Oni\nLEVEL:1\n#START\n" + new string('0', 127) + "1,\n1000,\n#END");
            Assert.That(chart.Notes[1].Time, Is.EqualTo(2).Within(1e-9));
            Assert.That(chart.Notes[0].Time, Is.EqualTo(2 - 2 / 128.0).Within(1e-9));
            var play = PlaySession.PracticeAt(chart, chart.Notes[1].Time, new PlaySession(chart, offset));
            Assert.That(play.Skipped[0], Is.True, "The measure before is not played.");
            Assert.That(play.Skipped[1], Is.False, "The bar's own note is.");
            Assert.That(play.Hit(false, 2 + offset), Is.EqualTo(Judgment.Good));
            play.Advance(3, false);
            Assert.That(play.Bad, Is.Zero);
        }

        [TestCase(-0.2)] [TestCase(0.2)]
        public void PracticePreservesBAndLongNotesUseTheShiftedWindow(double offset)
        {
            var chart = TjaParser.Parse("BPM:120\nCOURSE:Oni\nLEVEL:1\nBALLOON:10\n#START\n0078,\n0010,\n#END");
            var play = PlaySession.PracticeAt(chart, 1, new PlaySession(chart, offset));
            Assert.That(play.JudgeOffset, Is.EqualTo(offset));
            Assert.That(play.Hit(false, 1 + offset - .001), Is.EqualTo(Judgment.None));
            Assert.That(play.Hit(false, 1 + offset), Is.EqualTo(Judgment.Roll));
            Assert.That(play.Hit(false, 1.5 + offset), Is.EqualTo(Judgment.Roll));
            Assert.That(play.Hit(false, 1.5 + offset + .001), Is.EqualTo(Judgment.None));
            Assert.That(play.Hit(false, 3 + offset), Is.EqualTo(Judgment.Good));
        }
    }
}
