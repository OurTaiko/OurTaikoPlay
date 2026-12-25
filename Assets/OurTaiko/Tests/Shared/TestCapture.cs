using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OurTaiko.Tests
{
    /// <summary>
    /// Renders the active scene's Canvas (or the given one) through the main camera into
    /// TestResults/&lt;name>; a scene without a camera borrows a temporary one. The play scenes'
    /// PlayfieldMask canvas only letterboxes the screen, so it is not the scene's canvas.
    /// </summary>
    public static class TestCapture
    {
        /// <summary>
        /// False in a run started with -noTestCaptures (the Test workflow, which keeps no pictures):
        /// a capture is then only rendered when something looks at it (a verify), and
        /// nothing is written. Software rendering makes each picture cost about a second there.
        /// </summary>
        public static readonly bool Enabled = !System.Environment.GetCommandLineArgs().Contains("-noTestCaptures");

        public static Canvas SceneCanvas() => Object.FindObjectsByType<Canvas>()
            .Single(canvas => canvas.isRootCanvas && canvas.gameObject.scene == SceneManager.GetActiveScene()
                && !canvas.TryGetComponent<PlayfieldMask>(out _));

        /// <summary>
        /// Renders `canvas` (null: the scene's) through the main camera at the given size into
        /// TestResults/&lt;name>; `verify` sees the camera once it has rendered. Does nothing when
        /// captures are off and there is no verify.
        /// </summary>
        /// <param name="over">
        /// Canvases drawn on top of it, in that order (a layer over the scene, such as RewardOverlay's).
        /// </param>
        public static void Capture(string name, int width = 1920, int height = 1080, System.Action<Camera> verify = null, Canvas canvas = null,
            params Canvas[] over)
        {
            if (Enabled || verify != null) Render(name, width, height, verify, canvas, over);
        }

        static void Render(string name, int width, int height, System.Action<Camera> verify, Canvas canvas, Canvas[] over)
        {
            canvas ??= SceneCanvas();
            var camera = Camera.main;
            var borrowed = camera == null ? new GameObject("CaptureCamera", typeof(Camera)) : null;
            if (borrowed != null) { camera = borrowed.GetComponent<Camera>(); camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = Color.black; }
            var scaler = canvas.GetComponent<UnityEngine.UI.CanvasScaler>();
            var previous = RenderTexture.active; var previousTarget = camera.targetTexture;
            var previousMode = canvas.renderMode; var previousCamera = canvas.worldCamera; float previousDistance = canvas.planeDistance;
            var target = new RenderTexture(width, height, 24);
            var texture = new Texture2D(width, height, TextureFormat.RGB24, false);
            try
            {
                camera.targetTexture = target; canvas.renderMode = RenderMode.ScreenSpaceCamera; canvas.worldCamera = camera; canvas.planeDistance = 1;
                scaler.SendMessage("Handle");
                for (int i = 0; i < over.Length; i++)
                {
                    over[i].renderMode = RenderMode.ScreenSpaceCamera; over[i].worldCamera = camera; over[i].planeDistance = 0.9f - i * 0.05f;
                    over[i].GetComponent<UnityEngine.UI.CanvasScaler>()?.SendMessage("Handle");
                }
                Canvas.ForceUpdateCanvases();
                // Manual camera renders bypass the normal late-frame SortingGroup update.
                UnityEngine.Rendering.SortingGroup.UpdateAllSortingGroups();
                camera.Render();
                verify?.Invoke(camera);
                RenderTexture.active = target;
                texture.ReadPixels(new Rect(0, 0, width, height), 0, 0); texture.Apply();
                if (Enabled) { Directory.CreateDirectory("TestResults"); File.WriteAllBytes("TestResults/" + name, texture.EncodeToPNG()); }
            }
            finally
            {
                RenderTexture.active = previous; camera.targetTexture = previousTarget;
                canvas.renderMode = previousMode; canvas.worldCamera = previousCamera; canvas.planeDistance = previousDistance;
                scaler.SendMessage("Handle");
                foreach (var layer in over)
                {
                    layer.renderMode = RenderMode.ScreenSpaceOverlay; layer.worldCamera = null;
                    layer.GetComponent<UnityEngine.UI.CanvasScaler>()?.SendMessage("Handle");
                }
                Canvas.ForceUpdateCanvases();
                Object.Destroy(texture); Object.Destroy(target);
                if (borrowed != null) Object.Destroy(borrowed);
            }
        }
    }
}
