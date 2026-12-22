using UnityEngine;
using UnityEngine.SceneManagement;

namespace OurTaiko
{
    /// <summary>
    /// Publish the frame's time before collecting input and updating scenes. Also what the log knows
    /// of the application's state: each frame's beat for StallWatch, and when the system pauses the
    /// game or takes its focus (said as it happens: the Input System's device lines for the same
    /// thing are only written once the game is back).
    /// </summary>
    [DefaultExecutionOrder(-32000)]
    sealed class GameLoop : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Install()
        {
            InputManager.Initialize();
            GameTimeline.UpdateFrame();
            if (FindAnyObjectByType<GameLoop>() != null) return;
            var root = new GameObject(nameof(GameLoop)) { hideFlags = HideFlags.HideInHierarchy };
            DontDestroyOnLoad(root);
            root.AddComponent<GameLoop>();
            StallWatch.Start();
        }

        Scene scene;
        string sceneName;

        void Update()
        {
            GameTimeline.UpdateFrame();
            // Scene.name makes a new string each time it is read.
            var active = SceneManager.GetActiveScene();
            if (sceneName == null || active != scene) (scene, sceneName) = (active, active.name);
            StallWatch.Beat(sceneName);
            StallWatch.Doing("input");
            InputManager.OnPreUpdate();
            StallWatch.Doing("scene scripts");
        }

        /// <summary>First of the late updates: what follows is the other scripts' late update and the drawing.</summary>
        void LateUpdate() => StallWatch.Doing("late update and drawing");

        void OnApplicationPause(bool paused)
        {
            StallWatch.Paused(paused);
            Log.Info("App", paused ? "Paused by the system" : "Resumed");
        }

        void OnApplicationFocus(bool focused) => Log.Info("App", focused ? "Has the focus" : "Lost the focus");
    }
}
