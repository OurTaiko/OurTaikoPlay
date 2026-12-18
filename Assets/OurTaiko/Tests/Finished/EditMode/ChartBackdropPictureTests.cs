using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using OurTaiko.Editor;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OurTaiko.Tests
{
    /// <summary>
    /// A chart's background picture (BGIMAGE) in the chart backdrop (ChartBackdropView), as in
    /// OpenTaiko: it takes the headers' and the scene's place, the dancers, the drumroll effect, the
    /// stand and the crowd stay.
    /// </summary>
    public sealed class ChartBackdropPictureTests
    {
        string dir;

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Application.temporaryCachePath, "stage-picture");
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        /// <summary>A PNG of one colour.</summary>
        string Picture(string name, int width, int height, Color color)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            try
            {
                texture.SetPixels(Enumerable.Repeat(color, width * height).ToArray());
                string path = Path.Combine(dir, name);
                File.WriteAllBytes(path, texture.EncodeToPNG());
                return path;
            }
            finally { Object.DestroyImmediate(texture); }
        }

        static Color Pixel(StagePreview preview, float x, float y)
        {
            var shot = preview.Capture(480, 270);
            try { return shot.GetPixel((int)(x * 480), (int)((1 - y) * 270)); }
            finally { Object.DestroyImmediate(shot); }
        }

        [Test]
        public void APictureCoversTheAreaWithItsProportionsKept()
        {
            var area = new Vector2(1920, 1080);
            Assert.That(ChartBackdropView.Cover(area, new Vector2(1280, 720)), Is.EqualTo(new Rect(0, 0, 1, 1)));
            // 4:3 is cut at the top and the bottom, 32:9 at the sides; the middle is kept.
            var tall = ChartBackdropView.Cover(area, new Vector2(1440, 1080));
            Assert.That((tall.x, tall.width), Is.EqualTo((0f, 1f)));
            Assert.That(tall.height, Is.EqualTo(0.75f).Within(1e-5));
            Assert.That(tall.y, Is.EqualTo(0.125f).Within(1e-5));
            var wide = ChartBackdropView.Cover(area, new Vector2(3840, 1080));
            Assert.That((wide.y, wide.height), Is.EqualTo((0f, 1f)));
            Assert.That(wide.width, Is.EqualTo(0.5f).Within(1e-5));
            Assert.That(wide.x, Is.EqualTo(0.25f).Within(1e-5));
        }

        [Test]
        public void APictureTakesTheHeadersAndTheScenesPlace()
        {
            using var preview = new StagePreview(StageMode.Single);
            var stage = preview.Stage;
            var backdrop = preview.Backdrop;
            TestStage.Require("TOHO");
            preview.Use(preview.Choose("TOHO", 0));
            preview.LaneShown = false;
            Assert.That(backdrop.ShowsPicture, Is.False, "No picture until a chart names one.");

            var magenta = new Color(1, 0, 1, 1);
            backdrop.UsePicture(Picture("back.png", 64, 48, magenta), true);
            Assert.That(backdrop.Shown, Is.EqualTo(ChartBackdrop.Picture));
            Assert.That(backdrop.picture.texture.name, Is.EqualTo("BGIMAGE back.png"));
            Assert.That(backdrop.picture.uvRect.height, Is.EqualTo(0.75f).Within(1e-4), "A 4:3 picture is cut to the 16:9 play area.");
            Assert.That(stage.headers.Select(Alpha), Has.All.EqualTo(0));
            Assert.That(Alpha(stage.scene), Is.EqualTo(0));
            Assert.That(new Component[] { stage.dancers, stage.footer, stage.crowd }.Concat(stage.renda).Select(Alpha), Has.All.EqualTo(1),
                "The dancers, the drumroll effect, the stand and the crowd stay over the picture.");
            preview.Run(new StagePreview.Shot("normal", 0.3), 1);
            var top = Pixel(preview, 0.5f, 0.1f);
            Assert.That(new[] { top.r, top.g, top.b }, Is.EqualTo(new[] { 1f, 0f, 1f }).Within(0.02f), "The picture is where 1P's header was.");

            // Turned off it stays loaded, and the headers and the scene are back.
            backdrop.ShowPicture(false);
            Assert.That(backdrop.Shown, Is.EqualTo(ChartBackdrop.Stage));
            Assert.That(backdrop.HasPicture, Is.True);
            Assert.That(stage.headers.Select(Alpha), Has.All.EqualTo(1));
            backdrop.ShowPicture(true);
            Assert.That(backdrop.ShowsPicture, Is.True);

            var picture = backdrop.picture.texture;
            backdrop.UsePicture(null, true);
            Assert.That(picture == null, Is.True, "The picture's texture goes with it.");
            Assert.That(backdrop.ShowsPicture, Is.False);
            Assert.That(stage.headers.Select(Alpha), Has.All.EqualTo(1));
            Assert.That(Alpha(stage.scene), Is.EqualTo(1));
            preview.Run(new StagePreview.Shot("normal", 0.3), 1);
            Assert.That(Pixel(preview, 0.5f, 0.1f), Is.Not.EqualTo(magenta), "1P's header is back.");
        }

        [Test]
        public void AFileThatIsNotAPictureLeavesTheStage()
        {
            using var preview = new StagePreview(StageMode.Single);
            var stage = preview.Stage;
            var backdrop = preview.Backdrop;
            string path = Path.Combine(dir, "back.png");
            File.WriteAllText(path, "not a picture, but long enough to be read");
            LogAssert.Expect(LogType.Warning, new Regex(@"^\[Stage\] Background picture .*back\.png is not a picture this game shows"));
            backdrop.UsePicture(path, true);
            LogAssert.Expect(LogType.Warning, new Regex(@"^\[Stage\] Background picture .*gone\.png cannot be read: "));
            backdrop.UsePicture(Path.Combine(dir, "gone.png"), true);
            LogAssert.NoUnexpectedReceived();
            Assert.That(backdrop.Shown, Is.EqualTo(ChartBackdrop.Stage));
            Assert.That(stage.headers.Select(Alpha), Has.All.EqualTo(1));
            Assert.That(Alpha(stage.scene), Is.EqualTo(1));
        }

        /// <summary>
        /// In every play scene but Play.Dan (which shows none) the chart backdrop is drawn right over the Backdrop
        /// colour and under all of the stage art, so the dancers, the drumroll effect, the stand and
        /// the crowd stay over the picture (a movie hides them all).
        /// </summary>
        [TestCase("Play.Single"), TestCase("Play.Double"), TestCase("Play.Practice"), TestCase("Play.RPG")]
        public void TheChartBackdropIsDrawnUnderTheStageArt(string name)
        {
            var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenPreviewScene("Assets/Scenes/Play/" + name + ".unity");
            try
            {
                ChartBackdropView backdrop = null;
                foreach (var root in scene.GetRootGameObjects())
                    if (backdrop == null) backdrop = root.GetComponentInChildren<ChartBackdropView>(true);
                Assert.That(backdrop, Is.Not.Null);
                var parent = backdrop.transform.parent;
                Assert.That(backdrop.transform.GetSiblingIndex(), Is.EqualTo(parent.Find("Backdrop").GetSiblingIndex() + 1), "Right over the Backdrop colour.");
                Assert.That(backdrop.stageArt.Where(g => g.transform.parent == parent && g.name != "Backdrop").Select(g => g.transform.GetSiblingIndex()),
                    Has.All.GreaterThan(backdrop.transform.GetSiblingIndex()), "Under all of the stage art.");
                if (backdrop.picture != null) Assert.That(backdrop.picture.transform.parent, Is.SameAs(backdrop.transform));
            }
            finally { UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene); }
        }

        /// <summary>A stage part's opacity: the chart backdrop hides parts by their CanvasGroup.</summary>
        static float Alpha(Component part) => part.GetComponent<CanvasGroup>().alpha;
    }
}
