using System.Collections;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OurTaiko.Tests
{
    /// <summary>Scenes a PlayMode test makes for itself.</summary>
    public static class TestScenes
    {
        /// <summary>
        /// The object whose coroutines run the tests. The Test Framework keeps this name for code
        /// outside it to find the object by (PlaymodeTestsController.kPlaymodeTestControllerName).
        /// </summary>
        const string Runner = "Code-based tests runner";

        /// <summary>
        /// Makes a new empty scene the active one and unloads the scenes earlier tests left, so no
        /// scene script of theirs runs. The scene the test runner is in stays: until a test loads a
        /// scene alone, that is the scene the run started in, and unloading it destroys the runner
        /// in the middle of the test, which then never ends.
        /// </summary>
        public static IEnumerator Alone(string name)
        {
            var empty = SceneManager.CreateScene(name);
            SceneManager.SetActiveScene(empty);
            for (int i = SceneManager.sceneCount - 1; i >= 0; i--)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (scene == empty || HoldsRunner(scene)) continue;
                yield return SceneManager.UnloadSceneAsync(scene);
            }
        }

        /// <summary>
        /// Looked for in the scene, not with GameObject.Find: an open Editor keeps the runners of earlier
        /// runs, which are in no scene, and Find may return one of those.
        /// </summary>
        static bool HoldsRunner(Scene scene) => scene.GetRootGameObjects().Any(root => root.name == Runner);
    }
}
