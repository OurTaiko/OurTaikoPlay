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
    /// clock, above the lanes.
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

        /// <summary>One line, on the music from 2.2 s to 2.9 s: over the music's 2.5 s and clear of the chart's 2 s.</summary>
        const string OffsetScript = "[Script Info]\nPlayResX: 1920\nPlayResY: 1080\n\n[V4+ Styles]\n" +
            "Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding\n" +
            "Style: Default,Arial,64,&H00FFFFFF,&H000000FF,&H00000000,&H80000000,0,0,0,0,100,100,0,0,1,4,3,2,40,40,60,1\n\n" +
            "[Events]\nFormat: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\n" +
            "Dialogue: 0,0:00:02.20,0:00:02.90,Default,,0,0,0,,music line\n";

        static readonly Color32 Sung = new Color32(255, 255, 255, 255), Unsung = new Color32(255, 0, 0, 255);
        static SongDefinition song;
        static string folder;

        [UnityTest]
        public IEnumerator KaraokeLinesFollowTheSongClockAboveTheLane()
        {
            PlayScene play = null;
            try
            {
                yield return Play(false, false, p => play = p);
                var view = play.Lyrics;
                Assert.That(view, Is.Not.Null);
                Assert.That(view.transform.parent, Is.SameAs(play.firstLane.transform.parent));
                Assert.That(view.transform.GetSiblingIndex(), Is.EqualTo(play.firstLane.transform.GetSiblingIndex() + 1), "drawn just above the lane");
                Assert.That(view.Shown, Is.Empty);
                yield return Wait(() => play.SongTime >= 1.3, "The song did not reach the first line.");
                var line = view.Shown.Single();
                var text = view.TextOf(line);
                Assert.That(text.textInfo.characterCount, Is.EqualTo(4));
                Assert.That(text.font, Is.SameAs(UiFonts.Subtitles.font), "every language's lyrics are drawn in the subtitle face");
                Assert.That(Colour(text, 0), Is.EqualTo(Sung), "the first syllable is being sung");
                Assert.That(Colour(text, 2), Is.EqualTo(Unsung), "the second is not yet");
                // Bottom centre, MarginV above the bottom of 1080.
                var rect = (RectTransform)text.transform.parent;
                Assert.That(rect.anchoredPosition.y, Is.EqualTo(-(1080 - 60)).Within(.01));
                Assert.That(rect.pivot, Is.EqualTo(new Vector2(.5f, 0)));
                Assert.That(text.fontSharedMaterial.GetFloat(ShaderUtilities.ID_OutlineWidth), Is.GreaterThan(0));
                Assert.That(text.fontSharedMaterial.IsKeywordEnabled(ShaderUtilities.Keyword_Underlay), Is.True, "Shadow 3");
                yield return Wait(() => play.SongTime >= 2.2, "The song did not reach the second syllable.");
                Assert.That(Colour(text, 2), Is.EqualTo(Sung));
                TestCapture.Capture("Lyrics.png");
                yield return Wait(() => play.SongTime >= 3.7, "The song did not reach the late line.");
                Assert.That(view.Shown.Select(l => l.Text), Is.EqualTo(new[] { "late line" }));
                Assert.That(((RectTransform)view.TextOf(view.Shown[0]).transform.parent).pivot, Is.EqualTo(new Vector2(.5f, 1)), "\\an8: top centre");
            }
            finally { Cleanup(); }
        }

        /// <summary>The offsets move the chart against the music; the lines are timed on the music and stay with it.</summary>
        [UnityTest]
        public IEnumerator ThePlayersAudioOffsetDoesNotMoveTheLines()
        {
            PlayScene play = null;
            try
            {
                yield return Play(true, false, p => play = p, new GameSettings { play = new PlaySettings { audioOffsetMs = 500 } }, OffsetScript);
                yield return Wait(() => play.Practice?.Progress != null && play.IsPaused, "Practice did not open paused.");
                // Paused on the second measure, the clock stands still: the chart at 2 s, the music 500 ms on, at 2.5 s.
                play.Practice.MoveMeasure(1);
                yield return Wait(() => play.SongTime >= 2.4, "Practice did not move to the second measure.");
                Assert.That(play.SongTime, Is.EqualTo(2.5).Within(0.05), "the music's place at the chart's 2 s");
                yield return null;
                Assert.That(play.Lyrics.Shown.Select(l => l.Text), Is.EqualTo(new[] { "music line" }), "the line of the music's 2.5 s, not of the chart's 2 s");
            }
            finally { Cleanup(); }
        }

        [UnityTest]
        public IEnumerator PracticeShowsTheLineOfTheMeasureItMovesTo()
        {
            PlayScene play = null;
            try
            {
                yield return Play(true, false, p => play = p);
                Assert.That(play.IsPractice, Is.True);
                yield return Wait(() => play.Practice?.Progress != null && play.IsPaused, "Practice did not open paused.");
                // Measure 3 starts at 4 s (BPM 120): the late line, while paused.
                play.Practice.MoveMeasure(1); play.Practice.MoveMeasure(1);
                yield return Wait(() => play.SongTime >= 3.5 && play.Lyrics.Shown.Count == 1, "The third measure's line did not show.");
                Assert.That(play.Lyrics.Shown.Single().Text, Is.EqualTo("late line"));
                play.Practice.MoveMeasure(-1); play.Practice.MoveMeasure(-1);
                yield return Wait(() => play.SongTime < 1, "Practice did not move back to the first measure.");
                yield return null;
                Assert.That(play.Lyrics.Shown, Is.Empty);
            }
            finally { Cleanup(); }
        }

        [UnityTest]
        public IEnumerator TwoPlayersHaveThemAboveTheSecondLaneAndTheSettingTurnsThemOff()
        {
            PlayScene play = null;
            try
            {
                yield return Play(false, true, p => play = p);
                Assert.That(play.secondLane, Is.Not.Null);
                Assert.That(play.Lyrics.transform.GetSiblingIndex(), Is.EqualTo(play.secondLane.transform.GetSiblingIndex() + 1));
            }
            finally { Cleanup(); }
            yield return null;

            try
            {
                yield return Play(false, false, p => play = p, new GameSettings { display = new DisplaySettings { lyrics = false } });
                Assert.That(play.Lyrics, Is.Null);
            }
            finally { Cleanup(); }
        }

        static Color32 Colour(TMP_Text text, int character)
        {
            var info = text.textInfo.characterInfo[character];
            return text.textInfo.meshInfo[info.materialReferenceIndex].colors32[info.vertexIndex];
        }

        static IEnumerator Play(bool practice, bool twoPlayers, Action<PlayScene> started, GameSettings settings = null, string script = Script)
        {
            SettingManager.EnsureInstance().UseUnsaved(settings ?? new GameSettings());
            folder = Path.Combine(Application.temporaryCachePath, "lyrics-flow");
            Directory.CreateDirectory(folder);
            string file = Path.Combine(folder, "song.ass");
            File.WriteAllText(file, script);
            song = ScriptableObject.CreateInstance<SongDefinition>();
            song.chart = new TextAsset(Chart);
            song.music = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/OurTaiko/DefaultSkin/Sounds/entry/bgm.ogg");
            song.lyrics = new[] { LyricSource.FromFile(file) };
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene); yield return null;
            var switcher = SceneSwitcher.Instance;
            switcher.PracticeMode = practice;
            if (twoPlayers) switcher.SetSeats(Side.P1, Side.P2); else switcher.SetSeats(Side.P1);
            yield return TestPlay.Open(song, new SeatPlay("Oni", true), new SeatPlay(twoPlayers ? "Oni" : null, true));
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
