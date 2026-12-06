using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace OurTaiko.Tests
{
    // Each special move set in the first slot fires in a real battle and draws its own effect.
    [RequiresEnsoBattle]
    public sealed class EnsoBattleMovesFlowTests
    {
        // The guest P1's progress in the series being played.
        static string Key => OurTaiko.Battle.BattleProgress.Prefix(OurTaiko.Battle.BattleSeriesCatalog.Current, "P1");
        static readonly string[] Saved = { "skill.0", "skill.1", "skill.2", "moves", "orbRewards", "power" };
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

        // The move and a picture only its effect draws, late in the cut-in.
        static readonly object[] Moves =
        {
            new object[] { 0, "slash" }, new object[] { 1, "leaf_wind" }, new object[] { 2, "thunder_haze" },
            new object[] { 3, "rocks_tall" }, new object[] { 4, "hacchake_fire" }, new object[] { 5, "bubble_sparkles" },
            new object[] { 6, "beam_sparks" }, new object[] { 7, "cutin_don_punch" }, new object[] { 8, "holy_smoke" },
            new object[] { 9, "true_slash" },
        };

        [UnityTest]
        public IEnumerator TheMoveInTheFirstSlotFiresWithItsOwnEffect([ValueSource(nameof(Moves))] object[] move)
        {
            int id = (int)move[0];
            string picture = (string)move[1];
            PlayerPrefs.SetInt(Key + "moves", 9);
            PlayerPrefs.SetInt(Key + "orbRewards", 1);
            PlayerPrefs.SetInt(Key + "skill.0", id);
            PlayerPrefs.SetInt(Key + "skill.1", 11);
            PlayerPrefs.SetInt(Key + "skill.2", 11);
            var song = ScriptableObject.CreateInstance<SongDefinition>();
            // Easy fires its first special at 30 notes; the rests leave the cut-in time to play out.
            song.chart = new TextAsset("TITLE:Enso Battle Moves\nBPM:240\nCOURSE:Easy\nLEVEL:1\n#START\n"
                + "1111111111111111,\n1111111111111111,\n0,\n0,\n0,\n0,\n0,\n0,\n#END");
            song.music = null;
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            var switcher = SceneSwitcher.EnsureInstance();
            yield return null;
            switcher.Play(PlayRequest.EnsoBattle(song, "Easy", true, 0));
            yield return Waits.Until(() => SceneSwitcher.CurrentScene == SceneSwitcher.RpgPlayScene && !switcher.IsInputBlocked, seconds: 15);
            var battle = Object.FindAnyObjectByType<PlayScene>();
            yield return Waits.Until(() => { if (battle.IsPaused) battle.TogglePause(); return battle.Battle != null && battle.Battle.Round.SkillsFired == 1; }, seconds: 12);
            Assert.That(battle.Battle.Round.LastMove, Is.EqualTo(id));
            var field = PlayfieldMask.FindViewport(battle.gameObject.scene).Find("Battle Field");
            // Unity names an atlas's texture after its file.
            yield return Waits.Until(() => field.GetComponentsInChildren<RawImage>().Any(image => image.enabled && image.texture != null
                && image.texture.name == picture), picture + " is not drawn", seconds: 4);
            Assert.That(field.GetComponentsInChildren<RawImage>().Any(image => image.enabled && image.texture != null
                && image.texture.name.StartsWith("cutin_band", System.StringComparison.Ordinal)), Is.True);
            if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
                TestCapture.Capture("RpgMove" + (id + 1) + ".png");
        }

        // A special's kills are not counted at once: sparkles fly from the fallen to the count, which
        // then ticks up beside a "+N" of its own.
        [UnityTest]
        public IEnumerator ASpecialsKillsFlyToTheCount()
        {
            PlayerPrefs.SetInt(Key + "moves", 1);
            // A best no song here reaches: its banner, which sparkles too, stays away.
            PlayerPrefs.SetInt(Key + "power", 99999);
            PlayerPrefs.SetInt(Key + "skill.0", 0);
            PlayerPrefs.SetInt(Key + "skill.1", 11);
            PlayerPrefs.SetInt(Key + "skill.2", 11);
            var song = ScriptableObject.CreateInstance<SongDefinition>();
            song.chart = new TextAsset("TITLE:Enso Battle Moves\nBPM:240\nCOURSE:Easy\nLEVEL:1\n#START\n"
                + "1111111111111111,\n1111111111111111,\n0,\n0,\n0,\n0,\n0,\n0,\n#END");
            song.music = null;
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            var switcher = SceneSwitcher.EnsureInstance();
            yield return null;
            switcher.Play(PlayRequest.EnsoBattle(song, "Easy", true, 0));
            yield return Waits.Until(() => SceneSwitcher.CurrentScene == SceneSwitcher.RpgPlayScene && !switcher.IsInputBlocked, seconds: 15);
            var battle = Object.FindAnyObjectByType<PlayScene>();
            yield return Waits.Until(() => { if (battle.IsPaused) battle.TogglePause(); return battle.Battle != null && battle.Battle.Round.SkillsFired == 1; }, seconds: 12);
            var hud = battle.resultPanel.GetComponentInParent<Canvas>().transform.Find("Battle HUD");
            bool Drawn(string picture) => hud.GetComponentsInChildren<RawImage>().Any(image => image.enabled && image.texture != null
                && image.texture.name == picture);
            Assert.That(Drawn("kill_panel") && Drawn("kill_digits") && Drawn("chest_count_icon") && Drawn("power_digits"), Is.True);
            Assert.That(Drawn("kill_sparkle") || Drawn("kill_sparkle_small") || Drawn("best_banner_text"), Is.False);
            yield return Waits.Until(() => Drawn("kill_sparkle") || Drawn("kill_sparkle_small"), "No sparkles fly to the count", seconds: 2);
            if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null) TestCapture.Capture("RpgKillSparkles.png");
            yield return Waits.Until(() => Drawn("kill_skill_digits"), "No +N for the special's kills", seconds: 3);
            if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null) TestCapture.Capture("RpgKillAdd.png");
        }
    }
}
