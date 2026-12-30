using NUnit.Framework;
using TMPro;
using UnityEngine;

namespace OurTaiko.Tests
{
    /// <summary>Each script is drawn in its own UI face and a text never mixes faces (Runtime/Text).</summary>
    public sealed class UiFontTests
    {
        static UiFontSet Set => UiFonts.Set;
        static UiFontSet.Face Face(TextScript script) => Set.FaceFor(script);

        [Test]
        public void PicksTheFaceOfTheTextsScriptAndTheLanguageForNeutralText()
        {
            Assert.That(Set.Pick("さくら", TextScript.SimplifiedChinese), Is.SameAs(Face(TextScript.Japanese)));
            Assert.That(Set.Pick("我们的歌", TextScript.Japanese), Is.SameAs(Face(TextScript.SimplifiedChinese)));
            Assert.That(Set.Pick("我們的歌", TextScript.Japanese), Is.SameAs(Face(TextScript.TraditionalChinese)));
            Assert.That(Set.Pick("Hello", TextScript.Japanese), Is.SameAs(Face(TextScript.Japanese)));
            Assert.That(Set.Pick("Hello", TextScript.SimplifiedChinese), Is.SameAs(Face(TextScript.SimplifiedChinese)));
            Assert.That(Set.Pick("Hello 123!", TextScript.Latin), Is.SameAs(Face(TextScript.Latin)));
            Assert.That(Set.Pick("さくら", TextScript.Latin), Is.SameAs(Face(TextScript.Japanese)));
            Assert.That(Set.Pick("我们的歌", TextScript.Latin), Is.SameAs(Face(TextScript.SimplifiedChinese)));
        }

        [Test]
        public void MovesTheWholeTextToAnotherFaceWhenItsOwnLacksACharacter()
        {
            const string text = "我们的歌♪";
            var face = Set.Pick(text, TextScript.SimplifiedChinese);
            Assert.That(face, Is.Not.SameAs(Face(TextScript.SimplifiedChinese)));
            foreach (char c in text) Assert.That(face.Has(c), Is.True, c.ToString());
        }

        [Test]
        public void APanelsTextStaysInTheCommonFaceWhateverItSaysAndHoweverItIsRecolored()
        {
            var text = new GameObject("Text", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
            try
            {
                text.color = Color.white;
                text.UseCommonFont();
                foreach (string said in new[] { "さくら", "我们的歌", "Hello" })
                {
                    text.text = said;
                    text.ForceMeshUpdate();
                    Assert.That(text.font, Is.SameAs(Set.Common.font), said);
                }
                Assert.That(UiFonts.IsOutlined(text), Is.True);
                text.color = Color.black;
                text.UseUiFont();
                Assert.That(text.font, Is.SameAs(Set.Common.font));
                Assert.That(UiFonts.IsOutlined(text), Is.False, "Dark text has no outline.");
            }
            finally { Object.DestroyImmediate(text.gameObject); }
        }
    }
}
