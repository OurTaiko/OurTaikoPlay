using System;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;


namespace OurTaiko.Editor
{
    /// <summary>Creates the RPG mode's scenes from the scenes they are based on.</summary>
    public static class BattleSceneAssets
    {
        const string Play = "Assets/Scenes/Play/Play.RPG.unity";
        const string FormerPlay = "Assets/Scenes/Play/Play.Battle.unity";
        const string Select = "Assets/Scenes/CourseSelect/CourseSelect.RPG.unity";
        const string Result = "Assets/Scenes/Result/Result.RPG.unity";

        /// <summary>
        /// Creates the scenes that are missing and enables all three in the build settings:
        /// Play.RPG is the former Play.Battle moved, else a copy of Play.Single; CourseSelect.RPG a
        /// copy of CourseSelect.Enso; Result.RPG a copy of Story.Room whose StoryScene becomes an
        /// RpgResultScene on the same stage. Play.Battle leaves the build settings.
        /// </summary>
        [MenuItem("OurTaiko/Battle/Set Up RPG Scenes")]
        public static void Create()
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(Play) == null)
            {
                if (AssetDatabase.LoadAssetAtPath<SceneAsset>(FormerPlay) != null)
                {
                    string error = AssetDatabase.MoveAsset(FormerPlay, Play);
                    if (!string.IsNullOrEmpty(error)) throw new InvalidOperationException(error);
                }
                else Copy("Assets/Scenes/Play/Play.Single.unity", Play);
            }
            Copy("Assets/Scenes/CourseSelect/CourseSelect.Enso.unity", Select);
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(Result) == null)
                Copy("Assets/Scenes/Story/Story.Room.unity", Result);
            var previous = SceneManager.GetActiveScene();
            var scene = SceneManager.GetSceneByPath(Result);
            bool opened = !scene.isLoaded;
            if (opened) scene = EditorSceneManager.OpenScene(Result, OpenSceneMode.Additive);
            try
            {
                var story = scene.GetRootGameObjects().Select(root => root.GetComponentInChildren<StoryScene>(true))
                    .FirstOrDefault(component => component != null);
                if (story != null)
                {
                    var result = story.gameObject.AddComponent<RpgResultScene>();
                    result.stage = story.stage;
                    UnityEngine.Object.DestroyImmediate(story);
                    EditorSceneManager.MarkSceneDirty(scene);
                }
                var saved = scene.GetRootGameObjects().Select(root => root.GetComponentInChildren<RpgResultScene>(true))
                    .FirstOrDefault(component => component != null);
                if (saved == null) throw new InvalidOperationException("No RPG result controller in " + Result);
                if (saved.gameObject.name != nameof(RpgResultScene))
                {
                    saved.gameObject.name = nameof(RpgResultScene);
                    EditorSceneManager.MarkSceneDirty(scene);
                }
                if (scene.isDirty && !EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("Could not save " + Result);
            }
            finally
            {
                if (opened) EditorSceneManager.CloseScene(scene, true);
                if (previous.isLoaded) SceneManager.SetActiveScene(previous);
            }

            var scenes = EditorBuildSettings.scenes.Where(entry => entry.path != FormerPlay).ToList();
            foreach (string path in new[] { Select, Play, Result })
            {
                var existing = scenes.FindIndex(entry => entry.path == path);
                if (existing < 0) scenes.Add(new EditorBuildSettingsScene(path, true));
                else scenes[existing].enabled = true;
            }
            EditorBuildSettings.scenes = scenes.ToArray();
        }

        static void Copy(string source, string path)
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) == null && !AssetDatabase.CopyAsset(source, path))
                throw new InvalidOperationException("Could not create " + path);
        }
    }

    /// <summary>
    /// The Enso Battle package's textures (Runtime/Resources/EnsoBattle) import at their own size:
    /// no mip maps, no power-of-two scaling, uncompressed, clamped, up to 8192. Its story pictures
    /// are left to StoryPictureImport.
    /// </summary>
    sealed class BattleTextureImport : AssetPostprocessor
    {
        void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith("Packages/org.ourtaiko.series.ensobattle/Runtime/Resources/EnsoBattle/", StringComparison.Ordinal)
                || StoryPictureImport.IsStoryPicture(assetPath)) return;
            var texture = (TextureImporter)assetImporter;
            texture.mipmapEnabled = false;
            texture.npotScale = TextureImporterNPOTScale.None;
            texture.textureCompression = TextureImporterCompression.Uncompressed;
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Bilinear;
            texture.maxTextureSize = 8192;
        }
    }

    /// <summary>
    /// A series' content checked out or removed while the Editor is open takes the series in or out
    /// of the game at once, without waiting for the next domain reload; so does content imported
    /// only after the reload that registered its series, as on a project's first import
    /// (BattleSeriesCatalog.CheckContent).
    /// </summary>
    sealed class BattleSeriesContentImport : AssetPostprocessor
    {
        static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom, bool didDomainReload)
        {
            if (didDomainReload || imported.Concat(deleted).Concat(moved).Concat(movedFrom).Any(IsManifest))
                Battle.BattleSeriesCatalog.CheckContent();
        }

        static bool IsManifest(string assetPath)
            => Regex.IsMatch(assetPath.Replace('\\', '/'), @"/Resources/(?:[^/]+/)*" + Battle.BattleSeriesContent.Manifest + @"\.json\z");
    }

    /// <summary>
    /// A series' story pictures (&lt;its ResourceRoot>story/art, StoryPack) are sprites as the story
    /// players draw them: one sprite per file, no mip maps, the file's own pixels. The rule knows no
    /// series: it takes the folder wherever a series keeps its resources.
    /// </summary>
    public sealed class StoryPictureImport : AssetPostprocessor
    {
        public static bool IsStoryPicture(string assetPath)
            => Regex.IsMatch(assetPath.Replace('\\', '/'), @"/Resources/(?:[^/]+/)*story/art/[^/]+\z");

        void OnPreprocessTexture()
        {
            if (!IsStoryPicture(assetPath)) return;
            var importer = (TextureImporter)assetImporter;
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spritePixelsPerUnit = 100;
            importer.mipmapEnabled = false;
            importer.alphaIsTransparency = true;
            importer.filterMode = FilterMode.Bilinear;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.maxTextureSize = 4096;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.spriteBorder = Vector4.zero;
        }
    }
}
