using System;
using System.Linq;
using OurTaiko.Remote;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OurTaiko.Editor
{
    /// <summary>
    /// Makes what remote two-player play has in the project from its drawn art (Documentation/remote-art.swift) and
    /// マルチ演奏's room: the art asset and the Remote.Room scene. Run again, it changes only what is
    /// not as it says.
    /// </summary>
    public static class RemoteSceneAssets
    {
        const string Art = "Assets/OurTaiko/DefaultSkin/Graphics/remote/";
        const string ArtAsset = "Assets/OurTaiko/Resources/" + RemoteArt.ResourceName + ".asset";
        const string Room = "Assets/Scenes/Remote/" + SceneSwitcher.RemoteRoomScene + ".unity";
        const string MultiRoom = "Assets/Scenes/Multi/" + SceneSwitcher.MultiRoomScene + ".unity";

        [MenuItem("OurTaiko/Remote/Set Up Scenes")]
        public static void Create()
        {
            foreach (string path in AssetDatabase.FindAssets("t:Texture2D", new[] { Art.TrimEnd('/') }).Select(AssetDatabase.GUIDToAssetPath)) Import(path);
            var art = AssetDatabase.LoadAssetAtPath<RemoteArt>(ArtAsset);
            if (art == null) AssetDatabase.CreateAsset(art = ScriptableObject.CreateInstance<RemoteArt>(), ArtAsset);
            art.background = Load("remote_bg");
            art.mark = Load("remote_mark");
            art.seat = Load("remote_seat");
            art.ring = Load("remote_ring");
            EditorUtility.SetDirty(art);
            AssetDatabase.SaveAssetIfDirty(art);

            if (!AssetDatabase.IsValidFolder("Assets/Scenes/Remote")) AssetDatabase.CreateFolder("Assets/Scenes", "Remote");
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(Room) == null && !AssetDatabase.CopyAsset(MultiRoom, Room))
                throw new InvalidOperationException("Could not create " + Room);
            Edit(Room, SetUpRoom);
            var scenes = EditorBuildSettings.scenes.ToList();
            if (scenes.All(entry => entry.path != Room))
            {
                int multi = scenes.FindIndex(entry => entry.path == MultiRoom);
                scenes.Insert(multi < 0 ? scenes.Count : multi + 1, new EditorBuildSettingsScene(Room, true));
                EditorBuildSettings.scenes = scenes.ToArray();
            }
        }

        static Sprite Load(string name)
            => AssetDatabase.LoadAssetAtPath<Sprite>(Art + name + ".png") ?? throw new InvalidOperationException("Missing " + Art + name + ".png; draw it first.");

        internal static void Import(string path)
        {
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            if (importer.textureType == TextureImporterType.Sprite && importer.spriteImportMode == SpriteImportMode.Single && !importer.mipmapEnabled
                && settings.spriteMeshType == SpriteMeshType.FullRect && importer.wrapMode == TextureWrapMode.Clamp) return;
            importer.textureType = TextureImporterType.Sprite;
            importer.ReadTextureSettings(settings);
            settings.spriteMode = (int)SpriteImportMode.Single;
            settings.spriteMeshType = SpriteMeshType.FullRect;
            settings.spritePixelsPerUnit = 100;
            settings.spriteGenerateFallbackPhysicsShape = false;
            settings.alphaIsTransparency = true;
            settings.mipmapEnabled = false;
            settings.npotScale = TextureImporterNPOTScale.None;
            settings.filterMode = FilterMode.Bilinear;
            settings.wrapMode = TextureWrapMode.Clamp;
            importer.SetTextureSettings(settings);
            importer.maxTextureSize = 2048;
            importer.SaveAndReimport();
        }

        internal static void Edit(string path, Func<Scene, bool> edit)
        {
            var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            if (!edit(scene)) return;
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("Could not save " + path);
        }

        internal static T Find<T>(Scene scene) where T : Component
            => scene.GetRootGameObjects().Select(root => root.GetComponentInChildren<T>(true)).FirstOrDefault(found => found != null);

        /// <summary>マルチ演奏's room with this mode's screen in place of its own, on the same stage and sound sources.</summary>
        static bool SetUpRoom(Scene scene)
        {
            var former = Find<MultiRoomScene>(scene);
            if (former == null) return false;
            var room = former.gameObject.AddComponent<RemoteRoomScene>();
            room.stage = former.stage; room.bgm = former.bgm; room.sfx = former.sfx;
            UnityEngine.Object.DestroyImmediate(former);
            room.gameObject.name = nameof(RemoteRoomScene);
            return true;
        }
    }
}
