using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.U2D;

namespace OurTaiko.Editor
{
    /// <summary>
    /// Writes the tables a skin pack is applied by (SkinTable): which of the game's pictures each
    /// scene, and each prefab or art set under Resources, draws, with their keys.
    /// <code>
    ///   a scene      its SkinBinder is given the scene's table as the scene is built for a player
    ///                (the scene file keeps none, so it cannot fall behind the scene); in the
    ///                Editor the binder asks for it as it wakes (Skin.EditorTable)
    ///   Resources    a player build gets a SkinTableAsset beside each asset that draws the game's
    ///                art, in a folder made for the build and removed after it; in the Editor the
    ///                table is made when Skin.Load asks
    /// </code>
    /// A scene gets its binder from OurTaiko/Skin/Add Binders To Scenes.
    /// </summary>
    public sealed class SkinTableBuild : IProcessSceneWithReport, IPreprocessBuildWithReport, IPostprocessBuildWithReport
    {
        const string Root = "Assets/OurTaikoSkinBuild";
        const string ResourcesMarker = "/Resources/";
        public const string BinderName = "Skin";

        public int callbackOrder => 10;

        [InitializeOnLoadMethod]
        static void Hook() => Skin.EditorTable = Build;

        public void OnProcessScene(Scene scene, BuildReport report)
        {
            if (!BuildPipeline.isBuildingPlayer) return;
            var roots = scene.GetRootGameObjects();
            var binder = roots.Select(root => root.GetComponent<SkinBinder>()).FirstOrDefault(found => found != null && found.wholeScene);
            // Strip preview references before collecting dependencies, or the scene table
            // itself would pull every texture back into memory.
            foreach (var root in roots)
            {
                foreach (var select in root.GetComponentsInChildren<SongSelectScene>(true))
                {
                    Defer(select.genreBackgrounds, SongSelectScene.GenreFolder);
                    foreach (var tile in select.backgroundTiles) tile.sprite = null;
                    select.genreBinder = binder;
                }
                foreach (var view in root.GetComponentsInChildren<KusudamaView>(true))
                {
                    Defer(view.ballFrames, KusudamaView.BallFolder);
                    view.ball.sprite = null;
                    view.ballBinder = binder;
                }
            }
            var table = Build(roots);
            if (binder != null) binder.table = table;
            else if (!table.IsEmpty)
                throw new BuildFailedException($"{scene.path} draws the game's art and has no SkinBinder: run OurTaiko/Skin/Add Binders To Scenes.");
        }

        const string DeferredRoot = Root + "/Resources/" + SkinBinder.DeferredFolder;

        static void Defer(Sprite[] sprites, string folder)
        {
            for (int i = 0; i < sprites.Length; i++)
            {
                var asset = AssetDatabase.LoadAssetAtPath<SkinTableAsset>(DeferredRoot + folder + i + ".asset");
                if (asset == null || asset.table.pictures[0].sprites[0] != sprites[i])
                    throw new BuildFailedException($"Expected a single sprite at {folder}{i}.");
                sprites[i] = null;
            }
        }

        static void GenerateSprites(string folder)
        {
            Directory.CreateDirectory(DeferredRoot + folder);
            foreach (string path in Directory.GetFiles(SkinTable.ArtRoot + folder, "*.png"))
            {
                var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
                var asset = ScriptableObject.CreateInstance<SkinTableAsset>();
                asset.table = Build(new UnityEngine.Object[] { sprite });
                if (asset.table.pictures.Length != 1 || asset.table.pictures[0].sprites.Length != 1 || asset.table.pictures[0].texture == null)
                    throw new BuildFailedException($"Expected a single sprite outside an atlas at {path}.");
                AssetDatabase.CreateAsset(asset, DeferredRoot + folder + Path.GetFileNameWithoutExtension(path) + ".asset");
            }
        }

        /// <summary>The scenes of the build that draw the game's art and have no binder for a whole scene.</summary>
        public static List<string> ScenesWithoutBinder()
        {
            var missing = new List<string>();
            foreach (var entry in EditorBuildSettings.scenes)
            {
                if (!entry.enabled) continue;
                var dependencies = AssetDatabase.GetDependencies(entry.path, true);
                bool draws = dependencies.Any(path => SkinTable.PictureKey(path) != null);
                bool bound = dependencies.Any(path => path.EndsWith("/" + nameof(SkinBinder) + ".cs", StringComparison.Ordinal));
                if (draws && !bound) missing.Add(entry.path);
            }
            return missing;
        }

        /// <summary>Adds an object with a SkinBinder for the whole scene to every scene of the build that lacks one, and saves it.</summary>
        [MenuItem("OurTaiko/Skin/Add Binders To Scenes")]
        public static void AddBinders()
        {
            foreach (string path in ScenesWithoutBinder())
            {
                var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenScene(path, UnityEditor.SceneManagement.OpenSceneMode.Single);
                var holder = new GameObject(BinderName);
                SceneManager.MoveGameObjectToScene(holder, scene);
                holder.AddComponent<SkinBinder>().wholeScene = true;
                UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene);
                Debug.Log("Added a SkinBinder to " + path);
            }
        }

        public void OnPreprocessBuild(BuildReport report) => Generate();
        public void OnPostprocessBuild(BuildReport report) => Cleanup();
        public static void Cleanup() => AssetDatabase.DeleteAsset(Root);

        /// <summary>Writes a SkinTableAsset for every prefab and ScriptableObject under a Resources folder of the game that draws its art.</summary>
        public static void Generate()
        {
            Cleanup();
            GenerateSprites(SongSelectScene.GenreFolder);
            GenerateSprites(KusudamaView.BallFolder);
            foreach (string path in ResourceAssets())
            {
                var table = Build(new[] { AssetDatabase.LoadMainAssetAtPath(path) });
                if (table.IsEmpty) continue;
                int at = path.IndexOf(ResourcesMarker, StringComparison.Ordinal) + ResourcesMarker.Length;
                string resource = path.Substring(at, path.LastIndexOf('.') - at);
                string file = Root + "/Resources/" + SkinTableAsset.Folder + resource + ".asset";
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                var asset = ScriptableObject.CreateInstance<SkinTableAsset>();
                asset.table = table;
                AssetDatabase.CreateAsset(asset, file);
            }
            AssetDatabase.SaveAssets();
        }

        /// <summary>The game's prefabs and ScriptableObjects that Resources.Load can reach.</summary>
        static IEnumerable<string> ResourceAssets()
            => AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/OurTaiko" })
                .Concat(AssetDatabase.FindAssets("t:ScriptableObject", new[] { "Assets/OurTaiko" }))
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(path => path.Contains(ResourcesMarker))
                .Distinct()
                .OrderBy(path => path, StringComparer.Ordinal);

        /// <summary>
        /// The table of everything `roots` depend on: each picture under the game's Art folder that
        /// they reach, through prefabs, clips and art sets too, with the sprites of it they use.
        /// </summary>
        public static SkinTable Build(UnityEngine.Object[] roots)
        {
            var sprites = new SortedDictionary<string, List<Sprite>>(StringComparer.Ordinal);
            foreach (var dependency in EditorUtility.CollectDependencies(roots))
            {
                if (!(dependency is Sprite) && !(dependency is Texture2D)) continue;
                string path = AssetDatabase.GetAssetPath(dependency);
                if (SkinTable.PictureKey(path) == null || !path.EndsWith(SkinPack.PictureExtension, StringComparison.OrdinalIgnoreCase)) continue;
                if (!sprites.TryGetValue(path, out var used)) sprites[path] = used = new List<Sprite>();
                if (dependency is Sprite sprite) used.Add(sprite);
            }
            var atlases = Atlases();
            var pictures = new List<SkinTable.Picture>();
            foreach (var pair in sprites)
            {
                var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(pair.Key);
                if (!(AssetImporter.GetAtPath(pair.Key) is TextureImporter importer) || texture == null) continue;
                importer.GetSourceTextureWidthAndHeight(out int sourceWidth, out int sourceHeight);
                pictures.Add(new SkinTable.Picture
                {
                    key = SkinTable.PictureKey(pair.Key),
                    // A player holds a packed picture only as part of its atlas: naming the picture here would add it to the build again.
                    texture = pair.Value.Any(sprite => atlases.Any(atlas => atlas.CanBindTo(sprite))) ? null : texture,
                    sprites = pair.Value.OrderBy(sprite => sprite.name, StringComparer.Ordinal).ToArray(),
                    width = texture.width, height = texture.height,
                    sourceWidth = sourceWidth, sourceHeight = sourceHeight,
                    filter = texture.filterMode, wrap = texture.wrapMode, mipmaps = texture.mipmapCount > 1,
                });
            }
            return new SkinTable { pictures = pictures.ToArray() };
        }

        /// <summary>Where the sprite atlases that pack the game's art are kept: the game's own, beside the skin.</summary>
        public const string AtlasFolder = "Assets/OurTaiko/Atlases";

        /// <summary>The art's sprite atlases.</summary>
        static SpriteAtlas[] Atlases()
            => AssetDatabase.FindAssets("t:SpriteAtlas", new[] { AtlasFolder })
                .Select(guid => AssetDatabase.LoadAssetAtPath<SpriteAtlas>(AssetDatabase.GUIDToAssetPath(guid)))
                .Where(atlas => atlas != null)
                .ToArray();
    }
}
