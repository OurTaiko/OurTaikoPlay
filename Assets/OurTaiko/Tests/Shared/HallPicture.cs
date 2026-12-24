using System.Collections;
using System.Collections.Generic;
using System.IO;
using OurTaiko.Remote;
using OurTaiko.World;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko.Tests
{
    /// <summary>TestCapture for World.Lobby, whose picture is the 3D hall with a canvas over it.</summary>
    public static class HallPicture
    {
        /// <summary>The hall and what is over it, as a screen of a shape has it, into TestResults/&lt;name>.</summary>
        public static IEnumerator Take(string name, int width = 1920, int height = 1080)
        {
            if (!TestCapture.Enabled) yield break;
            var eye = Camera.main;
            // The hall's own, and the one over every scene, which has the messages.
            var canvases = new List<Canvas> { Object.FindAnyObjectByType<WorldLobbyScene>().stage.GetComponentInParent<Canvas>() };
            if (RemoteDirector.Instance != null) canvases.Add(RemoteDirector.Instance.GetComponent<Canvas>());
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            var texture = new Texture2D(width, height, TextureFormat.RGB24, false);
            // What lies over the picture is drawn in it, right before the eye.
            int seen = eye.cullingMask;
            eye.cullingMask |= 1 << HallBoards.Layer;
            eye.targetTexture = target;
            foreach (var canvas in canvases) Draw(canvas, eye);
            // It is drawn anew for the other size.
            yield return null;
            yield return null;
            var active = RenderTexture.active;
            Canvas.ForceUpdateCanvases();
            eye.Render();
            RenderTexture.active = target;
            texture.ReadPixels(new Rect(0, 0, width, height), 0, 0); texture.Apply();
            RenderTexture.active = active;
            Directory.CreateDirectory("TestResults"); File.WriteAllBytes("TestResults/" + name, texture.EncodeToPNG());
            foreach (var canvas in canvases) Draw(canvas, null);
            eye.targetTexture = null; eye.cullingMask = seen;
            Object.Destroy(texture); Object.Destroy(target);
            yield return null;
        }

        /// <summary>Has a canvas drawn by an eye, or over the screen again.</summary>
        static void Draw(Canvas canvas, Camera eye)
        {
            canvas.renderMode = eye != null ? RenderMode.ScreenSpaceCamera : RenderMode.ScreenSpaceOverlay;
            canvas.worldCamera = eye;
            canvas.planeDistance = 0.1f;
            canvas.GetComponent<CanvasScaler>().SendMessage("Handle");
        }
    }
}
