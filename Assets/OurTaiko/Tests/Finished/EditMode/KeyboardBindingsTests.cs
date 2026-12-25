using NUnit.Framework;
using UnityEngine.InputSystem;

namespace OurTaiko.Tests
{
    public sealed class KeyboardBindingsTests
    {
        [TearDown] public void Restore() => InputManager.ResetBindings();

        [Test]
        public void OldSettingsKeepDefaultsAndEmptyBindingsSurviveReload()
        {
            var old = GameSettings.FromJson("{\"general\":{\"language\":\"ja\"}}");
            Assert.That(old.general.keyboard.Get(InputKey.LeftDon), Is.EqualTo(new[] { Key.F }));
            old.general.keyboard.Set(InputKey.LeftDon);
            old.general.keyboard.Set(InputKey.RightDon, Key.A, Key.S, Key.S);
            var loaded = old.Clone();
            Assert.That(loaded.general.keyboard.Get(InputKey.LeftDon), Is.Empty);
            Assert.That(loaded.general.keyboard.Get(InputKey.RightDon), Is.EqualTo(new[] { Key.A, Key.S }));
            Assert.That(loaded.general.language, Is.EqualTo("ja"));
            loaded.general.keyboard.Set(InputKey.RightDon);
            Assert.That(old.general.keyboard.Get(InputKey.RightDon).Count, Is.EqualTo(2));
        }

        [Test]
        public void ASavedKeyWinsOverTheDefaultOfAnActionTheFileLacks()
        {
            var partial = new KeyboardBindings { bindings = new[] { new KeyboardBindings.Binding(InputKey.LeftDon, Key.J) } };
            partial.Normalize();
            Assert.That(partial.Get(InputKey.LeftDon), Is.EqualTo(new[] { Key.J }));
            Assert.That(partial.Get(InputKey.RightDon), Is.Empty);
        }

        [Test]
        public void AssignedKeysMoveOwnersAndRuntimeBindingsMatchSavedSettings()
        {
            var bindings = new KeyboardBindings();
            bindings.Set(InputKey.LeftDon, Key.J, Key.A);
            Assert.That(bindings.Get(InputKey.RightDon), Is.Empty);
            bindings.Apply();
            Assert.That(InputManager.GetBinding(InputKey.LeftDon), Is.EqualTo(new[] { Key.J, Key.A }));
            Assert.That(InputManager.GetBinding(InputKey.RightDon), Is.Empty);
            InputManager.SetBinding(InputKey.RightDon, Key.A);
            Assert.That(InputManager.GetBinding(InputKey.LeftDon), Is.EqualTo(new[] { Key.J }));
            Assert.That(InputManager.GetBinding(InputKey.RightDon), Is.EqualTo(new[] { Key.A }));
            InputManager.ResetBindings();
            Assert.That(InputManager.GetBinding(InputKey.LeftDon), Is.EqualTo(new[] { Key.F }));
        }
    }
}
