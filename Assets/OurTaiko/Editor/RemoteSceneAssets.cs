using System;
using System.Collections.Generic;
using System.Linq;
using OurTaiko.Remote;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OurTaiko.Editor
{
    /// <summary>
    /// Makes what remote two-player play has in the project from its drawn art (Documentation/remote-art.swift) and
    /// マルチ演奏's room: the art asset, the Remote.Room scene and Entry's board. Run again, it changes only what is
    /// not as it says.
    /// </summary>
    public static class RemoteSceneAssets
    {
        const string Art = "Assets/OurTaiko/DefaultSkin/Graphics/remote/";
        const string ArtAsset = "Assets/OurTaiko/Resources/" + RemoteArt.ResourceName + ".asset";
        const string Room = "Assets/Scenes/Remote/" + SceneSwitcher.RemoteRoomScene + ".unity";
        const string MultiRoom = "Assets/Scenes/Multi/" + SceneSwitcher.MultiRoomScene + ".unity";
        const string Entry = "Assets/Scenes/Entry.unity";

        [MenuItem("OurTaiko/Remote/Set Up Scenes")]
        public static void Create()
        {
            foreach (string path in AssetDatabase.FindAssets("t:Texture2D", new[] { Art.TrimEnd('/') }).Select(AssetDatabase.GUIDToAssetPath)) Import(path);
            var art = AssetDatabase.LoadAssetAtPath<RemoteArt>(ArtAsset);
            if (art == null) AssetDatabase.CreateAsset(art = ScriptableObject.CreateInstance<RemoteArt>(), ArtAsset);
            art.background = Load("remote_bg");
            art.mark = Load("remote_mark");
            art.seat = Load("remote_seat");
            art.ring = Load("remote_ring");
            EditorUtility.SetDirty(art);
            AssetDatabase.SaveAssetIfDirty(art);

            if (!AssetDatabase.IsValidFolder("Assets/Scenes/Remote")) AssetDatabase.CreateFolder("Assets/Scenes", "Remote");
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(Room) == null && !AssetDatabase.CopyAsset(MultiRoom, Room))
                throw new InvalidOperationException("Could not create " + Room);
            Edit(Room, SetUpRoom);
            Edit(Entry, AddBoard);
            var scenes = EditorBuildSettings.scenes.ToList();
            if (scenes.All(entry => entry.path != Room))
            {
                int multi = scenes.FindIndex(entry => entry.path == MultiRoom);
                scenes.Insert(multi < 0 ? scenes.Count : multi + 1, new EditorBuildSettingsScene(Room, true));
                EditorBuildSettings.scenes = scenes.ToArray();
            }
        }

        static Sprite Load(string name)
            => AssetDatabase.LoadAssetAtPath<Sprite>(Art + name + ".png") ?? throw new InvalidOperationException("Missing " + Art + name + ".png; draw it first.");

        internal static void Import(string path)
        {
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            if (importer.textureType == TextureImporterType.Sprite && importer.spriteImportMode == SpriteImportMode.Single && !importer.mipmapEnabled
                && settings.spriteMeshType == SpriteMeshType.FullRect && importer.wrapMode == TextureWrapMode.Clamp) return;
            importer.textureType = TextureImporterType.Sprite;
            importer.ReadTextureSettings(settings);
            settings.spriteMode = (int)SpriteImportMode.Single;
            settings.spriteMeshType = SpriteMeshType.FullRect;
            settings.spritePixelsPerUnit = 100;
            settings.spriteGenerateFallbackPhysicsShape = false;
            settings.alphaIsTransparency = true;
            settings.mipmapEnabled = false;
            settings.npotScale = TextureImporterNPOTScale.None;
            settings.filterMode = FilterMode.Bilinear;
            settings.wrapMode = TextureWrapMode.Clamp;
            importer.SetTextureSettings(settings);
            importer.maxTextureSize = 2048;
            importer.SaveAndReimport();
        }

        internal static void Edit(string path, Func<Scene, bool> edit)
        {
            var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            if (!edit(scene)) return;
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("Could not save " + path);
        }

        static T Find<T>(Scene scene) where T : Component
            => scene.GetRootGameObjects().Select(root => root.GetComponentInChildren<T>(true)).FirstOrDefault(found => found != null);

        /// <summary>マルチ演奏's room with this mode's screen in place of its own, on the same stage and sound sources.</summary>
        static bool SetUpRoom(Scene scene)
        {
            var former = Find<MultiRoomScene>(scene);
            if (former == null) return false;
            var room = former.gameObject.AddComponent<RemoteRoomScene>();
            room.stage = former.stage; room.bgm = former.bgm; room.sfx = former.sfx;
            UnityEngine.Object.DestroyImmediate(former);
            room.gameObject.name = nameof(RemoteRoomScene);
            return true;
        }

        static bool AddBoard(Scene scene)
            => AddBoard(scene, "Remote", SceneSwitcher.RemoteRoomScene, SceneSwitcher.MultiRoomScene, Load("remote_board_closed"), Load("remote_board_open"), "entry.remote");

        /// <summary>
        /// A mode's board on Entry, after another's and made like it. Boards are saved in the slots of the list as it
        /// first stands (EntryModeList), so the ones after it move on by one.
        /// </summary>
        /// <param name="key">The Menu table's keys of its texts begin with it.</param>
        /// <returns>Whether it was not there yet.</returns>
        internal static bool AddBoard(Scene scene, string name, string opens, string after, Sprite closed, Sprite open, string key)
        {
            var entry = Find<EntryScene>(scene);
            var view = entry.view;
            var boards = view.boards.ToList();
            if (boards.Any(board => board.scene == opens)) return false;
            int former = boards.FindIndex(board => board.scene == after);
            if (former < 0) throw new InvalidOperationException("Entry has no board of " + after);
            var list = LumenClip.Parse(entry.modeListTimeline.text);
            Vector2 Step(int slot)
            {
                var step = EntryModeList.Slot(list, slot + 1) - EntryModeList.Slot(list, slot);
                return new Vector2(step.x, -step.y);
            }

            // A copy keeps what the board refers to in itself: the view is found again by the paths of its parts.
            var model = boards[former];
            var root = UnityEngine.Object.Instantiate(model.root.gameObject, model.root.parent).GetComponent<RectTransform>();
            root.name = name;
            root.SetSiblingIndex(model.root.GetSiblingIndex() + 1);
            root.anchoredPosition = model.root.anchoredPosition + Step(former);
            T Same<T>(T part) where T : Component => part == null ? null : root.Find(AnimationUtility.CalculateTransformPath(part.transform, model.root)).GetComponent<T>();
            var added = new EntryView.BoardView
            {
                root = root, scene = opens, practice = false,
                cursor = Same(model.cursor), closed = Same(model.closed), open = Same(model.open), flash = Same(model.flash),
                title = Same(model.title), info = model.info.Select(Same).ToArray(),
                titleOpen = Same(model.titleOpen), titleClosed = Same(model.titleClosed), hit = Same(model.hit), hitRelay = Same(model.hitRelay),
                closedHitSize = model.closedHitSize, openHitSize = model.openHitSize,
            };
            added.closed.sprite = closed;
            added.open.sprite = open;
            Label(added.title, key + ".title");
            for (int i = 0; i < added.info.Length; i++) Label(added.info[i], key + ".info" + i);
            for (int i = former + 1; i < boards.Count; i++) boards[i].root.anchoredPosition += Step(i);
            boards.Insert(former + 1, added);
            view.boards = boards.ToArray();
            EditorUtility.SetDirty(view);
            return true;
        }

        static void Label(TMPro.TMP_Text text, string key)
        {
            var label = text.GetComponent<LocalizedText>();
            label.Set("Menu", key);
            text.text = Texts[key];
            EditorUtility.SetDirty(label);
            EditorUtility.SetDirty(text);
        }

        /// <summary>The texts as the scene keeps them for the Editor, in Japanese as every other board's; what is shown comes from the Menu table.</summary>
        static readonly Dictionary<string, string> Texts = new Dictionary<string, string>
        {
            ["entry.remote.title"] = "遠隔ふたり演奏", ["entry.remote.info0"] = "はなれた場所の友だちと", ["entry.remote.info1"] = "ふたりで同じ曲を演奏しよう！",
            ["entry.world.title"] = "ワールド", ["entry.world.info0"] = "ゲームセンターにあつまって", ["entry.world.info1"] = "みんなで太鼓をたたこう！",
        };
    }
}
