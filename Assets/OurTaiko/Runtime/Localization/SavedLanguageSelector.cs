using System;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;

namespace OurTaiko
{
    /// <summary>
    /// The Localization Settings' first startup locale selector: the interface's language
    /// (GameLanguages), which is the one picked in the settings, or the system's when none was picked.
    /// </summary>
    [Serializable]
    public sealed class SavedLanguageSelector : IStartupLocaleSelector
    {
        public Locale GetStartupLocale(ILocalesProvider availableLocales)
            => availableLocales.GetLocale(L10n.LocaleOf(GameLanguages.Interface));
    }
}
