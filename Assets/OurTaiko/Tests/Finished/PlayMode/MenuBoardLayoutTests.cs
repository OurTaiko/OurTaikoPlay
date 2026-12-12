using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    public sealed class MenuBoardLayoutTests
    {
        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
        }

        [UnityTest]
        public IEnumerator ReturnBoardMatchesSongBoardCapsAndOpenClosedSize()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.SongSelectScene);
            yield return null;
            var select = Object.FindAnyObjectByType<SongSelectScene>();
            // The local songs are in the Local folder: open it on the first one.
            select.Manager.OpenFolderAt(0); select.Manager.Navigate(3);
            yield return Waits.Until(() => select.IsSettled, "The wheel did not come to rest after the folder opened.");
            var back = select.wheel.GetComponentsInChildren<FolderBoardView>().Single(b => b.title.text == SongSelectManager.BackLabel);
            var song = select.view.songBoards[0];
            Assert.That(back.panelClosed.type, Is.EqualTo(UnityEngine.UI.Image.Type.Sliced));
            Assert.That(back.panelClosed.sprite.rect, Is.EqualTo(song.panel.sprite.rect));
            Assert.That(back.panelClosed.sprite.border, Is.EqualTo(song.panel.sprite.border));
            Assert.That(back.panelClosed.rectTransform.rect.size, Is.EqualTo(select.view.boardPrefab.panel.rectTransform.rect.size));
            Vector2 openSongSize = song.panel.rectTransform.rect.size;
            TestCapture.Capture("ReturnBoardClosed.png");
            back.click.Clicked();
            yield return Waits.Until(() => select.IsSettled, "The wheel did not come to rest on the return board.");
            Assert.That(select.Manager.FocusedKind, Is.EqualTo(SongSelectManager.ItemKind.Back));
            Assert.That(back.panelClosed.rectTransform.rect.size, Is.EqualTo(openSongSize));
            AssertTopHit(back.panelClosed.gameObject, back.panelClosed.rectTransform);
            TestCapture.Capture("ReturnBoardOpen.png");
            TestCapture.Capture("ReturnBoardOpen720.png", 1280, 720);
        }

        /// <summary>A pointer at the centre of `rect` lands on `expected` before anything else.</summary>
        internal static void AssertTopHit(GameObject expected, RectTransform rect)
        {
            var point = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
            var hits = new System.Collections.Generic.List<RaycastResult>();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = point }, hits);
            Assert.That(hits.Count, Is.GreaterThan(0));
            Assert.That(hits[0].gameObject, Is.SameAs(expected));
        }
    }
}
