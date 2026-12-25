using System.Linq;
using NUnit.Framework;
using OurTaiko.Editor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace OurTaiko.Tests
{
    /// <summary>The preset viewer's backdrop: each mode's own play scene, driven outside play.</summary>
    public sealed class StagePreviewTests
    {
        /// <summary>The preview's colour at a point, x and y as shares of its width and of its height from the top.</summary>
        static Color Pixel(StagePreview preview, float x, float y)
        {
            var picture = preview.Capture(480, 270);
            try { return picture.GetPixel((int)(x * 480), (int)((1 - y) * 270)); }
            finally { Object.DestroyImmediate(picture); }
        }

        [TestCase(StageMode.Single, 1, true)]
        [TestCase(StageMode.Double, 2, false)]
        public void EveryModeDrawsItsBackdrop(StageMode mode, int players, bool scene)
        {
            using var preview = new StagePreview(mode);
            Assert.That((preview.Players, preview.Stage.scene != null), Is.EqualTo((players, scene)));
            // What the game carries is enough for every mode.
            preview.Use(preview.Choose(null, 0));
            preview.Run(StagePreview.Shots[0], 1);
            Assert.That(preview.Stage.headers.Select(h => h.Layers.Count), Has.All.GreaterThan(0));
            Assert.That(Pixel(preview, 0.5f, 0.1f).maxColorComponent, Is.GreaterThan(0.1f), "1P's header is drawn.");
            Assert.That(Pixel(preview, 0.5f, 0.9f).maxColorComponent, Is.GreaterThan(0.1f), scene ? "The scene is drawn." : "2P's header is drawn.");
        }
    }
}
