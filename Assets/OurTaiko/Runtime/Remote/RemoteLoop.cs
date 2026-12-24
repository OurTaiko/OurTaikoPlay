using UnityEngine;

namespace OurTaiko.Remote
{
    /// <summary>
    /// Runs the open session every frame, over every scene: after GameLoop has taken the frame's time and
    /// before the scenes update, so a play sees what has arrived in the same frame.
    /// </summary>
    [DefaultExecutionOrder(-31000)]
    sealed class RemoteLoop : MonoBehaviour
    {
        static RemoteLoop instance;

        internal static void Ensure()
        {
            if (instance != null) return;
            var root = new GameObject(nameof(RemoteLoop)) { hideFlags = HideFlags.HideInHierarchy };
            DontDestroyOnLoad(root);
            instance = root.AddComponent<RemoteLoop>();
        }

        void Update() => RemoteSession.Current?.Update();

        void OnApplicationQuit() => RemoteSession.Current?.Dispose();
    }
}
