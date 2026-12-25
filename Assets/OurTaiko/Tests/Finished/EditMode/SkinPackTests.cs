using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OurTaiko.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko.Tests
{
    /// <summary>
    /// Skin packs: a folder's pictures and sounds found by the game's keys and put in the place of
    /// the game's own, cut the same way, wherever a scene keeps them; a picture of another size left
    /// out; and the bundle the Editor packs for them.
    /// </summary>
    public sealed class SkinPackTests
    {
        const string Drum = "Assets/OurTaiko/DefaultSkin/Graphics/game/lane/drum.png";
        /// <summary>Packed into the HUD atlas, with a nine-slice border.</summary>
        const string Bar = "Assets/OurTaiko/DefaultSkin/Graphics/game/judge_counter/bar.png";
        /// <summary>In no atlas.</summary>
        const string Background = "Assets/OurTaiko/DefaultSkin/Graphics/entry/background/bg.png";
        /// <summary>A sheet of many sprites.</summary>
        const string Notes = "Assets/OurTaiko/DefaultSkin/Graphics/game/notes/notes_atlas.png";
        const string Don = "Assets/OurTaiko/DefaultSkin/Sounds/don.ogg";
        /// <summary>The dan result's banners, one a genre: pictures of one size the game keeps apart.</summary>
        const string Banners = "Assets/OurTaiko/DefaultSkin/Graphics/dan_result/background/genre_banner/";

        /// <summary>Fields as a scene's component keeps them.</summary>
        [Serializable]
        sealed class Holder
        {
            public Sprite single;
            public Sprite[] many;
            public List<Sprite> listed;
            public Inner inner;
            public Cell[] cells;
            public Texture2D picture;
            [SerializeField] Sprite kept;
            [NonSerialized] public Sprite worked;
            Sprite own;

            public Sprite Kept { get => kept; set => kept = value; }
            public Sprite Own { get => own; set => own = value; }
        }

        [Serializable] sealed class Inner { public Sprite sprite; }
        [Serializable] struct Cell { public Sprite sprite; }

        string folder;
        SkinPack pack;
        readonly List<UnityEngine.Object> made = new List<UnityEngine.Object>();

        [SetUp]
        public void SetUp()
        {
            folder = Path.Combine(Application.temporaryCachePath, "skin-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(folder, "mine"));
            SkinLibrary.UseFolder(folder);
            pack = SkinPack.Read(Path.Combine(folder, "mine"));
            SkinLibrary.Use(pack);
        }

        [TearDown]
        public void TearDown()
        {
            SkinLibrary.Forget();
            foreach (var o in made) if (o != null) UnityEngine.Object.DestroyImmediate(o);
            made.Clear();
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        static Sprite SpriteAt(string path) => AssetDatabase.LoadAssetAtPath<Sprite>(path) ?? throw new InvalidOperationException(path);

        static Vector2Int SourceSize(string path)
        {
            ((TextureImporter)AssetImporter.GetAtPath(path)).GetSourceTextureWidthAndHeight(out int width, out int height);
            return new Vector2Int(width, height);
        }

        /// <summary>Writes a plain picture of that size as the pack's file for the asset.</summary>
        void Paint(string assetPath, int width, int height)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            var pixels = new Color32[width * height];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color32(255, 0, 255, 255);
            texture.SetPixels32(pixels);
            string file = Path.Combine(pack.Folder, SkinPack.GraphicsFolder, SkinTable.PictureKey(assetPath) + ".png");
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllBytes(file, texture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(texture);
        }

        void PaintAsSource(string assetPath)
        {
            var size = SourceSize(assetPath);
            Paint(assetPath, size.x, size.y);
        }

        Image NewImage(Sprite sprite)
        {
            var image = new GameObject("Image", typeof(RectTransform)).AddComponent<Image>();
            made.Add(image.gameObject);
            image.sprite = sprite;
            return image;
        }

        [Test]
        public void LibraryListsThePlayersFoldersAndReadsTheirManifests()
        {
            Directory.CreateDirectory(Path.Combine(folder, "other"));
            File.WriteAllText(Path.Combine(folder, "other", SkinPack.ManifestFile), "{ \"name\": \"Another One\", \"author\": \"someone\" }");
            Directory.CreateDirectory(Path.Combine(folder, "broken"));
            File.WriteAllText(Path.Combine(folder, "broken", SkinPack.ManifestFile), "{ not json");
            var packs = SkinLibrary.Packs();
            Assert.That(packs.Select(p => p.Id), Is.EqualTo(new[] { "broken", "mine", "other" }));
            Assert.That(packs[0].Name, Is.EqualTo("broken"), "A manifest that cannot be read leaves the folder's name.");
            Assert.That(packs[1].Name, Is.EqualTo("mine"));
            Assert.That(packs[2].Name, Is.EqualTo("Another One"));
            Assert.That(packs[2].Author, Is.EqualTo("someone"));
            Assert.That(File.Exists(Path.Combine(folder, SkinLibrary.ReadMeFile)), Is.True);
        }

        [Test]
        public void APacksPictureTakesTheSpritesPlaceCutTheSameWay()
        {
            PaintAsSource(Bar);
            var bar = SpriteAt(Bar);
            var image = NewImage(bar);
            var scope = Skin.Begin(SkinTableBuild.Build(new UnityEngine.Object[] { bar }));
            Skin.Bind(scope, image.gameObject);

            var shown = image.sprite;
            Assert.That(shown, Is.Not.SameAs(bar));
            Assert.That(AssetDatabase.GetAssetPath(shown), Is.Empty, "The pack's sprite is made, not an asset.");
            Assert.That(shown.name, Is.EqualTo(bar.name));
            Assert.That(shown.texture.name, Is.EqualTo("game/judge_counter/bar"));
            Assert.That(shown.rect, Is.EqualTo(bar.rect));
            Assert.That(shown.pivot, Is.EqualTo(bar.pivot));
            Assert.That(shown.border, Is.EqualTo(bar.border));
            Assert.That(shown.border, Is.Not.EqualTo(Vector4.zero));
            Assert.That(shown.pixelsPerUnit, Is.EqualTo(bar.pixelsPerUnit));
            Assert.That(Skin.Resolve(bar), Is.SameAs(shown), "One sprite of the pack for each of the game's.");
            Assert.That(Skin.Resolve(shown), Is.SameAs(shown));

            // Held while its scope lasts, destroyed once it has ended and the next scene is in.
            Skin.Collect();
            Assert.That(shown != null, Is.True);
            Skin.End(scope);
            Skin.Collect();
            Assert.That(shown == null, Is.True);
        }

        [Test]
        public void APictureOfAnotherSizeIsLeftOut()
        {
            var size = SourceSize(Drum);
            Paint(Drum, size.x + 8, size.y);
            var drum = SpriteAt(Drum);
            var image = NewImage(drum);
            var scope = Skin.Begin(SkinTableBuild.Build(new UnityEngine.Object[] { drum }));
            Skin.Bind(scope, image.gameObject);
            Assert.That(image.sprite, Is.SameAs(drum));
        }

        [Test]
        public void ThePacksPicturesGoIntoTheFieldsASceneFills()
        {
            PaintAsSource(Drum);
            PaintAsSource(Bar);
            PaintAsSource(Background);
            Sprite drum = SpriteAt(Drum), bar = SpriteAt(Bar), background = SpriteAt(Background);
            var picture = AssetDatabase.LoadAssetAtPath<Texture2D>(Background);
            var holder = new Holder
            {
                single = drum, many = new[] { drum, null, bar }, listed = new List<Sprite> { bar },
                inner = new Inner { sprite = drum }, cells = new[] { new Cell { sprite = bar } },
                picture = picture, worked = drum, Kept = bar, Own = drum,
            };
            Skin.Begin(SkinTableBuild.Build(new UnityEngine.Object[] { drum, bar, background, picture }));
            SkinReferences.BindFields(holder);

            Sprite skinDrum = Skin.Resolve(drum), skinBar = Skin.Resolve(bar);
            Assert.That(skinDrum, Is.Not.SameAs(drum));
            Assert.That(holder.single, Is.SameAs(skinDrum));
            Assert.That(holder.many, Is.EqualTo(new[] { skinDrum, null, skinBar }));
            Assert.That(holder.listed[0], Is.SameAs(skinBar));
            Assert.That(holder.inner.sprite, Is.SameAs(skinDrum));
            Assert.That(holder.cells[0].sprite, Is.SameAs(skinBar));
            Assert.That(holder.Kept, Is.SameAs(skinBar), "A private field Unity serializes is filled by the scene too.");
            Assert.That(holder.picture, Is.Not.SameAs(picture));
            Assert.That(holder.picture.name, Is.EqualTo("entry/background/bg"));
            Assert.That(holder.worked, Is.SameAs(drum), "What a component works out for itself is its own.");
            Assert.That(holder.Own, Is.SameAs(drum));
        }

        [Test]
        public void APackedPacksPicturesComeFromItsBundle()
        {
            var target = EditorUserBuildSettings.activeBuildTarget;
            if (StageBundles.PlatformName(target) != StageLibrary.Platform) Assert.Ignore("The Editor is set to build for another platform than it runs on.");
            string output = Path.Combine(folder, "packed");
            // One picture of an atlas, one of none, and a sheet of many sprites.
            var keys = new[] { "game/judge_counter/bar", "entry/background/bg", "game/notes/notes_atlas" };
            Assert.That(SkinPackBuild.Build(SkinTable.DefaultSkin.TrimEnd('/'), output, target, keys), Is.EqualTo(3));
            Assert.That(File.Exists(Path.Combine(output, SkinPack.BundleFile(StageLibrary.Platform))), Is.True);
            Assert.That(File.Exists(Path.Combine(output, "Sounds", "don.ogg")), Is.True, "The sounds go as they are.");
            Assert.That(File.Exists(Path.Combine(output, SkinPack.ManifestFile)), Is.True);
            Assert.That(AssetDatabase.IsValidFolder("Assets/OurTaikoSkinBuild"), Is.False, "Nothing is left in the project.");

            var packed = SkinPack.Read(output);
            Assert.That(packed.Bundle(), Is.Not.Null);
            SkinLibrary.Use(packed);
            Sprite bar = SpriteAt(Bar), drum = SpriteAt(Drum);
            var notes = AssetDatabase.LoadAllAssetsAtPath(Notes).OfType<Sprite>().ToArray();
            var background = AssetDatabase.LoadAssetAtPath<Texture2D>(Background);
            Skin.Begin(SkinTableBuild.Build(notes.Cast<UnityEngine.Object>().Concat(new UnityEngine.Object[] { bar, drum, background }).ToArray()));

            var shown = Skin.Resolve(bar);
            Assert.That(shown, Is.Not.SameAs(bar));
            Assert.That(AssetDatabase.GetAssetPath(shown), Is.Empty, "The bundle's sprite, not the project's.");
            Assert.That(shown.name, Is.EqualTo(bar.name));
            Assert.That(shown.rect.size, Is.EqualTo(bar.rect.size));
            Assert.That(shown.border, Is.EqualTo(bar.border));
            foreach (var note in notes)
            {
                var packedNote = Skin.Resolve(note);
                Assert.That(packedNote, Is.Not.SameAs(note), note.name);
                Assert.That(packedNote.name, Is.EqualTo(note.name));
                Assert.That(packedNote.rect.size, Is.EqualTo(note.rect.size), note.name);
            }
            var picture = Skin.Resolve(background);
            Assert.That(picture, Is.Not.SameAs(background));
            Assert.That(picture.width, Is.EqualTo(background.width));
            Assert.That(Skin.Resolve(drum), Is.SameAs(drum), "What the bundle leaves out is the game's.");

            // A file beside the bundle comes first: a pack's maker changes one picture without packing again.
            SkinLibrary.Use(null);
            string file = Path.Combine(output, SkinPack.GraphicsFolder, "game/judge_counter/bar.png");
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.Copy(Bar, file);
            SkinLibrary.Use(packed);
            Skin.Begin(SkinTableBuild.Build(new UnityEngine.Object[] { bar }));
            Assert.That(Skin.Resolve(bar).texture.name, Is.EqualTo("game/judge_counter/bar"));
        }

        /// <summary>Writes the pack's manifest and reads the pack again.</summary>
        SkinPack WithManifest(string folderOfPack, string json)
        {
            Directory.CreateDirectory(folderOfPack);
            File.WriteAllText(Path.Combine(folderOfPack, SkinPack.ManifestFile), json);
            var read = SkinPack.Read(folderOfPack);
            SkinLibrary.Use(read);
            return read;
        }

        [Test]
        public void TheManifestGivesSeveralKeysOneFile()
        {
            const string first = "dan_result/background/genre_banner/0", second = "dan_result/background/genre_banner/1", third = "dan_result/background/genre_banner/2";
            pack = WithManifest(pack.Folder, "{ \"name\": \"Mapped\", \"pictures\": { \"" + second + "\": \"" + first + "\", \"../outside\": \"" + first + "\", \"" + third + "\": \"/etc/passwd\" },"
                + " \"sounds\": { \"ka\": \"don\" } }");
            Assert.That(pack.Name, Is.EqualTo("Mapped"));
            Assert.That(pack.PictureSource(second), Is.EqualTo(first));
            Assert.That(pack.PictureSource(first), Is.EqualTo(first));
            Assert.That(pack.PictureSource("../outside"), Is.EqualTo("../outside"), "No entry reaches outside the pack.");
            Assert.That(pack.PictureSource(third), Is.EqualTo(third));

            string file = Path.Combine(pack.Folder, SkinPack.GraphicsFolder, first + ".png");
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.Copy(Banners + "0.png", file);
            Assert.That(pack.Picture(second), Is.EqualTo(file));
            Assert.That(pack.Picture(third), Is.Null);

            Sprite one = SpriteAt(Banners + "0.png"), two = SpriteAt(Banners + "1.png"), three = SpriteAt(Banners + "2.png");
            var table = SkinTableBuild.Build(new UnityEngine.Object[] { one, two, three });
            var held = Skin.Begin(table);
            Sprite shownOne = Skin.Resolve(one), shownTwo = Skin.Resolve(two);
            Assert.That(shownOne, Is.Not.SameAs(one));
            Assert.That(shownTwo, Is.Not.SameAs(two));
            Assert.That(shownTwo.texture, Is.SameAs(shownOne.texture), "One file is decoded once.");
            Assert.That(shownTwo.name, Is.EqualTo(two.name));
            Assert.That(shownTwo.rect, Is.EqualTo(two.rect));
            Assert.That(Skin.Resolve(three), Is.SameAs(three), "A key no file stands for is the game's.");
            var texture = shownOne.texture;
            Skin.End(held);
            Skin.Collect();
            Assert.That(texture == null, Is.True, "The file is let go when the last key is.");

            string sound = Path.Combine(pack.Folder, SkinPack.SoundsFolder, "don.wav");
            Directory.CreateDirectory(Path.GetDirectoryName(sound));
            File.WriteAllBytes(sound, new byte[] { 4, 5 });
            Assert.That(pack.Sound("ka"), Is.EqualTo(sound));
            Assert.That(pack.Sound("adlib"), Is.Null);
        }

        [Test]
        public void EverySceneThatDrawsTheGamesArtHasABinder()
        {
            Assert.That(SkinTableBuild.ScenesWithoutBinder(), Is.Empty, "Run OurTaiko/Skin/Add Binders To Scenes.");
        }

        [Test]
        public void APacksSoundIsReadInTheClipsPlace()
        {
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(Don);
            byte[] original = File.ReadAllBytes(Don);
            Assert.That(AudioAssetCatalog.Read(clip), Is.EqualTo(original));

            string file = Path.Combine(pack.Folder, SkinPack.SoundsFolder, "don.wav");
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllBytes(file, new byte[] { 1, 2, 3 });
            Assert.That(pack.Sound("don"), Is.EqualTo(file));
            Assert.That(AudioAssetCatalog.Read(clip), Is.EqualTo(new byte[] { 1, 2, 3 }));

            SkinLibrary.Use(null);
            Assert.That(AudioAssetCatalog.Read(clip), Is.EqualTo(original));
        }
    }
}
