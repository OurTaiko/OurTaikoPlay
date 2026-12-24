using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OurTaiko.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace OurTaiko.Editor
{
    /// <summary>
    /// Makes what world mode has in the project: the pipeline's second renderer, the cabinet's prefab and the
    /// World.Lobby scene with its places, walls and cabinets. The hall itself comes from HallBake and the cabinet's
    /// meshes from CabinetImport, both before this. Run again, it puts everything back where it says.
    /// </summary>
    public static class WorldSceneAssets
    {
        const string Pipeline = "Assets/Settings/UniversalRP.asset", Renderer = "Assets/Settings/WorldRenderer.asset";
        const string LobbyScene = "Assets/Scenes/World/" + SceneSwitcher.WorldScene + ".unity";
        const string CabinetPrefab = CabinetImport.Folder + "Cabinet.prefab";

        [MenuItem("OurTaiko/World/Set Up Scene")]
        public static void Create()
        {
            AddRenderer();
            var cabinet = MakeCabinet();
            if (!AssetDatabase.IsValidFolder("Assets/Scenes/World")) AssetDatabase.CreateFolder("Assets/Scenes", "World");
            bool isNew = !File.Exists(LobbyScene);
            var scene = isNew ? EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single) : EditorSceneManager.OpenScene(LobbyScene, OpenSceneMode.Single);
            SetUp(cabinet);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene, LobbyScene)) throw new InvalidOperationException("Could not save " + LobbyScene);
            var scenes = EditorBuildSettings.scenes.ToList();
            if (scenes.All(entry => entry.path != LobbyScene)) { scenes.Add(new EditorBuildSettingsScene(LobbyScene, true)); EditorBuildSettings.scenes = scenes.ToArray(); }
            RemoteSceneAssets.Edit("Assets/Scenes/" + SceneSwitcher.EntryScene + ".unity", entry => RemoteSceneAssets.AddBoard(entry, "World", SceneSwitcher.WorldScene,
                SceneSwitcher.RemoteRoomScene, Art("world_board_closed"), Art("world_board_open"), "entry.world"));
            AssetDatabase.SaveAssets();
        }

        static Sprite Art(string name)
        {
            string path = "Assets/OurTaiko/World/Art/" + name + ".png";
            RemoteSceneAssets.Import(path);
            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }

        static AudioClip Sound(string name) => AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/OurTaiko/World/Sound/" + name + ".wav")
            ?? throw new InvalidOperationException("Missing the sound " + name);

        /// <summary>Everything from the drawn art and the export on, and pictures of it.</summary>
        public static void CreateAll() { CabinetImport.Import(); HallBake.Bake(); Create(); Photograph(); }

        /// <summary>The same with rough light, and pictures of it.</summary>
        public static void Draft() { CabinetImport.Import(); HallBake.BakeDraft(); Create(); Photograph(); }

        /// <summary>
        /// The 3D renderer, second in the pipeline's list: only the hall's camera asks for it (WorldCamera.Renderer),
        /// the other scenes keep the 2D one, which is the default.
        /// </summary>
        static void AddRenderer()
        {
            var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(Renderer);
            if (renderer == null)
            {
                renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
                AssetDatabase.CreateAsset(renderer, Renderer);
                ResourceReloader.ReloadAllNullIn(renderer, UniversalRenderPipelineAsset.packagePath);
            }
            renderer.postProcessData = null;
            renderer.renderingMode = RenderingMode.Forward;
            renderer.shadowTransparentReceive = false;
            renderer.intermediateTextureMode = IntermediateTextureMode.Always;
            if (!renderer.TryGetRendererFeature<HallBuffer>(out _))
            {
                var buffer = ScriptableObject.CreateInstance<HallBuffer>();
                buffer.name = nameof(HallBuffer);
                AssetDatabase.AddObjectToAsset(buffer, renderer);
                renderer.rendererFeatures.Add(buffer);
            }
            EditorUtility.SetDirty(renderer);
            var pipeline = new SerializedObject(AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(Pipeline));
            var list = pipeline.FindProperty("m_RendererDataList");
            if (list.arraySize <= WorldCamera.Renderer) list.arraySize = WorldCamera.Renderer + 1;
            list.GetArrayElementAtIndex(WorldCamera.Renderer).objectReferenceValue = renderer;
            pipeline.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();
        }

        static Material Material(string path, string shader, Action<Material> fill)
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null) AssetDatabase.CreateAsset(material = new Material(Shader.Find(shader)), path);
            fill(material);
            EditorUtility.SetDirty(material);
            return material;
        }

        static GameObject MakeCabinet()
        {
            T Load<T>(string path) where T : UnityEngine.Object => AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new InvalidOperationException("Missing " + path);
            HallBake.Picture(CabinetImport.Folder + "cabinet.png", true, true);
            var body = Material(CabinetImport.Folder + "Cabinet.mat", "OurTaiko/World/Cabinet", m =>
            {
                m.SetTexture("_BaseMap", Load<Texture2D>(CabinetImport.Folder + "cabinet.png")); m.SetTexture("_Mirror", Load<Cubemap>(HallBake.MirrorPath));
            });
            var dark = Material(CabinetImport.Folder + "Screen.mat", "Universal Render Pipeline/Unlit", m => m.SetColor("_BaseColor", new Color(0.05f, 0.04f, 0.07f)));
            var root = new GameObject("Cabinet", typeof(HallCabinet), typeof(BoxCollider));
            try
            {
                MeshRenderer Part(string name, Mesh mesh, Material material)
                {
                    var part = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
                    part.transform.SetParent(root.transform, false);
                    part.GetComponent<MeshFilter>().sharedMesh = mesh;
                    return Plain(part.GetComponent<MeshRenderer>(), material);
                }
                var cabinet = root.GetComponent<HallCabinet>();
                cabinet.near = Load<Mesh>(CabinetImport.Near); cabinet.far = Load<Mesh>(CabinetImport.Away);
                cabinet.body = Part("Body", cabinet.near, body);
                cabinet.shape = cabinet.body.GetComponent<MeshFilter>();
                cabinet.screen = Part("Screen", Load<Mesh>(CabinetImport.Screen), dark);
                cabinet.board = Part("Board", Resources.GetBuiltinResource<Mesh>("Quad.fbx"), dark);
                cabinet.board.transform.localPosition = HallPlan.Board(1) - HallPlan.Cabinet(1);
                cabinet.board.transform.localScale = new Vector3(HallPlan.BoardWidth, HallPlan.BoardHeight, 1);
                var solid = root.GetComponent<BoxCollider>();
                solid.center = new Vector3(0, 1.15f, 0.33f); solid.size = new Vector3(1.62f, 2.3f, 1.02f);
                return PrefabUtility.SaveAsPrefabAsset(root, CabinetPrefab);
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        static MeshRenderer Plain(MeshRenderer renderer, Material material)
        {
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off; renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            return renderer;
        }

        // ---------------------------------------------------------------- the scene

        static GameObject Child(Transform parent, string name, params Type[] parts)
        {
            Transform found = parent == null
                ? UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects().FirstOrDefault(root => root.name == name)?.transform
                : parent.Find(name);
            if (found == null) { found = new GameObject(name, parts).transform; found.SetParent(parent, false); }
            foreach (var part in parts) if (found.GetComponent(part) == null) found.gameObject.AddComponent(part);
            return found.gameObject;
        }

        static Transform Point(Transform parent, string name, Vector3 at, Quaternion turn)
        {
            var point = Child(parent, name).transform;
            point.SetPositionAndRotation(at, turn);
            return point;
        }

        static void SetUp(GameObject cabinetPrefab)
        {
            RenderSettings.skybox = null; RenderSettings.fog = false;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(1, 0.84f, 0.76f); RenderSettings.ambientEquatorColor = new Color(0.62f, 0.51f, 0.62f); RenderSettings.ambientGroundColor = new Color(0.34f, 0.22f, 0.27f);
            RenderSettings.reflectionIntensity = 0;

            var hall = Child(null, "Hall", typeof(MeshFilter), typeof(MeshRenderer));
            hall.GetComponent<MeshFilter>().sharedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(HallBake.MeshPath);
            Plain(hall.GetComponent<MeshRenderer>(), AssetDatabase.LoadAssetAtPath<Material>(HallBake.MaterialPath));
            var haze = Child(hall.transform, "Haze", typeof(MeshFilter), typeof(MeshRenderer));
            haze.GetComponent<MeshFilter>().sharedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(HallBake.HazePath);
            Plain(haze.GetComponent<MeshRenderer>(), Material(HallBake.HazeMaterialPath, "OurTaiko/World/Hall Glow", _ => { }));
            var solids = HallBake.Draw().Solids;
            var walls = hall.GetComponents<BoxCollider>().ToList();
            while (walls.Count < solids.Count) walls.Add(hall.AddComponent<BoxCollider>());
            for (int i = solids.Count; i < walls.Count; i++) UnityEngine.Object.DestroyImmediate(walls[i]);
            for (int i = 0; i < solids.Count; i++) { walls[i].center = solids[i].center; walls[i].size = solids[i].size; }

            for (int i = 1; i <= HallPlan.Cabinets; i++)
            {
                string name = "Cabinet " + i;
                var cabinet = UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects().FirstOrDefault(root => root.name == name)
                    ?? (GameObject)PrefabUtility.InstantiatePrefab(cabinetPrefab);
                cabinet.name = name;
                cabinet.transform.SetPositionAndRotation(HallPlan.Cabinet(i), Quaternion.identity);
                cabinet.GetComponent<HallCabinet>().id = i;
            }

            var points = Child(null, "Points", typeof(HallPoints)).GetComponent<HallPoints>();
            points.entrance = Point(points.transform, "Entrance", HallPlan.Entrance, Quaternion.identity);
            points.cabinets = new HallPoints.AtCabinet[HallPlan.Cabinets];
            for (int i = 1; i <= HallPlan.Cabinets; i++)
            {
                var group = Point(points.transform, "Cabinet " + i, HallPlan.Cabinet(i), Quaternion.identity);
                float x = HallPlan.CabinetX(i), side = i <= HallPlan.Cabinets / 2 ? 1 : -1;
                Transform View(string name, Vector3 from, Vector3 to) => Point(group, name, from, Quaternion.LookRotation(to - from));
                points.cabinets[i - 1] = new HallPoints.AtCabinet
                {
                    stand1 = Point(group, "Stand 1P", HallPlan.Stand(i, 1), Quaternion.Euler(0, HallPlan.StandYaw(1), 0)),
                    stand2 = Point(group, "Stand 2P", HallPlan.Stand(i, 2), Quaternion.Euler(0, HallPlan.StandYaw(2), 0)),
                    off = Point(group, "Off", HallPlan.Off(i), Quaternion.identity),
                    views = new[]
                    {
                        // Over their shoulders, down on the drums and the hands.
                        View("View Behind", new Vector3(x, 2.6f, 2.8f), new Vector3(x, 1.12f, 4.95f)),
                        View("View Side", new Vector3(x + side * 1.85f, 2.0f, 3.75f), new Vector3(x + side * 0.1f, 1.05f, 4.8f)),
                        View("View Screen", new Vector3(x, 1.62f, 4.25f), new Vector3(x, 1.26f, 5.7f)),
                    },
                    audience = Point(group, "Audience", new Vector3(x, 0, 2.6f), Quaternion.identity),
                };
            }

            var sun = Child(null, "Light", typeof(Light)).GetComponent<Light>();
            sun.type = LightType.Directional; sun.shadows = LightShadows.None; sun.color = new Color(1, 0.87f, 0.72f); sun.intensity = 1;
            sun.transform.rotation = Quaternion.Euler(50, 18, 0);

            var eye = Child(null, "Main Camera", typeof(Camera), typeof(AudioListener));
            eye.tag = "MainCamera";
            SetEye(eye.GetComponent<Camera>(), HallPlan.Entrance + new Vector3(0, 2, -0.6f), Quaternion.Euler(8, 0, 0), WorldCamera.FieldOfView);
            Child(null, "EventSystem", typeof(EventSystem), typeof(UnityEngine.InputSystem.UI.InputSystemUIInputModule));
            SetUpScreen(eye.GetComponent<Camera>(), points);
        }

        /// <summary>The screen itself: the player's feet, the crowd, the sounds and the canvas over all of it.</summary>
        static void SetUpScreen(Camera eye, HallPoints points)
        {
            // The boards are drawn on a canvas of their own that only their camera sees.
            eye.cullingMask = ~(1 << HallBoards.Layer);
            var follow = Child(null, "Main Camera", typeof(WorldCamera)).GetComponent<WorldCamera>();
            var walker = Child(null, "Player", typeof(CharacterController), typeof(HallWalker));
            // The eye and the way to a cabinet go by the walls, not by the player.
            walker.layer = LayerMask.NameToLayer("Ignore Raycast");
            walker.transform.position = HallPlan.Entrance;

            var canvas = Child(null, "Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvas.layer = HallBoards.Layer;
            canvas.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvas.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            var pad = Child(canvas.transform, "Pad", typeof(HallPad)).GetComponent<HallPad>();
            var stage = Child(canvas.transform, "Stage", typeof(RectTransform)).GetComponent<RectTransform>();
            foreach (var part in new[] { (RectTransform)pad.transform, stage })
            {
                part.gameObject.layer = HallBoards.Layer;
                part.anchorMin = Vector2.zero; part.anchorMax = Vector2.one; part.offsetMin = part.offsetMax = Vector2.zero;
            }

            var root = Child(null, nameof(WorldLobbyScene), typeof(WorldLobbyScene), typeof(HallSound));
            var sound = root.GetComponent<HallSound>();
            AudioSource Source(string name)
            {
                var source = Child(root.transform, name, typeof(AudioSource)).GetComponent<AudioSource>();
                source.playOnAwake = false;
                return source;
            }
            sound.room = Source("Room"); sound.cues = Source("Cues");
            (sound.ambience, sound.seat, sound.stand, sound.turn, sound.invite) = (Sound("ambience"), Sound("seat"), Sound("stand"), Sound("turn"), Sound("invite"));
            var screen = root.GetComponent<WorldLobbyScene>();
            screen.stage = stage; screen.pad = pad; screen.eye = follow; screen.sound = sound; screen.points = points;
            screen.walker = walker.GetComponent<HallWalker>();
            screen.people = Child(null, "People", typeof(HallPeople), typeof(HallShow)).GetComponent<HallPeople>();
            screen.show = screen.people.GetComponent<HallShow>();
            screen.boards = Child(null, "Boards", typeof(HallBoards)).GetComponent<HallBoards>();
            screen.mark = Art("world_mark");
            screen.cabinets = Enumerable.Range(1, HallPlan.Cabinets).Select(i => Child(null, "Cabinet " + i).GetComponent<HallCabinet>()).ToArray();
        }

        // ---------------------------------------------------------------- pictures of it

        static void SetEye(Camera camera, Vector3 at, Quaternion turn, float field)
        {
            camera.transform.SetPositionAndRotation(at, turn);
            camera.fieldOfView = field; camera.nearClipPlane = 0.08f; camera.farClipPlane = 40;
            camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = new Color(0.03f, 0.02f, 0.06f); camera.allowHDR = false;
            var data = camera.GetUniversalAdditionalCameraData();
            data.SetRenderer(WorldCamera.Renderer);
            data.renderPostProcessing = false; data.renderShadows = false; data.requiresColorOption = CameraOverrideOption.Off; data.requiresDepthOption = CameraOverrideOption.Off;
        }

        /// <summary>A camera of the hall's, for a picture.</summary>
        internal static Camera Eye(Vector3 at, Quaternion turn, float field)
        {
            var camera = new GameObject("Eye", typeof(Camera)).GetComponent<Camera>();
            SetEye(camera, at, turn, field);
            return camera;
        }

        /// <summary>What a camera sees; the caller drops it.</summary>
        internal static Texture2D See(Camera camera, int width, int height)
        {
            var target = RenderTexture.GetTemporary(new RenderTextureDescriptor(width, height, RenderTextureFormat.ARGB32, 24) { sRGB = true, msaaSamples = 4 });
            camera.targetTexture = target; camera.aspect = (float)width / height;
            camera.Render();
            var former = RenderTexture.active;
            RenderTexture.active = target;
            var seen = new Texture2D(width, height, TextureFormat.RGB24, false);
            seen.ReadPixels(new Rect(0, 0, width, height), 0, 0); seen.Apply();
            RenderTexture.active = former; camera.targetTexture = null;
            RenderTexture.ReleaseTemporary(target);
            return seen;
        }

        public static void ReflectAndPhotograph() { HallBake.Reflect(); Create(); Photograph(); }

        /// <summary>
        /// Pictures of the empty hall to look at: -executeMethod OurTaiko.Editor.WorldSceneAssets.Photograph -photographTo folder.
        /// </summary>
        public static void Photograph()
        {
            var arguments = Environment.GetCommandLineArgs();
            string folder = arguments[Array.IndexOf(arguments, "-photographTo") + 1];
            Directory.CreateDirectory(folder);
            ShaderUtil.allowAsyncCompilation = false;
            EditorSceneManager.OpenScene(LobbyScene, OpenSceneMode.Single);
            var views = new Dictionary<string, (Vector3 From, Vector3 To)>
            {
                ["entrance"] = (new Vector3(0, 1.9f, -5.6f), new Vector3(0, 1.6f, 4)),
                ["west"] = (new Vector3(4.6f, 2.1f, -4.8f), new Vector3(-7, 1.2f, 2)),
                ["east"] = (new Vector3(-4.2f, 2, -4.6f), new Vector3(8, 1.1f, 1)),
                ["door"] = (new Vector3(1.6f, 2, 3), new Vector3(-0.6f, 1.4f, -6)),
                ["cabinets"] = (new Vector3(-3.4f, 1.8f, 0.4f), new Vector3(0.6f, 1.45f, 5.3f)),
                ["drum"] = (new Vector3(-4.4f, 1.7f, 1), new Vector3(-7.6f, 1.2f, 5)),
                ["barrels"] = (new Vector3(4.4f, 1.8f, 0.8f), new Vector3(7.8f, 1.1f, 5)),
                ["behind"] = (new Vector3(-1.3f, 1.95f, 2.35f), new Vector3(-1.3f, 1.2f, 5)),
            };
            foreach (var view in views)
            {
                var camera = Eye(view.Value.From, Quaternion.LookRotation(view.Value.To - view.Value.From), WorldCamera.FieldOfView);
                var seen = See(camera, 1920, 1080);
                File.WriteAllBytes(Path.Combine(folder, view.Key + ".png"), seen.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(seen); UnityEngine.Object.DestroyImmediate(camera.gameObject);
            }
        }
    }
}
