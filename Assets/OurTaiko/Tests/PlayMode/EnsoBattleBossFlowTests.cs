using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace OurTaiko.Tests
{
    // Each boss throws its own things across the lane, one set in normal time and another in GOGO time.
    public sealed class EnsoBattleBossFlowTests
    {
        const string Key = "EnsoBattle.v1.P1.";
        static readonly string[] Saved = { "stage", "bond", "hp", "exp", "cleared" };
        readonly int?[] before = new int?[Saved.Length];

        [SetUp]
        public void KeepProgress()
        {
            for (int i = 0; i < Saved.Length; i++)
                before[i] = PlayerPrefs.HasKey(Key + Saved[i]) ? PlayerPrefs.GetInt(Key + Saved[i]) : (int?)null;
        }

        [TearDown]
        public void RestoreProgress()
        {
            for (int i = 0; i < Saved.Length; i++)
                if (before[i].HasValue) PlayerPrefs.SetInt(Key + Saved[i], before[i].Value); else PlayerPrefs.DeleteKey(Key + Saved[i]);
            PlayerPrefs.Save();
        }

        // The stage, the bond level it opens at, and a picture of its normal and of its GOGO patterns.
        static readonly object[] Bosses =
        {
            new object[] { 2, 13, "wood_chick", "wood_chick" }, new object[] { 4, 28, "basil_rock", "basil_dust_alt" },
            new object[] { 6, 40, "scylla_bubble_big", "scylla_ink_skull" }, new object[] { 8, 52, "phoenix_fireball", "phoenix_smoke" },
            new object[] { 10, 64, "dragon_crystal_small", "dragon_explosion" }, new object[] { 11, 65, "maou_head", "maou_head" },
        };

        [UnityTest]
        public IEnumerator TheBossInterceptsInNormalAndInGogoTime([ValueSource(nameof(Bosses))] object[] boss)
        {
            int stage = (int)boss[0];
            PlayerPrefs.SetInt(Key + "stage", stage);
            PlayerPrefs.SetInt(Key + "bond", (int)boss[1]);
            PlayerPrefs.SetInt(Key + "exp", 0);
            PlayerPrefs.SetInt(Key + "cleared", 0);
            PlayerPrefs.DeleteKey(Key + "hp");
            var song = ScriptableObject.CreateInstance<SongDefinition>();
            // A second a measure: four in normal time, then GOGO time.
            song.chart = new TextAsset("TITLE:Enso Battle Boss\nBPM:240\nCOURSE:Easy\nLEVEL:1\n#START\n"
                + "1000,\n1000,\n1000,\n1000,\n#GOGOSTART\n1000,\n1000,\n1000,\n1000,\n1000,\n1000,\n#GOGOEND\n0,\n#END");
            song.music = null;
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            var switcher = SceneSwitcher.EnsureInstance();
            yield return null;
            switcher.Play(PlayRequest.EnsoBattle(song, "Easy", true, 0));
            yield return Waits.Until(() => SceneSwitcher.CurrentScene == SceneSwitcher.RpgPlayScene && !switcher.IsInputBlocked, seconds: 15);
            var battle = Object.FindAnyObjectByType<PlayScene>();
            yield return Waits.Until(() => { if (battle.IsPaused) battle.TogglePause(); return battle.Battle != null; }, seconds: 12);
            Assert.That(battle.Battle.Round.IsBoss, Is.True);
            var hud = battle.resultPanel.GetComponentInParent<Canvas>().transform.Find("Battle HUD");
            int Shown(string picture) => hud.GetComponentsInChildren<RawImage>().Count(image => image.enabled && image.texture != null
                && image.texture.name == picture);

            string normal = (string)boss[2], gogo = (string)boss[3];
            yield return Waits.Until(() => Shown(normal) > 0, normal + " is not thrown in normal time", seconds: 6);
            yield return new WaitForSecondsRealtime(.25f);
            if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
                TestCapture.Capture("RpgBoss" + stage + "Normal.png");
            // The Ghost Wood's GOGO chicks come three at a time; the others' GOGO patterns have pictures of their own.
            int wanted = stage == 2 ? 3 : 1;
            yield return Waits.Until(() => Shown(gogo) >= wanted, gogo + " is not thrown in GOGO time", seconds: 10);
            yield return new WaitForSecondsRealtime(.4f);
            if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
                TestCapture.Capture("RpgBoss" + stage + "Gogo.png");
        }
    }
}
