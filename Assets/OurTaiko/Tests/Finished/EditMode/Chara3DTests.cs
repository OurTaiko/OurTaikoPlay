using System.Linq;
using NUnit.Framework;
using OurTaiko.Chara;
using UnityEngine;

namespace OurTaiko.Tests
{
    /// <summary>
    /// The 3D Don ported from YataiDON: its glb parts and motions load from Resources/Chara, a
    /// one-shot goes back to its loop, and it draws something.
    /// </summary>
    public sealed class Chara3DTests
    {
        /// <summary>
        /// A copy of the built-in costume 0 as a downloaded file would be (Resources/Chara keeps
        /// only the plain Don; the rest come from the public bucket).
        /// </summary>
        internal static string CopyOfPlainDon(string name)
        {
            var asset = Resources.Load<GlbAsset>(DonLibrary.Root + "cos/0");
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "OurTaikoDonTests", name + ".glb");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
            System.IO.File.WriteAllBytes(path, asset.bytes);
            return path;
        }

        [Test]
        public void ThePlainDonIsBuiltInAndTheRestAreFiles()
        {
            var costume = DonLibrary.Part("cos", 0);
            Assert.That(costume, Is.Not.Null);
            Assert.That(costume.Primitives, Is.Not.Empty);
            Assert.That(costume.JointNames.Length, Is.EqualTo(40));
            Assert.That(costume.JointNames.Count(n => DonLibrary.Motions.Joints.ContainsKey(n)), Is.GreaterThan(30));
            Assert.That(costume.Materials.Count(m => m.Recolor), Is.GreaterThan(0));
            Assert.That(costume.FaceMaterial, Is.GreaterThanOrEqualTo(0));
            Assert.That(DonLibrary.Part("cos", 30), Is.Null, "not built in");
            Assert.That(DonLibrary.Part("head", 0, true), Is.Null, "not built in");
            DonLibrary.UseFile("head", 9001, CopyOfPlainDon("head9001"));
            var head = DonLibrary.Part("head", 9001, true);
            Assert.That(head, Is.Not.Null, "read from its file");
        }

        [Test]
        public void OneShotReturnsToTheLoopItInterrupted()
        {
            var chara = new Chara3D(DonLook.Default());
            try
            {
                chara.Bpm = 600;
                chara.SetAnim(DonAnim.Sabi);
                chara.SetAnim(DonAnim.Combo);
                Assert.That(chara.Anim, Is.EqualTo(DonAnim.Combo));
                for (double ms = 1; ms < 5000 && chara.Anim == DonAnim.Combo; ms += 1) chara.Update(ms);
                Assert.That(chara.Anim, Is.EqualTo(DonAnim.Sabi));
            }
            finally { chara.Dispose(); }
        }

        [Test]
        public void DrawsAnOutlinedDon()
        {
            var shot = new Editor.DonPreview.Shot("t", DonLook.Default(), DonAnim.Normal);
            var picture = Editor.DonPreview.Render(shot, 320, 400, 0.5f, 0.15f);
            try
            {
                var pixels = picture.GetPixels32();
                var back = pixels[0]; // the corner: the grey the Don was put on
                int grey = pixels.Count(p => p.r == back.r && p.g == back.g && p.b == back.b);
                int dark = pixels.Count(p => p.r < 30 && p.g < 30 && p.b < 30);
                int red = pixels.Count(p => p.r > 200 && p.g < 110 && p.b < 90);
                Assert.That(grey, Is.LessThan(pixels.Length), "nothing drawn");
                Assert.That(dark, Is.GreaterThan(200), "no outline");
                Assert.That(red, Is.GreaterThan(200), "no red face colour");
            }
            finally { UnityEngine.Object.DestroyImmediate(picture); }
        }
    }
}
