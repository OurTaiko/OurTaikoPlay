using System;
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace OurTaiko.Tests
{
    /// <summary>The way into a mode played with others online, as a player takes it.</summary>
    public static class OnlineModePicks
    {
        /// <summary>From Entry, its mode list up: 多人模式's board, then the mode's card.</summary>
        public static IEnumerator Enter(EntryScene entry, string scene)
        {
            int board = Array.FindIndex(entry.Modes, mode => mode.Scene == SceneSwitcher.OnlineModesScene);
            Assert.That(board, Is.Not.Negative, "Entry has no 多人模式.");
            entry.Ka(board - entry.Flow.SelectedMode);
            yield return new WaitForSecondsRealtime(.8f);
            entry.Don();
            yield return Arrive(SceneSwitcher.OnlineModesScene);
            var picker = Object.FindAnyObjectByType<OnlineModesScene>();
            for (int i = 0; i < picker.Modes.Count && picker.Modes[picker.Front].scene != scene; i++) picker.Turn(1);
            Assert.That(picker.Modes[picker.Front].scene, Is.EqualTo(scene));
            picker.Decide();
            yield return Arrive(scene);
        }

        public static IEnumerator Arrive(string scene) => Waits.Until(
            () => SceneManager.GetActiveScene().name == scene && !SceneSwitcher.Instance.IsInputBlocked, "Never came to " + scene + ".");
    }
}
