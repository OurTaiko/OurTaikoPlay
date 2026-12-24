using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    public sealed class KeyboardBindingsFlowTests
    {
        Keyboard keyboard;
        InputSettings.BackgroundBehavior background;
        InputSettings.EditorInputBehaviorInPlayMode editorInput;
        string directory;

        [SetUp]
        public void Setup()
        {
            background = InputSystem.settings.backgroundBehavior;
            editorInput = InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            keyboard = InputSystem.AddDevice<Keyboard>(); keyboard.MakeCurrent();
            directory = Path.Combine(Application.temporaryCachePath, "keyboard-" + System.Guid.NewGuid());
            SettingManager.EnsureInstance().Load(Path.Combine(directory, "settings.json"));
        }

        [TearDown]
        public void Cleanup()
        {
            InputSystem.RemoveDevice(keyboard);
            InputSystem.settings.backgroundBehavior = background;
            InputSystem.settings.editorInputBehaviorInPlayMode = editorInput;
            SettingManager.EnsureInstance().UseUnsaved(new GameSettings());
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }

        void Press(params Key[] keys) => InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));

        /// <summary>
        /// Reset to Default swaps X for F without changing how many keys are bound; the row's keycaps
        /// must follow the keys, not just their count.
        /// </summary>
        [UnityTest]
        public IEnumerator ResetToDefaultRedrawsTheKeycaps()
        {
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene);
            yield return null;
            var manager = SettingManager.EnsureInstance();
            var custom = manager.Settings.Clone();
            custom.general.keyboard.Set(InputKey.LeftDon, Key.X);
            manager.Set(custom);
            var overlay = SettingsOverlay.Open();
            var nav = overlay.Navigator;
            overlay.Move(1); overlay.Confirm();
            Assert.That(nav.Row.Key, Is.EqualTo(InputKey.LeftDon));
            Assert.That(Keycaps(overlay, nav.Row.Id), Is.EqualTo(new[] { "Key X" }));
            overlay.Confirm();
            Assert.That(nav.SheetOptions, Is.EqualTo(new[] { L10n.Get("Settings", "keys.add"), L10n.Format("Settings", "keys.remove", "X"),
                    L10n.Get("Settings", "keys.reset"), L10n.Get("Settings", "keys.clear") }));
            overlay.View.TapSheet(2);
            Assert.That(nav.Zone, Is.EqualTo(SettingsZone.Rows));
            Assert.That(nav.Settings.general.keyboard.Get(InputKey.LeftDon), Is.EqualTo(new[] { Key.F }));
            Assert.That(Keycaps(overlay, nav.Row.Id), Is.EqualTo(new[] { "Key F" }));
            overlay.Close();
            Object.Destroy(overlay.gameObject);
        }

        /// <summary>
        /// ↑↑↓↓←→←→ABAB on the settings' sidebar puts remote two-player play on Entry, for good, and takes it away
        /// again; ↓↓↑↑→←→←BABA does it with world mode. A drum on the A key plays no part in it, nor does an arrow too
        /// many before it.
        /// </summary>
        [UnityTest]
        public IEnumerator TheSecretCodesShowAndHideWhatIsNotAnnounced([Values(false, true)] bool world)
        {
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene);
            yield return null;
            bool Offered() => Object.FindAnyObjectByType<EntryScene>().Modes.Any(mode => mode.Scene == (world ? SceneSwitcher.WorldScene : SceneSwitcher.RemoteRoomScene));
            bool Set(GameSettings settings) => world ? settings.general.worldMode : settings.general.remoteTwoPlayer;
            var keys = world
                ? new[] { Key.DownArrow, Key.DownArrow, Key.DownArrow, Key.UpArrow, Key.UpArrow, Key.RightArrow, Key.LeftArrow, Key.RightArrow, Key.LeftArrow, Key.B, Key.A, Key.B, Key.A }
                : new[] { Key.UpArrow, Key.UpArrow, Key.UpArrow, Key.DownArrow, Key.DownArrow, Key.LeftArrow, Key.RightArrow, Key.LeftArrow, Key.RightArrow, Key.A, Key.B, Key.A, Key.B };
            var manager = SettingManager.EnsureInstance();
            var custom = manager.Settings.Clone();
            custom.general.keyboard.Set(InputKey.LeftDon, Key.A);
            manager.Set(custom);
            Assert.That(Offered(), Is.False);
            foreach (bool shown in new[] { true, false })
            {
                var entry = Object.FindAnyObjectByType<EntryScene>();
                yield return Waits.Until(() => SceneSwitcher.Instance == null || !SceneSwitcher.Instance.IsSwitching && !SceneSwitcher.Instance.IsCovered, "The last switch did not end.", 20);
                var overlay = SettingsOverlay.Open();
                yield return null;
                foreach (var key in keys)
                {
                    Assert.That(Set(manager.Settings), Is.EqualTo(!shown), "Not before the last key.");
                    Press(key); yield return null; yield return null;
                    Press(); yield return null; yield return null;
                }
                Assert.That((Set(manager.Settings), overlay.Navigator.Zone), Is.EqualTo((shown, SettingsZone.Rail)));
                Assert.That(overlay.Status, Is.EqualTo(L10n.Get("Settings", "status." + (world ? "world" : "remote") + (shown ? "Shown" : "Hidden"))));
                Assert.That(Set(GameSettings.FromJson(File.ReadAllText(Path.Combine(directory, "settings.json")))), Is.EqualTo(shown));
                overlay.Close();
                yield return Waits.Until(() => entry == null && Object.FindAnyObjectByType<EntryScene>()?.Modes != null && !SceneSwitcher.Instance.IsSwitching, "Entry did not reload.", 20);
                Assert.That(Offered(), Is.EqualTo(shown));
            }
            Object.Destroy(SettingsOverlay.Instance.gameObject);
        }

        /// <summary>The keycaps a key row draws, by name, newest row objects only (destroyed ones linger until the end of the frame).</summary>
        static string[] Keycaps(SettingsOverlay overlay, string rowId)
        {
            var list = overlay.View.transform.Find("Panel/Page/List");
            var row = Enumerable.Range(0, list.childCount).Select(list.GetChild).Last(t => t.name == rowId);
            var control = row.Find("Control");
            return Enumerable.Range(0, control.childCount).Select(i => control.GetChild(i).name).Where(n => n.StartsWith("Key ")).ToArray();
        }

        static PointerRelay Option(SettingsOverlay overlay, int index)
            => overlay.View.GetComponentsInChildren<PointerRelay>().Single(r => r.name == "Option" + index);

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
