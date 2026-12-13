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
        /// a capture is then only rendered when something looks at it (a verify, or Pixels), and
        /// nothing is written. Software rendering makes each picture cost about a second there.
        /// </summary>
        public static readonly bool Enabled = !System.Environment.GetCommandLineArgs().Contains("-noTestCaptures");

        public static Canvas SceneCanvas() => Object.FindObjectsByType<Canvas>()
            .Single(canvas => canvas.isRootCanvas && canvas.gameObject.scene == SceneManager.GetActiveScene()
                && !canvas.TryGetComponent<PlayfieldMask>(out _));

        /// <summary>
        /// For Capture's verify, with a capture of another shape than 16:9 (a tablet's, a phone's):
        /// the scene's 1920x1080 stage is whole and in the middle of the screen, as large as fits.
        /// Throws otherwise (this assembly has no NUnit).
        /// </summary>
        public static System.Action<Camera> StageIsCentred(RectTransform stage) => camera =>
        {
            var corners = new Vector3[4];
            stage.GetWorldCorners(corners);
            Vector2 low = camera.WorldToViewportPoint(corners[0]), high = camera.WorldToViewportPoint(corners[2]);
            Vector2 centre = (low + high) / 2, size = high - low;
            bool centred = Mathf.Abs(centre.x - 0.5f) < 0.002f && Mathf.Abs(centre.y - 0.5f) < 0.002f;
            bool fits = Mathf.Abs(Mathf.Max(size.x, size.y) - 1) < 0.002f && Mathf.Min(size.x, size.y) <= 1.002f;
            if (!centred || !fits)
                throw new System.InvalidOperationException("The stage is not whole in the middle of a " + camera.pixelWidth + "x" + camera.pixelHeight
                    + " screen: it covers " + low.ToString("F3") + " to " + high.ToString("F3") + " of it");
        };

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
            if (Enabled || verify != null) Render(name, width, height, verify, canvas, over, false);
        }

        /// <summary>Captures like Capture, always, and returns the picture's pixels.</summary>
        public static Color32[] Pixels(string name, int width = 1920, int height = 1080, Canvas canvas = null) =>
            Render(name, width, height, null, canvas, System.Array.Empty<Canvas>(), true);

        static Color32[] Render(string name, int width, int height, System.Action<Camera> verify, Canvas canvas, Canvas[] over, bool pixels)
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
                return pixels ? texture.GetPixels32() : null;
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
