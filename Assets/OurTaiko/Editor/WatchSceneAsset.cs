using System.Linq;
using System.Reflection;
using OurTaiko.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace OurTaiko.Editor
{
    /// <summary>
    /// Resources/World/WatchScreen.prefab: what a cabinet's screen shows of a play (WatchScene), taken from Play.Double:
    /// its lanes, their HUD, the titles, the stage and the art they draw with, without what only somebody at
    /// the drum needs; and the stage of Play.Single, for one who plays alone. To be built again when those scenes' lanes
    /// or stages or their PlayScene's art change; the prefab keeps its GUID.
    /// </summary>
    public static class WatchSceneAsset
    {
        const string Source = "Assets/Scenes/Play/Play.Double.unity", SoloSource = "Assets/Scenes/Play/Play.Single.unity", Path = "Assets/OurTaiko/Resources/" + WatchScene.ResourceName + ".prefab";

        [MenuItem("OurTaiko/World/Build Watch Screen")]
        public static void Build()
        {
            var scene = EditorSceneManager.OpenScene(Source, OpenSceneMode.Single);
            var play = PlaySceneOf(scene);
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

            // A chart's movie or picture is not fetched for a watched play.
            foreach (string name in new[] { "Kusudama", "ChartBackdrop" })
                Object.DestroyImmediate(watch.stage.Find(name).gameObject);
            watch.pairStage = MoveStage(play.stage, watch.stage, "PairStage");
            watch.soloStage = MoveStage(PlaySceneOf(EditorSceneManager.OpenScene(SoloSource, OpenSceneMode.Additive)).stage, watch.stage, "SoloStage");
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
            // As loud as the lanes' own drums (hitAudio): how much of it is heard is the scene's to say (WatchScene.Loudness).
            watch.faintDrum.volume = watch.hitAudio.volume;

            if (!AssetDatabase.IsValidFolder("Assets/OurTaiko/Resources/World")) AssetDatabase.CreateFolder("Assets/OurTaiko/Resources", "World");
            PrefabUtility.SaveAsPrefabAsset(root, Path, out bool saved);
            // The scenes themselves stay as they were.
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            if (!saved) throw new System.InvalidOperationException("Could not save " + Path);
            AssetDatabase.SaveAssets();
        }

        static PlayScene PlaySceneOf(Scene scene) => scene.GetRootGameObjects().Select(o => o.GetComponent<PlayScene>()).First(o => o != null);

        /// <summary>
        /// A play scene's backdrop with its parts, in the order they are drawn, under one object right over the plain
        /// Backdrop. It is off: the scene turns on the one its play has.
        /// </summary>
        static StageView MoveStage(StageView from, RectTransform viewport, string name)
        {
            var holder = SkinUi.Rect(name, viewport, 1920, 1080);
            holder.TopLeft(0, 0);
            holder.SetSiblingIndex(viewport.Find("Backdrop").GetSiblingIndex() + 1);
            foreach (var part in from.Parts.Select(part => part.transform).OrderBy(part => part.GetSiblingIndex()).ToList()) part.SetParent(holder, false);
            var stage = holder.gameObject.AddComponent<StageView>();
            EditorUtility.CopySerialized(from, stage);
            holder.gameObject.SetActive(false);
            return stage;
        }
    }
}
