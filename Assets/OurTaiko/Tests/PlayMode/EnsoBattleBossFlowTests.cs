using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace OurTaiko.Tests
{
    // Each boss throws its own things across the lane, one set in normal time and another in GOGO time.
    [RequiresEnsoBattle]
    public sealed class EnsoBattleBossFlowTests
    {
        // The guest P1's progress in the series being played.
        static string Key => OurTaiko.Battle.BattleProgress.Prefix(OurTaiko.Battle.BattleSeriesCatalog.Current, "P1");
        static readonly string[] Saved = { "stage", "bond", "hp", "exp", "beaten", "orbs", "orbRewards", "power", "stones", "moves" };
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
            PlayerPrefs.SetInt(Key + "beaten", 0);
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

        // Opens Play.RPG on `stage`'s boss with `chart`; hp: what is left of the boss's life (0: all of it).
        IEnumerator Fight(int stage, int bond, string chart, bool autoPlay, int hp = 0)
        {
            PlayerPrefs.SetInt(Key + "stage", stage);
            PlayerPrefs.SetInt(Key + "bond", bond);
            PlayerPrefs.SetInt(Key + "exp", 0);
            PlayerPrefs.SetInt(Key + "beaten", 0);
            if (hp > 0) PlayerPrefs.SetInt(Key + "hp", hp); else PlayerPrefs.DeleteKey(Key + "hp");
            var song = ScriptableObject.CreateInstance<SongDefinition>();
            song.chart = new TextAsset("TITLE:Enso Battle Boss\nBPM:240\nCOURSE:Easy\nLEVEL:1\n#START\n" + chart + "#END");
            song.music = null;
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            var switcher = SceneSwitcher.EnsureInstance();
            yield return null;
            switcher.Play(PlayRequest.EnsoBattle(song, "Easy", autoPlay, 0));
            yield return Waits.Until(() => SceneSwitcher.CurrentScene == SceneSwitcher.RpgPlayScene && !switcher.IsInputBlocked, seconds: 15);
            battle = Object.FindAnyObjectByType<PlayScene>();
            yield return Waits.Until(() => { if (battle.IsPaused) battle.TogglePause(); return battle.Battle != null; }, seconds: 12);
            Assert.That(battle.Battle.Round.IsBoss, Is.True);
        }

        PlayScene battle;

        // Whether a picture whose name starts with `picture` is drawn on the battle's field or its HUD.
        bool Drawn(string picture)
        {
            var field = PlayfieldMask.FindViewport(battle.gameObject.scene).Find("Battle Field");
            var hud = battle.resultPanel.GetComponentInParent<Canvas>().transform.Find("Battle HUD");
            return field.GetComponentsInChildren<RawImage>().Concat(hud.GetComponentsInChildren<RawImage>()).Any(image => image.enabled
                && image.texture != null && image.texture.name.StartsWith(picture, System.StringComparison.Ordinal));
        }

        static void Capture(string name)
        {
            if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null) TestCapture.Capture(name);
        }

        // The stage, its bond level, the boss's standing picture and the one it falls back in.
        static readonly object[] Thrown =
        {
            new object[] { 2, 13, "boss_ghost_wood", "boss_ghost_wood" }, new object[] { 10, 64, "boss_dragon_head", "boss_dragon_king_fall" },
        };

        [UnityTest]
        public IEnumerator ASpecialThrowsTheBossOffAndItFallsBack([ValueSource(nameof(Thrown))] object[] boss)
        {
            int stage = (int)boss[0];
            string standing = (string)boss[2], falling = (string)boss[3];
            // Easy fires its first special at 30 notes.
            yield return Fight(stage, (int)boss[1], "1111111111111111,\n1111111111111111,\n0,\n0,\n0,\n0,\n0,\n0,\n", true);
            yield return Waits.Until(() => Drawn(standing), "The boss does not come in", seconds: 4);
            yield return Waits.Until(() => battle.Battle.Round.SkillsFired == 1, seconds: 12);
            yield return Waits.Until(() => !Drawn(standing) && !Drawn(falling), "The special does not throw the boss out of sight", seconds: 4);
            yield return Waits.Until(() => Drawn(falling), "The boss does not fall back", seconds: 3);
            Capture("RpgBoss" + stage + "FallsBack.png");
            yield return Waits.Until(() => Drawn(standing), "The boss does not stand again", seconds: 4);
        }

        // The stage, its bond level, and the picture the beaten boss shakes in.
        static readonly object[] Beaten = { new object[] { 2, 13, "boss_ghost_wood" }, new object[] { 8, 52, "boss_phoenix" }, new object[] { 11, 65, "boss_maou_sob" } };

        [UnityTest]
        public IEnumerator ABeatenBossIsSealedAndBursts([ValueSource(nameof(Beaten))] object[] boss)
        {
            int stage = (int)boss[0];
            string dying = (string)boss[2];
            // One point of life: the first note beats it. オート never misses, so the banner says フルコンボ.
            yield return Fight(stage, (int)boss[1], "1000,\n0,\n", true, hp: 1);
            yield return Waits.Until(() => battle.Battle.Round.BossHp == 0, seconds: 8);
            Assert.That(Drawn("boss_seal"), Is.False, "The finish waits for the song's end");
            yield return Waits.Until(() => Drawn("boss_seal"), "The beaten boss is not sealed", seconds: 8);
            Assert.That(Drawn(dying), Is.True);
            yield return new WaitForSecondsRealtime(.45f);
            Capture("RpgBoss" + stage + "Sealed.png");
            yield return Waits.Until(() => Drawn("boss_seal_shards"), "The seal does not shatter", seconds: 4);
            yield return Waits.Until(() => Drawn("fc_text"), "No フルコンボ over the win band", seconds: 4);
            Assert.That(Drawn("boss_win_band"), Is.True);
            yield return new WaitForSecondsRealtime(.8f);
            Capture("RpgBoss" + stage + "Won.png");
            Assert.That(Drawn(dying) || Drawn("boss_maou") || Drawn("boss_chick"), Is.False, "The boss is gone");
        }

        [UnityTest]
        public IEnumerator ABossLeftStandingStaysUnderTheEndBanner()
        {
            // Nobody plays: the notes pass, the boss keeps its life.
            yield return Fight(6, 40, "1000,\n0,\n", false);
            yield return Waits.Until(() => Drawn("battle_end_banner"), "No end banner", seconds: 12);
            Assert.That(Drawn("boss_seal"), Is.False);
            Assert.That(Drawn("boss_scylla"), Is.True);
            Assert.That(battle.Battle.Round.BossHp, Is.EqualTo(battle.Battle.Round.BossMax));
            yield return new WaitForSecondsRealtime(.5f);
            Capture("RpgBoss6EndBanner.png");
        }
    }
}
