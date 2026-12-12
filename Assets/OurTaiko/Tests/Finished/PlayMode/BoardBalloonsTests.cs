using System.Collections;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    public sealed class BoardBalloonsTests
    {
        /// <summary>
        /// The balloon's pointer goes into the board it rests on (measured to the pointer, not to the
        /// shadow under it), and its line stands in the middle of its body in every face. The faces'
        /// line boxes sit differently around their glyphs, so a line centred by its line box is at
        /// another height in each: right for the Latin face, it drew Chinese and Japanese text low.
        /// </summary>
        [UnityTest]
        public IEnumerator TheTipDipsIntoTheBoardAndTheLineIsInTheMiddleOfTheBodyInEveryFace()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene);
            yield return null;
            SceneSwitcher.Instance.SwitchScene(SceneSwitcher.SongSelectScene);
            yield return Waits.Until(() => SceneManager.GetActiveScene().name == SceneSwitcher.SongSelectScene, "The song select never opened.");
            yield return null;
            var select = Object.FindAnyObjectByType<SongSelectScene>();
            var stage = (RectTransform)select.wheel.parent;
            // A board of no size in the middle of the stage, in front of everything else there.
            var board = new GameObject("Board", typeof(RectTransform)).GetComponent<RectTransform>();
            board.SetParent(stage, false);
            var balloons = new BoardBalloons(stage, stage.childCount, select.boardBalloon);
            // The body's rows in the picture (864x144): its grey inside is rows 43 to 101.
            float bodyCentre = select.boardBalloon.rect.height / 2 - (43 + 101) / 2f;
            balloons.Show(board, "1", board, 0, 1);
            // The pointer's tip is row 123 of the picture, and goes 8 px into the board.
            var picture = (RectTransform)stage.GetChild(stage.childCount - 1).GetChild(0);
            float tip = stage.InverseTransformPoint(picture.position).y + picture.rect.height / 2 - 123;
            Assert.That(tip, Is.EqualTo(board.localPosition.y - 8).Within(0.01f), "the pointer's tip dips into the board");
            foreach (string line in new[] { "Chart: Tester", "譜面：テスター", "谱师：小识" })
            {
                balloons.Show(board, line, board, 0, 1);
                yield return null;
                var label = stage.GetChild(stage.childCount - 1).GetComponentInChildren<TextMeshProUGUI>();
                Assert.That(label.text, Is.EqualTo(line));
                label.ForceMeshUpdate();
                var first = label.textInfo.characterInfo[0];
                float glyphCentre = label.rectTransform.localPosition.y + (first.bottomLeft.y + first.topRight.y) / 2;
                Assert.That(glyphCentre, Is.EqualTo(bodyCentre).Within(2f), "the first glyph of " + line + " in " + label.font.name);
                TestCapture.Capture("BoardBalloon_" + label.font.name + ".png");
            }
        }
    }
}
