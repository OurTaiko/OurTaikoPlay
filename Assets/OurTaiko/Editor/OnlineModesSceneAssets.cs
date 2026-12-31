using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OurTaiko.Editor
{
    /// <summary>
    /// Makes 多人模式's scene (OnlineModesScene) from マルチ演奏's room and its modes' drawn pictures
    /// (Documentation/multi-art.swift, remote-art.swift and world-art.swift), and puts it in the build. Run again, it sets the
    /// modes anew.
    /// </summary>
    public static class OnlineModesSceneAssets
    {
        const string Graphics = "Assets/OurTaiko/DefaultSkin/Graphics/";
        const string Path = "Assets/Scenes/Multi/" + SceneSwitcher.OnlineModesScene + ".unity";
        const string Model = "Assets/Scenes/Multi/" + SceneSwitcher.MultiRoomScene + ".unity";

        [MenuItem("OurTaiko/Multi/Set Up Online Modes Scene")]
        public static void Create()
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(Path) == null && !AssetDatabase.CopyAsset(Model, Path))
                throw new InvalidOperationException("Could not create " + Path);
            RemoteSceneAssets.Edit(Path, SetUp);
            var scenes = EditorBuildSettings.scenes.ToList();
            if (scenes.Any(entry => entry.path == Path)) return;
            scenes.Insert(scenes.FindIndex(entry => entry.path == Model), new EditorBuildSettingsScene(Path, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }

        static bool SetUp(Scene scene)
        {
            var screen = RemoteSceneAssets.Find<OnlineModesScene>(scene);
            if (screen == null)
            {
                var former = RemoteSceneAssets.Find<MultiRoomScene>(scene);
                screen = former.gameObject.AddComponent<OnlineModesScene>();
                screen.stage = former.stage;
                screen.bgm = former.bgm;
                // Its sounds are the menus' (SettingsOverlay.PlayMenuSound).
                UnityEngine.Object.DestroyImmediate(former.sfx);
                UnityEngine.Object.DestroyImmediate(former);
                screen.gameObject.name = nameof(OnlineModesScene);
            }
            screen.street = AssetDatabase.LoadAssetAtPath<Sprite>(Graphics + "entry/background/bg.png");
            // The way back lies opposite the first mode, so that the row opens on the modes alone.
            screen.modes = new[]
            {
                Mode(SceneSwitcher.MultiRoomScene, "onlineModes.multi", 0x7A48C8, Graphics + "multi/mode_multi.png"),
                Mode(SceneSwitcher.RemoteRoomScene, "onlineModes.remote", 0x16907F, Graphics + "remote/mode_remote.png"),
                Mode(SceneSwitcher.EntryScene, "onlineModes.back", 0x5A6684, Graphics + "multi/mode_back.png"),
                Mode(SceneSwitcher.WorldScene, "onlineModes.world", 0xB0418C, "Assets/OurTaiko/World/Art/mode_world.png"),
            };
            EditorUtility.SetDirty(screen);
            return true;
        }

        static OnlineModesScene.Mode Mode(string scene, string key, int color, string picture)
        {
            RemoteSceneAssets.Import(picture);
            return new OnlineModesScene.Mode { scene = scene, key = key, color = GlassPalette.Hex(color), picture = AssetDatabase.LoadAssetAtPath<Sprite>(picture) };
        }
    }
}
