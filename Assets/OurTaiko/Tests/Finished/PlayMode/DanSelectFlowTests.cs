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
            yield return new WaitForSecondsRealtime(0.2f);
            entry.Don();
            yield return WaitUntil(() => entry.Flow.IsModeReady(entry.Now), 3);
            yield return new WaitForSecondsRealtime(1f);
            entry.Ka(1);
            yield return new WaitForSecondsRealtime(0.8f);
            TestCapture.Capture("EntryDanBoard.png");
            entry.Don();
            yield return WaitForScene(SceneSwitcher.DanSelectScene);

            var scene = Object.FindAnyObjectByType<DanSelectScene>();
            var view = scene.view;
            // After Entry the whole 段位道場 intro plays: the four kanji are stamped on the shut doors.
            Assert.That(scene.FullIntro, Is.True);
            Assert.That(scene.intro.IsPlaying, Is.True);
            yield return WaitUntil(() => scene.intro.kanji.Count(k => k.enabled) == 4, 5);
            TestCapture.Capture("DanSelectIntro.png");
            scene.Ka(1);
            Assert.That(scene.Flow.Selected, Is.Zero, "No input while the doors play.");
            // Issue #39: the music and the welcome voice wait for the board to show.
            Assert.That(scene.MusicStarted, Is.False, "No music while the doors are shut.");
            Assert.That(scene.bgm.IsAudioPlaying(), Is.False);
            Assert.That(scene.voice.IsAudioPlaying(), Is.False);
            yield return WaitUntil(() => scene.intro.doorRight.rectTransform.anchoredPosition.x > 1500, 4);
            Assert.That(scene.MusicStarted, Is.False, "Still none with the doors open and the dojo picture up.");
            yield return WaitUntil(() => scene.MusicStarted, 4);
            yield return WaitUntil(() => scene.IntroDone, 4);
            Assert.That(scene.intro.gameObject.activeSelf, Is.False);
            Assert.That(scene.Courses.Count, Is.EqualTo(3));
            Assert.That(scene.Courses[0].IsPlayable, Is.True, scene.Courses[0].Error);
            Assert.That(scene.Courses[1].Error, Is.EqualTo(L10n.Format("Dan", "resolve.songNotFound", "Nowhere")));
            Assert.That(scene.Courses[2].IsPlayable, Is.False);
            yield return new WaitForSecondsRealtime(0.6f);

            // The first course: its chip under the cursor, its songs and exams on the board.
            Assert.That(view.chips.Count(c => c.root.gameObject.activeSelf), Is.EqualTo(3));
            Assert.That(view.cursor.rectTransform.anchoredPosition.x, Is.EqualTo(DanSelectScene.RibbonCenter).Within(0.01f));
            Assert.That(view.contents.alpha, Is.EqualTo(1));
            Assert.That(view.horiName.text, Is.EqualTo("十\n段"), "the plate reads top to bottom");
            Assert.That(view.chips.First(c => c.root.gameObject.activeSelf && Mathf.Abs(c.root.anchoredPosition.x - DanSelectScene.RibbonCenter) < 0.5f).name.text, Is.EqualTo("十\n段"), "a local course's chip carries its name");
            Assert.That(view.songs[0].title.text, Is.EqualTo("TEST PULSE"));
            Assert.That(view.songs[1].title.text, Is.EqualTo("？？？"), "Hidden songs keep their title back.");
            Assert.That(view.songs[2].title.text, Is.EqualTo("Branch Training"));
            Assert.That(view.gauge.gameObject.activeSelf, Is.True);
            Assert.That(view.gaugeCaption.text, Is.EqualTo(L10n.Format("Dan", "exam.gaugeMore", 100)));
            Assert.That(view.examRows.Select(r => r.root.gameObject.activeSelf), Is.EqualTo(new[] { true, true, true }));
            Assert.That(view.examRows[0].captions.Select(c => c.text), Is.EqualTo(new[] { L10n.Format("Dan", "exam.less", 30), "―", L10n.Format("Dan", "exam.less", 20) }));
            Assert.That(view.examRows[1].segments.Count(s => s.gameObject.activeSelf), Is.EqualTo(1), "A course-wide exam has one segment.");
            Assert.That(view.examRows[1].captions[0].text, Is.EqualTo(L10n.Format("Dan", "exam.less", 9)));
            Assert.That(view.error.gameObject.activeSelf, Is.False);
            TestCapture.Capture("DanSelect.png");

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
            yield return WaitUntil(() => scene.Flow.State == DanSelectFlow.Phase.Confirm, 2);
            Assert.That(view.options.gameObject.activeSelf, Is.False);

            // いいえ (a back) closes the confirmation; back again leaves for Entry.
            scene.Back();
            Assert.That(scene.Flow.State, Is.EqualTo(DanSelectFlow.Phase.Browsing));
            yield return null;
            Assert.That(view.confirm.gameObject.activeSelf, Is.False);
            scene.Back();
            yield return WaitForScene(SceneSwitcher.EntryScene);
        }

        [UnityTest]
        public IEnumerator TheBoardIsGreyedAndCannotBePickedWith2PIn()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene);
            yield return null;
            var entry = Object.FindAnyObjectByType<EntryScene>();
            yield return new WaitForSecondsRealtime(0.2f);
            entry.Don();
            entry.Join2P();
            yield return WaitUntil(() => entry.Flow.IsModeReady(entry.Now), 3);
            yield return new WaitForSecondsRealtime(1f);
            entry.Ka(1);
            yield return new WaitForSecondsRealtime(0.8f);
            Assert.That(entry.view.boards[1].closed.color.r, Is.LessThan(0.5f));
            entry.Don();
            Assert.That(entry.Flow.IsSelected, Is.False);
        }

        [UnityTest]
        public IEnumerator TheOnlinePagesListOnlyTheGaidenEntryWithoutAServerAndTakeACode()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.DanSelectScene);
            yield return null;
            var scene = Object.FindAnyObjectByType<DanSelectScene>();
            var view = scene.view;
            yield return WaitUntil(() => scene.IntroDone, 3);
            Assert.That(scene.Pages.Select(p => p.Title), Is.EqualTo(new[] { L10n.Get("Dan", "select.pageLocal"), "Fanmade", "Database" }));
            Assert.That(scene.Page, Is.Zero);
            Assert.That(scene.Courses.Count, Is.EqualTo(3), "the local page lists the local courses");

            // Down: the Fanmade page. Not signed in to any server, it holds the 外伝 entry alone.
            Assert.That(scene.SwitchPage(1), Is.True);
            Assert.That(scene.Page, Is.EqualTo(1));
            Assert.That(scene.Courses.Count, Is.EqualTo(1));
            Assert.That(scene.Courses[0].IsGaiden, Is.True);
            yield return new WaitForSecondsRealtime(0.5f);
            var chip = view.chips.First(c => c.root.gameObject.activeSelf);
            Assert.That(chip.folder.sprite, Is.SameAs(view.folders[6]), "the 外伝 chip is the green plaque");
            Assert.That(chip.folder.color, Is.EqualTo(Color.white));
            Assert.That(view.horiName.text, Is.EqualTo(string.Join("\n", L10n.Get("Dan", "select.gaiden").Where(c => !char.IsWhiteSpace(c)).Select(c => c.ToString()))), "the 外伝 plate reads top to bottom");
            Assert.That(view.exams.gameObject.activeSelf, Is.False);
            Assert.That(view.error.text, Is.EqualTo(L10n.Get("Dan", "select.gaidenHint")));
            TestCapture.Capture("DanSelectGaiden.png");

            // Don opens the code entry; a code goes nowhere without a connected server; Esc closes it.
            scene.Don();
            Assert.That(scene.IsEnteringCode, Is.True);
            Assert.That(scene.Flow.State, Is.EqualTo(DanSelectFlow.Phase.Browsing));
            yield return null;
            TestCapture.Capture("DanSelectCodeEntry.png");
            scene.SubmitCode("ab12c");
            Assert.That(scene.CodeMessage, Is.EqualTo(L10n.Get("Dan", "code.invalid")));
            scene.SubmitCode("ab12cd");
            Assert.That(scene.CodeMessage, Is.EqualTo(L10n.Get("Dan", "code.notConnected")));
            Assert.That(scene.SwitchPage(1), Is.False, "no page change while a code is typed");
            scene.Back();
            Assert.That(scene.IsEnteringCode, Is.False);
            Assert.That(scene.Flow.State, Is.EqualTo(DanSelectFlow.Phase.Browsing));

            // Right again: Database, the last page; up twice: back to ローカル with its first chip.
            Assert.That(scene.SwitchPage(1), Is.True);
            Assert.That(scene.Page, Is.EqualTo(2));
            Assert.That(scene.SwitchPage(1), Is.False, "the pages do not wrap");
            scene.SwitchPage(-1);
            scene.SwitchPage(-1);
            Assert.That(scene.Page, Is.Zero);
            Assert.That(scene.Flow.Selected, Is.Zero);
            Assert.That(scene.Courses.Count, Is.EqualTo(3));
        }

        [UnityTest]
        public IEnumerator ATapManyChipsAwaySlidesTheRibbonAllTheWay()
        {
            for (int i = 4; i <= 7; i++)
                File.WriteAllText(Path.Combine(DanFolder, i + " extra.otdan.json"),
                    "{\"format\":1,\"id\":\"local:extra-" + i + "\",\"title\":\"" + i + "段\",\"color\":" + (i % 7) + ","
                    + "\"songs\":[{\"chart\":{\"course\":\"Oni\"},\"title\":\"TEST PULSE\"}],\"exams\":[{\"type\":\"gauge\",\"range\":\"more\",\"value\":[100]}]}");
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.DanSelectScene);
            yield return null;
            var scene = Object.FindAnyObjectByType<DanSelectScene>();
            var view = scene.view;
            Assert.That(scene.Courses.Count, Is.EqualTo(7));
            // Not from Entry: only the doors' opening plays.
            Assert.That(scene.FullIntro, Is.False);
            yield return WaitUntil(() => scene.IntroDone, 3);
            Assert.That(scene.MusicStarted, Is.True);
            // The chip three to the right of the selected one.
            var target = view.chips.First(c => c.root.gameObject.activeSelf
                && Mathf.Abs(c.root.anchoredPosition.x - (DanSelectScene.RibbonCenter + 3 * DanSelectScene.RibbonSpacing)) < 0.5f);
            target.hit.Clicked();
            Assert.That(scene.Flow.Selected, Is.EqualTo(3));
            Assert.That(scene.Flow.State, Is.EqualTo(DanSelectFlow.Phase.Browsing), "A tap on another chip only moves to it.");
            yield return new WaitForSecondsRealtime(0.4f);
            Assert.That(view.cursor.rectTransform.anchoredPosition.x, Is.EqualTo(DanSelectScene.RibbonCenter).Within(0.01f));
            Assert.That(target.root.anchoredPosition.x, Is.EqualTo(DanSelectScene.RibbonCenter).Within(0.01f));
            Assert.That(view.horiName.text, Is.EqualTo("4\n段"));
            // Left past the first course wraps to the last.
            for (int i = 0; i < 4; i++) scene.Ka(-1);
            Assert.That(scene.Flow.Selected, Is.EqualTo(6));
            yield return new WaitForSecondsRealtime(0.4f);
            Assert.That(view.cursor.rectTransform.anchoredPosition.x, Is.EqualTo(DanSelectScene.RibbonCenter).Within(0.01f));
            Assert.That(SceneSwitcher.Instance.Seated.Count, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator TwoPCannotJoinOnceTheBoardIsPicked()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene);
            yield return null;
            var entry = Object.FindAnyObjectByType<EntryScene>();
            yield return new WaitForSecondsRealtime(0.2f);
            entry.Don();
            yield return WaitUntil(() => entry.Flow.IsModeReady(entry.Now), 3);
            yield return new WaitForSecondsRealtime(1f);
            entry.Ka(1);
            yield return new WaitForSecondsRealtime(0.8f);
            Assert.That(entry.view.boards[1].closed.color.r, Is.EqualTo(1), "Not greyed with 1P alone.");
            entry.Don();
            Assert.That(entry.Flow.IsSelected, Is.True);
            entry.Join2P();
            Assert.That(entry.Joined2P, Is.False);
            yield return WaitForScene(SceneSwitcher.DanSelectScene);
            Assert.That(SceneSwitcher.Instance.Seated.Count, Is.EqualTo(1));
        }

        static IEnumerator WaitUntil(System.Func<bool> condition, float seconds)
        {
            float deadline = Time.realtimeSinceStartup + seconds;
            while (!condition())
            {
                yield return null;
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline));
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
