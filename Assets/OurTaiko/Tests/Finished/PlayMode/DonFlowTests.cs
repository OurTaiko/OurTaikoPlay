using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using NUnit.Framework;
using OurTaiko.Chara;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    /// <summary>
    /// The 3D Don ported from YataiDON on the lane: it stands above the lane, cheers every tenth
    /// combo, dances through GOGO TIME, holds a balloon while it is hit, and stays away with the
    /// setting off.
    /// </summary>
    public sealed class DonFlowTests
    {
        const string Chart = "TITLE:Don Test\nBPM:240\nBALLOON:12\nCOURSE:Oni\nLEVEL:5\n#START\n" +
            "1111,\n1111,\n1111,\n#GOGOSTART\n1111,\n1111,\n#GOGOEND\n0,\n7000,\n0800,\n1000,\n0,\n0,\n#END";

        /// <summary>Opens the play of a chart; without オート nobody plays and every note is missed.</summary>
        static IEnumerator OpenPlay(SongDefinition song, GameSettings settings, bool autoPlay = true)
        {
            SettingManager.EnsureInstance().UseUnsaved(settings);
            // A switcher an earlier test left may be in practice or seated for two.
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene);
            yield return null;
            yield return TestPlay.Open(song, "Oni", autoPlay);
            float deadline = Time.realtimeSinceStartup + 20;
            do { yield return null; Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline)); }
            while (SceneSwitcher.Instance.IsSwitching || SceneManager.GetActiveScene().name != SceneSwitcher.GameScene);
        }

        /// <summary>
        /// A lone 2P plays in the one lane there is, but as 2P: their Don and settings, there and on the result.
        /// </summary>
        [UnityTest]
        public IEnumerator ALone2PsDonIsTheirOwn()
        {
            var song = ScriptableObject.CreateInstance<SongDefinition>();
            song.chart = new TextAsset(Chart);
            try
            {
                SettingManager.EnsureInstance().UseUnsaved(new GameSettings());
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                yield return null;
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene);
                yield return null;
                SceneSwitcher.EnsureInstance().SetSeats(Side.P2);
                yield return TestPlay.Open(song, "Oni", true);
                yield return Waits.Until(() => !SceneSwitcher.Instance.IsSwitching && SceneManager.GetActiveScene().name == SceneSwitcher.GameScene
                    && Object.FindAnyObjectByType<PlayScene>()?.Session != null, seconds: 20);
                var play = Object.FindAnyObjectByType<PlayScene>();
                var lane = play.Lane1;
                Assert.That((lane.Account, lane.DrumSeat, lane.Place), Is.EqualTo((1, 1, 0)));
                Assert.That((lane.DonChara.View.Seat, lane.DonChara.View.Side), Is.EqualTo((1, 1)));

                SceneSwitcher.Instance.ShowResult(song, new SeatResult(new PlayResult { Good = 1 }, null));
                yield return Waits.Until(() => SceneManager.GetActiveScene().name == SceneSwitcher.ResultScene, seconds: 20);
                yield return null;
                var don = Object.FindObjectsByType<DonView>(FindObjectsInactive.Include).Single(view => view.gameObject.scene.name == SceneSwitcher.ResultScene);
                Assert.That(don.Seat, Is.EqualTo(1));
            }
            finally
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                Object.Destroy(song.chart); Object.Destroy(song);
            }
        }

        [UnityTest]
        public IEnumerator TheDonFollowsThePlay()
        {
            var song = ScriptableObject.CreateInstance<SongDefinition>();
            song.chart = new TextAsset(Chart);
            try
            {
                yield return OpenPlay(song, new GameSettings());
                var play = Object.FindAnyObjectByType<PlayScene>();
                float deadline = Time.realtimeSinceStartup + 20;
                while (play.Session == null) { yield return null; Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline)); }
                var lane = play.Lanes[0];
                Assert.That(lane.DonChara, Is.Not.Null, "The lane has a Don.");
                var view = lane.DonChara.View;
                Assert.That(view.Chara, Is.Not.Null);
                var motions = DonLibrary.Motions;
                var baked = Enumerable.Range(0, motions.Count).Where(motions.IsBaked).ToHashSet();
                Vector2 home = ((RectTransform)view.transform).anchoredPosition;
                Assert.That(home, Is.EqualTo(new Vector2(248, -29)));

                var counter = (RectTransform)play.firstLane.judgeCounter.transform;
                Assert.That(Drawn(view).Overlaps(World(counter)), Is.False, "The judge counter stands beside the Don, not over it.");
                var seen = new HashSet<DonAnim>();
                bool captured = false, capturedBalloon = false;
                Vector2 balloonSpot = default, cheerSpot = default;
                int balloonOrder = int.MinValue;
                var donCanvas = view.GetComponent<Canvas>();
                int laneOrder = play.firstLane.GetComponent<Canvas>().sortingOrder;
                int foregroundOrder = play.firstLane.noteLayer.parent.parent.Find("LaneForeground").GetComponent<Canvas>().sortingOrder;
                int balloonCounterOrder = play.firstLane.balloonCounter.GetComponentInParent<Canvas>().sortingOrder;
                Assert.That(donCanvas.sortingOrder, Is.LessThan(laneOrder), "Standing above the lane, the Don is behind it.");
                while (!play.IsFinished && Time.realtimeSinceStartup < deadline + 15)
                {
                    yield return null;
                    var anim = Chara3D.BaseOf(view.Chara.Anim);
                    seen.Add(anim);
                    Assert.That(baked, Does.Contain((int)view.Chara.Anim), $"{anim} was baked while the play loaded, not in the frame that plays it.");
                    if (anim == DonAnim.BalloonSuccess && cheerSpot == default) cheerSpot = ((RectTransform)view.transform).anchoredPosition;
                    if (!captured && anim == DonAnim.Combo) { captured = true; TestCapture.Capture("DonPlayCombo.png"); }
                    if (anim == DonAnim.BalloonLoop)
                    {
                        balloonSpot = ((RectTransform)view.transform).anchoredPosition;
                        balloonOrder = donCanvas.sortingOrder;
                        Assert.That(Drawn(view).Overlaps(World(counter)), Is.False, "Nor over the Don holding the balloon.");
                        Assert.That(World((RectTransform)play.firstLane.balloonCounter.transform).Overlaps(World(counter)), Is.False,
                            "Nor over the balloon counter.");
                        if (!capturedBalloon) { capturedBalloon = true; TestCapture.Capture("DonPlayBalloon.png"); }
                    }
                }
                Assert.That(play.IsFinished, Is.True, "The play did not finish in time.");
                Assert.That(seen, Does.Contain(DonAnim.Combo), "Every tenth combo cheers.");
                Assert.That(seen.Contains(DonAnim.SabiStart) || seen.Contains(DonAnim.Sabi), "GOGO TIME dances.");
                Assert.That(seen, Does.Contain(DonAnim.BalloonLoop), "A balloon being hit is held.");
                Assert.That(balloonSpot, Is.EqualTo(new Vector2(615, -180)), "The Don holds the balloon where the cabinet does (issue #161).");
                // Player::draw_overlays (issue #113): the Don holding the balloon is drawn over the lane,
                // its notes and its foreground, and under the balloon counter.
                Assert.That(balloonOrder, Is.GreaterThan(laneOrder).And.GreaterThan(foregroundOrder),
                    "The Don holding the balloon is not covered by the lane.");
                Assert.That(balloonOrder, Is.LessThan(balloonCounterOrder), "The balloon counter stays on top.");
                Assert.That(seen, Does.Contain(DonAnim.BalloonSuccess), "A popped balloon cheers.");
                Assert.That(cheerSpot, Is.EqualTo(balloonSpot), "Where it held the balloon (Player::chara_at_balloon).");
                Assert.That(((RectTransform)view.transform).anchoredPosition, Is.EqualTo(home), "Back above the lane, where it stood at the start.");
                Assert.That(donCanvas.sortingOrder, Is.LessThan(laneOrder), "And behind it again.");
                var target = view.GetComponent<UnityEngine.UI.RawImage>().texture as RenderTexture;
                Assert.That(target, Is.Not.Null);
                Assert.That(target.memorylessMode, Is.EqualTo(DonView.TargetDescriptor(target.width, target.height).memoryless),
                    "Its samples and depth are kept only where the device cannot do without.");
            }
            finally
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                Object.Destroy(song.chart); Object.Destroy(song);
            }
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene);
        }

        /// <summary>
        /// GOGO TIME starting and ending while a balloon is being hit does not take the Don off the
        /// balloon: it keeps pumping (or waiting) until the balloon is over.
        /// </summary>
        [UnityTest]
        public IEnumerator TheDonKeepsTheBalloonThroughGogoTime()
        {
            var song = ScriptableObject.CreateInstance<SongDefinition>();
            song.chart = new TextAsset("TITLE:Don Balloon Gogo\nBPM:240\nBALLOON:500\nCOURSE:Oni\nLEVEL:5\n#START\n" +
                "1,\n7000,\n#GOGOSTART\n0,\n#GOGOEND\n0,\n0800,\n0,\n0,\n#END");
            try
            {
                yield return OpenPlay(song, new GameSettings());
                var play = Object.FindAnyObjectByType<PlayScene>();
                float deadline = Time.realtimeSinceStartup + 20;
                while (play.Session == null) { yield return null; Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline)); }
                var lane = play.Lanes[0];
                var chara = lane.DonChara.View.Chara;
                bool held = false, over = false, gogoWhileHeld = false, gogoEndedWhileHeld = false;
                while (!play.IsFinished && Time.realtimeSinceStartup < deadline + 15)
                {
                    yield return null;
                    var anim = Chara3D.BaseOf(chara.Anim);
                    if (anim == DonAnim.BalloonLoop) held = true;
                    if (!held || over) continue;
                    if (anim == DonAnim.BalloonFailure) { over = true; continue; }
                    bool gogo = lane.Session.IsGogo(lane.RenderedTime);
                    if (gogo) gogoWhileHeld = true;
                    else if (gogoWhileHeld) gogoEndedWhileHeld = true;
                    Assert.That(anim, Is.EqualTo(DonAnim.BalloonLoop).Or.EqualTo(DonAnim.BalloonNoBeat),
                        $"The Don holds the balloon until it is over (GOGO TIME {(gogo ? "on" : "off")}).");
                }
                Assert.That(play.IsFinished, Is.True, "The play did not finish in time.");
                Assert.That(held, "The balloon was hit.");
                Assert.That(gogoEndedWhileHeld, "GOGO TIME started and ended while the Don held the balloon.");
                Assert.That(over, "A balloon that was not popped ends in a sulk.");
            }
            finally
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                Object.Destroy(song.chart); Object.Destroy(song);
            }
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene);
        }

        /// <summary>
        /// GOGO TIME ending right after misses: the Don winces once and then dances its plain
        /// dance, not GOGO TIME's (the wince went back to the loop that was playing when it began).
        /// </summary>
        [UnityTest]
        public IEnumerator TheDonLeavesGogoTimesDanceWhenItEndsOnAMiss()
        {
            var song = ScriptableObject.CreateInstance<SongDefinition>();
            song.chart = new TextAsset("TITLE:Don Gogo Miss\nBPM:240\nCOURSE:Oni\nLEVEL:5\n#START\n" +
                "#GOGOSTART\n1100,\n0,\n#GOGOEND\n0,\n0,\n0,\n#END");
            try
            {
                yield return OpenPlay(song, new GameSettings(), autoPlay: false);
                var play = Object.FindAnyObjectByType<PlayScene>();
                float deadline = Time.realtimeSinceStartup + 20;
                while (play.Session == null) { yield return null; Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline)); }
                var lane = play.Lanes[0];
                var chara = lane.DonChara.View.Chara;
                bool danced = false, winced = false, rested = false;
                while (!play.IsFinished && Time.realtimeSinceStartup < deadline + 15)
                {
                    yield return null;
                    var anim = Chara3D.BaseOf(chara.Anim);
                    if (lane.Session.IsGogo(lane.RenderedTime))
                    {
                        if (anim is DonAnim.Sabi or DonAnim.SabiStart) danced = true;
                        continue;
                    }
                    if (!danced) continue;
                    if (anim == DonAnim.Miss) winced = true;
                    else if (winced)
                    {
                        Assert.That(anim, Is.EqualTo(DonAnim.Normal), "After the wince the Don dances its plain dance.");
                        rested = true;
                    }
                }
                Assert.That(play.IsFinished, Is.True, "The play did not finish in time.");
                Assert.That(lane.MissStreak, Is.EqualTo(2), "Both notes were missed during GOGO TIME.");
                Assert.That(winced, "GOGO TIME ending on a miss winces.");
                Assert.That(rested, "And the wince ends.");
            }
            finally
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                Object.Destroy(song.chart); Object.Destroy(song);
            }
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene);
        }

        /// <summary>A rect's area on the canvas.</summary>
        static Rect World(RectTransform rect)
        {
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            return Rect.MinMaxRect(corners[0].x, corners[0].y, corners[2].x, corners[2].y);
        }

        /// <summary>
        /// The part of a Don's area on the canvas that its last render drew in, black line included
        /// (Chara3D.Covered: units of the area, y down from its top left).
        /// </summary>
        static Rect Drawn(DonView view)
        {
            var rect = (RectTransform)view.transform;
            var area = World(rect);
            var covered = view.Chara.Covered;
            float sx = area.width / rect.rect.width, sy = area.height / rect.rect.height;
            return Rect.MinMaxRect(area.xMin + covered.xMin * sx, area.yMax - covered.yMax * sy,
                area.xMin + covered.xMax * sx, area.yMax - covered.yMin * sy);
        }

        /// <summary>A player's Don is downloaded while the login panel signs them in, before they are in.</summary>
        [UnityTest]
        public IEnumerator TheLoginPanelDownloadsTheJoiningPlayersDon()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            var manager = SettingManager.EnsureInstance();
            var site = new OnlineFixture();
            var model = Resources.Load<GlbAsset>(DonLibrary.Root + "cos/0").bytes;
            string hash;
            using (var sha = System.Security.Cryptography.SHA256.Create())
                hash = System.BitConverter.ToString(sha.ComputeHash(model)).Replace("-", "").ToLowerInvariant();
            string user = OnlineFixture.UserId("don");
            site.CustomRequest = context =>
            {
                string path = context.Request.Url.AbsolutePath;
                byte[] body;
                if (path == "/api/v2/users/" + user + "/don")
                    body = System.Text.Encoding.UTF8.GetBytes("{\"look\":{\"costume\":true,\"cos\":88,\"head\":0,\"body\":0,\"puchi\":0,\"colors\":null},"
                        + "\"files\":[{\"kind\":\"cos\",\"id\":88,\"3dCharaPath\":\"3dchara/cos/88.glb\",\"size\":" + model.Length + ",\"sha256\":\"" + hash + "\"}]}");
                else if (path == "/3dchara/cos/88.glb")
                {
                    // Slowly, so the bar is seen moving.
                    context.Response.ContentLength64 = model.Length;
                    for (int at = 0; at < model.Length; at += 8192)
                    {
                        context.Response.OutputStream.Write(model, at, System.Math.Min(8192, model.Length - at));
                        context.Response.OutputStream.Flush();
                        Thread.Sleep(60);
                    }
                    context.Response.Close();
                    return true;
                }
                else return false;
                context.Response.ContentLength64 = body.Length;
                context.Response.OutputStream.Write(body, 0, body.Length);
                context.Response.Close();
                return true;
            };
            try
            {
                manager.UseUnsaved(new GameSettings());
                site.Name = "Built-in";
                TestData.UseServers(site);
                DonDownloads.Forget(0);
                var online = Online.OnlineManager.EnsureInstance();
                var load = online.LoadSongListAsync();
                yield return Waits.Until(() => load.IsCompleted, "The song list never loaded.");
                var signIn = online.Center.LoginAsync("don", "katsu", "Test");
                yield return Waits.Until(() => signIn.IsCompleted, "The account center never answered the sign-in.");
                online.Accounts.Remember(signIn.Result);
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene);
                yield return null;
                var entry = Object.FindAnyObjectByType<EntryScene>();
                yield return Waits.Until(() => entry.Flow.CanJoin(entry.Now), "Entry never took the join.");
                LoginPanel.Ask = LoginPanel.Open;
                entry.Don();
                yield return null;
                yield return null;
                var panel = LoginPanel.Instance;
                Assert.That(panel.Flow.Current.Kind, Is.EqualTo(LoginPanelFlow.Kind.Account));
                panel.Don();
                float deadline = Time.realtimeSinceStartup + 30;
                while (!DonDownloads.Downloading || DonDownloads.Received == 0)
                {
                    yield return null;
                    Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "the download never started");
                }
                yield return null;
                Assert.That(LoginPanel.IsOpen, Is.True, "the panel waits for the Don");
                Assert.That(entry.Joined1P, Is.False);
                Assert.That(panel.GetComponentsInChildren<TMPro.TMP_Text>().Any(text => text.text.Contains("MB")), Is.True, "and says how far it is");
                TestCapture.Capture("LoginPanelDonDownload.png", over: new[] { LoginPanel.Instance.GetComponent<Canvas>() });
                while (LoginPanel.IsOpen)
                {
                    yield return null;
                    Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "the panel never closed");
                }
                Assert.That(entry.Joined1P, Is.True);
                Assert.That(DonLooks.For(0).cos, Is.EqualTo(88), "worn on joining");
                for (int i = 0; i < 90; i++) yield return null;
                TestCapture.Capture("EntryDownloadedDon.png");
                Assert.That(DonLibrary.Part("cos", 88), Is.Not.Null);
            }
            finally
            {
                TestData.SkipLoginPanel();
                DonDownloads.Forget(0);
                PlayerInfoController.Instance.UseUnsaved(new PlayerInfo());
                manager.UseUnsaved(new GameSettings());
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                TestData.UseServers();
                site.Dispose();
            }
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene);
        }

        /// <summary>
        /// A Don with a background on a canvas: the background's picture is made once and shown
        /// under the Don over the part of the area it covers (DonImage.Back), while the rim pass
        /// still runs over the Don's part alone; the Don's motion does not make it again.
        /// </summary>
        [UnityTest]
        public IEnumerator ABackgroundIsDrawnOnceUnderTheDon()
        {
            var root = new GameObject("DonBackgroundTest", typeof(Canvas), typeof(UnityEngine.UI.CanvasScaler));
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = root.GetComponent<UnityEngine.UI.CanvasScaler>();
            scaler.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 1;
            var backdrop = new GameObject("Backdrop", typeof(RectTransform), typeof(UnityEngine.UI.Image));
            backdrop.transform.SetParent(root.transform, false);
            var area = (RectTransform)backdrop.transform;
            area.anchorMin = Vector2.zero; area.anchorMax = Vector2.one; area.sizeDelta = Vector2.zero;
            backdrop.GetComponent<UnityEngine.UI.Image>().color = new Color(0.2f, 0.5f, 0.3f);
            try
            {
                DonLibrary.UseFile("background", 9101, DonFixture.WallBackground("background9101", -0.3f));
                var look = DonLook.Default(); look.background = 9101;
                double now = 0;
                var view = DonView.Create(root.transform, "Don1P", 960, 800);
                view.Clock = () => now;
                view.Show(look).SetAnim(DonAnim.Sabi);
                view.Alpha = 0;
                yield return null;
                Assert.That(view.GetComponent<UnityEngine.UI.RawImage>().texture, Is.Null, "A hidden seat needs no target.");
                view.Alpha = 1;
                yield return null;
                yield return null;

                var image = view.GetComponent<DonImage>();
                Assert.That(image.Back.width * image.Back.height, Is.GreaterThan(0.9f), "The wall's picture covers the area.");
                Assert.That(image.Shown.width * image.Shown.height, Is.GreaterThan(0).And.LessThan(0.35f), "The rim pass runs over the Don's part alone.");
                var layer = image.material.GetTexture("_BackTex");
                Assert.That(layer, Is.Not.Null);
                Assert.That(layer.width, Is.LessThan(image.texture.width), "The background is kept at screen size, not supersampled.");
                Assert.That(view.Chara.BackgroundDirty, Is.False);

                var pixels = TestCapture.Pixels("DonBackground.png", canvas: canvas);
                Assert.That(pixels.Count(p => p.r > 240 && p.g > 240 && p.b > 240), Is.GreaterThan(20000), "The white wall is not on the canvas.");
                Assert.That(pixels.Count(p => p.r > 200 && p.g < 110 && p.b < 90), Is.GreaterThan(2000), "The Don is not on its wall.");

                // The motion goes on: the Don is drawn again, its background is not.
                for (int frame = 0; frame < 5; frame++) { now += 100; yield return null; }
                Assert.That(image.material.GetTexture("_BackTex"), Is.SameAs(layer));
                Assert.That(view.Chara.BackgroundDirty, Is.False);

                // Without its background the layer goes.
                view.Show(DonLook.Default());
                yield return null;
                Assert.That(image.Back.width, Is.Zero);
                Assert.That(image.material.GetTexture("_BackTex"), Is.Null);
            }
            finally { Object.Destroy(root); }
        }
    }
}
