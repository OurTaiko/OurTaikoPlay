using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko.Tests
{
    /// <summary>
    /// The round icon button (RoundButton) shared by Entry's feedback and GitHub buttons, the play
    /// screens' pause button and the 段位道場 select's back button, and its press (PressedFace).
    /// </summary>
    public sealed class RoundButtonTests
    {
        /// <summary>A new button is a white disc inside a 5 px rim; held, its face sinks 4 px and turns yellow.</summary>
        [Test]
        public void ANewButtonDrawsTheDiscAndSinksAndYellowsWhileHeld()
        {
            var canvas = new GameObject("Canvas", typeof(Canvas));
            try
            {
                var button = new RoundButton("Button", canvas.transform, RoundButton.DesignSize).DrawBack();
                Assert.That(button.root.sizeDelta, Is.EqualTo(new Vector2(80, 80)));
                Assert.That(button.fill.rectTransform.sizeDelta, Is.EqualTo(new Vector2(70, 70)));
                Assert.That(button.fill.color, Is.EqualTo(Color.white));
                Assert.That(button.face.Find("ArrowShaft"), Is.Not.Null);
                Assert.That(button.face.Find("ArrowUpper").localEulerAngles.z, Is.EqualTo(45).Within(0.01f));

                // Only the root takes the pointer, through a clear image.
                var hit = button.root.GetComponent<Image>();
                Assert.That(hit.raycastTarget, Is.True);
                Assert.That(hit.color.a, Is.Zero);
                foreach (var image in button.root.GetComponentsInChildren<Image>())
                    if (image != hit) Assert.That(image.raycastTarget, Is.False, image.name);

                Vector2 up = button.face.anchoredPosition;
                button.press.OnPointerDown(null);
                Assert.That(button.press.Held, Is.True);
                Assert.That(button.face.anchoredPosition, Is.EqualTo(up + new Vector2(0, -4)));
                Assert.That(button.fill.color, Is.EqualTo(RoundButton.PressedFill));
                button.press.OnPointerExit(null);
                button.press.OnPointerUp(null);
                Assert.That(button.press.Held, Is.False);
                Assert.That(button.face.anchoredPosition, Is.EqualTo(up));
                Assert.That(button.fill.color, Is.EqualTo(Color.white));
            }
            finally { Object.DestroyImmediate(canvas); }
        }

        /// <summary>
        /// Over a saved scene's Button (the pause button: 48 px, its own outlined picture) the look is
        /// drawn at the button's size, the saved picture and outline go, the Button tints the disc
        /// (yellow pressed, grey disabled), and the face stays up while the Button cannot be pressed.
        /// </summary>
        [Test]
        public void OverASavedButtonTheLookReplacesItsPictureAndFollowsItsState()
        {
            var canvas = new GameObject("Canvas", typeof(Canvas));
            try
            {
                var saved = new GameObject("PauseButton", typeof(RectTransform), typeof(Image), typeof(Button), typeof(Outline));
                saved.transform.SetParent(canvas.transform, false);
                ((RectTransform)saved.transform).sizeDelta = new Vector2(48, 48);
                var picture = saved.GetComponent<Image>();
                picture.sprite = SettingsShapes.Ring;
                var button = saved.GetComponent<Button>();
                button.targetGraphic = picture;

                var look = RoundButton.Over(button).DrawPause();
                Assert.That(look.root, Is.SameAs(saved.transform));
                Assert.That(((RectTransform)saved.transform).sizeDelta, Is.EqualTo(new Vector2(48, 48)), "Its size stays the scene's.");
                Assert.That(saved.GetComponent<Outline>().enabled, Is.False);
                Assert.That(picture.sprite, Is.Null);
                Assert.That(picture.color.a, Is.Zero);
                Assert.That(picture.raycastTarget, Is.True, "The button's own square still takes the pointer.");
                Assert.That(look.fill.rectTransform.sizeDelta.x, Is.EqualTo(42).Within(0.001f), "48 less a rim of 5 × 48/80 each side.");
                Assert.That(look.face.Find("PauseLeft"), Is.Not.Null);
                Assert.That(look.face.Find("PauseRight"), Is.Not.Null);
                Assert.That(saved.GetComponentInChildren<TMPro.TMP_Text>(), Is.Null);

                Assert.That(button.targetGraphic, Is.SameAs(look.fill));
                Assert.That(button.transition, Is.EqualTo(Selectable.Transition.ColorTint));
                Assert.That(button.colors.normalColor, Is.EqualTo(Color.white));
                Assert.That(button.colors.pressedColor, Is.EqualTo(RoundButton.PressedFill));
                Assert.That(button.colors.disabledColor, Is.EqualTo(RoundButton.DisabledFill));

                float up = look.face.anchoredPosition.y;
                look.press.OnPointerDown(null);
                Assert.That(look.face.anchoredPosition.y, Is.EqualTo(up - 4 * 48f / 80).Within(0.001f));
                Assert.That(look.fill.color, Is.EqualTo(Color.white), "The Button tints the disc, not the press.");
                look.press.OnPointerUp(null);
                Assert.That(look.face.anchoredPosition.y, Is.EqualTo(up).Within(0.001f));

                button.interactable = false;
                look.press.OnPointerDown(null);
                Assert.That(look.press.Held, Is.False);
                Assert.That(look.face.anchoredPosition.y, Is.EqualTo(up).Within(0.001f));
            }
            finally { Object.DestroyImmediate(canvas); }
        }
    }
}
