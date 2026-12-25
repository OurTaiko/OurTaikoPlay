using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OurTaiko.Tests
{
    /// <summary>
    /// A chart's LYRICS in the real play scenes (LyricsView): an ASS file with karaoke on the music's
    /// clock.
    /// </summary>
    public sealed class LyricsFlowTests
    {
        const string Chart = "TITLE:Lyrics\nBPM:120\nCOURSE:Oni\nLEVEL:1\n#START\n0010,\n0010,\n0010,\n0010,\n0010,\n0010,\n0010,\n0010,\n#END";
        const string Script = "[Script Info]\nPlayResX: 1920\nPlayResY: 1080\n\n[V4+ Styles]\n" +
            "Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding\n" +
            "Style: Default,Arial,64,&H00FFFFFF,&H000000FF,&H00000000,&H80000000,0,0,0,0,100,100,0,0,1,4,3,2,40,40,60,1\n\n" +
            "[Events]\nFormat: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\n" +
            "Dialogue: 0,0:00:01.00,0:00:03.00,Default,,0,0,0,,{\\k100}かな{\\k100}うた\n" +
            "Dialogue: 0,0:00:03.50,0:00:07.00,Default,,0,0,0,,{\\an8}late line\n";

        static readonly Color32 Sung = new Color32(255, 255, 255, 255), Unsung = new Color32(255, 0, 0, 255);
        static SongDefinition song;
        static string folder;

        [UnityTest]
        public IEnumerator KaraokeLinesFollowTheSongClock()
        {
            PlayScene play = null;
            try
            {
                yield return Play(p => play = p);
                var view = play.Lyrics;
                Assert.That(view, Is.Not.Null);
                Assert.That(view.Shown, Is.Empty);
                yield return Wait(() => play.SongTime >= 1.3, "The song did not reach the first line.");
                var line = view.Shown.Single();
                var text = view.TextOf(line);
                Assert.That(text.textInfo.characterCount, Is.EqualTo(4));
                Assert.That(Colour(text, 0), Is.EqualTo(Sung), "the first syllable is being sung");
                Assert.That(Colour(text, 2), Is.EqualTo(Unsung), "the second is not yet");
                yield return Wait(() => play.SongTime >= 2.2, "The song did not reach the second syllable.");
                Assert.That(Colour(text, 2), Is.EqualTo(Sung));
                TestCapture.Capture("Lyrics.png");
                yield return Wait(() => play.SongTime >= 3.7, "The song did not reach the late line.");
                Assert.That(view.Shown.Select(l => l.Text), Is.EqualTo(new[] { "late line" }));
            }
            finally { Cleanup(); }
        }

        static Color32 Colour(TMP_Text text, int character)
        {
            var info = text.textInfo.characterInfo[character];
            return text.textInfo.meshInfo[info.materialReferenceIndex].colors32[info.vertexIndex];
        }

        static IEnumerator Play(Action<PlayScene> started)
        {
            SettingManager.EnsureInstance().UseUnsaved(new GameSettings());
            folder = Path.Combine(Application.temporaryCachePath, "lyrics-flow");
            Directory.CreateDirectory(folder);
            string file = Path.Combine(folder, "song.ass");
            File.WriteAllText(file, Script);
            song = ScriptableObject.CreateInstance<SongDefinition>();
            song.chart = new TextAsset(Chart);
            song.music = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/OurTaiko/DefaultSkin/Sounds/entry/bgm.ogg");
            song.lyrics = new[] { LyricSource.FromFile(file) };
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene); yield return null;
            var switcher = SceneSwitcher.Instance;
            switcher.PracticeMode = false;
            switcher.SetSeats(Side.P1);
            yield return TestPlay.Open(song, new SeatPlay("Oni", true), new SeatPlay(null, true));
            yield return Wait(() => !switcher.IsInputBlocked && SceneManager.GetActiveScene().name == switcher.SelectedPlayScene, "The play scene did not open.");
            var play = Object.FindAnyObjectByType<PlayScene>();
            yield return Wait(() => play.Session != null, "The play scene made no session.");
            started(play);
        }

        static void Cleanup()
        {
            var play = Object.FindAnyObjectByType<PlayScene>();
            if (play != null) Object.Destroy(play.gameObject);
            if (SceneSwitcher.Instance != null)
            {
                SceneSwitcher.Instance.SetSeats(Side.P1); SceneSwitcher.Instance.PracticeMode = false;
                Object.Destroy(SceneSwitcher.Instance.gameObject);
            }
            if (song != null) { Object.Destroy(song.chart); Object.Destroy(song); song = null; }
            if (folder != null && Directory.Exists(folder)) Directory.Delete(folder, true);
            SettingManager.EnsureInstance().UseUnsaved(new GameSettings());
        }

        static IEnumerator Wait(Func<bool> condition, string message) => Waits.Until(condition, message);
    }
}
