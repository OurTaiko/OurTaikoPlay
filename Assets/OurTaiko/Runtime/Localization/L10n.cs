using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using UnityEngine.Localization.Tables;

namespace OurTaiko
{
    /// <summary>
    /// The interface text, from the Unity Localization string tables built from
    /// Assets/OurTaiko/Localization/Strings/&lt;table>.csv. Every table is preloaded, so lookups are
    /// synchronous; the first one waits for the package to finish initializing. A key missing from its
    /// table comes back as the key itself, with a warning.
    ///
    /// The language is GeneralSettings.Language (en / ja / zh, which also picks song titles); the
    /// locale codes are en / ja / zh-Hans. SettingManager switches the locale when the setting changes.
    /// </summary>
    public static class L10n
    {
        /// <summary>Raised once for each change of locale, when the new language's strings can be read.</summary>
        public static event Action LanguageChanged;

        static bool ready;
        static readonly HashSet<string> warnedMissing = new HashSet<string>();

        /// <summary>
        /// Clears this class's state as a Play session starts.
        /// The project enters Play mode without a domain reload, so these statics outlive a Play session,
        /// while the package resets its own state (initialization, preloaded tables) on leaving and entering
        /// Play mode. Without this a second session would skip waiting for the restarted initialization,
        /// and a language change during it (SettingManager applying the settings) would drop the string
        /// preload the initialization is waiting on: "could not preload string tables".
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            ready = false;
            notified = null;
            warnedMissing.Clear();
        }

        /// <summary>The locale of a GeneralSettings language code.</summary>
        public static string LocaleOf(string language) => language == "zh" ? "zh-Hans" : language == "ja" ? "ja" : "en";

        /// <summary>The selected language as a GeneralSettings code (en / ja / zh).</summary>
        public static string Language
        {
            get
            {
                EnsureReady();
                string code = LocalizationSettings.SelectedLocale != null ? LocalizationSettings.SelectedLocale.Identifier.Code : "en";
                return code == "zh-Hans" ? "zh" : code == "ja" ? "ja" : "en";
            }
        }

        /// <summary>
        /// Once a session: waits for the package to finish initializing, listens for locale changes and,
        /// where no startup selector chose a locale, chooses the settings' one. Every lookup calls it.
        /// </summary>
        public static void EnsureReady()
        {
            if (ready) return;
            ready = true;
            var initialization = LocalizationSettings.InitializationOperation;
            if (!initialization.IsDone) initialization.WaitForCompletion();
            // The settings asset keeps its subscribers across Play sessions too.
            LocalizationSettings.SelectedLocaleChanged -= OnSelectedLocaleChanged;
            LocalizationSettings.SelectedLocaleChanged += OnSelectedLocaleChanged;
            // The startup selectors only run in Play mode and players; in the Editor outside Play mode (edit-mode
            // tests) there is no locale until one is chosen, so choose the settings' one.
            if (LocalizationSettings.SelectedLocale == null)
                SetLanguage(SettingManager.Instance != null ? SettingManager.Instance.Settings.general.Language : GeneralSettings.SystemLanguage());
            notified = LocalizationSettings.SelectedLocale;
        }

        /// <summary>The text of key in table for the selected language.</summary>
        public static string Get(string table, string key)
        {
            if (string.IsNullOrEmpty(key)) return string.Empty;
            EnsureReady();
            StringTableEntry entry = LocalizationSettings.StringDatabase.GetTableEntry(table, key).Entry;
            if (entry == null || entry.Value == null)
            {
                if (warnedMissing.Add(table + "/" + key)) Debug.LogWarning($"[L10n] Missing string {table}/{key} for {Language}");
                return key;
            }
            return entry.Value;
        }

        /// <summary>Get with string.Format placeholders ({0}, {1}, ...).</summary>
        public static string Format(string table, string key, params object[] args)
        {
            string format = Get(table, key);
            if (args == null || args.Length == 0) return format;
            try { return string.Format(format, args); }
            catch (FormatException e)
            {
                Debug.LogWarning($"[L10n] Bad format in {table}/{key} for {Language}: {e.Message}");
                return format;
            }
        }

        /// <summary>Whether the table has the key; unlike Get, a missing one is not logged.</summary>
        public static bool Has(string table, string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            EnsureReady();
            return LocalizationSettings.StringDatabase.GetTableEntry(table, key).Entry != null;
        }

        /// <summary>Switches to a GeneralSettings language code (en / ja / zh).</summary>
        public static void SetLanguage(string language)
        {
            EnsureReady();
            Locale locale = LocalizationSettings.AvailableLocales.GetLocale(LocaleOf(language));
            if (locale == null || locale == LocalizationSettings.SelectedLocale) return;
            LocalizationSettings.SelectedLocale = locale;
            // The package may raise SelectedLocaleChanged only once the new tables are loaded, a frame later;
            // tell listeners now, so that the code that changed the language reads the new text at once.
            Notify();
        }

        static Locale notified;

        static void OnSelectedLocaleChanged(Locale locale) => Notify();

        /// <summary>Raises LanguageChanged once for the selected locale, after waiting for its tables.</summary>
        static void Notify()
        {
            Locale locale = LocalizationSettings.SelectedLocale;
            if (locale == notified) return;
            notified = locale;
            // Wait for the new locale's preloaded tables so that listeners can read strings synchronously.
            var initialization = LocalizationSettings.InitializationOperation;
            if (!initialization.IsDone) initialization.WaitForCompletion();
            var preload = LocalizationSettings.StringDatabase.PreloadOperation;
            if (!preload.IsDone) preload.WaitForCompletion();
            LanguageChanged?.Invoke();
        }
    }
}
