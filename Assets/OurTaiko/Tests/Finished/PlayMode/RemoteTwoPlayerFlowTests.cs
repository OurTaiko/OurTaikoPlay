using System.Collections;
using System.Linq;
using NUnit.Framework;
using OurTaiko.Remote;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    /// <summary>
    /// Remote two-player play against the trial's made-up partner: loaded as any song, 1P above and 2P below
    /// wherever this machine's player sits; the partner's strikes show later and are not heard; the play leaves
    /// only the player's own result.
    /// </summary>
    public sealed class RemoteTwoPlayerFlowTests
    {
        /// <summary>BPM 240: a measure is a second. Notes, two rolls in a row, a balloon, a kusudama (shown as a balloon) and a last note.</summary>
        const string Tja = "TITLE:Remote\nBPM:240\nOFFSET:-1\nCOURSE:Oni\nLEVEL:3\nBALLOON:5,6\n#START\n1020,\n3111,\n5000000850000008,\n1000,\n7000000000080000,\n"
            + "0,\n9000000000000008,\n0,\n1121,\n1000,\n#END\n";

        Keyboard keyboard;
        InputSettings.BackgroundBehavior originalBackground;
        InputSettings.EditorInputBehaviorInPlayMode originalEditorBehavior;
        PlayOptions originalFirst;
        GameSettings saved;
        SongDefinition song;
        double clock;

        [SetUp]
        public void SetUp()
        {
            var input = InputSystem.settings;
            originalBackground = input.backgroundBehavior;
            originalEditorBehavior = input.editorInputBehaviorInPlayMode;
            input.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            input.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            keyboard = InputSystem.AddDevice<Keyboard>("RemoteKeyboard");
            keyboard.MakeCurrent();
            clock = InputState.currentTime;
            originalFirst = PlayOptions.Shared;
            PlayOptions.Shared = new PlayOptions();
            saved = SettingManager.EnsureInstance().Settings.Clone();
            var settings = new GameSettings();
            settings.play.judgeOffsetMs = 20;
            SettingManager.EnsureInstance().UseUnsaved(settings);
            StageLibrary.UseFolder(System.IO.Path.Combine(Application.temporaryCachePath, "remote-stage-none"));
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            var previous = SceneManager.GetActiveScene();
            SceneManager.SetActiveScene(SceneManager.CreateScene("RemoteTearDown"));
            yield return SceneManager.UnloadSceneAsync(previous);
            SceneSwitcher.EnsureInstance().SetSeats(Side.P1);
            SettingManager.EnsureInstance().UseUnsaved(saved);
            PlayOptions.Shared = originalFirst;
            StageLibrary.Forget();
            if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
            InputSystem.settings.backgroundBehavior = originalBackground;
            InputSystem.settings.editorInputBehaviorInPlayMode = originalEditorBehavior;
            if (song != null) { Object.Destroy(song.chart); Object.Destroy(song); song = null; }
        }

        IEnumerator Press(Key key)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(key), clock += 0.001);
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(), clock += 0.001);
            yield return null;
        }

        PlayScene play;
        RemoteTrialLink link;

        /// <summary>From the song select through the loading scene onto the lanes, up to the start both agreed.</summary>
        IEnumerator Open(RemoteTrialOptions options)
        {
            var switcher = SceneSwitcher.EnsureInstance();
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene);
            yield return null;
            song = ScriptableObject.CreateInstance<SongDefinition>();
            song.chart = new TextAsset(Tja);
            song.course = "Oni";
            var match = RemoteTrial.Match(song, options);
            link = (RemoteTrialLink)match.Link;
            switcher.Play(PlayRequest.RemoteRound(song, match));
            yield return Waits.Until(() => SceneManager.GetActiveScene().name == SceneSwitcher.DoublePlayScene && !switcher.IsInputBlocked, "The play did not open.", 40);
            play = Object.FindAnyObjectByType<PlayScene>();
            yield return Waits.Until(() => link.SongZeroAt.HasValue && !play.Remote.IsWaiting, "The play did not start.");
            Assert.That(play.Remote, Is.Not.Null);
        }

        [UnityTest]
        public IEnumerator TheSecondSeatPlaysBelowWithThePartnerLateAndSilent()
        {
            yield return Open(new RemoteTrialOptions { seat = 1, overlay = false, seed = 3 });
            var remote = play.RemotePair;
            PlayerLane own = remote.Own, partner = remote.Partner;
            var notes = partner.Session.Chart.Notes;

            Assert.That(own.Views, Is.SameAs(play.secondLane));
            Assert.That(partner.Views, Is.SameAs(play.firstLane));
            Assert.That(own.Account, Is.EqualTo(0), "Their own account and drum, whichever seat they play.");
            var ball = own.Session.Chart.Notes.Last(n => n.IsLong);
            int struck = 0;
            // The own drum is struck three times on that balloon only: anything else heard would be the partner's.
            var effects = play.hitAudio.GetComponent<AudioBus>();
            int heard = effects != null ? effects.EffectPlays : 0;
            while (!play.IsFinished)
            {
                yield return null;
                double t = own.RenderedTime;
                if (play.IsFinished || double.IsInfinity(t)) break;
                Assert.That(partner.RenderedTime, Is.EqualTo(t), "Both lanes are drawn at one time.");
                Assert.That(remote.Playout.JudgedTo, Is.LessThanOrEqualTo(t - link.FeedbackDelay + 1e-9));
                if (struck < 3 && t > ball.Time + 0.1 * (struck + 1)) { own.Hit(false, struck % 2 == 0); struck++; }
            }
            if (effects != null) Assert.That(effects.EffectPlays, Is.EqualTo(heard + own.DrumSounds), "The partner is not heard.");
            Assert.That(partner.DrumSounds, Is.Zero);
            // Their combo voice, their notes and their drum left nothing on the player's lane.
            Assert.That((own.Session.Good + own.Session.Ok, own.Session.Rolls), Is.EqualTo((0, 3)));
            Assert.That((own.Record.Inputs.Count, own.DrumSounds), Is.EqualTo((3, 3)));

            Assert.That(link.FinishedWith, Is.SameAs(own.Result));
            Assert.That(link.ReportedMs, Is.GreaterThan(notes[^1].Time * 1000));
            var switcher = SceneSwitcher.Instance;
            yield return Waits.Until(() => SceneManager.GetActiveScene().name == SceneSwitcher.ResultScene && !switcher.IsInputBlocked, "No result.", 40);
            var outcome = switcher.RemoteOutcome;
            Assert.That(outcome.Own, Is.SameAs(link.FinishedWith));
            Assert.That(outcome.Partner, Is.SameAs(link.Expected));
            Assert.That(outcome.Recounted.Score, Is.EqualTo(link.Expected.Score));
            Assert.That(outcome.Differences(), Is.Empty);
            Assert.That(partner.Session.Score, Is.EqualTo(link.Expected.Score), "What was shown to the end is what they played.");
        }

        [UnityTest]
        public IEnumerator APartnerWhoIsCutOffIsToldAndThePlayerLeavesByTheirOwnKey()
        {
            yield return Open(new RemoteTrialOptions { overlay = false, dropAt = 2, dropSeconds = 2.5f });
            var remote = play.RemotePair;
            Assert.That(remote.Hud.Notice, Is.Empty);
            yield return Waits.Until(() => link.PartnerState == RemotePartnerState.Reconnecting, "Never cut off.", 10);
            yield return Waits.Until(() => remote.Playout.IsStarved, "The partner's lane did not wait.", 3);
            yield return null;
            Assert.That(remote.Hud.Notice, Is.EqualTo(L10n.Get("Play", "remote.reconnecting")));
            int bad = remote.Partner.Session.Bad, combo = remote.Partner.Session.Combo;
            double stopped = remote.Playout.JudgedTo;
            yield return new WaitForSecondsRealtime(1);
            TestCapture.Capture("RemoteReconnecting.png");
            Assert.That(remote.Playout.JudgedTo, Is.EqualTo(stopped));
            Assert.That((remote.Partner.Session.Bad, remote.Partner.Session.Combo), Is.EqualTo((bad, combo)), "What has not arrived is not missed.");
            Assert.That(remote.Own.RenderedTime, Is.GreaterThan(stopped + 1), "The player's own play goes on.");
            yield return Waits.Until(() => link.PartnerState == RemotePartnerState.Playing, "Never back.", 6);
            yield return Waits.Until(() => !remote.Playout.Silent && remote.Playout.JudgedTo > stopped + 2, "Not caught up.", 3);
            yield return null;
            Assert.That(remote.Hud.Notice, Is.Empty);

            // No pause: Back asks once, and the second press leaves.
            yield return Press(Key.Escape);
            Assert.That(play.IsPaused, Is.False);
            Assert.That(link.HasLeft, Is.False);
            TestCapture.Capture("RemoteLeaveAsked.png");
            yield return Press(Key.Escape);
            Assert.That(link.HasLeft, Is.True);
            var switcher = SceneSwitcher.Instance;
            yield return Waits.Until(() => SceneManager.GetActiveScene().name != SceneSwitcher.DoublePlayScene && !switcher.IsInputBlocked, "Did not leave.", 20);
        }
    }
}
