using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OurTaiko.Remote;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OurTaiko.Tests
{
    /// <summary>
    /// Remote two-player play against the trial's made-up partner: loaded as any song, 1P above and 2P below
    /// wherever this machine's player sits; the partner's notes fade before the circle, their strikes show later
    /// and are not heard; the play leaves only the player's own result.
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

        static float Alpha(RectTransform root) => root.GetComponentInChildren<LaneSprite>().color.a;
        static float ScreenY(Component view) => view.transform.position.y;

        [UnityTest]
        public IEnumerator EachSeatSeesTheSamePlayWithThePartnerFadingOutAndSilent([Values(0, 1)] int seat)
        {
            yield return Open(new RemoteTrialOptions { seat = seat, overlay = false, seed = 3 });
            var remote = play.RemotePair;
            PlayerLane own = remote.Own, partner = remote.Partner;
            var notes = partner.Session.Chart.Notes;
            string view = (seat + 1) + "P";

            Assert.That(own.Views, Is.SameAs(seat == 0 ? play.firstLane : play.secondLane));
            Assert.That(partner.Views, Is.SameAs(seat == 0 ? play.secondLane : play.firstLane));
            Assert.That(ScreenY(play.firstLane.noteLayer), Is.GreaterThan(ScreenY(play.secondLane.noteLayer)));
            Assert.That(own.Account, Is.EqualTo(0), "Their own account and drum, whichever seat they play.");
            Assert.That(Object.FindObjectsByType<NameplateView>().Single(p => p.seat == 1 - seat).Info.name, Is.EqualTo("Trial"));
            Assert.That(play.pauseButton.gameObject.activeInHierarchy, Is.False);
            var ball = own.Session.Chart.Notes.Last(n => n.IsLong);
            int ballIndex = own.Session.Chart.Notes.IndexOf(ball), struck = 0;
            foreach (var lane in new[] { own, partner })
            {
                Assert.That(lane.Session.Chart.Notes[ballIndex].Kind, Is.EqualTo(NoteKind.Kusudama), "The chart keeps it.");
                Assert.That(lane.Session.KindOf(ballIndex), Is.EqualTo(NoteKind.Balloon));
            }

            // The own drum is struck three times on that balloon only: anything else heard would be the partner's.
            var effects = play.hitAudio.GetComponent<AudioBus>();
            int heard = effects != null ? effects.EffectPlays : 0;
            var gone = new double[notes.Count];
            var halfway = new HashSet<int>();
            var faces = new List<double>();
            bool facePlayed = false, sawArc = false, sawRoll = false, sawBalloon = false, sawBall = false, sawBallNote = false, sawBallText = false, sawEmptyCircle = false;
            var shot = new HashSet<string>();
            void Shoot(string name) { if (shot.Add(name)) TestCapture.Capture("Remote" + view + name + ".png"); }
            while (!play.IsFinished)
            {
                yield return null;
                double t = own.RenderedTime;
                if (play.IsFinished || double.IsInfinity(t)) break;
                Assert.That(partner.RenderedTime, Is.EqualTo(t), "Both lanes are drawn at one time.");
                Assert.That(remote.Playout.JudgedTo, Is.LessThanOrEqualTo(t - link.FeedbackDelay + 1e-9));
                for (int i = 0; i < notes.Count; i++)
                {
                    var (theirs, ours) = (partner.NoteRoot(i), own.NoteRoot(i));
                    if (ours != null) Assert.That(Alpha(ours), Is.EqualTo(1), "The own notes do not fade.");
                    if (theirs != null && ours != null) Assert.That(theirs.anchoredPosition, Is.EqualTo(ours.anchoredPosition), $"Note {i} at {t}");
                    if (i == ballIndex)
                        foreach (var lane in new[] { own, partner })
                        {
                            if (lane.NoteRoot(i) != null) { sawBallNote = true; Assert.That((lane.NoteRoot(i).name, lane.NoteRoot(i).Find("BalloonTail") != null), Is.EqualTo(("Balloon", true))); }
                            if (lane.MojiRoot(i) != null) { sawBallText = true; Assert.That(lane.MojiRoot(i).GetComponentInChildren<LaneSprite>().sprite, Is.SameAs(play.mojiSprites[NoteMoji.Balloon])); }
                        }
                    if (notes[i].IsLong) { if (theirs != null) Assert.That(Alpha(theirs), Is.EqualTo(1)); continue; }
                    if (theirs == null) { if (t >= notes[i].Time && gone[i] == 0) gone[i] = t; continue; }
                    Assert.That(gone[i], Is.Zero, $"Note {i} came back at {t}.");
                    // By its distance from the judge circle, (120, 110) in the lane, and gone on it.
                    float share = t >= notes[i].Time ? 0 : Mathf.Min(1, Vector2.Distance(theirs.anchoredPosition, new Vector2(120, -110)) / 140);
                    float fade = Mathf.Pow(share, 1.8f);
                    Assert.That(Alpha(theirs), Is.EqualTo(fade).Within(1e-4), $"Note {i} at {t}");
                    if (fade < 1) halfway.Add(i);
                    if (i == 0 && fade < 0.65f) Shoot("1Fading");
                }
                bool face = partner.Views.hitFace.IsPlaying;
                if (face && !facePlayed) faces.Add(t);
                facePlayed = face;
                if (!face && t > notes[0].Time + 0.08 && t < notes[0].Time + 0.2) { sawEmptyCircle = true; Shoot("2EmptyCircle"); }
                if (faces.Count == 1 && partner.Views.noteArcs.ActiveCount > 0 && t > faces[0] + 0.03) { sawArc = true; Shoot("3Struck"); }
                var second = notes.Where(n => n.IsDrumroll).ElementAt(1);
                if (partner.Views.drumrollCounter.IsVisible && t > second.Time + 0.3) { sawRoll = true; Shoot("4Rolls"); }
                var balloon = notes.First(n => n.Kind == NoteKind.Balloon);
                if (t > balloon.Time + 0.02 && t < balloon.Time + 0.12) Shoot("5BalloonWaits");
                if (partner.Views.balloonCounter.IsVisible && !partner.Views.balloonCounter.IsPopped && t > balloon.Time + 0.45) { sawBalloon = true; Shoot("6Balloon"); }
                // The kusudama is a balloon on each lane, with its own count.
                Assert.That(play.kusudama.IsShowing, Is.False, "No ball, whoever hits.");
                if (struck < 3 && t > ball.Time + 0.1 * (struck + 1)) { own.Hit(false, struck % 2 == 0); struck++; }
                var (mine, other) = (own.Views.balloonCounter, partner.Views.balloonCounter);
                if (mine.NoteIndex == ballIndex && other.NoteIndex == ballIndex && struck == 3 && !other.IsPopped)
                {
                    sawBall = true;
                    Assert.That(mine.Remaining, Is.EqualTo(ball.BalloonHits - 3));
                    Assert.That(other.Remaining, Is.EqualTo(ball.BalloonHits - partner.Session.LongHits[ballIndex]));
                    Shoot("7Kusudama");
                }
                if (t > notes[^1].Time + 0.05) Shoot("8LastNote");
            }
            Assert.That(halfway.Count, Is.GreaterThan(notes.Count / 3), "Notes were seen on their way out.");
            Assert.That(sawEmptyCircle && sawArc && sawRoll && sawBalloon && sawBall, Is.True, $"circle {sawEmptyCircle} arc {sawArc} roll {sawRoll} balloon {sawBalloon} ball {sawBall}");
            Assert.That((sawBallNote, sawBallText), Is.EqualTo((true, true)));
            Assert.That(faces.Count, Is.GreaterThan(3));
            Assert.That(faces[0], Is.GreaterThan(notes[0].Time + link.FeedbackDelay - 0.08), "The hit is shown when it is judged here.");
            if (effects != null) Assert.That(effects.EffectPlays, Is.EqualTo(heard + own.DrumSounds), "The partner is not heard.");
            Assert.That(partner.DrumSounds, Is.Zero);
            // Their combo voice, their notes and their drum left nothing on the player's lane.
            Assert.That((own.Session.Good + own.Session.Ok, own.Session.Rolls), Is.EqualTo((0, 3)));
            Assert.That((own.Record.Inputs.Count, own.DrumSounds), Is.EqualTo((3, 3)));

            Assert.That(link.FinishedWith, Is.SameAs(own.Result));
            Assert.That(link.ReportedMs, Is.GreaterThan(notes[^1].Time * 1000));
            Shoot("9Ending");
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
            Assert.That(remote.Partner.Views.scoreCounter.Text, Is.EqualTo(remote.Partner.Session.Score.ToString()), "The lane shows how the play stands.");

            // No pause: Back asks once, and the second press leaves.
            yield return Press(Key.Escape);
            Assert.That(play.IsPaused, Is.False);
            Assert.That(link.HasLeft, Is.False);
            TestCapture.Capture("RemoteLeaveAsked.png");
            yield return Press(Key.Escape);
            Assert.That(link.HasLeft, Is.True);
            var switcher = SceneSwitcher.Instance;
            yield return Waits.Until(() => SceneManager.GetActiveScene().name != SceneSwitcher.DoublePlayScene && !switcher.IsInputBlocked, "Did not leave.", 20);

            // The same song is loaded again, as after a round given up: with the new round's seed, not on the old backdrop.
            Assert.That(switcher.PreparedStage(song), Is.Not.Null);
            var again = RemoteTrial.Match(song, new RemoteTrialOptions { overlay = false });
            again.StageSeed = 72;
            Assert.That(switcher.Play(PlayRequest.RemoteRound(song, again)), Is.True);
            Assert.That(switcher.PreparedStage(song), Is.Null);
            yield return Waits.Until(() => SceneManager.GetActiveScene().name == SceneSwitcher.DoublePlayScene && !switcher.IsInputBlocked, "The next play did not open.", 40);
            Assert.That(switcher.PreparedStage(song), Is.EqualTo(StageLibrary.ChooseHere(new string[0], StageMode.Double, StageDraw.Of(72))));
        }
    }
}
