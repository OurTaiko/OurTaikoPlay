using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using ItemKind = OurTaiko.SongSelectManager.ItemKind;

namespace OurTaiko.Tests
{
    /// <summary>
    /// The play backdrop in a real play: its bands loop from the start, and crossing the clear line
    /// brings each band's clear clip in over them, with the fifth dancer.
    /// </summary>
    public sealed class StageFlowTests
    {
        /// <summary>
        /// 32 notes in two measures, then nothing for a long while: an autoplayed full combo is over
        /// the clear line with the song still running.
        /// </summary>
        static string Chart(string course) =>
            $"TITLE:Stage\nBPM:240\nCOURSE:{course}\nLEVEL:1\n#START\n1111111111111111,\n1111111111111111,\n" + string.Concat(Enumerable.Repeat("0,\n", 60)) + "#END";

        [UnityTest]
        public IEnumerator TheBandsChangeWhenThePlayerClears()
        {
            var song = ScriptableObject.CreateInstance<SongDefinition>();
            song.chart = new TextAsset("SCENEPRESET:TOHO\n" + Chart("Oni"));
            try
            {
                TestStage.Require("TOHO");
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                yield return null;
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene);
                yield return null;
                yield return TestPlay.Open(song, autoPlay: true);
                yield return WaitForScene(SceneSwitcher.GameScene);
                var play = Object.FindAnyObjectByType<PlayScene>();
                Assert.That(Bands(play).Select(b => b.name), Is.EqualTo(new[] { "StageUpper", "StageLower" }));
                Assert.That((play.stage.Choice.Preset, play.stage.Choice.Header, play.stage.Choice.Scene, play.stage.Choice.Troupe), Is.EqualTo(("TOHO", "toho", "toho", "toho")),
                    "The chart names its backdrop.");
                yield return Until(() => Bands(play).All(b => b.Seconds > 0.3), 5);
                Assert.That(play.Lane1.Shown.IsClear, Is.False);
                Assert.That(Bands(play).Select(b => (b.ClearAlpha, b.Clear.RunCount)), Has.All.EqualTo((0f, 0)), "Only the everyday clips before the clear.");
                Assert.That(Bands(play).Select(b => b.Layers[0].RunCount), Has.All.EqualTo(1));
                TestCapture.Capture("StageNormal.png");

                yield return Until(() => play.Lane1.Shown.IsClear, 15);
                yield return Until(() => Bands(play).All(b => b.ClearAlpha >= 1), 2);
                Assert.That(Bands(play).Select(b => b.ClearSeconds), Has.All.InRange(0.2, 1.5), "The clear clips started when the gauge crossed the line.");
                // The clear scene is in, and the fifth dancer has come.
                yield return Until(() => play.stage.scene.ClearSeconds > 2 && play.stage.dancers.Troupe.Active == 5
                    && Enumerable.Range(0, 5).All(slot => play.stage.dancers.Troupe.FrameOf(slot) >= 80), 10);
                Assert.That(Bands(play).Select(b => b.Clear.RunCount), Has.All.GreaterThan(0));
                // Every dancer is drawn, each over the whole stage (its clip says where it stands).
                var drawn = play.stage.dancers.GetComponentsInChildren<UnityEngine.UI.MaskableGraphic>();
                Assert.That(drawn.Length, Is.EqualTo(5));
                Assert.That(drawn.Select(g => g.rectTransform.rect.size), Has.All.EqualTo(new Vector2(1920, 1080)));
                TestCapture.Capture("StageClear.png");
            }
            finally
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            }
        }

        /// <summary>Each header follows its own player: 1P clears here, 2P (who plays nothing) does not.</summary>
        [UnityTest]
        public IEnumerator EachPlayersHeaderFollowsItsOwnGauge()
        {
            var song = ScriptableObject.CreateInstance<SongDefinition>();
            song.chart = new TextAsset("SCENEPRESET:MIKU\n" + Chart("Oni"));
            try
            {
                TestStage.Require("MIKU");
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                yield return null;
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene);
                yield return null;
                yield return Waits.Until(() => !SceneSwitcher.Instance.IsInputBlocked, "The menu scene kept its input blocked.");
                SceneSwitcher.Instance.SetSeats(Side.P1, Side.P2);
                yield return TestPlay.Open(song, new SeatPlay("Oni", true), new SeatPlay("Oni", false));
                yield return WaitForScene(SceneSwitcher.DoublePlayScene);
                var play = Object.FindAnyObjectByType<PlayScene>();
                Assert.That(play.stage.headers.Select(b => (b.name, b.player, b.Layers[0].clip)), Is.EqualTo(new[] { ("StageUpper", 0, "normal"), ("StageUpper2P", 1, "normal") }),
                    "Both players have the same header.");
                yield return Until(() => play.Lanes[0].Shown.IsClear && play.stage.headers[0].ClearAlpha >= 1, 15);
                Assert.That(play.Lanes[1].Shown.IsClear, Is.False);
                Assert.That((play.stage.headers[1].ClearAlpha, play.stage.headers[1].Clear.RunCount, play.stage.headers[1].Layers[0].RunCount), Is.EqualTo((0f, 0, 1)));
                TestCapture.Capture("StageTwoPlayers.png");
            }
            finally
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            }
        }

        /// <summary>
        /// A local song in a box.def folder that names a backdrop plays on it; its own SCENEPRESET
        /// comes first.
        /// </summary>
        [UnityTest]
        public IEnumerator AFoldersScenePresetIsForTheSongsOpenedFromIt()
        {
            string root = System.IO.Path.Combine(Application.temporaryCachePath, "stage-songs-" + System.Guid.NewGuid().ToString("N"));
            void Write(string relative, string text)
            {
                string path = System.IO.Path.Combine(root, relative);
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
                System.IO.File.WriteAllText(path, text);
            }
            Write("Outer/box.def", "#TITLE:Outer\n#SCENEPRESET:MIKU\n");
            Write("Outer/Inner/box.def", "#TITLE:Inner\n#SCENEPRESET:TOHO\n");
            Write("Outer/Inner/a.tja", Chart("Oni"));
            Write("Outer/Inner/b.tja", "SCENEPRESET:GUMI\n" + Chart("Oni"));
            Write("Outer/Inner/c.tja", "SCENEPRESET:no such backdrop\n" + Chart("Oni"));
            try
            {
                TestStage.Require("TOHO");
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                yield return null;
                TestData.UseServers();
                LocalSongLibrary.EnsureInstance().UseRoot(root);
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.SongSelectScene);
                yield return null;
                var manager = Object.FindAnyObjectByType<SongSelectScene>().Manager;
                int Board(string title) => Enumerable.Range(0, manager.Items.Count)
                    .First(i => manager.Items[i].Kind == ItemKind.Folder && manager.Folders[manager.Items[i].Folder].Title == title);
                // Local, then Outer inside it, then Inner inside that.
                foreach (string title in new[] { SongSelectManager.LocalTitle, "Outer", "Inner" })
                {
                    manager.OpenFolderAt(Board(title));
                    yield return null;
                }
                var boards = manager.Items.Where(i => i.Kind == ItemKind.Song).ToArray();
                Assert.That(boards.Length, Is.EqualTo(3));
                Assert.That(boards.Select(manager.ScenePresetsOf), Has.All.EqualTo(new[] { "TOHO", "MIKU" }),
                    "The folders a song was opened from, the nearest first; Local names none.");
                var third = boards.First(b => b.Info.ScenePreset == "no such backdrop");
                var switcher = SceneSwitcher.Instance;
                yield return Waits.Until(() => !switcher.IsInputBlocked, "The song select kept its input blocked.");
                switcher.Select(new PlayRequest(third.Song, new[] { new SeatPlay(null, true), new SeatPlay(null, false) }, manager.ScenePresetsOf(third)));
                Assert.That(switcher.Request.ScenePresets(third.Info.ScenePreset), Is.EqualTo(new[] { "no such backdrop", "TOHO", "MIKU" }), "The chart's own counts most.");
                yield return SceneManager.LoadSceneAsync(switcher.SelectedPlayScene);
                yield return WaitForScene(SceneSwitcher.GameScene);
                // A play that is not opened from a folder has only the chart's.
                Assert.That(switcher.Request.ScenePresets("GUMI"), Has.Length.EqualTo(3));
                var play = Object.FindAnyObjectByType<PlayScene>();
                Assert.That((play.stage.Choice.Preset, play.stage.Choice.Header), Is.EqualTo(("TOHO", "toho")),
                    "The chart names a backdrop the game does not have, so its nearest folder's is the one.");
            }
            finally
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                // Back to the test songs TestData set up, not the player's own Songs folder.
                LocalSongLibrary.EnsureInstance().UseRoot(TestSongs.Root);
                System.IO.Directory.Delete(root, true);
            }
        }

        /// <summary>
        /// A chart's BGIMAGE in a real play, as in OpenTaiko: the picture in place of the headers and
        /// the scene, the dancers, the drumroll effect, the stand and the crowd over it.
        /// </summary>
        [UnityTest]
        public IEnumerator AChartsBackgroundPictureTakesTheHeadersAndTheScenesPlace()
        {
            PlayScene play = null;
            yield return PlayWithPicture(false, false, p => play = p);
            try
            {
                var stage = play.stage;
                var backdrop = play.backdrop;
                Assert.That(backdrop.Shown, Is.EqualTo(ChartBackdrop.Picture));
                Assert.That(backdrop.picture.texture.width, Is.EqualTo(16));
                Assert.That(backdrop.picture.transform.parent, Is.SameAs(backdrop.transform), "The picture is in the movie's container.");
                Assert.That(Alpha(stage.headers[0]), Is.EqualTo(0));
                Assert.That(Alpha(stage.scene), Is.EqualTo(0));
                Assert.That(new Component[] { stage.dancers, stage.footer, stage.crowd }.Concat(stage.renda).Select(Alpha), Has.All.EqualTo(1));
                Assert.That(backdrop.blackout.enabled, Is.False);
                yield return Until(() => stage.dancers.Troupe.Active > 0, 5);
                TestCapture.Capture("StageBackgroundImage.png");
            }
            finally { EndPictureTest(); }
        }

        /// <summary>Two players: the picture takes both headers' place (Play.Double has no scene), each player's drumroll effect stays.</summary>
        [UnityTest]
        public IEnumerator BothPlayersHeadersGiveWayToTheBackgroundPicture()
        {
            PlayScene play = null;
            yield return PlayWithPicture(false, true, p => play = p);
            try
            {
                var stage = play.stage;
                Assert.That(stage.headers.Length, Is.EqualTo(2));
                Assert.That(play.backdrop.ShowsPicture, Is.True);
                Assert.That(stage.headers.Select(Alpha), Has.All.EqualTo(0));
                Assert.That(stage.renda.Select(Alpha), Has.All.EqualTo(1));
            }
            finally { EndPictureTest(); }
        }

        /// <summary>
        /// Practice shows the picture too, and its menu turns it off and on for the song: the headers
        /// and the scene come back while it is off.
        /// </summary>
        [UnityTest]
        public IEnumerator PracticesMenuTurnsTheBackgroundPictureOffAndOn()
        {
            PlayScene play = null;
            yield return PlayWithPicture(true, false, p => play = p);
            try
            {
                Assert.That(play.IsPractice, Is.True);
                var stage = play.stage;
                var backdrop = play.backdrop;
                yield return Waits.Until(() => play.IsPaused, "Practice did not open on its menu.", 10);
                Assert.That(backdrop.ShowsPicture, Is.True);
                var row = play.pauseMenu.pictureToggle.value.transform.parent.gameObject;
                Assert.That(row.activeInHierarchy, Is.True, "The menu offers the picture the song has.");
                Assert.That(play.pauseMenu.movieToggle.value.transform.parent.gameObject.activeSelf, Is.False, "The song has no movie.");
                Assert.That(play.pauseMenu.pictureToggle.value.text, Is.EqualTo(L10n.Get("Settings", "value.on")));
                play.StepPicture(1);
                Assert.That(backdrop.Shown, Is.EqualTo(ChartBackdrop.Stage));
                Assert.That(backdrop.HasPicture, Is.True, "Off, the picture stays loaded to turn on again.");
                Assert.That(backdrop.picture.enabled, Is.False);
                Assert.That(Alpha(stage.headers[0]), Is.EqualTo(1));
                Assert.That(Alpha(stage.scene), Is.EqualTo(1));
                Assert.That(play.pauseMenu.pictureToggle.value.text, Is.EqualTo(L10n.Get("Settings", "value.off")));
                Assert.That(SettingManager.EnsureInstance().Settings.display.backgroundImage, Is.True, "Only this song's play changes.");
                play.StepPicture(-1);
                Assert.That(backdrop.ShowsPicture, Is.True);
                Assert.That(Alpha(stage.headers[0]), Is.EqualTo(0));
            }
            finally { EndPictureTest(); }
        }

        /// <summary>
        /// With the setting off the picture is not shown but the menu can turn it on for the song,
        /// and a restart and the switch to practice keep that.
        /// </summary>
        [UnityTest]
        public IEnumerator ThePauseMenuTurnsAPictureOnForTheSongThroughRestartAndModeSwitch()
        {
            PlayScene play = null;
            yield return PlayWithPicture(false, false, p => play = p, new GameSettings { display = new DisplaySettings { backgroundImage = false } });
            try
            {
                Assert.That(play.backdrop.ShowsPicture, Is.False);
                Assert.That(play.backdrop.HasPicture, Is.True);
                Assert.That(Alpha(play.stage.headers[0]), Is.EqualTo(1));
                play.TogglePause();
                yield return Waits.Until(() => play.IsPaused, "The play did not pause.", 10);
                Assert.That(play.pauseMenu.pictureToggle.value.text, Is.EqualTo(L10n.Get("Settings", "value.off")));
                play.StepPicture(1);
                Assert.That(play.backdrop.ShowsPicture, Is.True);
                var switcher = SceneSwitcher.Instance;
                play.Restart();
                yield return Waits.Until(() => Object.FindAnyObjectByType<PlayScene>() is PlayScene next && next != play && next.Session != null && !switcher.IsInputBlocked, "The play did not restart.", 20);
                var again = Object.FindAnyObjectByType<PlayScene>();
                Assert.That(again.backdrop.ShowsPicture, Is.True, "The restart keeps the song's choice.");
                // And so does the switch to practice of the same song.
                Assert.That(switcher.SwitchToPractice(0, BranchRoute.Normal), Is.True);
                yield return Waits.Until(() => Object.FindAnyObjectByType<PlayScene>() is PlayScene next && next.IsPractice && next.Session != null && !switcher.IsInputBlocked, "Practice did not open.", 20);
                var practice = Object.FindAnyObjectByType<PlayScene>();
                Assert.That(practice.backdrop.ShowsPicture, Is.True, "The mode switch keeps the song's choice.");
                Assert.That(SettingManager.EnsureInstance().Settings.display.backgroundImage, Is.False);
            }
            finally { EndPictureTest(); }
        }

        /// <summary>A stage part's opacity: the chart backdrop hides parts by their CanvasGroup.</summary>
        static float Alpha(Component part) => part.GetComponent<CanvasGroup>().alpha;

        string picturePath;

        /// <summary>Opens a play of a chart whose BGIMAGE is a 16×9 PNG of one colour: practice or not, one player or two.</summary>
        IEnumerator PlayWithPicture(bool practice, bool twoPlayers, System.Action<PlayScene> started, GameSettings settings = null)
        {
            SettingManager.EnsureInstance().UseUnsaved(settings ?? new GameSettings());
            picturePath = System.IO.Path.Combine(Application.temporaryCachePath, "stage-bgimage-" + System.Guid.NewGuid().ToString("N") + ".png");
            var texture = new Texture2D(16, 9, TextureFormat.RGBA32, false);
            texture.SetPixels(Enumerable.Repeat(new Color(0.2f, 0.6f, 1f), 16 * 9).ToArray());
            System.IO.File.WriteAllBytes(picturePath, texture.EncodeToPNG());
            Object.Destroy(texture);
            var song = ScriptableObject.CreateInstance<SongDefinition>();
            song.chart = new TextAsset("SCENEPRESET:TOHO\n" + Chart("Oni"));
            song.backgroundImagePath = picturePath;
            TestStage.Require("TOHO");
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene);
            yield return null;
            var switcher = SceneSwitcher.Instance;
            switcher.PracticeMode = practice;
            if (twoPlayers) switcher.SetSeats(Side.P1, Side.P2); else switcher.SetSeats(Side.P1);
            yield return TestPlay.Open(song, new SeatPlay("Oni", true), new SeatPlay(twoPlayers ? "Oni" : null, true));
            yield return Waits.Until(() => !switcher.IsInputBlocked && SceneManager.GetActiveScene().name == switcher.SelectedPlayScene, "The play scene did not open.", 20);
            var play = Object.FindAnyObjectByType<PlayScene>();
            yield return Waits.Until(() => play.Session != null, "The play did not start.", 20);
            started(play);
        }

        void EndPictureTest()
        {
            if (SceneSwitcher.Instance != null)
            {
                SceneSwitcher.Instance.PracticeMode = false;
                Object.Destroy(SceneSwitcher.Instance.gameObject);
            }
            if (picturePath != null) System.IO.File.Delete(picturePath);
            picturePath = null;
            SettingManager.EnsureInstance().UseUnsaved(new GameSettings());
        }

        static StageBandView[] Bands(PlayScene play) => new[] { play.stage.headers[0], play.stage.scene };

        static IEnumerator Until(System.Func<bool> done, float seconds) =>
            Waits.Until(done, "Timed out waiting for the backdrop.", seconds);

        static IEnumerator WaitForScene(string scene)
        {
            float deadline = Time.realtimeSinceStartup + 20;
            do { yield return null; Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline)); }
            while (SceneSwitcher.Instance.IsSwitching || SceneManager.GetActiveScene().name != scene);
            yield return null;
        }
    }
}
