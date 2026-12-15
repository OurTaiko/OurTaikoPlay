using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OurTaiko.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace OurTaiko.Tests
{
    /// <summary>
    /// Skin packs: a folder's pictures and sounds found by the game's keys and put in the place of
    /// the game's own, cut the same way, wherever a scene keeps them; a picture of another size left
    /// out; and the tables and the export the Editor makes for them.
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
        /// <summary>Wider than the import's largest size, so the game draws it scaled down.</summary>
        const string Counter = "Assets/OurTaiko/DefaultSkin/Graphics/game/kusudama/counter.png";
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

        [TestCase(SongSelectScene.GenreFolder, 10)]
        [TestCase(KusudamaView.BallFolder, 5)]
        public void DeferredPicturesCanBeLoadedIndependently(string directory, int count)
        {
            for (int index = 0; index < count; index++)
            {
                string key = directory + index;
                var sprite = SpriteAt(SkinTable.ArtRoot + key + SkinPack.PictureExtension);
                var table = SkinTableBuild.Build(new UnityEngine.Object[] { sprite });
                Assert.That(table.pictures.Length, Is.EqualTo(1), key);
                Assert.That(table.pictures[0].key, Is.EqualTo(key));
                Assert.That(table.pictures[0].sprites, Is.EqualTo(new[] { sprite }));
                Assert.That(table.pictures[0].texture, Is.Not.Null, "Packing these together defeats lazy loading.");
            }
        }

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
        public void KeysAreThePathsUnderTheArtAndAudioFolders()
        {
            Assert.That(SkinTable.PictureKey(Drum), Is.EqualTo("game/lane/drum"));
            Assert.That(SkinTable.SoundKey("Assets/OurTaiko/DefaultSkin/Sounds/hit_sounds/3/don.ogg"), Is.EqualTo("hit_sounds/3/don"));
            Assert.That(SkinTable.PictureKey("Assets/OurTaiko/Resources/About/icon.png"), Is.Null);
            Assert.That(SkinTable.SoundKey(Drum), Is.Null);
            Assert.That(SkinTable.PictureKey(""), Is.Null);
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
        public void WhatAPackLeavesOutStaysTheGames()
        {
            var drum = SpriteAt(Drum);
            var image = NewImage(drum);
            var scope = Skin.Begin(SkinTableBuild.Build(new UnityEngine.Object[] { drum }));
            Skin.Bind(scope, image.gameObject);
            Assert.That(image.sprite, Is.SameAs(drum));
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
        public void WithoutAPackNothingIsChanged()
        {
            PaintAsSource(Drum);
            var drum = SpriteAt(Drum);
            var table = SkinTableBuild.Build(new UnityEngine.Object[] { drum });
            SkinLibrary.Use(null);
            Skin.Register(table);
            Assert.That(Skin.Active, Is.False);
            Assert.That(Skin.Resolve(drum), Is.SameAs(drum));
        }

        [Test]
        public void EverySpriteOfASheetIsCutFromThePacksSheet()
        {
            PaintAsSource(Notes);
            var sprites = AssetDatabase.LoadAllAssetsAtPath(Notes).OfType<Sprite>().ToArray();
            Assert.That(sprites.Length, Is.GreaterThan(10));
            Skin.Begin(SkinTableBuild.Build(sprites.Cast<UnityEngine.Object>().ToArray()));
            var first = Skin.Resolve(sprites[0]);
            foreach (var sprite in sprites)
            {
                var shown = Skin.Resolve(sprite);
                Assert.That(shown, Is.Not.SameAs(sprite), sprite.name);
                Assert.That(shown.texture, Is.SameAs(first.texture), sprite.name);
                Assert.That(shown.rect, Is.EqualTo(sprite.rect), sprite.name);
                Assert.That(shown.pivot, Is.EqualTo(sprite.pivot), sprite.name);
            }
        }

        [Test]
        public void APictureOfTheFilesSizeIsScaledAsTheImportScalesTheGames()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) Assert.Ignore("Scaling a picture needs a graphics device.");
            var source = SourceSize(Counter);
            var imported = AssetDatabase.LoadAssetAtPath<Texture2D>(Counter);
            Assert.That(imported.width, Is.LessThan(source.x), "The test needs a picture the import scales down.");
            Paint(Counter, source.x, source.y);
            var sprites = AssetDatabase.LoadAllAssetsAtPath(Counter).OfType<Sprite>().ToArray();
            var table = SkinTableBuild.Build(sprites.Cast<UnityEngine.Object>().ToArray());
            Assert.That(table.pictures[0].width, Is.EqualTo(imported.width));
            Assert.That(table.pictures[0].sourceWidth, Is.EqualTo(source.x));
            Skin.Begin(table);
            var shown = Skin.Resolve(sprites[0]);
            Assert.That(shown, Is.Not.SameAs(sprites[0]));
            Assert.That(shown.texture.width, Is.EqualTo(imported.width));
            Assert.That(shown.texture.height, Is.EqualTo(imported.height));
            Assert.That(shown.rect, Is.EqualTo(sprites[0].rect));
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
        public void AnArtSetIsCopiedAndTheGamesLeftAsItIs()
        {
            PaintAsSource(Drum);
            var drum = SpriteAt(Drum);
            var art = ScriptableObject.CreateInstance<RatingArt>();
            made.Add(art);
            art.good = drum;
            Skin.Register(SkinTableBuild.Build(new UnityEngine.Object[] { drum }));

            var skinned = Skin.Bound(art);
            Assert.That(skinned, Is.Not.SameAs(art));
            Assert.That(skinned.good, Is.SameAs(Skin.Resolve(drum)));
            Assert.That(skinned.good, Is.Not.SameAs(drum));
            Assert.That(art.good, Is.SameAs(drum));
            Assert.That(Skin.Bound(art), Is.SameAs(skinned), "One copy.");

            // The copy outlives the scenes: a scope ending does not take its pictures.
            var scope = Skin.Begin(SkinTableBuild.Build(new UnityEngine.Object[] { drum }));
            Skin.End(scope);
            Skin.Collect();
            Assert.That(skinned.good != null, Is.True);
        }

        [Test]
        public void ATableNamesAPackedPictureByItsSpritesOnly()
        {
            var table = SkinTableBuild.Build(new UnityEngine.Object[] { SpriteAt(Bar), SpriteAt(Background) });
            var bar = table.pictures.Single(p => p.key == "game/judge_counter/bar");
            var background = table.pictures.Single(p => p.key == "entry/background/bg");
            Assert.That(bar.texture == null, Is.True, "Naming the picture would add it to a build beside its atlas.");
            Assert.That(bar.sprites, Has.Length.EqualTo(1));
            Assert.That(background.texture != null, Is.True);
            var size = SourceSize(Background);
            Assert.That(new Vector2Int(background.width, background.height), Is.EqualTo(size));
        }

        [Test]
        public void APrefabsTableNamesEveryPictureItDraws()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/OurTaiko/Generated/SongBoard.prefab");
            var table = SkinTableBuild.Build(new UnityEngine.Object[] { prefab });
            Assert.That(table.pictures, Is.Not.Empty);
            Assert.That(table.pictures.Select(p => p.key), Is.Ordered.Using((IComparer<string>)StringComparer.Ordinal));
            Assert.That(table.pictures.Select(p => p.key), Does.Contain("song_select/box/bar_genre/0"));
            foreach (var picture in table.pictures)
            {
                Assert.That(picture.sprites, Is.Not.Empty, picture.key);
                Assert.That(picture.width, Is.GreaterThan(0), picture.key);
            }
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
        public void APackedPackFollowsTheManifestToo()
        {
            var target = EditorUserBuildSettings.activeBuildTarget;
            if (StageBundles.PlatformName(target) != StageLibrary.Platform) Assert.Ignore("The Editor is set to build for another platform than it runs on.");
            const string first = "dan_result/background/genre_banner/0", second = "dan_result/background/genre_banner/1";
            string output = Path.Combine(folder, "packed");
            Assert.That(SkinPackBuild.Build(SkinTable.DefaultSkin.TrimEnd('/'), output, target, new[] { first }), Is.EqualTo(1));
            var packed = WithManifest(output, "{ \"pictures\": { \"" + second + "\": \"" + first + "\" } }");

            Sprite one = SpriteAt(Banners + "0.png"), two = SpriteAt(Banners + "1.png");
            Skin.Begin(SkinTableBuild.Build(new UnityEngine.Object[] { one, two }));
            Sprite shownOne = Skin.Resolve(one), shownTwo = Skin.Resolve(two);
            Assert.That(AssetDatabase.GetAssetPath(shownOne), Is.Empty, "The bundle's sprite, not the project's.");
            Assert.That(shownTwo, Is.SameAs(shownOne), "The bundle holds the picture once.");
            Assert.That(shownTwo.rect.size, Is.EqualTo(two.rect.size));
        }

        /// <summary>The voice that calls the game's name is the game's, not a skin's.</summary>
        [Test]
        public void TheGamesOwnSoundsAreInNoPack()
        {
            string voice = SkinTable.OwnSounds + "presented/ourtaiko.ogg";
            Assert.That(AssetDatabase.LoadAssetAtPath<AudioClip>(voice), Is.Not.Null);
            Assert.That(SkinTable.SoundKey(voice), Is.Null);
            Assert.That(SkinExport.Files().Select(file => file.asset), Has.None.EqualTo(voice));
            Assert.That(AssetDatabase.GetDependencies("Assets/Scenes/Presented.unity", true), Does.Contain(voice), "The opening screen still plays it.");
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

        [Test]
        public void TheExportPutsEveryFileWhereAPackKeepsIt()
        {
            var files = SkinExport.Files().ToList();
            Assert.That(files.Select(f => f.inPack), Is.Unique);
            Assert.That(files, Does.Contain((Drum, "Graphics/game/lane/drum.png")));
            Assert.That(files, Does.Contain((Don, "Sounds/don.ogg")));
            foreach (var (asset, inPack) in files)
            {
                string key = inPack.Substring(inPack.IndexOf('/') + 1);
                key = key.Substring(0, key.LastIndexOf('.'));
                Assert.That(inPack.StartsWith("Graphics/") ? SkinTable.PictureKey(asset) : SkinTable.SoundKey(asset), Is.EqualTo(key), asset);
            }
        }
    }
}
