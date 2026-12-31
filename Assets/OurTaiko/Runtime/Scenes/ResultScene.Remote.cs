using System;
using System.Collections.Generic;
using System.Linq;
using OurTaiko.Multi;
using OurTaiko.Online;
using OurTaiko.Remote;
using OurTaiko.Remote.Proto;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <remarks>
    /// The result of a song played with a remote partner (SceneSwitcher.RemoteOutcome): both players' numbers one
    /// under the other, 1P above and 2P below on either machine, the same thing in the same column. The partner's
    /// row has numbers only once their own game has reported them; until then, and when it never will, it says so
    /// (RemoteFlow.RowOf). Nobody is named the winner.
    ///
    /// From here the player asks for another song, looks at their own result as after any play (the screen
    /// underneath, which leads back here), or leaves the room; without a room any more, looks for another partner or
    /// goes back to Entry. At a cabinet of the hall another song is there to ask for while the turn lasts, and the way
    /// out leads to the hall. When both have asked for another song RemoteDirector takes them on.
    /// </remarks>
    public sealed partial class ResultScene
    {
        static readonly float[] RowY = { 330, 610 };
        const float RowDonX = 178, RowDonScale = 0.62f, RowPlateX = 474;
        static readonly Color[] RowColor = { new Color(0.86f, 0.3f, 0.22f, 0.9f), new Color(0.16f, 0.52f, 0.68f, 0.9f) };

        RemoteOutcome outcome;
        RectTransform remoteLayer, remotePlates;
        PlateUi remoteUi;
        string remoteDrawn;
        /// <summary>What the player was about to do when they were asked how the chart was.</summary>
        Action remoteNext;

        /// <summary>The two results are up; false while the own one is looked at, and after any other play.</summary>
        public bool RemoteShown => remoteLayer != null && remoteLayer.gameObject.activeSelf;
        public IReadOnlyList<PlateUi.Control> RemoteControls => remoteUi.Controls;
        public string RemoteAllText => remoteUi?.AllText ?? "";
        RectTransform RatingLayer => remoteLayer != null ? remoteLayer : stage;

        /// <summary>The room this was played in; null once another was opened, and for a play without one (RemoteTrial).</summary>
        RemoteSession RemoteRoom => RemoteSession.Current is { } session && (session.Match == null || session.Match == outcome.Match) ? session : null;
        string RemoteClosed => RemoteRoom == null ? "" : RemoteRoom.Status == RemoteStatus.Closed ? RemoteRoom.ClosedCode : null;

        void BuildRemote()
        {
            outcome = switcher.RemoteOutcome;
            if (outcome == null) return;
            var layout = (RectTransform)Chara.DonStage.LayoutOf(stage) ?? stage;
            remoteLayer = SkinUi.Rect("RemoteResult", layout, 1920, 1080);
            remoteLayer.TopLeft(0, 0);
            // It covers the own result whole, also where a screen that is not 16:9 shows more of it.
            var cover = SkinUi.Image("Cover", remoteLayer, null, 4000, 4000);
            cover.rectTransform.Center(960, 540);
            cover.color = new Color(0.05f, 0.05f, 0.12f);
            cover.raycastTarget = true;
            var art = RemoteArt.Load();
            SkinUi.Image("Background", remoteLayer, art.background, 1920, 1080).rectTransform.Center(960, 540);
            var ui = SkinUi.Rect("Rows", remoteLayer, 1920, 1080);
            ui.TopLeft(0, 0);
            remotePlates = SkinUi.Rect("Plates", remoteLayer, 1920, 1080);
            remotePlates.TopLeft(0, 0);
            for (int seat = 0; seat < 2; seat++)
            {
                var player = outcome.Match.Seats[seat];
                RemotePlayers.Don(remotePlates, seat, seat == outcome.Match.LocalSeat, player.Don, RowDonX, RowY[seat] + 86, RowDonScale);
                RemotePlayers.Plate(remotePlates, seat, player.Player, RowPlateX, RowY[seat] - 74);
            }
            remoteUi = new PlateUi(ui, MultiArt.Load(), key => { if (remoteUi.Focus(key)) PressRemote(); });
            sfx.PrepareAudioEffects(remoteUi.Art.ka);
            DrawRemote();
        }

        /// <summary>Each frame: drawn again when what it says has changed, and the player's keys while it is up.</summary>
        void UpdateRemote()
        {
            if (outcome == null) return;
            if (RemoteState() != remoteDrawn) DrawRemote();
            if (!RemoteShown || IsLeaving || switcher.IsInputBlocked) return;
            if (Rating != null && Rating.IsOpen) HandleRatingInput();
            else PlateUi.ReadKeys(BackRemote, PressRemote, row => Move(remoteUi.MoveRow(row)), delta => Move(remoteUi.Move(delta)));
            void Move(bool moved) { if (moved) sfx.PlayAudioOneShot(remoteUi.Art.ka); }
        }

        /// <summary>Everything the drawing depends on, in one line.</summary>
        string RemoteState()
        {
            var room = RemoteRoom;
            return string.Join("/", RowOfPartner(), RemoteClosed, room?.Phase, room?.Me?.Again, room?.Partner?.Again, room?.IsChooser, room?.IsLeaving,
                RemoteDirector.Instance?.Draining, switcher.CabinetTurn?.MayPlayAgain, L10n.Language);
        }

        RemoteRow RowOfPartner() => RemoteFlow.RowOf(outcome.PartnerState, outcome.Partner != null, RemoteClosed);

        void DrawRemote()
        {
            remoteDrawn = RemoteState();
            var ui = remoteUi;
            ui.Begin();
            ui.Picture(ui.Content, RemoteArt.Load().mark, 104, 104, 92, 76);
            ui.Label(ui.Content, RemoteText.Get("result.title"), 58, 160, 74, 0, false, -1);
            ui.Label(ui.Content, Result.Title, 44, 1860, 74, 1000, false, 1);
            for (int seat = 0; seat < 2; seat++) DrawRow(seat);
            string preferred = DrawRemoteEnd();
            if (!Application.isMobilePlatform || InputManager.HardwareKeyboardConnected) ui.Label(ui.Content, RemoteText.Get("hint"), 28, 960, 1048);
            ui.Settle(RemoteClosed == null ? "room" : "over", preferred);
        }

        /// <summary>One player's row: nameplate, course and crown, the score, then the counts, each in its column.</summary>
        void DrawRow(int seat)
        {
            var ui = remoteUi;
            var content = ui.Content;
            float y = RowY[seat];
            bool own = seat == outcome.Match.LocalSeat;
            ui.Picture(content, ui.Art.panel, 1800, 250, 960, y);
            ui.Picture(content, ui.Art.bar, 1764, 214, 960, y, RowColor[seat]);
            var played = outcome.Match.Seats[seat];
            ui.CourseIcon(content, played.Course, LevelOf(played), 64, RowPlateX - 10, y + 66);

            var stats = own ? RemoteOutcome.StatsOf(outcome.Own) : outcome.Partner;
            var row = RowOfPartner();
            if (stats == null)
            {
                ui.Label(content, RemoteText.Get(row switch
                {
                    RemoteRow.Left => "result.left", RemoteRow.Lost => "result.lost", RemoteRow.Reconnecting => "state.reconnecting", _ => "result.waiting",
                }), 46, 1170, y - 3, 1080);
                return;
            }
            var crown = stats.Crown switch
            {
                Crown.DonderfulCombo => ui.Art.crownDonderful, Crown.FullCombo => ui.Art.crownFullCombo, Crown.Clear => ui.Art.crownClear, _ => null,
            };
            if (crown != null) ui.Picture(content, crown, 110, 110, 742, y);
            else ui.Label(content, RemoteText.Get("result.notCleared"), 28, 742, y, 116);
            ui.Label(content, PlateUi.Number(stats.Score), 74, 1120, y - 6, 306, false, 1);
            Count(ui.Art.judgeGood, stats.Good, 1290, y - 56);
            Count(ui.Art.judgeOk, stats.Ok, 1290, y);
            Count(ui.Art.judgeBad, stats.Bad, 1290, y + 56);
            Count(ui.Art.labelMaxCombo, stats.MaxCombo, 1640, y - 34);
            Count(ui.Art.labelDrumroll, stats.Rolls, 1640, y + 34);
        }

        /// <summary>A label ending at x and its number in the column beside it.</summary>
        void Count(Sprite label, int count, float x, float y)
        {
            const float height = 40;
            var content = remoteUi.Content;
            if (label != null)
            {
                float width = Math.Min(240, height * label.rect.width / label.rect.height);
                remoteUi.Picture(content, label, width, width * label.rect.height / label.rect.width, x - width / 2, y);
            }
            remoteUi.Label(content, PlateUi.Number(count), 40, x + 150, y - 2, 140, false, 1);
        }

        /// <summary>The stars of the course a seat played; 0 when the song does not say.</summary>
        int LevelOf(RemoteSeat seat)
        {
            var online = OnlineManager.Instance;
            var chart = online != null ? online.ChartOf(switcher.Request?.Song) : null;
            return chart?.Blocks.FirstOrDefault(block => block.Course == seat.Course && block.Side == seat.Side)?.Level ?? 0;
        }

        /// <summary>What comes after the song: the line under the rows and the plates.</summary>
        /// <returns>The control the focus starts on.</returns>
        string DrawRemoteEnd()
        {
            var ui = remoteUi;
            var content = ui.Content;
            var room = RemoteRoom;
            string closed = RemoteClosed;
            string Say(string key) => RemoteText.Get(key);
            void Line(string text, string more)
            {
                ui.Label(content, text, 36, 960, 792, 1700);
                ui.Label(content, more, 28, 960, 842, 1700).color = PlateUi.Gold;
            }
            if (closed != null)
            {
                // A play without a room (RemoteTrial) has nobody to say goodbye to.
                Line(room == null ? Say("greet.thanks") : RemoteText.Describe(closed), room == null ? "" : Say("result.saved"));
                bool atCabinet = switcher.CabinetTurn != null;
                if (!atCabinet) ui.TextButton("find", content, 440, 104, 480, 940, PlateUi.Orange, Say("over.find"), 40, () => GoRemote(FindRemote));
                ui.TextButton("details", content, 440, 104, 960, 940, PlateUi.Teal, Say("result.details"), 38, ShowOwnResult);
                ui.TextButton("exit", content, 440, 104, 1440, 940, PlateUi.Slate, Say("over.exit"), 38, () => GoRemote(ExitRemote));
                return atCabinet ? "exit" : "find";
            }
            bool over = room.Phase == Phase.Result, mine = room.Me?.Again ?? false, theirs = room.Partner?.Again ?? false;
            bool draining = RemoteDirector.Instance != null && RemoteDirector.Instance.Draining, turnOver = switcher.CabinetTurn is { MayPlayAgain: false };
            Line(Say(turnOver ? "greet.thanks" : mine ? "again.waiting" : theirs ? "again.partner" : "greet.thanks"),
                turnOver ? Say("cabinet.nextPlayer") : draining ? Say("notice.draining") : over ? Say(room.IsChooser ? "again.nextYours" : "again.nextTheirs") : "");
            if (!turnOver) ui.TextButton("again", content, 440, 104, 480, 940, mine ? PlateUi.Slate : PlateUi.Orange, Say(mine ? "again.cancel" : "again"), 42,
                () => { if (mine) room.Again(false); else GoRemote(() => room.Again(true)); }, over && !room.IsLeaving && (mine || !draining));
            ui.TextButton("details", content, 440, 104, 960, 940, PlateUi.Teal, Say("result.details"), 38, ShowOwnResult);
            ui.TextButton("leave", content, 440, 104, 1440, 940, PlateUi.Rose, Say("leave"), 38, LeaveRemote);
            return !over ? "details" : turnOver ? "leave" : "again";
        }

        // ---------------------------------------------------------------- what the plates do

        public void PressRemote()
        {
            if (!RemoteShown || IsLeaving || switcher.IsInputBlocked || Rating != null && Rating.IsOpen || remoteUi.Focused == null) return;
            sfx.PlayAudioOneShot(don);
            remoteUi.Focused.Press?.Invoke();
        }

        /// <summary>For tests: the plate of a key, as if tapped.</summary>
        public void PressRemote(string key) { if (remoteUi.Focus(key)) PressRemote(); }

        void BackRemote()
        {
            sfx.PlayAudioOneShot(remoteUi.Art.ka);
            if (RemoteClosed == null) LeaveRemote();
            else GoRemote(ExitRemote);
        }

        /// <summary>The own result as after any play; its way out leads back here.</summary>
        void ShowOwnResult() => remoteLayer.gameObject.SetActive(false);

        bool LeaveToRemote()
        {
            if (outcome == null || RemoteShown) return false;
            loop.StopAudio();
            remoteLayer.gameObject.SetActive(true);
            return true;
        }

        /// <summary>Goes on to `next`, once the player has said how the chart was when that is still to be asked.</summary>
        void GoRemote(Action next)
        {
            remoteNext = next;
            if (!AskRating()) GoOnRemote();
        }

        /// <returns>False when nothing was waiting.</returns>
        bool GoOnRemote()
        {
            var next = remoteNext;
            remoteNext = null;
            next?.Invoke();
            return next != null;
        }

        /// <summary>Leaves the room (AskLeave) and goes back to where the mode was picked, or to the hall.</summary>
        void LeaveRemote()
        {
            if (RemoteDirector.Ensure().AskLeave()) GoRemote(ExitRemote);
        }

        void ExitRemote()
        {
            IsLeaving = true;
            if (switcher.CabinetTurn != null) { switcher.LeaveCabinet(); return; }
            RemoteSession.Forget();
            switcher.SwitchScene(SceneSwitcher.OnlineModesScene);
        }

        void FindRemote()
        {
            IsLeaving = true;
            RemoteSession.Forget();
            RemoteDirector.Ensure().FindAgain = true;
            switcher.SwitchScene(SceneSwitcher.RemoteRoomScene);
        }
    }
}
