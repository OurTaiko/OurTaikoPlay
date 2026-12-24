using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OurTaiko.Chara;
using OurTaiko.Online;
using OurTaiko.Remote;
using OurTaiko.Remote.Proto;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static OurTaiko.PlateUi;

namespace OurTaiko
{
    /// <remarks>
    /// Remote.Room's drawing on the 1920x1080 stage. The two players keep their places at the sides in every view
    /// of a room, on a layer of their own that outlives a redraw; what is between them, and each one's card under
    /// their nameplate, is drawn anew with PlateUi whenever something changes.
    /// </remarks>
    public sealed partial class RemoteRoomScene
    {
        static readonly float[] SideX = { 300, 1620 };
        const float DonY = 640, PlateY = 664, CardY = 868, CentreWidth = 820;

        /// <summary>A side's occupant as last drawn: who, and which of this machine's looks and names they have.</summary>
        sealed class Place
        {
            public string Key = "";
            public DonView Don;
            public RectTransform Root;
        }

        readonly Place[] places = { new Place(), new Place() };
        RectTransform players;
        TextMeshProUGUI hint;
        /// <summary>What the line under the view was last drawn for (Status).</summary>
        (string Time, bool Draining, string Language) shownStatus;
        /// <summary>The partner's Version as drawn; -1 without one.</summary>
        int shownPartner = -1;
        /// <summary>The empty seat's shadow and the rings going out from it, while a partner is waited for.</summary>
        Image emptySeat;
        readonly List<Image> rings = new List<Image>();

        RectTransform content => ui.Content;
        /// <summary>The texts on screen, for tests.</summary>
        public string AllText => ui.AllText;
        /// <summary>The name on a side's nameplate; "" for an empty side.</summary>
        public string NameAt(int seat) => places[seat].Root != null ? places[seat].Root.GetComponentInChildren<NameplateView>().Info.name : "";

        void BuildBackdrop()
        {
            var remote = RemoteArt.Load();
            ui.Picture(stage, remote.background, 1920, 1080, 960, 540);
            ui.Picture(stage, remote.mark, 104, 104, 92, 76);
            ui.Label(stage, RemoteText.Get("title"), 58, 160, 74, 0, false, -1);
            hint = ui.Label(stage, RemoteText.Get("hint"), 28, 960, 1048);
            players = SkinUi.Rect("Players", stage, 1920, 1080);
            players.TopLeft(0, 0);
        }

        /// <summary>Draws the view the room's state asks for anew and settles the focus in it.</summary>
        void Rebuild()
        {
            dirty = false;
            Shown = ViewNow;
            if (Shown == RemoteView.Setup) TakeSetup();
            ui.Begin();
            emptySeat = null;
            rings.Clear();
            DrawPlayers();
            string preferred = "";
            switch (Shown)
            {
                case RemoteView.Menu: BuildMenu(); break;
                case RemoteView.Code:
                    pad.Draw(ui, RemoteText.Get("code.heading"), RemoteText.Get("code.paste"), JoinTyped, CanJoin);
                    BackButton(CanJoin);
                    Line(Session != null ? RemoteText.Get("wait.connecting") : Message, 968, 1080);
                    preferred = "key:ok";
                    break;
                case RemoteView.Connecting: BuildWaiting(RemoteText.Get("wait.connecting"), "", ""); break;
                case RemoteView.Waiting:
                    string code = Session.Room.Code;
                    if (code.Length > 0) BuildWaiting(RemoteText.Get("wait.friend"), RemoteText.Get("wait.friendInfo"), code);
                    else BuildWaiting(RemoteText.Get("wait.anyone"), RemoteText.Get("wait.anyoneInfo"), "");
                    break;
                case RemoteView.Choosing: BuildChoosing(); break;
                case RemoteView.Setup: preferred = BuildSetup(); break;
                case RemoteView.Starting: Heading(RemoteText.Get("room.starting"), ""); LeaveButton(960); break;
                case RemoteView.PartnerPlaying:
                    // Alone at a cabinet there is nobody to wait for: the room is about to say that the song is over.
                    if (Session.Partner == null) Heading(RemoteText.Get("room.over"), "");
                    else Heading(RemoteText.Get("room.partnerPlaying"), RemoteText.Get("room.partnerPlayingInfo"));
                    LeaveButton(960);
                    break;
                case RemoteView.Over: preferred = BuildOver(); break;
                case RemoteView.Leaving: Heading(RemoteText.Get("leaving"), ""); break;
                default: preferred = BuildEnded(); break;
            }
            shownStatus = Status;
            // Under what the view says: what the room itself has to say.
            string status = StatusLine(shownStatus.Time, shownStatus.Draining);
            if (status.Length > 0) Line(status, 1000);
            ui.Settle(Shown + "/" + (Session?.Room?.Round ?? 0), preferred);
        }

        /// <summary>What holds for the room whatever it is doing, looked at every frame: the time told, "" for none, and whether it takes no new song.</summary>
        (string Time, bool Draining, string Language) Status
            => Session == null || Session.Status == RemoteStatus.Closed ? ("", false, L10n.Language) : (director.TimeText, director.Draining, L10n.Language);

        /// <summary>Status in words: the time a cabinet leaves, or that the room is about to close for want of anything happening, or takes no new song.</summary>
        string StatusLine(string time, bool draining)
        {
            // A cabinet's time is always told, and would keep the other from being so.
            if (!draining || time.Length > 0 && switcher.CabinetTurn == null) return time;
            return time.Length == 0 ? RemoteText.Get("notice.draining") : time + "　" + RemoteText.Get("notice.draining");
        }

        // ---------------------------------------------------------------- the two players

        /// <summary>
        /// Each side's Don and nameplate, drawn again only when somebody else is there. This machine's player is
        /// at the side the room gives them, 1P's while there is none; the menu and the number entry have nobody.
        /// </summary>
        void DrawPlayers()
        {
            bool inRoom = Shown != RemoteView.Menu && Shown != RemoteView.Code && Shown != RemoteView.Leaving;
            int own = Session?.Room != null ? Session.LocalSeat : 0;
            var partner = director.Partner;
            shownPartner = partner?.Version ?? -1;
            for (int seat = 0; seat < 2; seat++)
            {
                bool mine = seat == own;
                bool taken = inRoom && (mine || partner != null && Shown != RemoteView.Ended);
                string key = !taken ? "" : mine ? "own" : "partner/" + partner.UserId + "/" + partner.Nickname + "/" + partner.Version;
                Occupy(seat, key, mine ? null : partner);
            }
        }

        /// <param name="partner">Null for this machine's player.</param>
        void Occupy(int seat, string key, RemotePartner partner)
        {
            var place = places[seat];
            if (place.Key == key) return;
            place.Key = key;
            if (place.Root != null) Destroy(place.Root.gameObject);
            place.Root = null; place.Don = null;
            if (key.Length == 0) return;
            place.Root = SkinUi.Rect(seat == 0 ? "1P" : "2P", players, 1920, 1080);
            place.Root.TopLeft(0, 0);
            place.Don = RemotePlayers.Don(place.Root, seat, partner == null, partner?.Don, SideX[seat], DonY);
            RemotePlayers.Plate(place.Root, seat, partner?.Player ?? RemoteDirector.OwnPlayer(), SideX[seat], PlateY);
        }

        // ---------------------------------------------------------------- pieces

        void Heading(string text, string info)
        {
            ui.Picture(content, art.panel, CentreWidth, info.Length > 0 ? 190 : 130, 960, 470);
            ui.Label(content, text, 46, 960, info.Length > 0 ? 436 : 466, CentreWidth - 80);
            if (info.Length > 0) ui.Label(content, info, 30, 960, 506, CentreWidth - 80);
        }

        void Line(string text, float y, float width = 1300)
        {
            if (text.Length == 0) return;
            ui.Picture(content, art.panel, width, 72, 960, y);
            ui.Label(content, text, 32, 960, y - 2, width - 60);
        }

        void BackButton(bool enabled) => ui.TextButton("back", content, 300, 92, 210, 950, Slate, L10n.Get("Common", "back"), 38, Back, enabled);
        void LeaveButton(float x, float y = 900) => ui.TextButton("leave", content, 380, 92, x, y, Rose, RemoteText.Get("leave"), 36, () => director.AskLeave());

        // ---------------------------------------------------------------- the views

        void BuildMenu()
        {
            void Board(string key, float x, Color color, Sprite icon, System.Action press)
                => ui.Board(key, content, x, 500, color, icon, RemoteText.Get("menu." + key + ".title"), RemoteText.Get("menu." + key + ".info0"),
                    RemoteText.Get("menu." + key + ".info1"), press, CanJoin);
            Board("quick", 380, Orange, art.open, Find);
            Board("create", 960, Teal, art.locked, CreateRoom);
            Board("join", 1540, Violet, art.mark, EnterCode);
            BackButton(CanJoin);
            if (Message.Length == 0) return;
            ui.Picture(content, art.panel, 1500, 96, 960, 800);
            ui.Label(content, Message, 36, 960, 798, 1440);
        }

        /// <summary>Alone: the empty seat calls out on the other side; a private room's number is in the middle, large.</summary>
        void BuildWaiting(string heading, string info, string code)
        {
            Heading(heading, info);
            if (code.Length > 0)
            {
                for (int i = 0; i < code.Length; i++)
                {
                    float x = 960 + (i - (code.Length - 1) / 2f) * 132;
                    ui.Picture(content, art.plate, 120, 144, x, 654, Paper);
                    ui.Label(content, code[i].ToString(), 84, x, 647, 0, true);
                }
                ui.TextButton("copy", content, 380, 92, 760, 850, Teal, RemoteText.Get("wait.copy"), 36, CopyCode);
            }
            ui.TextButton("cancel", content, 380, 92, code.Length > 0 ? 1160 : 960, 850, Rose, RemoteText.Get("wait.cancel"), 36, Back);
            var remote = RemoteArt.Load();
            float seat = SideX[1 - (Session?.Room != null ? Session.LocalSeat : 0)];
            for (int i = 0; i < 3; i++) rings.Add(ui.Picture(content, remote.ring, 512, 512, seat, 480));
            emptySeat = ui.Picture(content, remote.seat, 300, 300, seat, 480);
            Animate();
        }

        /// <summary>The two have met and one picks the song: at first with a word of greeting each.</summary>
        void BuildChoosing()
        {
            if (!director.Met)
            {
                Heading(RemoteText.Get("pair.met"), "");
                Bubble(0, RemoteText.Get("greet.first"));
                Bubble(1, RemoteText.Get("greet.second"));
                return;
            }
            // The one who picks is on their way to song select (RemoteDirector).
            if (Session.IsChooser) { Heading(RemoteText.Get("pick.yours"), RemoteText.Get("pick.yoursInfo")); return; }
            Heading(RemoteText.Get("pick.theirs"), RemoteText.Get("pick.theirsInfo"));
            LeaveButton(960);
        }

        void Bubble(int seat, string text)
        {
            float x = SideX[seat] + (seat == 0 ? 130 : -130);
            var bubble = ui.Picture(content, art.bubble, 380, 130, x, 210);
            // Its tail points at 1P's side as it is drawn.
            if (seat == 1) bubble.rectTransform.localScale = new Vector3(-1, 1, 1);
            ui.Label(content, text, 34, x, 196, 330, true);
        }

        /// <summary>The song, each player's card, and this player's course, options and readiness.</summary>
        /// <returns>The control the focus starts on.</returns>
        string BuildSetup()
        {
            var room = Session.Room;
            var me = Session.Me;
            var partner = Session.Partner;
            var song = director.Song();
            var chart = ChartOf(song);
            bool ready = me?.Ready ?? false;

            var info = song != null ? song.ReadDisplayInfo() : null;
            string title = string.IsNullOrEmpty(info?.Title) ? room.Song?.Title ?? "" : info.Title, subtitle = info != null ? info.Subtitle : room.Song?.Subtitle ?? "";
            ui.Picture(content, art.panel, CentreWidth, 196, 960, 236);
            ui.Label(content, title, 50, 960, string.IsNullOrEmpty(subtitle) ? 214 : 196, CentreWidth - 80);
            if (!string.IsNullOrEmpty(subtitle)) ui.Label(content, subtitle, 28, 960, 248, CentreWidth - 80);
            if (chart != null) ui.Label(content, OnlineManager.Instance.ServerDisplayName(chart.Server), 26, 960, 294, CentreWidth - 80).color = Gold;

            for (int seat = 0; seat < 2; seat++) SeatCard(seat);

            string line = chart == null ? RemoteText.Get(Session.IsChooser ? "setup.noSongMine" : "setup.noSong")
                : director.Failure.Length > 0 && !ready ? director.Failure
                : RemoteText.Get(ready ? partner == null ? "room.starting" : "setup.waiting" : partner?.Ready == true ? "setup.partnerReady" : "setup.choose");
            var said = ui.Label(content, line, 30, 960, 372, CentreWidth);
            if (chart == null || director.Failure.Length > 0 && !ready) said.color = Gold;

            if (chart != null)
            {
                Courses(chart, !ready);
                Choices(!ready);
                ui.TextButton("ready", content, 480, 104, 960, 806, ready ? Slate : Orange, RemoteText.Get(ready ? "setup.unready" : "setup.ready"), 46,
                    () => SetReady(!ready));
            }
            // Only the one who picked the song can put it back.
            if (Session.IsChooser)
            {
                ui.TextButton("change", content, 380, 84, 760, 920, Violet, RemoteText.Get("setup.change"), 34, Session.UnpickSong, !ready);
                LeaveButton(1160, 920);
            }
            else LeaveButton(960, 920);
            return chart != null ? "ready" : Session.IsChooser ? "change" : "leave";
        }

        void Courses(OnlineChart chart, bool enabled)
        {
            var courses = CoursesOf(chart);
            for (int i = 0; i < courses.Count; i++)
            {
                int course = courses[i];
                var block = Session.BlockOf(chart, course);
                bool chosen = course == Course;
                float x = 960 + (i - (courses.Count - 1) / 2f) * 162;
                var root = ui.Button("course:" + block.Course, content, 150, 132, x, 480, chosen ? Gold : Slate, () => ChooseCourse(course), enabled);
                var icon = art.CourseIcon(block.Course);
                if (icon != null) ui.Picture(root, icon, 76 * icon.rect.width / icon.rect.height, 76, 75, 44);
                ui.Label(root, "★" + block.Level, 28, 75, 97, 130, true);
            }
        }

        void Choices(bool enabled)
        {
            const float y = 634;
            var speed = SkinUi.Rect("speed", content, 330, 116);
            speed.Center(715, y);
            ui.Picture(speed, art.plate, 330, 116, 165, 58, enabled ? Paper : Dim);
            ui.Label(speed, RemoteText.Get("setup.speed"), 26, 165, 32, 140, true);
            ui.Label(speed, (Options.speed / 10f).ToString("0.0", CultureInfo.InvariantCulture), 42, 165, 76, 140, true);
            ui.TextButton("speed-", content, 80, 88, 600, y, Teal, "-", 48, () => StepSpeed(-1), enabled);
            ui.TextButton("speed+", content, 80, 88, 830, y, Teal, "+", 48, () => StepSpeed(1), enabled);
            Choice("inverse", 965, y, RemoteText.Get("setup.inverse"), OnOff(Options.inverse), Options.inverse, () => Choose(() => Options.inverse = !Options.inverse), enabled);
            Choice("display", 1125, y, RemoteText.Get("setup.display"), OnOff(Options.display), Options.display, () => Choose(() => Options.display = !Options.display), enabled);
            Choice("random", 1285, y, RemoteText.Get("setup.random"), RandomText(Options.random), Options.random != RandomMode.Off,
                () => Choose(() => Options.random = (RandomMode)(((int)Options.random + 1) % 3)), enabled);
        }

        public void StepSpeed(int direction) => Choose(() => Options.speed = PlayOptions.StepSpeed(Options.speed, direction));

        void Choice(string key, float x, float y, string name, string value, bool on, System.Action press, bool enabled)
        {
            var root = ui.Button(key, content, 148, 116, x, y, on ? Gold : Paper, press, enabled);
            ui.Label(root, name, 26, 74, 32, 130, true);
            ui.Label(root, value, 34, 74, 76, 130, true);
        }

        static string OnOff(bool on) => RemoteText.Get(on ? "setup.on" : "setup.off");
        static string RandomText(RandomMode random) => RemoteText.Get(random == RandomMode.Off ? "setup.off" : random == RandomMode.Kimagure ? "setup.kimagure" : "setup.detarame");

        /// <summary>
        /// What a player has chosen, under their nameplate, and whether they are ready. The own choice is shown as
        /// it is made; the partner's as the room tells it.
        /// </summary>
        void SeatCard(int seat)
        {
            var member = Session.MemberAt(seat);
            if (member == null) return;
            bool own = seat == Session.LocalSeat;
            var setup = own && Course >= 0 ? Session.SetupFor(ChartOf(chosenFor), Course, Options) : member.Setup;
            float x = SideX[seat];
            ui.Picture(content, art.panel, 460, 190, x, CardY);
            if (setup != null && setup.DifficultyId != 0)
            {
                ui.CourseIcon(content, setup.Course, setup.Level, 62, x, CardY - 56);
                ui.Label(content, OptionsText(setup), 26, x, CardY - 4, 410);
            }
            else ui.Label(content, "—", 40, x, CardY - 30, 410);
            bool ready = member.Ready && member.Connected;
            ui.Picture(content, art.plate, 300, 60, x, CardY + 52, !member.Connected ? Rose : ready ? Teal : Slate);
            ui.Label(content, RemoteText.Get(!member.Connected ? "state.reconnecting" : ready ? "state.ready" : "state.choosing"), 30, x, CardY + 49, 270, true);
        }

        static string OptionsText(Setup setup)
        {
            var parts = new List<string> { RemoteText.Get("setup.speed") + " " + (setup.Speed / 10f).ToString("0.0", CultureInfo.InvariantCulture) };
            if (setup.Inverse) parts.Add(RemoteText.Get("setup.inverse"));
            if (setup.Display) parts.Add(RemoteText.Get("setup.display"));
            if (setup.Random != 0) parts.Add(RemoteText.Get("setup.random") + " " + RandomText((RandomMode)setup.Random));
            return string.Join(" / ", parts);
        }

        /// <summary>The song has ended and this player is here, not on its result: they left it, or have looked at it. A cabinet's turn may be over with it.</summary>
        string BuildOver()
        {
            bool mine = Session.Me?.Again ?? false, theirs = Session.Partner?.Again ?? false;
            if (switcher.CabinetTurn is { MayPlayAgain: false })
            {
                Heading(RemoteText.Get("room.over"), RemoteText.Get("cabinet.nextPlayer"));
                LeaveButton(960, 700);
                return "leave";
            }
            Heading(RemoteText.Get("room.over"), RemoteText.Get(mine && Session.Partner != null ? "again.waiting" : theirs ? "again.partner" : Session.IsChooser ? "again.nextYours" : "again.nextTheirs"));
            ui.TextButton("again", content, 400, 104, 740, 700, mine ? Slate : Orange, RemoteText.Get(mine ? "again.cancel" : "again"), 42,
                () => Session.Again(!mine), mine || !director.Draining);
            LeaveButton(1180, 700);
            return "again";
        }

        /// <summary>The partner is gone, or the room is: why, that nothing of the song is lost, and what next.</summary>
        string BuildEnded()
        {
            Heading(RemoteText.Describe(Session.ClosedCode), Session.Room?.Completed > 0 ? RemoteText.Get("result.saved") : RemoteText.Get("over.heading"));
            ui.TextButton("find", content, 460, 104, 960, 660, Orange, RemoteText.Get("over.find"), 42, () => { ToMenu(); Find(); });
            ui.TextButton("menu", content, 380, 92, 760, 800, Teal, RemoteText.Get("over.menu"), 36, ToMenu);
            ui.TextButton("exit", content, 380, 92, 1160, 800, Slate, RemoteText.Get("over.exit"), 36, Exit);
            return "find";
        }

        // ---------------------------------------------------------------- motion

        /// <summary>The empty seat breathes and its rings go out one after another.</summary>
        void Animate()
        {
            if (emptySeat == null) return;
            float t = Time.unscaledTime;
            emptySeat.Alpha(0.55f + 0.35f * Mathf.Sin(t * 2.4f));
            for (int i = 0; i < rings.Count; i++)
            {
                float u = Mathf.Repeat(t / 3f + i / (float)rings.Count, 1);
                float size = Mathf.Lerp(250, 520, u);
                rings[i].rectTransform.sizeDelta = new Vector2(size, size);
                rings[i].Alpha(0.7f * (1 - u) * Mathf.Clamp01(u * 8));
            }
        }
    }
}
