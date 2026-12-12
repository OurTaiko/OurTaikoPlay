using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OurTaiko.Tests
{
    /// <summary>
    /// Song select shows a translated song's original title small above it, in the face of the
    /// original's own script whatever the interface language is.
    /// </summary>
    public sealed class OriginTitleFlowTests
    {
        string root;
        GameSettings previous;

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            var scene = SceneManager.GetActiveScene();
            SceneManager.SetActiveScene(SceneManager.CreateScene("OriginTitleTearDown"));
            yield return SceneManager.UnloadSceneAsync(scene);
            SettingManager.Instance.UseUnsaved(previous);
            TestSongs.Install();
            if (root != null) Directory.Delete(root, true);
        }

        static string Chart(string titles) => titles + "\nSUBTITLE:--Artist\nBPM:120\nCOURSE:Oni\nLEVEL:8\n#START\n1,\n#END\n";

        [UnityTest]
        public IEnumerator TheOriginalIsShownAboveATranslationInItsOwnFace()
        {
            const string language = "zh";
            var settings = SettingManager.EnsureInstance();
            previous = settings.Settings.Clone();
            var chosen = previous.Clone();
            chosen.general.language = language;
            settings.UseUnsaved(chosen);
            TestData.UseServers();
            root = Path.Combine(Application.temporaryCachePath, "origin-songs-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, "1.tja"), Chart("TITLE:六兆年\nTITLEZH:六兆年与一夜\nTITLEEN:Six Trillion Years"));
            File.WriteAllText(Path.Combine(root, "2.tja"), Chart("TITLE:Dreams come true with a very long original title that has to be narrowed to fit\nTITLEZH:梦想成真\nTITLEJA:ゆめ"));
            File.WriteAllText(Path.Combine(root, "3.tja"), Chart("TITLE:我们的歌\nTITLEJA:ぼくらの歌\nTITLEEN:Our Song"));
            LocalSongLibrary.EnsureInstance().UseRoot(root);
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.SongSelectScene);
            yield return null;
            var select = Object.FindAnyObjectByType<SongSelectScene>();
            var manager = select.Manager;
            if (manager.OpenFolder == null) manager.OpenFolderAt(0);
            yield return AtRest(select);
            foreach (string title in new[] { "六兆年", "Dreams", "我们的歌" })
            {
                var item = manager.Items.First(i => i.Song != null && i.Info.Titles["origin"].StartsWith(title));
                manager.SelectItem(item);
                Assert.That(manager.Items[manager.Focused], Is.SameAs(item), "The tap did not move the wheel to the song.");
                yield return AtRest(select);
                string shown = item.Info.OriginTitle();
                var board = Object.FindObjectsByType<SongBoardView>().Single(b => b.title.text == item.Info.Title);
                Assert.That(board.originTitle.text, Is.EqualTo(shown));
                if (shown != "")
                {
                    var script = title == "六兆年" ? TextScript.Japanese : title == "Dreams" ? TextScript.Latin : TextScript.SimplifiedChinese;
                    Assert.That(board.originTitle.font, Is.SameAs(UiFonts.Set.FaceFor(script).font), title);
                    Assert.That(board.originTitle.fontSize, Is.LessThan(board.title.fontSize));
                    Assert.That(board.originTitle.rectTransform.anchoredPosition.y, Is.GreaterThan(board.title.rectTransform.anchoredPosition.y));
                }
                if (title == "Dreams") TestCapture.Capture("OriginTitle-" + language + ".png");
            }
            manager.SelectItem(manager.Items.First(i => i.Song != null && i.Info.Titles["origin"] == "Dreams come true with a very long original title that has to be narrowed to fit"));
            yield return AtRest(select);
            var info = manager.Items[manager.Focused].Info;
            if (manager.Phase == SongSelectManager.State.Browsing) manager.Confirm();
            yield return Waits.Until(() => select.CourseFade >= 1);
            Assert.That(select.view.headerOrigin.text, Is.EqualTo(info.OriginTitle()).And.Not.Empty);
            Assert.That(select.view.headerOrigin.font, Is.SameAs(UiFonts.Set.FaceFor(info.OriginScript()).font));
            TestCapture.Capture("OriginTitleCourse-" + language + ".png");
        }

        /// <summary>The wheel has come to rest (SongSelectScene.IsSettled) and takes input: its boards are drawn where they stay.</summary>
        static IEnumerator AtRest(SongSelectScene select)
        {
            yield return Waits.Until(() => select.IsSettled && select.Manager.AcceptsInput(), "The song wheel did not come to rest.");
        }
    }
}
