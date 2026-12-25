using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    public sealed class KeyboardBindingsFlowTests
    {
        Keyboard keyboard;
        InputSettings.BackgroundBehavior background;
        InputSettings.EditorInputBehaviorInPlayMode editorInput;

        [SetUp]
        public void Setup()
        {
            background = InputSystem.settings.backgroundBehavior;
            editorInput = InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            keyboard = InputSystem.AddDevice<Keyboard>(); keyboard.MakeCurrent();
        }

        [TearDown]
        public void Cleanup()
        {
            InputSystem.RemoveDevice(keyboard);
            InputSystem.settings.backgroundBehavior = background;
            InputSystem.settings.editorInputBehaviorInPlayMode = editorInput;
            SettingManager.EnsureInstance().UseUnsaved(new GameSettings());
        }

        void Press(params Key[] keys) => InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));

        [UnityTest]
        public IEnumerator EveryBoundKeyProducesTheActionAndHoldingEitherKeepsItHeld()
        {
            yield return TestScenes.Alone("KeyboardRuntime");
            var settings = new GameSettings();
            settings.general.keyboard.Set(InputKey.LeftDon, Key.A, Key.S);
            settings.general.keyboard.Set(InputKey.RightDon);
            SettingManager.EnsureInstance().UseUnsaved(settings);
            yield return null;
            Press(Key.A); yield return null;
            Assert.That(InputManager.GetKeyDown(InputKey.LeftDon), Is.True);
            Press(Key.A, Key.S); yield return null;
            Assert.That(InputManager.GetKeyDown(InputKey.LeftDon), Is.True);
            Assert.That(InputManager.PressesThisFrame.Count(p => p.Key == InputKey.LeftDon), Is.EqualTo(1));
            Press(Key.S); yield return null;
            Assert.That(InputManager.GetKey(InputKey.LeftDon), Is.True);
            Assert.That(InputManager.GetKeyDown(InputKey.LeftDon), Is.False);
            Press(Key.J); yield return null;
            Assert.That(InputManager.GetKey(InputKey.LeftDon), Is.False);
            Assert.That(InputManager.GetKeyDown(InputKey.RightDon), Is.False);
            Press(); yield return null;
        }
    }
}
