using OurTaiko.Remote;
using OurTaiko.World.Trial;
using UnityEditor;
using UnityEditor.SceneManagement;

namespace OurTaiko.Editor
{
    /// <summary>OurTaiko > World > Watch Trial: enters play mode on an empty scene with WatchTrial's four cabinets.</summary>
    static class WatchTrialMenu
    {
        const string StartKey = "OurTaiko.WatchTrial.Start";

        [MenuItem("OurTaiko/World/Watch Trial")]
        static void Start()
        {
            if (EditorApplication.isPlaying) { WatchTrial.Begin(new RemoteTrialOptions()); return; }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            SessionState.SetBool(StartKey, true);
            EditorApplication.isPlaying = true;
        }

        [InitializeOnLoadMethod]
        static void Listen() => EditorApplication.playModeStateChanged += change =>
        {
            if (change != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(StartKey, false)) return;
            SessionState.EraseBool(StartKey);
            WatchTrial.Begin(new RemoteTrialOptions());
        };
    }
}
