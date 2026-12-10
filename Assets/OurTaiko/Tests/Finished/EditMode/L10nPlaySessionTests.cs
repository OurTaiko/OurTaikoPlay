using System.Collections;
using NUnit.Framework;
using UnityEngine.Localization.Settings;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    /// <summary>
    /// The project enters Play mode without a domain reload (EditorSettings), so L10n's statics outlive a
    /// Play session while the Localization package starts over in each. Every session must wait for the
    /// package's own initialization before it changes the language; a change during it drops the string
    /// preload the initialization is waiting on, which logs "Failed to initialize localization, could not
    /// preload string tables" and fails whatever test runs first.
    /// </summary>
    public sealed class L10nPlaySessionTests
    {
        [UnityTest]
        public IEnumerator EverySessionCanChangeTheLanguageAtOnce()
        {
            for (int session = 0; session < 2; session++)
            {
                yield return new EnterPlayMode();
                // The locale the session started in is the settings' (SavedLanguageSelector); switch away
                // from it at once, as the first test of a run does with its own settings (TestData.Use).
                string started = SettingManager.Instance.Settings.general.Language;
                L10n.SetLanguage(L10n.LocaleOf(started) == "ja" ? "en" : "ja");
                var initialization = LocalizationSettings.InitializationOperation;
                while (!initialization.IsDone) yield return null;
                Assert.That(initialization.Status, Is.EqualTo(AsyncOperationStatus.Succeeded), "session " + (session + 1));
                Assert.That(L10n.Get("Menu", "entry.dan.title"), Is.Not.EqualTo("entry.dan.title"), "session " + (session + 1));
                L10n.SetLanguage(started);
                yield return new ExitPlayMode();
            }
        }
    }
}
