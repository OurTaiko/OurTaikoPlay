using System.Collections;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    /// <summary>
    /// A UI text that never went through SkinUi (a prefab instantiated at run time) is moved to the face
    /// of its content when TMP first draws it, in the same frame (Runtime/Text/UiFonts.cs).
    /// </summary>
    public sealed class UiFontFlowTests
    {
        [UnityTest]
        public IEnumerator ATextFirstDrawnInTheWrongFaceIsRedrawnInItsOwnBeforeItIsShown()
        {
            var traditional = UiFonts.Set.FaceFor(TextScript.TraditionalChinese);
            var japanese = UiFonts.Set.FaceFor(TextScript.Japanese);
            var canvas = new GameObject("Canvas", typeof(Canvas));
            try
            {
                var text = new GameObject("Text", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
                text.transform.SetParent(canvas.transform, false);
                text.font = japanese.font;
                text.fontSharedMaterial = japanese.outline;
                text.text = "我們的歌";
                Assert.That(text.textPreprocessor, Is.Null);

                yield return null;
                Assert.That(text.textPreprocessor, Is.Not.Null, "The first draw attaches the face selector.");
                Assert.That(text.font, Is.SameAs(traditional.font));
                Assert.That(text.fontSharedMaterial, Is.SameAs(traditional.outline), "The outline carries over.");
                Assert.That(text.canvasRenderer.GetMaterial(0).mainTexture, Is.EqualTo(traditional.font.atlasTexture),
                    "The renderer draws from the new face's atlas.");
                for (int i = 0; i < text.textInfo.characterCount; i++)
                    Assert.That(text.textInfo.characterInfo[i].fontAsset, Is.SameAs(traditional.font));

                text.text = "さくら";
                yield return null;
                Assert.That(text.font, Is.SameAs(japanese.font));
                Assert.That(text.canvasRenderer.GetMaterial(0).mainTexture, Is.EqualTo(japanese.font.atlasTexture));
                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                Object.Destroy(canvas);
            }
        }

        /// <summary>
        /// Emoji come from the system's color emoji font one by one; the rest of the text stays in its
        /// own face, outlined, and the emoji keep their colors (Runtime/Text/SymbolFont.cs).
        /// </summary>
        [UnityTest]
        public IEnumerator EmojiAreDrawnInColorFromTheSystemFontInsideTheTextsOwnFace()
        {
            if (SymbolFont.Font == null) Assert.Ignore("This system has no color emoji font.");
            Assert.That(TMP_Settings.emojiFallbackTextAssets, Does.Contain(SymbolFont.Font));
            Assert.That(TMP_Settings.fallbackFontAssets, Does.Contain(SymbolFont.Font));
            var simplified = UiFonts.Set.FaceFor(TextScript.SimplifiedChinese);
            var canvas = new GameObject("Canvas", typeof(Canvas), typeof(UnityEngine.UI.CanvasScaler));
            try
            {
                var text = SkinUi.Text("Text", canvas.transform, 96);
                text.rectTransform.anchorMin = text.rectTransform.anchorMax = text.rectTransform.pivot = new Vector2(0.5f, 0.5f);
                text.rectTransform.anchoredPosition = Vector2.zero;
                text.rectTransform.sizeDelta = new Vector2(1600, 200);
                text.alignment = TextAlignmentOptions.Center;
                const string content = "我们的歌😀⭐";
                text.color = Color.black;
                text.text = content;
                yield return null;
                Assert.That(text.font, Is.SameAs(simplified.font));
                Assert.That(UiFonts.IsOutlined(text), Is.True);
                var info = text.textInfo;
                Assert.That(info.characterCount, Is.EqualTo(6));
                for (int i = 0; i < 4; i++)
                {
                    Assert.That(info.characterInfo[i].fontAsset, Is.SameAs(simplified.font), "character " + i);
                    Assert.That(info.characterInfo[i].vertex_BL.color, Is.EqualTo((Color32)Color.black), "character " + i);
                }
                for (int i = 4; i < 6; i++)
                {
                    Assert.That(info.characterInfo[i].fontAsset, Is.SameAs(SymbolFont.Font), "emoji " + i);
                    Assert.That(info.characterInfo[i].vertex_BL.color, Is.EqualTo(new Color32(255, 255, 255, 255)), "an emoji keeps its colors");
                }
                Assert.That(SymbolFont.Font.atlasTexture.format, Is.EqualTo(TextureFormat.RGBA32), "a color atlas");
                text.color = Color.white;
                yield return null;
                TestCapture.Capture("EmojiFont.png", canvas: canvas.GetComponent<Canvas>());
            }
            finally
            {
                Object.Destroy(canvas);
            }
        }

    }
}
