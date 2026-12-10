using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace OurTaiko.Tests
{
    /// <summary>
    /// A skin pack in a running game: a scene entered with a pack in use is drawn with the pack's
    /// pictures, put there before any of the scene's own components wakes, and the scene switcher
    /// made from its prefab is bound the same way.
    /// </summary>
    public sealed class SkinPackFlowTests
    {
        const string Key = "entry/background/bg";
        string folder;

        [SetUp]
        public void SetUp()
        {
            folder = Path.Combine(Application.temporaryCachePath, "skin-flow-" + Guid.NewGuid().ToString("N"));
            string file = Path.Combine(folder, "mine", SkinPack.GraphicsFolder, Key + ".png");
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            // The game's own file, drawn over in one colour: the same size, plainly another picture.
            var source = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            source.LoadImage(File.ReadAllBytes(Path.Combine(Application.dataPath, "OurTaiko/DefaultSkin/Graphics", Key + ".png")));
            var pixels = new Color32[source.width * source.height];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color32(255, 0, 255, 255);
            source.SetPixels32(pixels);
            File.WriteAllBytes(file, source.EncodeToPNG());
            UnityEngine.Object.Destroy(source);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            // The switcher made with the pack keeps the pack's pictures: the next test makes its own.
            if (SceneSwitcher.Instance != null) UnityEngine.Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            SkinLibrary.Forget();
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        [UnityTest]
        public IEnumerator ASceneIsDrawnWithThePacksPicturesFromBeforeItWakes()
        {
            if (SceneSwitcher.Instance != null) UnityEngine.Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            SkinLibrary.UseFolder(folder);
            SkinLibrary.Use(SkinPack.Read(Path.Combine(folder, "mine")));

            var bound = new List<SkinBinder>();
            var awake = new List<string>();
            void OnBound(SkinBinder binder)
            {
                bound.Add(binder);
                if (!binder.wholeScene) return;
                foreach (var root in binder.gameObject.scene.GetRootGameObjects())
                    foreach (var behaviour in root.GetComponentsInChildren<MonoBehaviour>(true))
                        // Unity's own components (Image, Canvas scalers) keep no pictures of their own making.
                        if (behaviour != null && behaviour != binder && behaviour.didAwake && behaviour.GetType().Namespace?.StartsWith("OurTaiko") == true)
                            awake.Add(behaviour.GetType().Name);
            }
            SkinBinder.Bound += OnBound;
            try { yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene); }
            finally { SkinBinder.Bound -= OnBound; }
            yield return null;

            var scene = SceneManager.GetActiveScene();
            var binder = bound.SingleOrDefault(b => b.wholeScene && b.gameObject.scene == scene);
            Assert.That(binder, Is.Not.Null, "The scene has a binder.");
            Assert.That(binder.table.pictures.Select(p => p.key), Does.Contain(Key));
            Assert.That(awake, Is.Empty, "The pack's pictures are in before the scene's own components wake.");

            var images = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Image>(true)).ToList();
            var skinned = images.Where(image => image.sprite != null && image.sprite.texture != null && image.sprite.texture.name == Key).ToList();
            Assert.That(skinned, Is.Not.Empty, "The background is the pack's.");
            Assert.That(images.Any(image => image.sprite != null && image.sprite.texture != null && image.sprite.texture.name != Key),
                Is.True, "What the pack leaves out is the game's own.");

            // The switcher's prefab is under Resources: its copy binds itself as it wakes.
            var switcher = SceneSwitcher.EnsureInstance();
            Assert.That(switcher.GetComponent<SkinBinder>(), Is.Not.Null);
            Assert.That(bound, Does.Contain(switcher.GetComponent<SkinBinder>()));
        }
    }
}
