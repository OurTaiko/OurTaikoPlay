using System.Collections;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    public sealed class DanSelectFlowTests
    {
        /// <summary>An intro frame with the four kanji stamped (by 157) and the doors still shut (until 182).</summary>
        const double StampedFrame = 170;

        static string DanFolder => Path.Combine(TestSongs.Root, DanCourseLoader.LocalFolder);

        [SetUp]
        public void WriteCourses()
        {
            Directory.CreateDirectory(DanFolder);
            string pulse;
            using (var sha = SHA256.Create())
                pulse = System.BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(TestSongs.ChartPath(TestSongs.TestPulse)))).Replace("-", "").ToLowerInvariant();
            File.WriteAllText(Path.Combine(DanFolder, "1 first.otdan.json"),
                "{\"format\":1,\"id\":\"local:test-1\",\"title\":\"十段\",\"color\":3,\"songs\":["
                + "{\"chart\":{\"sha256\":\"" + pulse + "\",\"course\":\"Oni\"}},"
                + "{\"chart\":{\"course\":\"Hard\"},\"title\":\"Input Calibration\",\"hidden\":true},"
                + "{\"chart\":{\"course\":\"Oni\"},\"title\":\"Branch Training\"}],"
                + "\"exams\":[{\"type\":\"gauge\",\"range\":\"more\",\"value\":[100]},"
                + "{\"type\":\"ok\",\"range\":\"less\",\"value\":[[30,15],null,[20,10]]},"
                + "{\"type\":\"bad\",\"range\":\"less\",\"value\":[9,5]},"
                + "{\"type\":\"combo\",\"range\":\"more\",\"value\":[300]}]}");
            File.WriteAllText(Path.Combine(DanFolder, "2 missing.otdan.json"),
                "{\"format\":1,\"id\":\"local:test-2\",\"title\":\"名人\",\"color\":5,\"songs\":[{\"chart\":{\"course\":\"Oni\"},\"title\":\"Nowhere\"}],"
                + "\"exams\":[{\"type\":\"gauge\",\"range\":\"more\",\"value\":[100]}]}");
            File.WriteAllText(Path.Combine(DanFolder, "3 broken.otdan.json"), "{");
        }

        [TearDown]
        public void Cleanup()
        {
            if (Directory.Exists(DanFolder)) Directory.Delete(DanFolder, true);
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
        }

        /// <summary>
        /// The plates' stacked names: the same distance between the two characters in every interface
        /// language, whose faces have line heights of their own (the Chinese face's is far shorter
        /// than the Japanese one's, and the characters used to land on top of each other).
        /// </summary>
        [UnityTest]
        public IEnumerator AStackedNameKeepsItsLinePitchInEveryLanguagesFace()
        {
            var settings = SettingManager.EnsureInstance().Settings.general;
            string saved = settings.language, shown = L10n.Language;
            var canvas = new GameObject("Canvas", typeof(Canvas));
            var text = new GameObject("Name", typeof(RectTransform)).AddComponent<TMPro.TextMeshProUGUI>();
            text.rectTransform.SetParent(canvas.transform, false);
            text.fontSize = DanPlateText.ChipFontSize;
            text.UseUiFont();
            try
            {
                var faces = new System.Collections.Generic.List<TMPro.TMP_FontAsset>();
                foreach (string language in new[] { "ja", "zh", "en" })
                {
                    settings.language = language;
                    L10n.SetLanguage(language);
                    DanPlateText.Write(text, "名人", DanPlateText.ChipLinePitch);
                    text.ForceMeshUpdate();
                    yield return null;
                    Assert.That(text.text, Is.EqualTo("名\n人"));
                    Assert.That(text.textInfo.lineCount, Is.EqualTo(2), language);
                    float pitch = text.textInfo.lineInfo[0].baseline - text.textInfo.lineInfo[1].baseline;
                    Assert.That(pitch, Is.EqualTo(DanPlateText.ChipLinePitch * DanPlateText.ChipFontSize).Within(0.5f), language + " in " + text.font.name);
                    faces.Add(text.font);
                }
                Assert.That(faces[1], Is.Not.EqualTo(faces[0]), "Chinese draws the name in its own face.");
            }
            finally
            {
                settings.language = saved;
                L10n.SetLanguage(shown);
                Object.Destroy(canvas);
            }
        }

        [UnityTest]
        public IEnumerator EntrysBoardOpensTheCourseSelectAndItsConfirmation()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene);
            yield return null;
            var entry = Object.FindAnyObjectByType<EntryScene>();
            // ストーリー only with a battle series (its content installed).
            var modes = new[] { "enso", "dan", "practice", "ghost", "multi", "story", "settings" }.Where(m => m != "story" || Battle.BattleSeriesCatalog.Any);
            Assert.That(entry.Modes.Select(m => m.Title), Is.EqualTo(modes.Select(m => L10n.Get("Menu", "entry." + m + ".title"))));
            Assert.That(entry.Modes[1].Scene, Is.EqualTo(SceneSwitcher.DanSelectScene));
            yield return WaitUntil(() => entry.Flow.CanJoin(entry.Now) && !SceneSwitcher.Instance.IsInputBlocked, 5, "Entry never took the join.");
            entry.Don();
            yield return WaitUntil(() => entry.Flow.IsModeReady(entry.Now), 3, "Entry's mode list never came up.");
            yield return new WaitForSecondsRealtime(1f);
            entry.Ka(1);
            yield return new WaitForSecondsRealtime(0.8f);
            TestCapture.Capture("EntryDanBoard.png");
            entry.Don();
            yield return WaitUntil(() => SceneManager.GetActiveScene().name == SceneSwitcher.DanSelectScene, 5, "Entry's 段位道場 never loaded the course select.");
            float loaded = Time.realtimeSinceStartup;
            yield return WaitForScene(SceneSwitcher.DanSelectScene);
            // The whole intro begins on black, so the fade over it goes at once (not 0.8 s of black
            // fading off black before the doors start).
            Assert.That(Time.realtimeSinceStartup - loaded, Is.LessThan(0.4f));

            var scene = Object.FindAnyObjectByType<DanSelectScene>();
            var view = scene.view;
            // After Entry the whole 段位道場 intro plays: the four kanji are stamped on the shut doors.
            Assert.That(scene.FullIntro, Is.True);
            Assert.That(scene.intro.IsPlaying, Is.True);
            yield return WaitUntil(() => scene.intro.kanji.Count(k => k.enabled) == 4, 5, () => $"The four kanji never stamped (intro playing {scene.intro.IsPlaying}, input blocked {SceneSwitcher.Instance.IsInputBlocked}, switching {SceneSwitcher.Instance.IsSwitching}).");
            // No capture here: it holds the frame, and the doors would open and go unseen meanwhile.
            scene.Ka(1);
            Assert.That(scene.Flow.Selected, Is.Zero, "No input while the doors play.");
            // Issue #39: the music and the welcome voice wait for the board to show.
            Assert.That(scene.MusicStarted, Is.False, "No music while the doors are shut.");
            Assert.That(scene.bgm.IsAudioPlaying(), Is.False);
            Assert.That(scene.voice.IsAudioPlaying(), Is.False);
            yield return WaitUntil(() => scene.intro.doorRight.rectTransform.anchoredPosition.x > 1500, 4, "The doors never opened.");
            Assert.That(scene.MusicStarted, Is.False, "Still none with the doors open and the dojo picture up.");
            yield return WaitUntil(() => scene.MusicStarted, 4, "The music never started after the doors.");
            yield return WaitUntil(() => scene.IntroDone, 4, "The intro never ended.");
            Assert.That(scene.intro.gameObject.activeSelf, Is.False);
            // The stamped doors' picture, drawn again now that nothing follows them.
            scene.intro.Show(StampedFrame);
            TestCapture.Capture("DanSelectIntro.png");
            scene.intro.Hide();
            Assert.That(scene.Courses.Count, Is.EqualTo(3));
            Assert.That(scene.Courses[0].IsPlayable, Is.True, scene.Courses[0].Error);
            Assert.That(scene.Courses[1].Error, Is.EqualTo(L10n.Format("Dan", "resolve.songNotFound", "Nowhere")));
            Assert.That(scene.Courses[2].IsPlayable, Is.False);
            yield return new WaitForSecondsRealtime(0.6f);

            // The first course: its chip under the cursor, its songs and exams on the board.
            Assert.That(view.chips.Count(c => c.root.gameObject.activeSelf), Is.EqualTo(3));
            // The arcade's row: the courses in order from the left, the selected (first) one dropped.
            var shownChips = view.chips.Where(c => c.root.gameObject.activeSelf).ToList();
            Assert.That(shownChips.Select(c => c.root.anchoredPosition), Is.EqualTo(new[]
            {
                new Vector2(DanSelectScene.RibbonLeft, -DanSelectScene.SelectedDrop),
                new Vector2(DanSelectScene.RibbonLeft + DanSelectScene.RibbonPitch, 0),
                new Vector2(DanSelectScene.RibbonLeft + 2 * DanSelectScene.RibbonPitch, 0),
            }));
            Assert.That(view.cursor.rectTransform.anchoredPosition.x, Is.EqualTo(DanSelectScene.RibbonLeft).Within(0.01f));
            // The page tabs stand clear of the row.
            var tabs = view.board.parent.Find("PageTabs") as RectTransform;
            Assert.That(tabs.anchoredPosition.x, Is.GreaterThan(DanSelectScene.RibbonLeft + (DanSelectScene.RibbonChips - 0.5f) * DanSelectScene.RibbonPitch));
            // The back button (issue #240), a round icon button, stands in the corner left of the row,
            // clear of the first chip's arrow (its pivot is its middle).
            var backButton = scene.BackButton;
            Assert.That(backButton.root.gameObject.activeInHierarchy, Is.True);
            Assert.That(backButton.root.Find("Face/ArrowShaft"), Is.Not.Null);
            Assert.That(backButton.root.anchoredPosition.x + backButton.root.sizeDelta.x / 2,
                Is.LessThan(view.arrowLeft.rectTransform.anchoredPosition.x - view.arrowLeft.rectTransform.sizeDelta.x / 2));
            Assert.That(view.contents.alpha, Is.EqualTo(1));
            Assert.That(view.horiName.text, Is.EqualTo("十\n段"), "the plate reads top to bottom");
            Assert.That(view.chips.First(c => c.root.gameObject.activeSelf && Mathf.Abs(c.root.anchoredPosition.x - DanSelectScene.RibbonLeft) < 0.5f).name.text, Is.EqualTo("十\n段"), "a local course's chip carries its name");
            Assert.That(view.songs[0].title.text, Is.EqualTo("TEST PULSE"));
            Assert.That(view.songs[1].title.text, Is.EqualTo("？？？"), "Hidden songs keep their title back.");
            Assert.That(view.songs[2].title.text, Is.EqualTo("Branch Training"));
            // Each song's level is one upright "★N" picture (★1 .. ★10, then ★10+).
            Assert.That(view.levels.Length, Is.EqualTo(11));
            Assert.That(view.songs.Select(s => s.level.enabled), Is.EqualTo(new[] { true, true, true }));
            Assert.That(view.songs.Select(s => System.Array.IndexOf(view.levels, s.level.sprite)), Has.All.GreaterThanOrEqualTo(0));
            Assert.That(view.gauge.gameObject.activeSelf, Is.True);
            Assert.That(view.gaugeCaption.text, Is.EqualTo(L10n.Format("Dan", "exam.gaugeMore", 100)));
            Assert.That(view.examRows.Select(r => r.root.gameObject.activeSelf), Is.EqualTo(new[] { true, true, true }));
            Assert.That(view.examRows[0].captions.Select(c => c.text), Is.EqualTo(new[] { L10n.Format("Dan", "exam.less", 30), "―", L10n.Format("Dan", "exam.less", 20) }));
            Assert.That(view.examRows[1].segments.Count(s => s.gameObject.activeSelf), Is.EqualTo(1), "A course-wide exam has one segment.");
            Assert.That(view.examRows[1].captions[0].text, Is.EqualTo(L10n.Format("Dan", "exam.less", 9)));
            Assert.That(view.error.gameObject.activeSelf, Is.False);
            TestCapture.Capture("DanSelect.png");
            // Each condition is written on its highlight, centred on it whatever the face's metrics:
            // the gauge's is part of exam_gauge_box (its rows 59..98 of 171), a row's is its segment label.
            var corners = new Vector3[4];
            float CentreY(RectTransform rect, float from = 0, float to = 1) { rect.GetWorldCorners(corners); return Mathf.Lerp(corners[1].y, corners[0].y, (from + to) / 2); }
            // The middle of the drawn glyphs (textBounds is the lines' box, which is the face's).
            float TextY(TMPro.TextMeshProUGUI text)
            {
                text.ForceMeshUpdate();
                var glyphs = text.textInfo.characterInfo.Take(text.textInfo.characterCount).Where(c => c.isVisible).ToList();
                return text.rectTransform.TransformPoint(0, (glyphs.Min(c => c.bottomLeft.y) + glyphs.Max(c => c.topRight.y)) / 2, 0).y;
            }
            float pixel = view.board.lossyScale.y;
            var gaugeBox = view.gauge.Find("GaugeBox") as RectTransform;
            Assert.That(TextY(view.gaugeCaption), Is.EqualTo(CentreY(gaugeBox, 59 / 171f, 99 / 171f)).Within(1.5f * pixel), "the gauge condition on its highlight");
            for (int k = 0; k < 3; k += 2)
                Assert.That(TextY(view.examRows[0].captions[k]), Is.EqualTo(CentreY(view.examRows[0].segments[k].rectTransform)).Within(1.5f * pixel), "segment " + k);
            // The 自己ベスト lines are drawn as the captions are: in their own text's face, with its shared outline.
            var bests = view.board.GetComponentsInChildren<TMPro.TextMeshProUGUI>().Where(t => t.name.StartsWith("Best")).ToList();
            Assert.That(bests, Is.Not.Empty);
            foreach (var best in bests)
            {
                Assert.That(best.font, Is.EqualTo(UiFonts.FaceFor(best.text).font), best.text);
                Assert.That(UiFonts.IsOutlined(best), Is.True, best.text);
            }

            // Right ka: the course whose song is missing is greyed and does not open.
            scene.Ka(1);
            Assert.That(scene.Flow.Selected, Is.EqualTo(1));
            yield return new WaitForSecondsRealtime(0.6f);
            Assert.That(view.error.gameObject.activeSelf, Is.True);
            Assert.That(view.error.text, Is.EqualTo(L10n.Format("Dan", "resolve.songNotFound", "Nowhere")));
            Assert.That(view.exams.gameObject.activeSelf, Is.False);
            TestCapture.Capture("DanSelectMissingSong.png");
            scene.Don();
            Assert.That(scene.Flow.State, Is.EqualTo(DanSelectFlow.Phase.Browsing));

            // Back to the first course, then the confirmation.
            scene.Ka(-1);
            yield return new WaitForSecondsRealtime(0.3f);
            scene.Don();
            Assert.That(scene.Flow.State, Is.EqualTo(DanSelectFlow.Phase.Confirm));
            yield return new WaitForSecondsRealtime(0.6f);
            Assert.That(view.confirm.gameObject.activeSelf, Is.True);
            Assert.That(view.confirm.alpha, Is.EqualTo(1));
            Assert.That(view.noOutline.enabled, Is.True);
            scene.Ka(-1);
            Assert.That(scene.Flow.Cursor, Is.EqualTo(DanSelectFlow.Choice.Yes));
            yield return null;
            Assert.That(view.yesOutline.enabled && !view.noOutline.enabled, Is.True);
            TestCapture.Capture("DanSelectConfirm.png");

            // オプション opens the 演奏オプション panel; confirming every row slides it out again.
            scene.Ka(-1);
            scene.Don();
            Assert.That(scene.Flow.State, Is.EqualTo(DanSelectFlow.Phase.Options));
            yield return new WaitForSecondsRealtime(0.5f);
            Assert.That(view.options.gameObject.activeSelf, Is.True);
            TestCapture.Capture("DanSelectOptions.png");
            for (int i = 0; i < OptionMenu.Rows.Length; i++) scene.Options.Confirm();
            yield return WaitUntil(() => scene.Flow.State == DanSelectFlow.Phase.Confirm, 2, () => $"The options panel never slid out (state {scene.Flow.State}).");
            Assert.That(view.options.gameObject.activeSelf, Is.False);

            // いいえ (a back) closes the confirmation; back again leaves for Entry.
            scene.Back();
            Assert.That(scene.Flow.State, Is.EqualTo(DanSelectFlow.Phase.Browsing));
            yield return null;
            Assert.That(view.confirm.gameObject.activeSelf, Is.False);

            // What the panel changed for a course left unplayed is gone when one is picked again.
            PlayOptions.Shared.speed = 30; PlayOptions.Shared.auto = true;
            scene.Don();
            Assert.That(scene.Flow.State, Is.EqualTo(DanSelectFlow.Phase.Confirm));
            Assert.That((PlayOptions.Shared.speed, PlayOptions.Shared.auto), Is.EqualTo((PlayOptions.DefaultSpeed, false)));
            // A tap on the back button is the back key for a player without one (a touch screen,
            // issue #240): it closes the confirmation, and from the ribbon leaves for Entry.
            backButton.hit.Clicked();
            Assert.That(scene.Flow.State, Is.EqualTo(DanSelectFlow.Phase.Browsing));
            backButton.hit.Clicked();
            Assert.That(scene.HasLeft, Is.True);
            yield return WaitForScene(SceneSwitcher.EntryScene);
        }

        static IEnumerator WaitUntil(System.Func<bool> condition, float seconds, string message = "Timed out waiting on the course select.") =>
            Waits.Until(condition, message, seconds);

        /// <summary>The message is read when the wait times out, so it can tell the state it ended in.</summary>
        static IEnumerator WaitUntil(System.Func<bool> condition, float seconds, System.Func<string> message) =>
            Waits.Until(condition, message, seconds);

        static IEnumerator WaitForScene(string scene)
        {
            float deadline = Time.realtimeSinceStartup + 20;
            do { yield return null; Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline)); }
            while (SceneSwitcher.Instance.IsSwitching || SceneManager.GetActiveScene().name != scene);
            yield return null;
        }
    }
}
