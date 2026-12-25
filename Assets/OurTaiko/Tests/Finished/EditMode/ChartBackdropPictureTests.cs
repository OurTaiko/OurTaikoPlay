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

        [Test]
        public void APictureTakesTheHeadersAndTheScenesPlace()
        {
            using var preview = new StagePreview(StageMode.Single);
            var stage = preview.Stage;
            var backdrop = preview.Backdrop;
            TestStage.Require("TOHO");
            preview.Use(preview.Choose("TOHO", 0));
            Assert.That(backdrop.ShowsPicture, Is.False, "No picture until a chart names one.");

            backdrop.UsePicture(Picture("back.png", 64, 48, Color.magenta), true);
            Assert.That(backdrop.Shown, Is.EqualTo(ChartBackdrop.Picture));
            Assert.That(backdrop.picture.texture.name, Is.EqualTo("BGIMAGE back.png"));
            Assert.That(stage.headers.Select(Alpha), Has.All.EqualTo(0));
            Assert.That(Alpha(stage.scene), Is.EqualTo(0));
            Assert.That(new Component[] { stage.dancers, stage.footer, stage.crowd }.Concat(stage.renda).Select(Alpha), Has.All.EqualTo(1),
                "The dancers, the drumroll effect, the stand and the crowd stay over the picture.");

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
            LogAssert.NoUnexpectedReceived();
            Assert.That(backdrop.Shown, Is.EqualTo(ChartBackdrop.Stage));
            Assert.That(stage.headers.Select(Alpha), Has.All.EqualTo(1));
            Assert.That(Alpha(stage.scene), Is.EqualTo(1));
        }

        /// <summary>A stage part's opacity: the chart backdrop hides parts by their CanvasGroup.</summary>
        static float Alpha(Component part) => part.GetComponent<CanvasGroup>().alpha;
    }
}
