using System;
using System.Collections.Generic;
using System.IO;
using OurTaiko.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace OurTaiko.Editor
{
    /// <summary>
    /// Makes the hall of world mode from HallModel: the mesh, the light on it (baked by Unity in a scene of its own
    /// that is thrown away, and written as one picture) and the small cube picture its polish shows. Some minutes;
    /// run again after a change of HallModel, HallDraft or the picture atlas.
    /// </summary>
    public static class HallBake
    {
        public const string Folder = "Assets/OurTaiko/World/Hall/";
        public const string MeshPath = Folder + "Hall.asset", MaterialPath = Folder + "Hall.mat", MirrorPath = Folder + "HallMirror.asset", HazePath = Folder + "HallHaze.asset", HazeMaterialPath = Folder + "HallHaze.mat";
        const string Atlas = Folder + "hall_atlas.png", LightPath = Folder + "hall_light.png", Work = "Assets/HallBake";
        const int AtlasSize = 2048, LightSize = 2048, MirrorSize = 128;
        /// <summary>The light a white pixel of the picture stands for; it holds the square root (Hall.shader).</summary>
        const float Brightest = 4;

        public static HallDraft Draw() => HallModel.Draw(Folder + "hall_atlas.txt", AtlasSize);

        [MenuItem("OurTaiko/World/Bake Hall")]
        public static void Bake() => Bake(true);
        /// <summary>With rough light, to look at a change.</summary>
        [MenuItem("OurTaiko/World/Bake Hall (Draft)")]
        public static void BakeDraft() => Bake(false);

        static void Bake(bool fine)
        {
            Picture(Atlas, true, true);
            var draft = Draw();
            var mesh = draft.ToMesh("Hall");
            Unwrapping.GenerateSecondaryUVSet(mesh, new UnwrapParam { angleError = 0.08f, areaError = 0.15f, hardAngle = 60, packMargin = 3f / LightSize });
            Debug.Log($"Hall: {draft.Triangles} triangles, {mesh.vertexCount} vertices");
            mesh = CabinetImport.Save(mesh, MeshPath);
            CabinetImport.Save(draft.HazeToMesh("HallHaze"), HazePath);
            var material = Material();
            AssetDatabase.DeleteAsset(Work);
            AssetDatabase.CreateFolder("Assets", "HallBake");
            try
            {
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                RenderSettings.skybox = null;
                RenderSettings.ambientMode = AmbientMode.Flat;
                RenderSettings.ambientLight = new Color(0.10f, 0.07f, 0.17f);
                var hall = Still("Hall", mesh, material, Vector3.zero);
                hall.receiveGI = ReceiveGI.Lightmaps; hall.scaleInLightmap = 1;
                var cabinet = AssetDatabase.LoadAssetAtPath<Mesh>(CabinetImport.Near);
                var plain = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                AssetDatabase.CreateAsset(plain, Work + "/Plain.mat");
                for (int i = 1; i <= HallPlan.Cabinets; i++) Still("Cabinet", cabinet, plain, HallPlan.Cabinet(i)).receiveGI = ReceiveGI.LightProbes;
                Lights();
                EditorSceneManager.SaveScene(scene, Work + "/Bake.unity");
                Lightmapping.lightingSettings = new LightingSettings
                {
                    name = "Hall", lightmapper = LightingSettings.Lightmapper.UnityComputeGPU, bakedGI = true, realtimeGI = false,
                    directionalityMode = LightmapsMode.NonDirectional, lightmapMaxSize = LightSize, lightmapPadding = 3, lightmapResolution = 64,
                    lightmapCompression = LightmapCompression.None, albedoBoost = 1, indirectScale = 1.1f, mixedBakeMode = MixedLightingMode.IndirectOnly,
                    sampling = LightingSettings.Sampling.Fixed, directSampleCount = fine ? 64 : 16, indirectSampleCount = fine ? 512 : 64, environmentSampleCount = fine ? 128 : 32,
                    maxBounces = fine ? 4 : 2, ao = true, aoMaxDistance = 0.7f, aoExponentIndirect = 1.2f, aoExponentDirect = 0.3f, filteringMode = LightingSettings.FilterMode.Auto,
                };
                double from = EditorApplication.timeSinceStartup;
                if (!Lightmapping.Bake()) throw new InvalidOperationException("The hall's light could not be baked.");
                var maps = LightmapSettings.lightmaps;
                if (maps.Length != 1) throw new InvalidOperationException($"The hall's light took {maps.Length} pictures instead of one.");
                var place = hall.lightmapScaleOffset;
                Debug.Log($"Hall: baked in {EditorApplication.timeSinceStartup - from:0} s, {maps[0].lightmapColor.width} pixels, at {place}");
                Encode(AssetDatabase.GetAssetPath(maps[0].lightmapColor));
                var uv = new List<Vector2>();
                mesh.GetUVs(1, uv);
                for (int i = 0; i < uv.Count; i++) uv[i] = new Vector2(uv[i].x * place.x + place.z, uv[i].y * place.y + place.w);
                mesh.SetUVs(1, uv);
                EditorUtility.SetDirty(mesh);
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }
            finally { AssetDatabase.DeleteAsset(Work); }
            Picture(LightPath, false, false);
            material.SetTexture("_Light", AssetDatabase.LoadAssetAtPath<Texture2D>(LightPath));
            AssetDatabase.SaveAssets();
            Reflect();
        }

        /// <summary>The last step alone: the picture in the polish.</summary>
        [MenuItem("OurTaiko/World/Bake Hall's Reflection")]
        public static void Reflect()
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            material.SetTexture("_Mirror", null);
            Mirror(AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath), material);
            AssetDatabase.SaveAssets();
        }

        static Material Material()
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (material == null) AssetDatabase.CreateAsset(material = new Material(Shader.Find("OurTaiko/World/Hall")), MaterialPath);
            material.SetTexture("_Atlas", AssetDatabase.LoadAssetAtPath<Texture2D>(Atlas));
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive;
            EditorUtility.SetDirty(material);
            return material;
        }

        static MeshRenderer Still(string name, Mesh mesh, Material material, Vector3 at)
        {
            var part = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            part.transform.position = at;
            part.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = part.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            GameObjectUtility.SetStaticEditorFlags(part, StaticEditorFlags.ContributeGI);
            return renderer;
        }

        static void Lights()
        {
            Light Lamp(LightType type, Vector3 at, Vector3 way, Color color, float strength, float range)
            {
                var lamp = new GameObject("Lamp", typeof(Light)).GetComponent<Light>();
                lamp.transform.position = at;
                lamp.transform.rotation = Quaternion.LookRotation(way, Mathf.Abs(way.normalized.y) > 0.9f ? Vector3.forward : Vector3.up);
                lamp.type = type; lamp.color = color; lamp.intensity = strength; lamp.range = range;
                lamp.lightmapBakeType = LightmapBakeType.Baked; lamp.shadows = LightShadows.Soft;
                return lamp;
            }
            Color warm = new Color(1, 0.82f, 0.6f), cool = new Color(0.55f, 0.62f, 1), rose = new Color(1, 0.42f, 0.62f);
            foreach (float z in new[] { -2.9f, 0.1f })
                foreach (float x in new[] { -3.2f, 0, 3.2f }) Lamp(LightType.Rectangle, new Vector3(x, 3.86f, z), Vector3.down, warm, 6.5f, 12).areaSize = new Vector2(2.4f, 1.2f);
            for (int i = 1; i <= HallPlan.Cabinets; i++)
            {
                // Down on the drums and the boards before them.
                var spot = Lamp(LightType.Spot, new Vector3(HallPlan.CabinetX(i), 3.75f, 2.6f), new Vector3(0, -2.6f, 1.9f), warm, 38, 8);
                spot.spotAngle = 62; spot.innerSpotAngle = 25;
            }
            // The street and the drinks machines.
            Lamp(LightType.Rectangle, new Vector3(0, 1.35f, -5.9f), Vector3.forward, cool, 5, 8).areaSize = new Vector2(2.4f, 2.2f);
            Lamp(LightType.Rectangle, new Vector3(8, 1.05f, -2.84f), Vector3.left, new Color(0.85f, 0.92f, 1), 5, 7).areaSize = new Vector2(3, 1.6f);
            foreach (float s in new[] { -1f, 1f })
            {
                Lamp(LightType.Point, new Vector3(s * 7.3f, 3.1f, 3.3f), Vector3.down, warm, 8, 7).shapeRadius = 0.2f;
                Lamp(LightType.Point, new Vector3(s * 7.4f, 3.2f, -3.6f), Vector3.down, s < 0 ? rose : cool, 5, 6).shapeRadius = 0.2f;
            }
            // Over the mural.
            for (int i = 0; i < 3; i++)
            {
                var wash = Lamp(LightType.Spot, new Vector3(-7.7f, 3.7f, -2.35f + i * 1.8f), new Vector3(-1.2f, -1.6f, 0), warm, 14, 5);
                wash.spotAngle = 80; wash.innerSpotAngle = 20;
            }
        }

        /// <summary>The baked picture as the shader reads it.</summary>
        static void Encode(string baked)
        {
            var importer = (TextureImporter)AssetImporter.GetAtPath(baked);
            importer.textureType = TextureImporterType.Default; importer.sRGBTexture = false; importer.isReadable = true; importer.mipmapEnabled = false; importer.maxTextureSize = LightSize;
            var platform = importer.GetDefaultPlatformTextureSettings();
            platform.format = TextureImporterFormat.RGBAHalf; platform.maxTextureSize = LightSize;
            importer.SetPlatformTextureSettings(platform);
            importer.SaveAndReimport();
            var from = AssetDatabase.LoadAssetAtPath<Texture2D>(baked);
            var pixels = from.GetPixels();
            float Half(float light) => Mathf.Sqrt(Mathf.Clamp01(light / Brightest));
            for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color(Half(pixels[i].r), Half(pixels[i].g), Half(pixels[i].b), 1);
            var to = new Texture2D(from.width, from.height, TextureFormat.RGB24, false, true);
            to.SetPixels(pixels);
            File.WriteAllBytes(LightPath, to.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(to);
            AssetDatabase.ImportAsset(LightPath);
        }

        /// <summary>A picture of the hall or the cabinet: clamped, and compressed as well as each platform can.</summary>
        public static void Picture(string path, bool isColor, bool mipmaps)
        {
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            if (importer.wrapMode == TextureWrapMode.Clamp && importer.textureCompression == TextureImporterCompression.CompressedHQ && importer.sRGBTexture == isColor && importer.mipmapEnabled == mipmaps) return;
            importer.textureType = TextureImporterType.Default; importer.sRGBTexture = isColor; importer.mipmapEnabled = mipmaps; importer.wrapMode = TextureWrapMode.Clamp;
            importer.alphaSource = TextureImporterAlphaSource.None; importer.anisoLevel = mipmaps ? 6 : 1; importer.maxTextureSize = 2048; importer.textureCompression = TextureImporterCompression.CompressedHQ;
            importer.SaveAndReimport();
        }

        /// <summary>What is seen from the middle of the hall, as the cube picture polish shows.</summary>
        static void Mirror(Mesh mesh, Material material)
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Still("Hall", mesh, material, Vector3.zero);
            var camera = WorldSceneAssets.Eye(new Vector3(0, 1.4f, 0), Quaternion.identity, 90);
            var cube = new Cubemap(MirrorSize, TextureFormat.RGBA32, true) { name = "HallMirror", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
            Vector3[] ways = { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back }, ups = { Vector3.up, Vector3.up, Vector3.back, Vector3.forward, Vector3.up, Vector3.up };
            for (int face = 0; face < 6; face++)
            {
                camera.transform.rotation = Quaternion.LookRotation(ways[face], ups[face]);
                var seen = WorldSceneAssets.See(camera, MirrorSize, MirrorSize);
                // A cube's faces have their first row at the top.
                var rows = new List<Color>();
                for (int y = MirrorSize - 1; y >= 0; y--) rows.AddRange(seen.GetPixels(0, y, MirrorSize, 1));
                cube.SetPixels(rows.ToArray(), (CubemapFace)face);
                UnityEngine.Object.DestroyImmediate(seen);
            }
            cube.Apply(true, false);
            var former = AssetDatabase.LoadAssetAtPath<Cubemap>(MirrorPath);
            if (former == null) AssetDatabase.CreateAsset(cube, MirrorPath);
            else { EditorUtility.CopySerialized(cube, former); EditorUtility.SetDirty(former); UnityEngine.Object.DestroyImmediate(cube); cube = former; }
            material.SetTexture("_Mirror", cube);
            material.SetVector("_MirrorAt", camera.transform.position);
            EditorUtility.SetDirty(material);
        }
    }
}
