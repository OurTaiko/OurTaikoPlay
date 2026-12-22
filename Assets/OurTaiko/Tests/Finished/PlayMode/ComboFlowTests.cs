using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    public sealed class ComboFlowTests
    {
        [TestCase(49, 0)]
        [TestCase(50, 1)]
        [TestCase(99, 1)]
        [TestCase(100, 2)]
        [TestCase(1019, 11)]
        public void OnlyReachableComboVoicesArePrepared(int maximum, int count)
            => Assert.That(ComboAnnounceView.VoiceCount(maximum), Is.EqualTo(count));

        [UnityTest, Category("SpriteRendering")]
        public IEnumerator ComboShowsFromTenWithWhiteSilverAndGoldDigitsAndAnnouncesFiftyAndEachHundred()
        {
            var song = ScriptableObject.CreateInstance<SongDefinition>();
            song.chart = new TextAsset("TITLE:Combo\nBPM:120\nCOURSE:Oni\nLEVEL:5\n#START\n"
                + string.Concat(Enumerable.Repeat("1111111111111111,\n", 14)) + "#END");
            try
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                yield return null;
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene);
                yield return null;
                yield return TestPlay.Open(song, autoPlay: true);
                yield return WaitForScene(SceneSwitcher.GameScene);
                var play = Object.FindAnyObjectByType<PlayScene>();
                if (!play.IsPaused) play.TogglePause();
                play.pausePanel.SetActive(false);
                var combo = play.firstLane.combo;
                var lane = combo.transform.parent;
                Assert.That(combo.gameObject.activeSelf, Is.False, "The saved preview is hidden at start.");
                var announce = play.firstLane.comboAnnounce;
                Assert.That(announce.IsShowing, Is.False, "The saved announce preview is hidden at start.");
                // Drawn over the soul gauge (draw_overlays), aligned with the lane.
                Assert.That(announce.transform.GetSiblingIndex(), Is.GreaterThan(play.firstLane.soulGauge.transform.GetSiblingIndex()));
                Assert.That(((RectTransform)announce.transform).anchoredPosition, Is.EqualTo(((RectTransform)play.firstLane.noteLayer.parent.parent).anchoredPosition));

                // Centred on the drum: combo_ja at (320, 136) and the digit row's centre at x 401.
                var drum = (RectTransform)lane.Find("Drum");
                float drumCentre = drum.anchoredPosition.x + drum.sizeDelta.x / 2;
                var caption = combo.captionImage.rectTransform;
                Assert.That(((RectTransform)combo.transform).anchoredPosition + caption.anchoredPosition - new Vector2(80, -20),
                    Is.EqualTo(new Vector2(320, -136)));
                Assert.That(Mathf.Abs(320 + 80 - drumCentre), Is.LessThan(1));

                var session = play.Session;
                int hit = 0;
                void HitTo(int count) { while (hit < count) session.Hit(false, session.Chart.Notes[hit++].Time); }

                HitTo(9);
                Assert.That(combo.gameObject.activeSelf, Is.False, "9 combo stays hidden.");
                HitTo(10);
                Assert.That(combo.gameObject.activeSelf, Is.True);
                Assert.That(combo.Text, Is.EqualTo("10"));
                Assert.That(combo.Digit(0).sprite, Is.SameAs(combo.whiteDigits[1]));
                Assert.That(combo.captionImage.sprite, Is.SameAs(combo.caption));
                Assert.That(combo.glimmer.gameObject.activeSelf, Is.False);
                Assert.That(combo.Stretch, Is.GreaterThan(0), "A combo change restarts the stretch.");
                // Two digits 52 apart, centred on the row: lefts at -58 and -6, tops raised by the stretch.
                Assert.That(combo.Digit(0).rectTransform.anchoredPosition.x, Is.EqualTo(-58).Within(0.01f));
                Assert.That(combo.Digit(1).rectTransform.anchoredPosition.x, Is.EqualTo(-6).Within(0.01f));
                var digit = combo.Digit(0).rectTransform;
                Assert.That(digit.sizeDelta.y * digit.localScale.y, Is.EqualTo(80 + combo.Stretch).Within(0.001f));
                TestCapture.Capture("Combo10.png");

                HitTo(49);
                Assert.That(combo.Digit(0).sprite, Is.SameAs(combo.whiteDigits[4]));
                Assert.That(announce.IsShowing, Is.False);
                HitTo(50);
                Assert.That(announce.IsShowing, Is.True);
                Assert.That(announce.Combo, Is.EqualTo(50));
                Assert.That(announce.voices.Length, Is.EqualTo(51));
                Assert.That(announce.voices[0].name, Is.EqualTo("50_1p"));
                Assert.That(announce.Announce(50, play.SongTime), Is.SameAs(announce.voices[0]));
                Assert.That(announce.number.GetComponentsInChildren<UnityEngine.UI.Image>().Where(i => i != announce.text)
                    .Select(i => i.sprite), Is.EqualTo(new[] { announce.digits[5], announce.digits[0] }));
                Assert.That(combo.Digit(0).sprite, Is.SameAs(combo.silverDigits[5]));
                Assert.That(combo.captionImage.sprite, Is.SameAs(combo.caption));
                Assert.That(combo.glimmer.gameObject.activeSelf, Is.False);
                TestCapture.Capture("Combo50.png");
                announce.ShowTime(play.SongTime + 1.8);
                Assert.That(announce.IsShowing, Is.False);

                HitTo(99);
                Assert.That(announce.IsShowing, Is.False);
                HitTo(100);
                Assert.That(announce.IsShowing, Is.True);
                Assert.That(announce.Combo, Is.EqualTo(100));
                Assert.That(announce.voices[1].name, Is.EqualTo("100_1p"));
                Assert.That(announce.voices[50].name, Is.EqualTo("5000_1p"));
                Assert.That(announce.Announce(100, play.SongTime), Is.SameAs(announce.voices[1]));
                // ComboAnnounce: 100 ms fade in, hold to 1666.67 ms, 100 ms fade out.
                double t0 = play.SongTime;
                var group = announce.GetComponent<CanvasGroup>();
                foreach (var (dt, alpha) in new[] { (0.05, 0.5f), (1.0, 1f), (1.71667, 0.5f) })
                {
                    announce.ShowTime(t0 + dt);
                    Assert.That(group.alpha, Is.EqualTo(alpha).Within(0.01f), $"{dt} s");
                }
                announce.ShowTime(t0 + 0.5);
                TestCapture.Capture("ComboAnnounce100.png");
                announce.ShowTime(t0 + 1.8);
                Assert.That(announce.IsShowing, Is.False, "Gone after 1766.67 ms.");

                HitTo(101);
                Assert.That(combo.Text, Is.EqualTo("101"));
                Assert.That(Enumerable.Range(0, 3).Select(i => combo.Digit(i).sprite),
                    Is.EqualTo(new[] { combo.goldDigits[1], combo.goldDigits[0], combo.goldDigits[1] }));
                Assert.That(combo.captionImage.sprite, Is.SameAs(combo.goldCaption));
                Assert.That(combo.glimmer.gameObject.activeSelf, Is.True);
                combo.ShowTime(0.05);
                TestCapture.Capture("Combo101.png");

                HitTo(200);
                Assert.That(announce.IsShowing && announce.Combo == 200, Is.True);
                Assert.That(announce.number.GetComponentsInChildren<UnityEngine.UI.Image>().Where(i => i != announce.text)
                    .Select(i => i.sprite), Is.EqualTo(new[] { announce.digits[2], announce.digits[0], announce.digits[0] }));

                // A missed note breaks the combo and hides it again.
                Assert.That(announce.Announce(5000, play.SongTime), Is.SameAs(announce.voices[50]));
                Assert.That(announce.Announce(5100, play.SongTime), Is.Null);
                session.Advance(session.Chart.Notes[hit].Time + 0.5, false);
                Assert.That(session.Combo, Is.Zero);
                Assert.That(combo.gameObject.activeSelf, Is.False);
            }
            finally
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                Object.Destroy(song.chart); Object.Destroy(song);
            }
        }

        static IEnumerator WaitForScene(string scene)
        {
            float deadline = Time.realtimeSinceStartup + 20;
            do { yield return null; Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline)); }
            while (SceneSwitcher.Instance.IsSwitching || SceneManager.GetActiveScene().name != scene);
            yield return null;
        }
    }
}
