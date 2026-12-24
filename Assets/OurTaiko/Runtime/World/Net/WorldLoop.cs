using UnityEngine;

namespace OurTaiko.World
{
    /// <summary>
    /// Runs the open hall's session every frame, over every scene, as RemoteLoop does the room's: the hall is
    /// left for the plays at its cabinets, and its connection is not.
    /// </summary>
    [DefaultExecutionOrder(-31000)]
    sealed class WorldLoop : MonoBehaviour
    {
        static WorldLoop instance;

        internal static void Ensure()
        {
            if (instance != null) return;
            var root = new GameObject(nameof(WorldLoop)) { hideFlags = HideFlags.HideInHierarchy };
            DontDestroyOnLoad(root);
            instance = root.AddComponent<WorldLoop>();
        }

        void Update() => WorldSession.Current?.Update();

        void OnApplicationQuit() => WorldSession.Current?.Dispose();
    }
}
