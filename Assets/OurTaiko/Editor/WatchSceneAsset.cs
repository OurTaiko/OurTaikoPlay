using System.Linq;
using System.Reflection;
using OurTaiko.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace OurTaiko.Editor
{
    /// <summary>
    /// Resources/World/WatchScreen.prefab: what a cabinet's screen shows of a play (WatchScene), taken from Play.Double:
    /// its lanes, their HUD, the titles and the art they draw with, without what only somebody at
    /// the drum needs. To be built again when that scene's lanes or its PlayScene's art change; the prefab keeps its GUID.
    /// </summary>
    public static class WatchSceneAsset
    {
        const string Source = "Assets/Scenes/Play/Play.Double.unity", Path = "Assets/OurTaiko/Resources/" + WatchScene.ResourceName + ".prefab";
        /// <summary>The faint drum's own volume, under the player's drum volume.</summary>
        const float FaintVolume = 0.2f;

        [MenuItem("OurTaiko/World/Build Watch Screen")]
        public static void Build()
        {
            var scene = EditorSceneManager.OpenScene(Source, OpenSceneMode.Single);
            var play = scene.GetRootGameObjects().Select(o => o.GetComponent<PlayScene>()).First(o => o != null);
            var camera = scene.GetRootGameObjects().Select(o => o.GetComponent<Camera>()).First(o => o != null);
            var canvas = scene.GetRootGameObjects().Select(o => o.GetComponent<Canvas>()).First(o => o != null);

            var root = new GameObject("WatchScreen");
            var watch = root.AddComponent<WatchScene>();
            foreach (var field in typeof(PlaySceneBase).GetFields(BindingFlags.Instance | BindingFlags.Public))
                field.SetValue(watch, field.GetValue(play));
            watch.secondLane = play.secondLane;
            watch.title = play.title;
            watch.subtitle = play.subtitle;
            // A kusudama is a balloon of each seat's own here (WatchSeat).
            watch.kusudama = null;
            watch.view = camera;
            watch.stage = (RectTransform)canvas.transform.Find(PlayfieldMask.ViewportName);

            foreach (string name in new[] { "StageRenda", "StageRenda2P", "StageUpper", "StageUpper2P", "Kusudama", "ChartBackdrop" })
                Object.DestroyImmediate(watch.stage.Find(name).gameObject);
            // In place of the stage's sets, which are downloaded and move: one picture.
            var backdrop = watch.stage.Find("Backdrop").GetComponent<UnityEngine.UI.Image>();
            backdrop.sprite = Remote.RemoteArt.Load().background;
            backdrop.color = Color.white;
            var hud = watch.stage.Find("Hud");
            foreach (var child in hud.Cast<Transform>().ToList())
                if (child.GetComponent<LaneHudViews>() == null) Object.DestroyImmediate(child.gameObject);
            foreach (var raycaster in canvas.GetComponentsInChildren<UnityEngine.UI.GraphicRaycaster>(true)) Object.DestroyImmediate(raycaster);
            Object.DestroyImmediate(camera.GetComponent<AudioListener>());
            camera.tag = "Untagged";
            camera.name = "Camera";
            camera.enabled = false;

            foreach (var part in new[] { camera.transform, canvas.transform, watch.music.transform, watch.hitAudio.transform }) part.SetParent(root.transform, false);
            watch.faintDrum = new GameObject("FaintDrum").AddComponent<AudioSource>();
            watch.faintDrum.transform.SetParent(root.transform, false);
            watch.faintDrum.playOnAwake = false;
            watch.faintDrum.volume = FaintVolume;

            if (!AssetDatabase.IsValidFolder("Assets/OurTaiko/Resources/World")) AssetDatabase.CreateFolder("Assets/OurTaiko/Resources", "World");
            PrefabUtility.SaveAsPrefabAsset(root, Path, out bool saved);
            // The scene itself stays as it was.
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            if (!saved) throw new System.InvalidOperationException("Could not save " + Path);
            AssetDatabase.SaveAssets();
        }
    }
}
