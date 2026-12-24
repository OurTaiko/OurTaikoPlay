using OurTaiko.Multi;
using OurTaiko.World.Proto;
using UnityEngine;

namespace OurTaiko.World
{
    /// <summary>
    /// The four boards over the cabinets, each cabinet's state, players, song and queue, drawn with the game's own
    /// text into one picture that is only drawn again when something on it changes.
    /// </summary>
    public sealed class HallBoards : MonoBehaviour
    {
        const int Width = 1024, Each = 256;
        /// <summary>The layer the boards are drawn on, out of the hall's sight.</summary>
        public const int Layer = 5;

        WorldSession session;
        MultiArt art;
        RenderTexture picture;
        Camera printer;
        PlateUi ui;
        Material[] faces;
        bool changed = true;

        public void Open(WorldSession world, HallCabinet[] cabinets)
        {
            session = world; art = MultiArt.Load();
            // A picture's unit is a metre: far enough that no camera sees it but the printer.
            transform.position = Vector3.right * 5000;
            picture = new RenderTexture(Width, Each * HallPlan.Cabinets, 24, RenderTextureFormat.ARGB32) { name = "Hall Boards", useMipMap = true, autoGenerateMips = true, anisoLevel = 4 };
            printer = new GameObject("Printer", typeof(Camera)) { layer = Layer }.GetComponent<Camera>();
            printer.transform.SetParent(transform, false); printer.transform.localPosition = Vector3.back * 10;
            printer.orthographic = true; printer.orthographicSize = Each * HallPlan.Cabinets / 2f; printer.farClipPlane = 20;
            printer.cullingMask = 1 << Layer; printer.clearFlags = CameraClearFlags.SolidColor; printer.backgroundColor = new Color(0.055f, 0.045f, 0.1f);
            printer.targetTexture = picture; printer.enabled = false;
            var canvas = new GameObject("Boards", typeof(RectTransform), typeof(Canvas)) { layer = Layer };
            canvas.transform.SetParent(transform, false);
            canvas.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            var stage = (RectTransform)canvas.transform;
            stage.sizeDelta = new Vector2(Width, Each * HallPlan.Cabinets);
            ui = new PlateUi(stage, art, null);
            faces = new Material[cabinets.Length];
            foreach (var cabinet in cabinets)
            {
                // Its quarter of the picture, the first at the top.
                var face = faces[cabinet.id - 1] = new Material(cabinet.board.sharedMaterial);
                face.SetColor("_BaseColor", Color.white); face.SetTexture("_BaseMap", picture);
                face.SetTextureScale("_BaseMap", new Vector2(1, 1f / HallPlan.Cabinets));
                face.SetTextureOffset("_BaseMap", new Vector2(0, 1 - (float)cabinet.id / HallPlan.Cabinets));
                cabinet.board.sharedMaterial = face;
            }
            world.Changed += Mark;
        }

        void Mark() => changed = true;

        void OnDestroy()
        {
            if (session != null) session.Changed -= Mark;
            if (faces != null) foreach (var face in faces) Destroy(face);
            if (picture != null) { picture.Release(); Destroy(picture); }
        }

        void LateUpdate()
        {
            // What a render texture held is gone after the device was lost.
            if (session == null || !changed && picture.IsCreated()) return;
            changed = false;
            if (ui.Content != null) ui.Content.gameObject.SetActive(false);
            ui.Begin();
            for (int i = 1; i <= HallPlan.Cabinets; i++) Draw(session.Cabinet((uint)i) ?? new Cabinet { Id = (uint)i, State = CabinetState.Idle }, (i - 1) * Each);
            foreach (var part in ui.Content.GetComponentsInChildren<Transform>(true)) part.gameObject.layer = Layer;
            Canvas.ForceUpdateCanvases();
            printer.Render();
        }

        public static Color ColorOf(CabinetState state, bool isDraining) => state switch
        {
            CabinetState.Idle => isDraining ? PlateUi.Slate : PlateUi.Teal,
            CabinetState.Waiting2P => PlateUi.Orange,
            CabinetState.Handover => PlateUi.Violet,
            CabinetState.Playing => PlateUi.Rose,
            CabinetState.Result => PlateUi.Gold,
            _ => PlateUi.Slate,
        };

        void Draw(Cabinet cabinet, float top)
        {
            var parent = ui.Content;
            float middle = top + Each / 2f;
            ui.Picture(parent, null, 14, Each - 40, 26, middle, ColorOf(cabinet.State, session.IsDraining));
            ui.Label(parent, cabinet.Id.ToString(), 150, 112, middle - 6);
            var pill = ui.Picture(parent, art.plate, 330, 76, 372, top + 58, ColorOf(cabinet.State, session.IsDraining));
            pill.pixelsPerUnitMultiplier = 1;
            ui.Label(parent, WorldText.State(cabinet, session.IsDraining), 38, 372, top + 55, 290, true);
            string queue = cabinet.Queue.Count == 0 ? WorldText.Get("board.queue.none") : WorldText.Format("board.queue", cabinet.Queue.Count);
            ui.Label(parent, queue, 42, 990, top + 56, 380, false, 1).color = cabinet.Queue.Count == 0 ? PlateUi.Slate : PlateUi.Gold;
            var members = cabinet.Room?.Members;
            if (members == null || members.Count == 0)
            {
                ui.Label(parent, cabinet.State == CabinetState.Idle && !session.IsDraining ? WorldText.Get("board.free") : "", 64, 214, top + 172, 770, false, -1).color = PlateUi.Teal;
                return;
            }
            string names = members.Count == 2 ? WorldText.Format("who.two", WorldText.NameOf(session, members[0]), WorldText.NameOf(session, members[1])) : WorldText.NameOf(session, members[0]);
            string title = cabinet.Room.Song?.Title;
            ui.Label(parent, names, 50, 214, top + (string.IsNullOrEmpty(title) ? 172 : 138), 770, false, -1);
            if (!string.IsNullOrEmpty(title)) ui.Label(parent, "♪ " + title, 44, 214, top + 204, 770, false, -1).color = PlateUi.Gold;
        }
    }
}
