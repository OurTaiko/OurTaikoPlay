using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    public sealed class HitFaceFlowTests
    {
        [UnityTest]
        public IEnumerator FaceAppearsOnlyForGoodAndOk()
        {
            var song = ScriptableObject.CreateInstance<SongDefinition>();
            // Dons at 0 and 0.5 s, big don at 1 s; roll 2–3 s; don at 4 s.
            song.chart = new TextAsset("TITLE:Hit Face\nBPM:120\nCOURSE:Oni\nLEVEL:1\n#START\n11\n#GOGOSTART\n30,\n5080,\n#GOGOEND\n1000,\n#END");
            try
            {
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene); yield return null;
                yield return TestPlay.Open(song);
                float deadline = Time.realtimeSinceStartup + 20;
                do { yield return null; Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline)); }
                while (SceneSwitcher.Instance.IsInputBlocked || SceneManager.GetActiveScene().name != SceneSwitcher.GameScene);
                yield return null;
                var play = Object.FindAnyObjectByType<PlayScene>();
                // The pause is refused until the song clock has started; the frozen clock is the session's time base.
                while (!play.IsPaused) { play.TogglePause(); Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline)); yield return null; }
                play.pausePanel.SetActive(false);
                var face = play.firstLane.hitFace;
                var ring = play.firstLane.hitRing;
                Assert.That(face.image.enabled || ring.image.enabled, Is.False);

                // The session is driven directly; the views are timed from the frozen chart clock
                // (the song clock less the audio offset, at a whole millisecond).
                double now = TjaTime.Truncate(play.SongTime - (song.audioOffsetMs + song.measuredOffsetMs + (double)SettingManager.EnsureInstance().Settings.play.audioOffsetMs) / 1000);

                // A timed-out note is 不可 and draws no face.
                play.Session.Advance(0.2, false);
                Assert.That(play.Session.Missed[0], Is.True);
                face.ShowTime(now);
                ring.ShowTime(now);
                Assert.That(face.IsPlaying || face.image.enabled || ring.IsPlaying, Is.False, "A miss must not show the face or ring.");

                // A hit judged 不可 draws no face either.
                Assert.That(play.Session.Hit(false, 0.6), Is.EqualTo(Judgment.Bad));
                face.ShowTime(now);
                ring.ShowTime(now);
                Assert.That(face.IsPlaying || face.image.enabled || ring.IsPlaying || ring.image.enabled, Is.False, "不可 must not show the face or ring.");

                // 良 on a big note uses the big face and follows animation 77.
                Assert.That(play.Session.Hit(false, 1.0), Is.EqualTo(Judgment.Good));
                face.ShowTime(now + 0.1);
                Assert.That(face.image.enabled, Is.True);
                Assert.That(face.image.sprite, Is.SameAs(face.goodBig));
                Assert.That(face.image.color.a, Is.EqualTo(1 - .1 / .2833).Within(0.001));
                ring.ShowTime(now + 0.1);
                Assert.That(ring.image.enabled, Is.True);
                Assert.That(ring.image.sprite.name, Does.Match("^HitRing_outer_good_big\\d+$"), "The big 良 ring, whichever frame of it.");
                Assert.That(ring.image.color.a, Is.EqualTo(1).Within(0.001));
                var gogo = play.firstLane.gogo;
                Assert.That(gogo.explosions, Has.Length.EqualTo(6));
                for (int i = 0; i < gogo.explosions.Length; i++)
                {
                    // The two outer pairs lean inward. Horizontal sprite mirroring must not flip the tilt.
                    var jet = gogo.explosions[i].rectTransform;
                    float tilt = Vector3.SignedAngle(Vector3.up, jet.localRotation * Vector3.up, Vector3.forward);
                    Assert.That(tilt, Is.EqualTo((i < 3 ? i - 2 : i - 3) * 5.8875f).Within(.01f));
                }
                gogo.ShowTime(play.Session, 1);
                Assert.That(gogo.fire.transform.localScale.x, Is.EqualTo(1.351f).Within(.001f));
                gogo.ShowTime(play.Session, 1.03334);
                Assert.That(gogo.fire.transform.localScale.x, Is.EqualTo(3.474f).Within(.001f));
                Assert.That(gogo.fire.color.a, Is.EqualTo(.82f).Within(.001f));
                gogo.ShowTime(play.Session, 1.2);
                Assert.That(gogo.fire.enabled && gogo.explosions[0].enabled, Is.True);
                Assert.That(gogo.fire.transform.localScale.x, Is.EqualTo(1.88f).Within(.02f));
                Assert.That(gogo.fireLoop.clip.length, Is.EqualTo(.26672f).Within(.0001f));
                Assert.That(gogo.fire.color.a, Is.EqualTo(.76f).Within(.002f));
                var text = play.firstLane.judgment;
                var pop = text.GetComponent<ClipSampler>();
                pop.Sample(.1);
                var arcs = play.firstLane.noteArcs;
                arcs.ShowTime(now + .08);
                Assert.That(arcs.VisibleSparkCount, Is.Zero);
                arcs.ShowTime(now + .1);
                Assert.That(arcs.VisibleSparkCount, Is.EqualTo(1));
                TestCapture.Capture("BigHitGogo.png", 960, 540);
                pop.Sample(5.0 / 24);
                Assert.That(text.color.a, Is.EqualTo(.5f).Within(.01f));
                ring.ShowTime(now + .2);
                Assert.That(ring.image.color.a, Is.EqualTo(.5f).Within(.01f));
                gogo.ShowTime(play.Session, 1.6);
                Assert.That(gogo.fire.transform.localScale.x, Is.EqualTo(1.351f).Within(.001f));
                Assert.That(gogo.explosions[0].enabled, Is.False);
                gogo.ShowTime(play.Session, .9);
                Assert.That(gogo.fire.enabled, Is.False);
                ring.ShowTime(now + 0.251);
                Assert.That(ring.image.enabled, Is.False, "The ring is gone after 250 ms.");
                ring.ShowTime(now + .3);
                face.ShowTime(now + .3);
                pop.Sample(.25);
                arcs.ShowTime(now + .3);
                Assert.That(arcs.VisibleSparkCount, Is.EqualTo(5));
                TestCapture.Capture("BigHitTrail.png", 960, 540);
                arcs.ShowTime(now + .55);
                Assert.That(arcs.ActiveCount, Is.Zero);
                Assert.That(arcs.VisibleSparkCount, Is.GreaterThan(0));
                arcs.ShowTime(now + .71);
                Assert.That(arcs.VisibleSparkCount, Is.Zero);
                face.ShowTime(now + 0.36);
                Assert.That(face.image.enabled, Is.False, "The face is removed after 283 ms.");

                // Roll hits draw no face.
                Assert.That(play.Session.Hit(false, 2.5), Is.EqualTo(Judgment.Roll));
                face.ShowTime(now + 0.36);
                ring.ShowTime(now + 0.36);
                Assert.That(face.IsPlaying || face.image.enabled || ring.IsPlaying || ring.image.enabled, Is.False, "Roll hits must not show the face or ring.");

                // 可 on a small note shows the small ok face.
                Assert.That(play.Session.Hit(false, 4.05), Is.EqualTo(Judgment.Ok));
                face.ShowTime(now);
                Assert.That(face.image.enabled, Is.True);
                Assert.That(face.image.sprite, Is.SameAs(face.ok));
                ring.ShowTime(now);
                Assert.That(ring.image.enabled, Is.True);
                Assert.That(ring.image.sprite.name, Does.Match("^HitRing_outer_ok\\d+$"), "The small 可 ring, whichever frame of it.");
                play.Back();
                float leavingDeadline = Time.realtimeSinceStartup + 20;
                while (SceneSwitcher.Instance.IsSwitching || SceneManager.GetActiveScene().name != SceneSwitcher.SongSelectScene)
                {
                    Assert.That(Time.realtimeSinceStartup, Is.LessThan(leavingDeadline));
                    yield return null;
                }
            }
            finally
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                Object.Destroy(song.chart); Object.Destroy(song);
            }
        }
    }
}
