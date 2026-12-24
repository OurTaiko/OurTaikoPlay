using System.Collections.Generic;
using System.Linq;
using OurTaiko.Multi;
using OurTaiko.Remote;
using OurTaiko.Remote.Proto;
using OurTaiko.World.Proto;
using UnityEngine;

namespace OurTaiko.World
{
    /// <summary>
    /// A cabinet's screen while no lane runs on it: a picture of who is there, what they play and how it came out, drawn
    /// once and again when something of it changes. One stage with a camera of its own draws the cards of every
    /// cabinet, one after another, into the texture each gives.
    /// </summary>
    sealed class CabinetCard : MonoBehaviour
    {
        /// <summary>A seat as the card shows it; the counts only on a result.</summary>
        public struct SeatShown
        {
            public int Seat;
            public PlayerInfo Player;
            public string Course;
            public int Level;
            public PlayStats Stats;
        }

        /// <summary>What the card says.</summary>
        public struct Shown
        {
            public CabinetState State;
            public string Title, Subtitle;
            public Sprite Jacket;
            public List<SeatShown> Seats;
        }

        const float Width = 1920, Height = 1080;
        static readonly Vector3 Place = new Vector3(-100, -1000, 0);
        static readonly Color Shade = new Color(0, 0, 0, 0.45f);
        static CabinetCard instance;

        new Camera camera;
        Canvas canvas;
        PlateUi ui;
        RemoteArt art;

        static int users, drawnIn = -1;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { instance = null; users = 0; drawnIn = -1; }

        /// <summary>The stage stays while a screen may ask for a card.</summary>
        public static void Use() => users++;
        public static void Leave()
        {
            if (--users > 0 || instance == null) return;
            Destroy(instance.gameObject);
            instance = null;
        }

        static CabinetCard Instance => instance != null ? instance : instance = Create();

        static CabinetCard Create()
        {
            var root = new GameObject(nameof(CabinetCard));
            DontDestroyOnLoad(root);
            root.transform.position = Place;
            var card = root.AddComponent<CabinetCard>();
            card.camera = new GameObject("Camera").AddComponent<Camera>();
            card.camera.transform.SetParent(root.transform, false);
            card.camera.enabled = false;
            card.camera.orthographic = true;
            card.camera.orthographicSize = 5;
            card.camera.clearFlags = CameraClearFlags.SolidColor;
            card.camera.backgroundColor = Color.black;
            card.camera.farClipPlane = 10;
            card.canvas = new GameObject("Canvas", typeof(RectTransform)).AddComponent<Canvas>();
            card.canvas.transform.SetParent(root.transform, false);
            card.canvas.renderMode = RenderMode.ScreenSpaceCamera;
            card.canvas.worldCamera = card.camera;
            card.canvas.planeDistance = 5;
            var stage = SkinUi.Rect("Stage", card.canvas.transform, Width, Height);
            stage.TopLeft(0, 0);
            card.ui = new PlateUi(stage, MultiArt.Load(), null);
            card.art = RemoteArt.Load();
            return card;
        }

        /// <summary>Whether a card can be drawn in this frame: the canvas is only laid out for one, a second would come out as a mixture.</summary>
        public static bool IsFree => drawnIn != Time.frameCount;

        /// <summary>Draws a card into a 16:9 texture, now.</summary>
        public static void Draw(in Shown shown, RenderTexture target)
        {
            drawnIn = Time.frameCount;
            Instance.DrawNow(shown, target);
        }

        void DrawNow(in Shown shown, RenderTexture target)
        {
            canvas.gameObject.SetActive(true);
            // The last drawing goes at the end of the frame.
            if (ui.Content != null) ui.Content.gameObject.SetActive(false);
            ui.Begin();
            ui.Picture(ui.Content, art.background, Width, Height, Width / 2, Height / 2);
            if (shown.Seats.Count == 0) Idle();
            else if (shown.State == CabinetState.Result) Result(shown);
            else Seated(shown);
            camera.targetTexture = target;
            canvas.scaleFactor = target.width / Width;
            Canvas.ForceUpdateCanvases();
            camera.Render();
            camera.targetTexture = null;
            canvas.gameObject.SetActive(false);
        }

        static string Text(string key) => L10n.Get("Play", "watch." + key);

        void Idle()
        {
            ui.Picture(ui.Content, art.mark, 420, 420 * art.mark.rect.height / art.mark.rect.width, 960, 360);
            ui.Label(ui.Content, Text("idle.title"), 132, 960, 690, 1700);
            ui.Label(ui.Content, Text("idle.hint"), 58, 960, 850, 1700).color = PlateUi.Gold;
        }

        void Seated(in Shown shown)
        {
            Ribbon(Text(shown.State switch
            {
                CabinetState.Waiting2P => "state.waiting",
                CabinetState.Playing => "state.playing",
                CabinetState.Handover => "state.handover",
                CabinetState.Choosing => shown.Title.Length > 0 ? "state.preparing" : "state.choosing",
                _ => "state.choosing",
            }));
            if (shown.Title.Length > 0) Song(shown, 330, 460);
            for (int i = 0; i < shown.Seats.Count; i++)
            {
                float x = shown.Seats.Count == 1 ? 960 : i == 0 ? 520 : 1400;
                float y = shown.Title.Length > 0 ? 870 : 560;
                ui.Picture(ui.Content, null, 800, 250, x, y, Shade);
                bool hasCourse = !string.IsNullOrEmpty(shown.Seats[i].Course);
                Plate(shown.Seats[i], x, hasCourse ? y - 50 : y, 1.5f);
                if (hasCourse) ui.CourseIcon(ui.Content, shown.Seats[i].Course, shown.Seats[i].Level, 80, x, y + 72);
            }
        }

        void Result(in Shown shown)
        {
            Ribbon(Text("state.result"));
            ui.Label(ui.Content, shown.Title, 64, 960, 210, 1700);
            for (int i = 0; i < shown.Seats.Count; i++)
            {
                var seat = shown.Seats[i];
                float x = shown.Seats.Count == 1 ? 960 : i == 0 ? 500 : 1420;
                ui.Picture(ui.Content, null, 860, 740, x, 650, Shade);
                Plate(seat, x, 370, 1.5f);
                if (seat.Stats == null) { ui.Label(ui.Content, Text("left"), 64, x, 680, 780); continue; }
                var stats = seat.Stats;
                ui.CourseIcon(ui.Content, seat.Course, seat.Level, 72, x - 290, 540);
                ui.Label(ui.Content, PlateUi.Number(stats.Score), 118, x + 90, 545, 520);
                var crown = (Crown)stats.Crown switch
                {
                    Crown.DonderfulCombo => ui.Art.crownDonderful, Crown.FullCombo => ui.Art.crownFullCombo, Crown.Clear => ui.Art.crownClear, _ => null,
                };
                ui.Label(ui.Content, Text(stats.Cleared ? "cleared" : "failed"), 58, crown != null ? x + 50 : x, 670, 640).color = stats.Cleared ? PlateUi.Gold : PlateUi.Slate;
                if (crown != null) ui.Picture(ui.Content, crown, 110, 110 * crown.rect.height / crown.rect.width, x - 230, 666);
                ui.Counts(ui.Content, x - 390, 800, 54, 44, (ui.Art.judgeGood, stats.Good), (ui.Art.judgeOk, stats.Ok), (ui.Art.judgeBad, stats.Bad));
                ui.Counts(ui.Content, x - 390, 910, 54, 44, (ui.Art.labelDrumroll, stats.Rolls), (ui.Art.labelMaxCombo, stats.MaxCombo));
            }
        }

        void Ribbon(string words)
        {
            ui.Picture(ui.Content, ui.Art.bar, 900, 110, 960, 90, PlateUi.Orange);
            ui.Label(ui.Content, words, 60, 960, 86, 840, true);
        }

        /// <summary>The jacket with the titles beside it; the titles alone where there is no jacket.</summary>
        void Song(in Shown shown, float x, float y)
        {
            bool jacket = shown.Jacket != null;
            ui.Picture(ui.Content, null, 1720, 520, 960, y, Shade);
            if (jacket)
            {
                var size = shown.Jacket.rect.size * (460 / Mathf.Max(shown.Jacket.rect.width, shown.Jacket.rect.height));
                ui.Picture(ui.Content, shown.Jacket, size.x, size.y, x + 40, y);
            }
            float at = jacket ? 660 : 960, width = jacket ? 1120 : 1640;
            int align = jacket ? -1 : 0;
            bool hasSubtitle = !string.IsNullOrEmpty(shown.Subtitle);
            ui.Label(ui.Content, shown.Title, 100, at, hasSubtitle ? y - 45 : y, width, false, align);
            if (hasSubtitle) ui.Label(ui.Content, shown.Subtitle, 50, at, y + 75, width, false, align);
        }

        void Plate(in SeatShown seat, float x, float y, float scale)
        {
            var holder = SkinUi.Rect("Plate", ui.Content);
            holder.Center(x, y);
            holder.localScale = new Vector3(scale, scale, 1);
            RemotePlayers.Plate(holder, seat.Seat, seat.Player, 0, -NameplateLayout.Height / 2f);
        }
    }
}
