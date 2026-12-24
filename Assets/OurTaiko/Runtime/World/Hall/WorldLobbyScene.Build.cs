using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OurTaiko.Multi;
using OurTaiko.World.Proto;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static OurTaiko.PlateUi;

namespace OurTaiko.World
{
    /// <remarks>
    /// What World.Lobby draws over the hall, in the game's own plates, in canvas pixels from the top left of the
    /// screen's safe area, whose size (Wide, High) is at least 1920x1080 whatever the screen's shape: what belongs in a
    /// corner or at an edge is placed from there, and a panel by its middle.
    /// </remarks>
    public sealed partial class WorldLobbyScene
    {
        static readonly Color Shade = new Color(0.04f, 0.02f, 0.1f, 0.55f), Curtain = new Color(0.07f, 0.04f, 0.13f, 1);

        Vector2 drawnFor;
        float Wide => stage.rect.width;
        float High => stage.rect.height;
        /// <summary>The seconds left to answer, and what they are left of.</summary>
        TextMeshProUGUI countdown;
        Image countdownBar;
        float countdownWidth;
        /// <summary>The button that says what E is for.</summary>
        RectTransform prompt;

        /// <summary>The place of a cabinet's screen over the whole picture, 16:9 on black.</summary>
        void BuildFull(RectTransform layer)
        {
            var back = SkinUi.Image("Back", layer, null, 0, 0);
            back.color = Color.black;
            back.rectTransform.anchorMin = Vector2.zero; back.rectTransform.anchorMax = Vector2.one;
            // As far as the screen goes, beyond its safe area.
            back.rectTransform.offsetMin = Vector2.one * -400; back.rectTransform.offsetMax = Vector2.one * 400;
            full = new GameObject("Screen", typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage), typeof(AspectRatioFitter)).GetComponent<RawImage>();
            full.transform.SetParent(layer, false);
            full.raycastTarget = false;
            var fitter = full.GetComponent<AspectRatioFitter>();
            fitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent; fitter.aspectRatio = 16f / 9;
            layer.gameObject.SetActive(false);
        }

        void BuildPad()
        {
            var ring = SkinUi.Image("Stick", stage, art.disc, 236, 236);
            ring.color = new Color(1, 1, 1, 0.16f);
            var knob = SkinUi.Image("Knob", ring.transform, art.disc, 104, 104);
            knob.color = new Color(1, 1, 1, 0.5f);
            foreach (var part in new[] { ring.rectTransform, knob.rectTransform }) { part.pivot = new Vector2(0.5f, 0.5f); part.anchorMin = part.anchorMax = new Vector2(0.5f, 0.5f); }
            ring.rectTransform.anchorMin = ring.rectTransform.anchorMax = Vector2.zero;
            knob.rectTransform.anchoredPosition = Vector2.zero;
            ring.transform.SetAsFirstSibling();
            pad.stick = ring.rectTransform; pad.knob = knob.rectTransform;
            pad.Rest(new Vector2(230, 230));
            ring.gameObject.SetActive(false);
        }

        /// <summary>Fingers steer here, or may: no keys are named then.</summary>
        bool HasKeys => !(Application.isMobilePlatform || pad.IsTouch) || InputManager.HardwareKeyboardConnected && !pad.IsTouch;

        void Rebuild(HallPanel shown)
        {
            var safe = Screen.safeArea;
            stage.anchorMin = new Vector2(safe.xMin / Screen.width, safe.yMin / Screen.height);
            stage.anchorMax = new Vector2(safe.xMax / Screen.width, safe.yMax / Screen.height);
            stage.offsetMin = stage.offsetMax = Vector2.zero;
            drawnFor = stage.rect.size;
            dirty = false;
            bool isNew = shown != Shown;
            Shown = shown;
            countdown = null; countdownBar = null; prompt = null;
            hud.Begin();
            if (placed && Session.Status != WorldStatus.Closed) BuildHud();
            hud.Settle("", "");
            ui.Begin();
            string preferred = shown switch
            {
                HallPanel.Connect => BuildConnect(),
                HallPanel.Intro => BuildIntro(),
                HallPanel.Offer => BuildOffer(),
                HallPanel.Invite => BuildInvite(),
                HallPanel.Cabinet => BuildCabinet(),
                HallPanel.List => BuildList(),
                HallPanel.Watch => BuildWatch(),
                HallPanel.Person => BuildPerson(),
                HallPanel.Block => BuildBlock(),
                HallPanel.Report => BuildReport(),
                HallPanel.Emotes => BuildEmotes(),
                HallPanel.Menu => BuildMenu(),
                HallPanel.Blocks => BuildBlocks(),
                _ => "",
            };
            ui.Settle(shown + "/" + Cabinet + person, preferred);
            if (isNew && shown is HallPanel.Offer or HallPanel.Invite) sound.Play(shown == HallPanel.Offer ? HallSound.Cue.Turn : HallSound.Cue.Invite);
        }

        void Animate()
        {
            bool isFull = opened == HallPanel.Watch && view == Views.Length - 1 && !HasLeft;
            if (isFull != full.transform.parent.gameObject.activeSelf)
            {
                full.transform.parent.gameObject.SetActive(isFull);
                // Nothing of the hall is to be seen, so nothing of it is drawn.
                eye.Eye.cullingMask = isFull ? 0 : ~(1 << HallBoards.Layer);
            }
            // Another texture after every change of what the screen shows.
            if (isFull) full.texture = show.ScreenOf(Cabinet).Texture;
            watchBar.alpha = Mathf.MoveTowards(watchBar.alpha, isFull && Shown == HallPanel.Watch && Time.unscaledTime - touchedAt > BarSeconds ? 0 : 1, Time.unscaledDeltaTime * 4);
            watchBar.blocksRaycasts = watchBar.alpha > 0.5f;
            pad.stick.gameObject.SetActive(pad.IsTouch && Shown == HallPanel.None && placed);
            if (prompt != null) prompt.localScale = Vector3.one * (1 + 0.03f * Mathf.Sin(Time.unscaledTime * 5));
            if (countdown == null) return;
            var (left, whole) = Shown == HallPanel.Offer ? (Session.OfferRemainingMs, Session.Offer?.AnswerMs ?? 1) : (Session.InviteRemainingMs, Session.Invite?.AnswerMs ?? 1);
            countdown.text = WorldText.Format("seconds", ((int)System.Math.Ceiling(left / 1000)).ToString(CultureInfo.InvariantCulture));
            countdownBar.rectTransform.sizeDelta = new Vector2(countdownWidth * Mathf.Clamp01((float)(left / System.Math.Max(1, whole))), countdownBar.rectTransform.sizeDelta.y);
            countdownBar.color = left < 5000 ? Rose : Orange;
        }

        // ---------------------------------------------------------------- what is always there

        void BuildHud()
        {
            var top = hud.Content;
            bool watching = Shown == HallPanel.Watch;
            if (!watching)
            {
                var place = hud.Picture(top, art.panel, 430, 104, 24 + 215, 24 + 52);
                hud.Picture(place.transform, mark, 66, 66, 52, 50);
                hud.Label(place.transform, WorldText.Hall(Session.Lobby.Name), 34, 96, 38, 310, false, -1);
                hud.Label(place.transform, WorldText.Format("hall.people", Session.Players.Count, Session.Lobby.Capacity), 27, 96, 74, 310, false, -1).color = Gold;
                float x = Wide - 24 - 95;
                foreach (var (key, text, color, press) in new (string, string, Color, System.Action)[]
                {
                    ("menu", "hud.menu", Slate, () => Open(HallPanel.Menu)), ("emotes", "hud.emotes", Violet, () => Open(HallPanel.Emotes)), ("list", "hud.list", Teal, () => Open(HallPanel.List)),
                })
                {
                    hud.TextButton(key, top, 190, 84, x, 24 + 46, color, WorldText.Get(text), 30, press);
                    x -= 204;
                }
            }
            BuildQueue(top);
            string said = Session.Status == WorldStatus.Reconnecting ? WorldText.Get("connect.lost") : IsTakingSeat ? WorldText.Get("seat.taking") : Session.IsDraining ? WorldText.Get("connect.draining") : "";
            if (said.Length > 0)
            {
                float y = Session.QueuedAt != 0 ? 190 : 76;
                // Between the hall's name and the buttons, on the narrowest screen too.
                hud.Picture(top, art.bar, 660, 72, Wide / 2, y, new Color(1, 1, 1, 0.92f));
                hud.Label(top, said, 30, Wide / 2, y - 2, 610);
            }
            if (Shown != HallPanel.None || IsTakingSeat) return;
            if (Near != 0) BuildPrompt(top);
            if (!HasKeys) return;
            string hint = WorldText.Get(UsesPad ? "hint.pad" : "hint.keys");
            var line = hud.Label(top, hint, 25, Wide / 2, High - 30, Wide - 80);
            line.color = new Color(1, 1, 1, 0.86f);
        }

        /// <summary>A gamepad was the last thing used.</summary>
        static bool UsesPad
        {
            get
            {
                var pad = UnityEngine.InputSystem.Gamepad.current;
                double keys = UnityEngine.InputSystem.Keyboard.current?.lastUpdateTime ?? 0, mouse = UnityEngine.InputSystem.Mouse.current?.lastUpdateTime ?? 0;
                return pad != null && pad.lastUpdateTime > System.Math.Max(keys, mouse);
            }
        }

        /// <summary>Which queue the player is in and how far, with the way out of it.</summary>
        void BuildQueue(Transform top)
        {
            if (Session.QueuedAt == 0) return;
            var bar = hud.Picture(top, art.panel, 620, 104, Wide / 2, 76);
            hud.Picture(bar.transform, art.wait, 54, 54, 54, 50);
            hud.Label(bar.transform, WorldText.Format("queue.at", Session.QueuedAt), 34, 96, 50, 160, false, -1);
            hud.Label(bar.transform, Session.Ahead == 0 ? WorldText.Get("queue.next") : WorldText.Format("queue.ahead", Session.Ahead), 34, 268, 50, 150, false, -1).color = Gold;
            hud.TextButton("dequeue", bar.transform, 172, 72, 514, 50, Rose, WorldText.Get("queue.leave"), 26, () => Session.Dequeue());
        }

        /// <summary>What E is for here.</summary>
        void BuildPrompt(Transform top)
        {
            float y = High - 132;
            var root = hud.Button("use", top, 460, 92, Wide / 2, y, Orange, Use);
            prompt = root;
            if (HasKeys)
            {
                hud.Picture(root, art.disc, 58, 58, 56, 44, Ink);
                hud.Label(root, UsesPad ? "A" : "E", 34, 56, 42);
            }
            hud.Label(root, WorldText.CabinetName((uint)Near) + "　" + WorldText.Get("hint.here"), 32, HasKeys ? 258 : 230, 43, HasKeys ? 340 : 410, true);
        }

        // ---------------------------------------------------------------- the pieces of a panel

        /// <summary>A panel's sheet with its title; its children are placed from its top left corner.</summary>
        RectTransform Sheet(float width, float height, float x, float y, string title, bool shade = true)
        {
            if (shade) ui.Picture(ui.Content, null, Wide + 400, High + 400, Wide / 2, High / 2, Shade);
            var sheet = ui.Picture(ui.Content, art.panel, width, height, x, y);
            // A press beside the controls is not one on the hall.
            sheet.raycastTarget = true;
            if (title.Length > 0) ui.Label(sheet.transform, title, 46, width / 2, 62, width - 120);
            return sheet.rectTransform;
        }

        void Countdown(Transform sheet, float x, float y, float width)
        {
            countdownWidth = width;
            ui.Picture(sheet, null, width, 14, x, y, new Color(1, 1, 1, 0.2f));
            countdownBar = ui.Picture(sheet, null, width, 14, x, y, Orange);
            countdownBar.rectTransform.pivot = new Vector2(0, 0.5f);
            countdownBar.rectTransform.anchoredPosition = new Vector2(x - width / 2, -y);
            countdown = ui.Label(sheet, "", 54, x, y - 50);
            countdown.color = Gold;
        }

        // ---------------------------------------------------------------- coming in, and going

        string BuildConnect()
        {
            // The hall is not to be seen before the player is in it.
            var curtain = ui.Picture(ui.Content, null, Wide + 400, High + 400, Wide / 2, High / 2, Curtain);
            curtain.raycastTarget = true;
            float x = Wide / 2, y = High / 2;
            ui.Picture(ui.Content, mark, 150, 150, x, y - 230);
            ui.Label(ui.Content, WorldText.Get("title"), 76, x, y - 110);
            if (closedCode.Length == 0)
            {
                ui.Label(ui.Content, WorldText.Get("connect.entering"), 38, x, y + 20, 1400);
                if (!signingIn) ui.TextButton("back", ui.Content, 320, 92, x, y + 200, Slate, WorldText.Get("do.back"), 36, Exit);
                return "back";
            }
            ui.Label(ui.Content, WorldText.Describe(closedCode), 38, x, y + 20, 1500);
            bool signIn = closedCode is "SIGN_IN_REQUIRED" or "AUTH_REQUIRED";
            // What another try cannot change: only the way back.
            bool again = signIn || closedCode is not ("UPDATE_REQUIRED" or "NOT_AVAILABLE" or "WORLD_UNAVAILABLE" or "BANNED" or "REMOVED");
            if (again) ui.TextButton("retry", ui.Content, 360, 92, x + 200, y + 200, Orange, WorldText.Get(signIn ? "do.login" : "do.retry"), 36, Retry);
            ui.TextButton("back", ui.Content, 360, 92, again ? x - 200 : x, y + 200, Slate, WorldText.Get("do.back"), 36, Exit);
            return again ? "retry" : "back";
        }

        /// <summary>Another try after the session ended; the scene begins anew, as people and boards belonged to the last one.</summary>
        void Retry()
        {
            if (!placed) { if (closedCode is "SIGN_IN_REQUIRED" or "AUTH_REQUIRED") SignIn(closedCode); else Enter(); return; }
            WorldSession.Forget();
            switcher.SwitchScene(SceneSwitcher.WorldScene);
        }

        string BuildIntro()
        {
            var sheet = Sheet(1240, 620, Wide / 2, High / 2, WorldText.Get("intro.title"));
            for (int i = 0; i < 3; i++)
            {
                float y = 180 + i * 96;
                ui.Picture(sheet, i == 2 ? art.locked : art.check, 48, 48, 104, y);
                ui.Label(sheet, WorldText.Get("intro.body" + i), 34, 150, y, 1010, false, -1);
            }
            ui.TextButton("ok", sheet, 420, 100, 620, 520, Orange, WorldText.Get("intro.ok"), 40, AcceptIntro);
            return "ok";
        }

        string BuildMenu()
        {
            var sheet = Sheet(720, 640, Wide / 2, High / 2, WorldText.Get("menu.title"));
            ui.TextButton("close", sheet, 560, 96, 360, 172, Teal, WorldText.Get("do.back"), 36, Close);
            ui.TextButton("saver", sheet, 560, 96, 360, 284, Slate, WorldText.Get(SavesPower ? "menu.saver.on" : "menu.saver.off"), 36, ToggleSaver);
            ui.TextButton("blocks", sheet, 560, 96, 360, 396, Slate, WorldText.Get("menu.blocks"), 36, OpenBlocks);
            ui.TextButton("leave", sheet, 560, 96, 360, 526, Rose, WorldText.Get("menu.leave"), 36, Exit);
            return "close";
        }

        /// <summary>Names a page of the blocked has.</summary>
        const int BlocksAPage = 6;
        int blocksPage;

        string BuildBlocks()
        {
            var sheet = Sheet(960, 800, Wide / 2, High / 2, WorldText.Get("menu.blocks"));
            ui.TextButton("close", sheet, 320, 84, 480, 714, Slate, WorldText.Get("do.back"), 34, () => Open(HallPanel.Menu));
            if (blocked == null || blocked.Count == 0)
            {
                ui.Label(sheet, WorldText.Get(blocked == null ? "blocks.loading" : "blocks.none"), 34, 480, 360, 860);
                return "close";
            }
            int pages = (blocked.Count + BlocksAPage - 1) / BlocksAPage;
            blocksPage = Mathf.Clamp(blocksPage, 0, pages - 1);
            int row = 0;
            foreach (var player in blocked.Skip(blocksPage * BlocksAPage).Take(BlocksAPage))
            {
                float y = 158 + row * 86;
                ui.Avatar(sheet, row, player.Nickname, 64, 96, y, player.AvatarUrl);
                ui.Label(sheet, WorldText.Name(player.Nickname), 34, 146, y, 500, false, -1);
                string id = player.UserId;
                ui.TextButton("unblock:" + row, sheet, 220, 70, 790, y, Teal, WorldText.Get("blocks.undo"), 28, () => Block(id, false));
                row++;
            }
            if (pages == 1) return "close";
            ui.TextButton("former", sheet, 120, 84, 220, 714, Slate, "◀", 34, () => { blocksPage--; dirty = true; }, blocksPage > 0);
            ui.TextButton("next", sheet, 120, 84, 740, 714, Slate, "▶", 34, () => { blocksPage++; dirty = true; }, blocksPage < pages - 1);
            return "close";
        }

        // ---------------------------------------------------------------- what the server asks

        string BuildOffer()
        {
            var offer = Session.Offer;
            bool second = offer.What == Offer.Types.What.SecondSeat, together = !second && offer.WithUserId.Length > 0;
            string with = WorldText.NameOf(Session, offer.WithUserId);
            // Over everything, whatever the player is looking at.
            var sheet = Sheet(1280, 660, Wide / 2, High / 2, "");
            ui.Picture(sheet, art.ribbon, 1000, 120, 640, 70, second ? Violet : Orange);
            ui.Label(sheet, WorldText.Get(second ? "second.title" : "turn.title"), 58, 640, 62, 900);
            string body = second ? WorldText.Format("second.body", offer.CabinetId, with)
                : WorldText.Format("turn.body", offer.CabinetId) + (together ? "\n" + WorldText.Format("turn.together", offer.CabinetId, with) : "");
            ui.Label(sheet, body, 38, 640, 208, 1120);
            Countdown(sheet, 640, 372, 800);
            if (second || together)
            {
                ui.TextButton("accept", sheet, 480, 112, 900, 530, Orange, WorldText.Get("do.accept.two"), 40, () => Session.Answer(true));
                ui.TextButton("decline", sheet, 480, 112, 380, 530, Slate, WorldText.Get("do.decline"), 36, () => Session.Answer(false));
                return "accept";
            }
            ui.TextButton("decline", sheet, 300, 112, 210, 530, Slate, WorldText.Get("do.decline"), 34, () => Session.Answer(false));
            ui.TextButton("accept", sheet, 380, 112, 580, 530, Orange, WorldText.Get("do.accept"), 40, () => Session.Answer(true));
            ui.TextButton("open", sheet, 400, 112, 1000, 530, Teal, WorldText.Get("do.accept.open"), 34, () => Session.Answer(true, true));
            return "accept";
        }

        string BuildInvite()
        {
            var invite = Session.Invite;
            var sheet = Sheet(1120, 560, Wide / 2, High / 2, WorldText.Get("party.title"));
            Session.Players.TryGetValue(invite.FromUserId, out var from);
            ui.Avatar(sheet, 0, from?.Nickname, 110, 140, 186, from?.AvatarUrl);
            ui.Label(sheet, WorldText.Format("party.body", invite.CabinetId, WorldText.NameOf(Session, invite.FromUserId)), 36, 224, 186, 820, false, -1);
            Countdown(sheet, 560, 342, 700);
            ui.TextButton("decline", sheet, 420, 100, 320, 454, Slate, WorldText.Get("do.decline"), 36, () => Session.AnswerParty(false));
            ui.TextButton("accept", sheet, 420, 100, 800, 454, Orange, WorldText.Get("do.accept.two"), 38, () => Session.AnswerParty(true));
            return "accept";
        }

        // ---------------------------------------------------------------- cabinets

        /// <summary>What can be done about a cabinet now, in the order to offer it.</summary>
        List<(string Key, string Text, Color Color, System.Action Press)> ActionsAt(Cabinet cabinet)
        {
            var actions = new List<(string, string, Color, System.Action)>();
            uint id = cabinet.Id;
            bool isFree = cabinet.State == CabinetState.Idle && cabinet.Queue.Count == 0;
            if (Session.QueuedAt == id) actions.Add(("dequeue", "do.unqueue", Rose, () => Session.Dequeue()));
            else if (!Session.IsDraining)
            {
                if (isFree)
                {
                    actions.Add(("solo", "do.solo", Orange, () => Session.Sit(id, false)));
                    actions.Add(("open", "do.open", Teal, () => Session.Sit(id, true)));
                }
                else if (cabinet.State == CabinetState.Waiting2P && cabinet.Queue.Count == 0) actions.Add(("join", "do.join", Orange, () => Session.TakeSeat(id)));
                else actions.Add(("queue", "do.queue", Orange, () => Session.Enqueue(id)));
            }
            if (cabinet.Room != null && cabinet.Room.Members.Count > 0) actions.Add(("watch", "do.watch", Violet, () => WatchCabinet((int)id)));
            return actions;
        }

        string BuildCabinet()
        {
            var cabinet = Session.Cabinet((uint)Cabinet);
            const float width = 760, height = 900;
            // To the side, so that the cabinet itself stays in view.
            var sheet = Sheet(width, height, Wide - 48 - width / 2, High / 2 + 40, "", false);
            ui.Label(sheet, WorldText.CabinetName(cabinet.Id), 50, 56, 66, 320, false, -1);
            ui.Picture(sheet, art.plate, 330, 64, width - 210, 64, HallBoards.ColorOf(cabinet.State, Session.IsDraining));
            ui.Label(sheet, WorldText.State(cabinet, Session.IsDraining), 28, width - 210, 61, 290, true);

            Heading(sheet, "panel.now", 138);
            var members = cabinet.Room?.Members;
            if (members == null || members.Count == 0) ui.Label(sheet, WorldText.Get("panel.nobody"), 30, 56, 196, 640, false, -1).color = Slate;
            else
                for (int i = 0; i < members.Count; i++)
                {
                    float x = 56 + i * 330;
                    ui.Avatar(sheet, members[i].Seat == Remote.Proto.Seat._2P ? 1 : 0, WorldText.NameOf(Session, members[i]), 64, x + 32, 200, Session.IsBlocked(members[i].UserId) ? null : members[i].AvatarUrl);
                    ui.Label(sheet, WorldText.NameOf(Session, members[i]), 30, x + 76, 200, 236, false, -1);
                }
            Heading(sheet, "panel.song", 268);
            string title = cabinet.Room?.Song?.Title ?? "";
            ui.Label(sheet, title.Length > 0 ? title : WorldText.Get("panel.nosong"), 32, 56, 324, 640, false, -1).color = title.Length > 0 ? Color.white : Slate;
            if (cabinet.SongsThisTurn > 0)
                ui.Label(sheet, cabinet.SongsPerTurn > 0 ? WorldText.Format("panel.turn", cabinet.SongsThisTurn, cabinet.SongsPerTurn) : WorldText.Format("panel.turn.free", cabinet.SongsThisTurn), 26, 704, 268, 300, false, 1).color = Gold;

            Heading(sheet, "panel.queue", 392);
            if (cabinet.Queue.Count == 0) ui.Label(sheet, WorldText.Get("panel.queue.none"), 30, 56, 448, 640, false, -1).color = Slate;
            const int most = 3;
            for (int i = 0; i < cabinet.Queue.Count && i < most; i++)
            {
                var entry = cabinet.Queue[i];
                bool mine = entry.UserIds.Contains(Session.MyUserId);
                var name = ui.Label(sheet, (i + 1) + ".  " + WorldText.Names(Session, entry) + (entry.Away ? " " + WorldText.Get("seat.away") : ""), 30, 56, 448 + i * 44, 640, false, -1);
                if (mine) name.color = Gold;
            }
            if (Session.QueuedAt == Cabinet)
                ui.Label(sheet, Session.Ahead == 0 ? WorldText.Get("panel.ahead.none") : WorldText.Format("panel.ahead", Session.Ahead), 30, 704, 392, 380, false, 1).color = Gold;
            else if (cabinet.Queue.Count > most) ui.Label(sheet, WorldText.Format("panel.queue.more", cabinet.Queue.Count - most), 26, 704, 392, 300, false, 1).color = Slate;

            var actions = ActionsAt(cabinet);
            float y = height - 72 - actions.Count * 92;
            string first = "close";
            foreach (var (key, text, color, press) in actions)
            {
                if (first == "close") first = key;
                ui.TextButton(key, sheet, 640, 84, width / 2, y, color, WorldText.Get(text), 34, press);
                y += 92;
            }
            ui.TextButton("close", sheet, 640, 76, width / 2, y, Slate, WorldText.Get("do.close"), 30, Close);
            return first;
        }

        void Heading(Transform sheet, string key, float y) => ui.Label(sheet, WorldText.Get(key), 26, 56, y, 420, false, -1).color = Orange;

        string BuildList()
        {
            var sheet = Sheet(1560, 700, Wide / 2, High / 2, WorldText.Get("list.title"));
            string preferred = "";
            for (int i = 1; i <= HallPlan.Cabinets; i++)
            {
                int id = i;
                // A hall may have fewer.
                if (Session.Cabinet((uint)i) is not { } cabinet) continue;
                float x = 210 + (i - 1) * 380;
                bool isFree = cabinet.State == CabinetState.Idle && cabinet.Queue.Count == 0;
                if (isFree && !Session.IsDraining && preferred.Length == 0) preferred = "cabinet:" + i;
                var plate = ui.Button("cabinet:" + i, sheet, 356, 380, x, 320, Paper, () => Go(id));
                ui.Picture(plate, art.plate, 316, 60, 178, 50, HallBoards.ColorOf(cabinet.State, Session.IsDraining));
                ui.Label(plate, WorldText.State(cabinet, Session.IsDraining), 27, 178, 47, 286, true);
                ui.Label(plate, WorldText.CabinetName(cabinet.Id), 46, 178, 122, 316, true);
                var members = cabinet.Room?.Members;
                for (int seat = 0; members != null && seat < members.Count; seat++)
                    ui.Label(plate, WorldText.NameOf(Session, members[seat]), 28, 178, 184 + seat * 38, 316, true);
                if (isFree) ui.Label(plate, WorldText.Get("board.free"), 32, 178, 200, 316, true).color = new Color(0.05f, 0.45f, 0.4f);
                string title = cabinet.Room?.Song?.Title ?? "";
                if (title.Length > 0) ui.Label(plate, "♪ " + title, 26, 178, 272, 316, true);
                ui.Label(plate, WorldText.Format("list.queue", cabinet.Queue.Count), 28, 178, 326, 316, true).color = cabinet.Queue.Count > 0 ? new Color(0.72f, 0.2f, 0.2f) : new Color(0.4f, 0.4f, 0.46f);
            }
            ui.TextButton("close", sheet, 320, 80, 780, 592, Slate, WorldText.Get("do.close"), 32, Close);
            if (HasKeys) ui.Label(sheet, WorldText.Get("list.hint"), 25, 780, 658, 1400).color = Slate;
            return preferred.Length > 0 ? preferred : ui.Controls[0].Key;
        }

        // ---------------------------------------------------------------- watching

        static readonly string[] Views = { "watch.behind", "watch.side", "watch.screen", "watch.full" };

        string BuildWatch()
        {
            var cabinet = Session.Cabinet((uint)Cabinet);
            float y = High - 78;
            ui.Picture(ui.Content, null, Wide + 400, 156, Wide / 2, y, Shade).raycastTarget = true;
            var actions = ActionsAt(cabinet).Where(action => action.Key != "watch").ToList();
            float width = 250, x = Wide / 2 - (Views.Length + actions.Count) * (width + 14) / 2;
            for (int i = 0; i < Views.Length; i++, x += width + 14)
            {
                int index = i;
                ui.TextButton("view:" + i, ui.Content, width, 80, x, y - 12, i == view ? Gold : Slate, WorldText.Get(Views[i]), 30, () => SetView(index));
            }
            foreach (var (key, text, color, press) in actions)
            {
                ui.TextButton(key, ui.Content, width, 80, x, y - 12, color, WorldText.Get(text), 28, press);
                x += width + 14;
            }
            ui.TextButton("leave", ui.Content, width, 80, x, y - 12, Paper, WorldText.Get("watch.leave"), 28, Close);
            if (HasKeys) ui.Label(ui.Content, WorldText.Get("watch.hint"), 23, Wide / 2, High - 22, Wide - 80).color = Slate;
            if (cabinet.State != CabinetState.Playing) ui.Label(ui.Content, WorldText.Get("watch.between"), 30, Wide / 2, High - 186, Wide - 200);
            return "view:0";
        }

        // ---------------------------------------------------------------- the others

        string BuildPerson()
        {
            var player = Session.Players[person];
            // Lining up together is for the cabinet one queues for, or stands at.
            int at = Session.QueuedAt != 0 ? Session.QueuedAt : Near;
            bool party = at != 0 && player.CabinetId == 0 && !Session.IsDraining;
            float height = party ? 640 : 530;
            var sheet = Sheet(720, height, Wide / 2, High / 2, "");
            ui.Avatar(sheet, 0, player.Nickname, 96, 104, 88, player.AvatarUrl);
            ui.Label(sheet, WorldText.Name(player.Nickname), 42, 172, 88, 490, false, -1);
            float y = 206;
            if (party)
            {
                ui.TextButton("party", sheet, 600, 92, 360, y, Orange, WorldText.Format("person.party", at), 34, () => { string id = person; Say(WorldText.Format("party.sent", WorldText.NameOf(Session, id))); Session.Enqueue((uint)at, id); Close(); });
                y += 108;
            }
            ui.TextButton("block", sheet, 600, 92, 360, y, Rose, WorldText.Get("person.block"), 34, () => Open(HallPanel.Block));
            ui.TextButton("report", sheet, 600, 92, 360, y + 108, Slate, WorldText.Get("person.report"), 34, () => Open(HallPanel.Report));
            ui.TextButton("close", sheet, 600, 84, 360, y + 216, Paper, WorldText.Get("do.close"), 32, Close);
            return "close";
        }

        string BuildBlock()
        {
            var sheet = Sheet(1120, 420, Wide / 2, High / 2, WorldText.Get("person.block"));
            ui.Label(sheet, WorldText.Format("person.block.sure", WorldText.NameOf(Session, person)), 34, 560, 184, 1000);
            ui.TextButton("no", sheet, 420, 96, 320, 318, Slate, WorldText.Get("do.back"), 34, () => Open(HallPanel.Person));
            ui.TextButton("yes", sheet, 420, 96, 800, 318, Rose, WorldText.Get("person.block"), 34, () => Block(person, true));
            return "no";
        }

        static readonly (string Key, string Reason)[] Reasons =
        {
            ("report.behavior", WorldModeration.Behavior), ("report.name", WorldModeration.Name), ("report.appearance", WorldModeration.Appearance),
            ("report.cheating", WorldModeration.Cheating), ("report.other", WorldModeration.Other),
        };

        string BuildReport()
        {
            var sheet = Sheet(760, 820, Wide / 2, High / 2, WorldText.Format("report.title", WorldText.NameOf(Session, person)));
            for (int i = 0; i < Reasons.Length; i++)
            {
                string reason = Reasons[i].Reason;
                ui.TextButton(reason, sheet, 620, 88, 380, 168 + i * 102, Violet, WorldText.Get(Reasons[i].Key), 34, () => Report(person, reason));
            }
            ui.TextButton("back", sheet, 620, 84, 380, 710, Slate, WorldText.Get("do.back"), 32, () => Open(HallPanel.Person));
            return "back";
        }

        /// <summary>The six emotes round a wheel, the first at the top.</summary>
        string BuildEmotes()
        {
            float x = Wide / 2, y = High / 2;
            ui.Picture(ui.Content, art.disc, 760, 760, x, y, new Color(0.1f, 0.06f, 0.2f, 0.72f));
            ui.Label(ui.Content, WorldText.Get("emote.title"), 40, x, y);
            for (int i = 0; i < 6; i++)
            {
                int id = i + 1;
                float turn = i * 60 * Mathf.Deg2Rad;
                var plate = ui.Button("emote:" + id, ui.Content, 270, 108, x + Mathf.Sin(turn) * 330, y - Mathf.Cos(turn) * 262, MultiArt.SlotColor(i), () => ShowEmote(id));
                ui.Label(plate, WorldText.Get("emote." + id), 34, 135, 51, 236, true);
            }
            return "emote:1";
        }
    }
}
