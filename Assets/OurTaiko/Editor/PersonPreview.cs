using System;
using System.Collections.Generic;
using System.IO;
using OurTaiko.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace OurTaiko.Editor
{
    /// <summary>
    /// Draws the people of the world mode doing everything they do, a strip of moments for each, to look over
    /// without a hall: from the side and from the front, on a floor of 25 cm squares. Menu OurTaiko/Render
    /// Person Previews, or batch: -executeMethod OurTaiko.Editor.PersonPreview.RenderBatch, into
    /// TestResults/people. PERSON_PREVIEW_GLB names a model of the site's kind to draw in place of the one
    /// that comes with the game, PERSON_PREVIEW_ONLY the strips to draw, with commas between.
    /// </summary>
    public static class PersonPreview
    {
        sealed class Strip
        {
            public string Name;
            /// <summary>Metres a second, and degrees a second.</summary>
            public float Speed, Turn;
            /// <summary>Seconds before the first picture, and from one to the next.</summary>
            public float After = 1.5f, Every = 0.12f;
            /// <summary>Called once `After` has passed.</summary>
            public Action<WorldPerson> Begin;
            /// <summary>Called at the very beginning.</summary>
            public Action<WorldPerson> From;
        }

        static IEnumerable<Strip> Strips()
        {
            yield return new Strip { Name = "idle", Every = 1.1f };
            yield return new Strip { Name = "walk-1.2", Speed = 1.2f, Every = 0.12f };
            yield return new Strip { Name = "walk-2.5", Speed = 2.5f, Every = 0.08f };
            yield return new Strip { Name = "run-4.5", Speed = 4.5f, Every = 0.07f };
            yield return new Strip { Name = "turn", Turn = 150, Every = 0.1f };
            yield return new Strip { Name = "stop", Speed = 2.5f, Every = 0.09f, Begin = p => p.Walk(0) };
            yield return new Strip { Name = "waiting", From = p => p.Stance = PersonStance.Waiting, Every = 1.3f };
            yield return new Strip { Name = "to-the-drum", Begin = p => p.Stance = PersonStance.Ready, Every = 0.07f };
            yield return new Strip { Name = "drumming", From = p => p.DrumLoop(true, 140), Every = 0.055f };
            yield return new Strip { Name = "plate", From = p => PersonPlate.Create(p, "", "どんちゃん"), Every = 0.5f };
            string[] emotes = { "wave", "clap", "cheer", "thanks", "point", "bow" };
            for (int i = 0; i < emotes.Length; i++)
            {
                int id = i + 1;
                yield return new Strip { Name = "emote-" + id + "-" + emotes[i], Begin = p => p.PlayEmote(id), Every = 0.19f };
            }
        }

        const int Moments = 12, Width = 280, Height = 420;

        [MenuItem("OurTaiko/Render Person Previews")]
        public static void RenderBatch()
        {
            string dir = Path.Combine("TestResults", "people");
            Directory.CreateDirectory(dir);
            string other = Environment.GetEnvironmentVariable("PERSON_PREVIEW_GLB"), only = Environment.GetEnvironmentVariable("PERSON_PREVIEW_ONLY");
            string prefix = string.IsNullOrEmpty(other) ? "" : Path.GetFileNameWithoutExtension(other) + "-";
            var model = string.IsNullOrEmpty(other) ? PersonModel.Default : PersonModel.Read(File.ReadAllBytes(other), PersonModel.HallTexture);
            var pipeline = GraphicsSettings.defaultRenderPipeline;
            var quality = QualitySettings.renderPipeline;
            int samples = QualitySettings.antiAliasing;
            var renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
            ResourceReloader.ReloadAllNullIn(renderer, UniversalRenderPipelineAsset.packagePath);
            var asset = UniversalRenderPipelineAsset.Create(renderer);
            asset.msaaSampleCount = 4;
            // Or the new scene of every strip unloads them.
            renderer.hideFlags = asset.hideFlags = HideFlags.HideAndDontSave;
            try
            {
                GraphicsSettings.defaultRenderPipeline = asset;
                QualitySettings.renderPipeline = asset;
                foreach (var strip in Strips())
                {
                    if (!string.IsNullOrEmpty(only) && Array.IndexOf(only.Split(','), strip.Name) < 0) continue;
                    File.WriteAllBytes(Path.Combine(dir, prefix + strip.Name + ".png"), Draw(strip, model));
                }
            }
            finally
            {
                GraphicsSettings.defaultRenderPipeline = pipeline;
                QualitySettings.renderPipeline = quality;
                QualitySettings.antiAliasing = samples;
                UnityEngine.Object.DestroyImmediate(asset);
                UnityEngine.Object.DestroyImmediate(renderer);
                PersonModels.Unload();
            }
            Debug.Log("Person previews written to " + dir);
        }

        static byte[] Draw(Strip strip, PersonModel model)
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.45f, 0.45f, 0.5f);
            var sun = new GameObject("Sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 0.9f;
            sun.transform.rotation = Quaternion.Euler(48, 205, 0);
            Floor();
            var person = WorldPerson.Create(null, model);
            // Every picture here is taken in one frame, for which Unity would skin once.
            person.GetComponentInChildren<SkinnedMeshRenderer>().forceMatrixRecalculationPerRender = true;
            var camera = new GameObject("Camera").AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.62f, 0.68f, 0.74f);
            camera.fieldOfView = 30;
            var target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
            camera.targetTexture = target;
            var sheet = new Texture2D(Width * Moments, Height * 2, TextureFormat.RGB24, false);

            strip.From?.Invoke(person);
            person.Walk(strip.Speed);
            void Go(float seconds, float speed)
            {
                const float Frame = 1f / 120;
                for (float t = 0; t < seconds - 1e-4f; t += Frame)
                {
                    person.transform.Rotate(0, strip.Turn * Frame, 0);
                    person.transform.position += person.transform.forward * (speed * Frame);
                    person.Tick(Frame);
                }
            }
            Go(strip.After, strip.Speed);
            strip.Begin?.Invoke(person);
            float moving = strip.Name == "stop" ? 0 : strip.Speed;
            for (int i = 0; i < Moments; i++)
            {
                Go(strip.Every, moving);
                var at = person.transform.position + new Vector3(0, 0.88f, 0);
                foreach (var (row, from) in new[] { (1, new Vector3(4, 0.25f, 0.4f)), (0, new Vector3(-0.9f, 0.45f, 4)) })
                {
                    camera.transform.position = at + from;
                    camera.transform.LookAt(at);
                    WorldPerson.Eye = camera.transform;
                    foreach (var plate in person.GetComponentsInChildren<PersonPlate>()) plate.Follow();
                    Canvas.ForceUpdateCanvases();
                    camera.Render();
                    WorldPerson.Eye = null;
                    RenderTexture.active = target;
                    sheet.ReadPixels(new Rect(0, 0, Width, Height), i * Width, row * Height);
                    RenderTexture.active = null;
                }
            }
            sheet.Apply();
            var png = sheet.EncodeToPNG();
            UnityEngine.Object.DestroyImmediate(sheet);
            camera.targetTexture = null;
            target.Release();
            UnityEngine.Object.DestroyImmediate(target);
            UnityEngine.Object.DestroyImmediate(person.gameObject);
            return png;
        }

        static void Floor()
        {
            var squares = new Texture2D(2, 2) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Repeat };
            squares.SetPixels(new[] { Color.white * 0.52f, Color.white * 0.62f, Color.white * 0.62f, Color.white * 0.52f });
            squares.Apply();
            var floor = GameObject.CreatePrimitive(PrimitiveType.Quad);
            floor.transform.SetPositionAndRotation(Vector3.zero, Quaternion.Euler(90, 0, 0));
            floor.transform.localScale = Vector3.one * 60;
            var mesh = UnityEngine.Object.Instantiate(floor.GetComponent<MeshFilter>().sharedMesh);
            mesh.uv = Array.ConvertAll(mesh.uv, uv => uv * 120);
            floor.GetComponent<MeshFilter>().sharedMesh = mesh;
            var material = new Material(Resources.Load<Material>("World/Person"));
            material.SetTexture("_BaseMap", squares);
            floor.GetComponent<MeshRenderer>().sharedMaterial = material;
        }
    }
}
