using UnityEditor;
using UnityEngine;

namespace OurTaiko.Editor
{
    /// <summary>
    /// Resources/SettingsOverlay.prefab: the settings overlay and the sounds it plays. The overlay
    /// builds its hierarchy at runtime, so the prefab holds only the component and its clips.
    /// Rebuilding keeps the prefab's GUID.
    /// </summary>
    public static class SettingsOverlayAsset
    {
        const string Path = "Assets/OurTaiko/Resources/" + SettingsOverlay.ResourceName + ".prefab";

        [MenuItem("OurTaiko/Build Settings Overlay")]
        public static void Build()
        {
            var root = new GameObject(SettingsOverlay.ResourceName);
            try
            {
                root.AddComponent<AudioSource>().playOnAwake = false;
                var overlay = root.AddComponent<SettingsOverlay>();
                overlay.don = Clip("Assets/OurTaiko/DefaultSkin/Sounds/don.ogg");
                overlay.ka = Clip("Assets/OurTaiko/DefaultSkin/Sounds/ka.ogg");
                // The voice the old settings scene previewed Voice Volume with.
                overlay.previewVoice = Clip("Assets/OurTaiko/DefaultSkin/Sounds/entry/select_mode.ogg");
                PrefabUtility.SaveAsPrefabAsset(root, Path);
            }
            finally { Object.DestroyImmediate(root); }
            AssetDatabase.SaveAssets();
        }

        static AudioClip Clip(string path) => AssetDatabase.LoadAssetAtPath<AudioClip>(path)
            ?? throw new System.InvalidOperationException("Missing " + path);
    }
}
