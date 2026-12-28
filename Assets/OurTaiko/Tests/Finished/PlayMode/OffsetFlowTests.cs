using System;
using System.Collections;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OurTaiko.Tests
{
    public sealed class OffsetFlowTests
    {
        [UnityTest, Category("SpriteRendering")] public IEnumerator SinglePlayPositiveOffsets() => CheckPlay(false, 120, 200, 0);
        [UnityTest, Category("SpriteRendering")] public IEnumerator PracticeNegativeOffsets() => CheckPlay(true, -120, -200, 50);

        static IEnumerator CheckPlay(bool practice, int a, int b, int visual)
        {
            SettingManager.EnsureInstance().UseUnsaved(new GameSettings
                { play = new PlaySettings { audioOffsetMs = a, judgeOffsetMs = b, inputDelayMs = 0 } });
            var song = ScriptableObject.CreateInstance<SongDefinition>();
            song.chart = new TextAsset("TITLE:A B offset\nBPM:120\nCOURSE:Oni\nLEVEL:1\n#START\n0010,\n0010,\n1000,\n#END");
            song.visualOffsetMs = visual;
            song.music = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/OurTaiko/DefaultSkin/Sounds/entry/bgm.ogg");
            try
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                yield return null;
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene); yield return null;
                var switcher = SceneSwitcher.Instance; switcher.PracticeMode = practice;
                yield return TestPlay.Open(song, "Oni", false);
                yield return Wait(() => !switcher.IsInputBlocked && SceneManager.GetActiveScene().name == switcher.SelectedPlayScene);
                var play = Object.FindAnyObjectByType<PlayScene>();
                yield return Wait(() => play.Session != null && (!practice || play.Practice?.Progress != null));
                yield return null;
                Assert.That(play.Session.JudgeOffset, Is.EqualTo(b / 1000.0));
                if (practice)
                {
                    Assert.That(play.BarRoot(0).anchoredPosition.x, Is.EqualTo(120).Within(.1));
                    Assert.That(play.SongTime, Is.EqualTo((a + visual) / 1000.0).Within(1e-6), "B must not move the bar cursor or audio seek.");
                    play.Practice.MoveMeasure(1); yield return Scrolled(play);
                    Assert.That(play.BarRoot(1).anchoredPosition.x, Is.EqualTo(120).Within(.1));
                    Assert.That(play.SongTime, Is.EqualTo(2 + (a + visual) / 1000.0).Within(1e-6));
                    play.Practice.MoveMeasure(-1); yield return Scrolled(play);
                    play.Practice.StepSpeed(-1); play.Practice.StepSpeed(-1);
                    yield return TestPlay.StartPracticeAttempt(play);
                    Assert.That(play.Practice.Progress.Speed, Is.EqualTo(.8));
                }
                // A and B are real milliseconds: in chart time they shrink with the practice speed.
                double rate = practice ? .8 : 1, audio = a / 1000.0 * rate, judge = b / 1000.0 * rate, drawnLate = visual / 1000.0 * rate;
                Assert.That(play.Session.JudgeOffset, Is.EqualTo(judge).Within(1e-12));
                double hitAt = 1 + audio + judge;
                yield return Wait(() => play.SongTime >= hitAt);
                Assert.That(play.SongTime - hitAt, Is.LessThan(PlaySession.GoodWindow * rate));
                double songTime = play.SongTime;
                Assert.That(play.music.IsAudioPlaying(), Is.True);
                Assert.That(play.music.AudioPosition(), Is.EqualTo(songTime).Within(.15), "A/B must not desynchronize the music clock.");
                // Judging and drawing use the play clock's whole millisecond.
                Assert.That(play.RenderedTime, Is.EqualTo(TjaTime.Truncate(songTime - audio) - drawnLate).Within(1e-6), "A moves notes; B leaves visual time unchanged.");
                Assert.That(play.Session.Bad, Is.Zero, "A delayed window must not time out early.");
                play.Hit(false, false);
                Assert.That(play.Session.Good, Is.EqualTo(1));
                Assert.That(play.Record.Inputs[0].Ms, Is.EqualTo(TjaTime.Ms(songTime - audio) - judge * 1000).Within(1e-6));
                Assert.That(play.Record.AudioOffsetMs, Is.EqualTo(a + b));
                Assert.That(play.Record.VisualOffsetMs, Is.EqualTo(visual - b));
                Assert.That(play.firstLane.hitFace.IsPlaying, Is.True);
                if (practice)
                {
                    play.TogglePause(); yield return null;
                    Assert.That(play.Session.Good, Is.EqualTo(1), "The stopped attempt keeps its judgments until the next one starts.");
                    Assert.That(play.Lane1.Shown.Good, Is.Zero);
                    Assert.That(play.Lane1.Shown.JudgeOffset, Is.EqualTo(judge).Within(1e-12));
                    Assert.That(play.RenderedTime, Is.EqualTo(songTime - audio - drawnLate).Within(.05));
                    // Which notes an attempt has is the chart's alone: the one on its first bar line is played.
                    yield return null;
                    play.Practice.MoveMeasure(1); play.Practice.MoveMeasure(1); yield return Scrolled(play);
                    Assert.That(play.Practice.Progress.Target, Is.EqualTo(4));
                    yield return TestPlay.StartPracticeAttempt(play);
                    Assert.That(play.Session.Skipped, Is.EqualTo(new[] { true, true, false }));
                }
            }
            finally
            {
                var play = Object.FindAnyObjectByType<PlayScene>();
                if (play != null) Object.Destroy(play.gameObject);
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                Object.Destroy(song.chart); Object.Destroy(song);
                SettingManager.EnsureInstance().UseUnsaved(new GameSettings());
            }
        }

        /// <summary>
        /// The automatic offset: the loading scene measures the song, here TEST PULSE with its chart
        /// started 25 ms after the music, and the play moves the chart by what it measured, on top of A.
        /// </summary>
        [UnityTest] public IEnumerator AutoOffsetMovesTheChartByWhatTheLoadingMeasured()
        {
            SettingManager.EnsureInstance().UseUnsaved(new GameSettings
                { play = new PlaySettings { audioOffsetMs = 7, autoOffset = true, inputDelayMs = 0 } });
            TestSongs.Install();
            try
            {
                string path = TestSongs.ChartPath(TestSongs.TestPulse);
                string text = File.ReadAllText(path);
                var offset = new Regex(@"^OFFSET:0\r?$", RegexOptions.Multiline);
                Assert.That(offset.IsMatch(text), Is.True, "TEST PULSE's notes sit on its pulses at OFFSET:0.");
                File.WriteAllText(path, offset.Replace(text, "OFFSET:-0.025"));
                LocalSongLibrary.Instance.Refresh();
                var song = TestSongs.Load(TestSongs.TestPulse);
                song.SetPreparedAudio(null);
                song.measuredOffsetMs = 123;
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                yield return null;
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene); yield return null;
                var switcher = SceneSwitcher.Instance;
                Assert.That(switcher.Play(new PlayRequest(song)), Is.True);
                yield return Wait(() => !switcher.IsInputBlocked && SceneManager.GetActiveScene().name == switcher.SelectedPlayScene);
                var play = Object.FindAnyObjectByType<PlayScene>();
                yield return Wait(() => play.Session != null);
                Assert.That(song.measuredOffsetMs, Is.EqualTo(-25).Within(2), "The chart moves 25 ms earlier, onto the music.");
                Assert.That(play.Record.AudioOffsetMs, Is.EqualTo((int)Math.Round(song.measuredOffsetMs + 7)), "A replay keeps the whole offset.");
            }
            finally
            {
                var play = Object.FindAnyObjectByType<PlayScene>();
                if (play != null) Object.Destroy(play.gameObject);
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                // A fresh copy of the test songs, as the assembly's set-up leaves them: the chart was rewritten.
                TestSongs.Install();
                SettingManager.EnsureInstance().UseUnsaved(new GameSettings());
            }
        }

        /// <summary>The practice lane has scrolled to the measure it was moved to, and has been drawn there.</summary>
        static IEnumerator Scrolled(PlayScene play)
        {
            yield return Waits.Until(() => !play.Practice.Progress.Scrolling, "The lane did not finish scrolling.");
            yield return null;
        }

        static IEnumerator Wait(Func<bool> condition)
        {
            double end = Time.realtimeSinceStartupAsDouble + 25;
            while (!condition()) { Assert.That(Time.realtimeSinceStartupAsDouble, Is.LessThan(end)); yield return null; }
        }
    }
}
