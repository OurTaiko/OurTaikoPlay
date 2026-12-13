using System;
using System.Collections.Generic;
using OurTaiko.Multi;
using UnityEngine;

namespace OurTaiko
{
    /// <remarks>
    /// Song select in a マルチ演奏 room (SceneSwitcher.MultiPick). The room's round is spent here: the
    /// players pick their songs on the wheel, the room draws one (the wheel becomes the players'
    /// picks and rolls to the one drawn), and the drawn song's courses open here for each player
    /// to take one, with the play options beside them as always.
    ///
    ///  - A don on a song sends it to the room at once (PickForRoom): its courses do not open, so
    ///    there are no play options to change for a song that may not be the one drawn. ランダム
    ///    leaves the song to the room (おまかせ). Either way the player then waits (RoomWaiting):
    ///    nothing more is taken, and the room's overlay says the pick is in (MultiDirector).
    ///  - Until the room draws, a ka takes the pick back (UnpickForRoom): the wheel is the player's
    ///    again, where they left it, and the next don picks anew.
    ///  - ShowRoomDraw puts every member's pick on the wheel, a board each, and rolls it by its
    ///    own sliding to the pick the room drew (the room has drawn already: the roll tells it).
    ///  - ShowRoomSong puts the drawn song alone on the wheel with its courses open (RoomCourse);
    ///    deciding there takes the course and says the player is ready.
    ///  - Every way out of the screen is the way out of the room, asked twice (MultiDirector.AskLeave).
    /// </remarks>
    public sealed partial class SongSelectManager
    {
        /// <summary>The player's choice is with the room: the song they picked, or the course they took.</summary>
        public bool RoomWaiting { get; private set; }
        /// <summary>The wheel is the room's drawn song alone, its courses open.</summary>
        public bool RoomCourse { get; private set; }

        /// <summary>
        /// A member's pick, on its board in the draw: whose it is, and the song (null: left to
        /// chance, or a song this game cannot name, with Label to say which).
        /// </summary>
        public sealed class RoomPick
        {
            public string UserId = "", Nickname = "", AvatarUrl = "", Label = "";
            public int Slot;
            public SongDefinition Song;
        }

        /// <summary>The wheel is the members' picks; it rolls to the one the room drew, then rests.</summary>
        public bool RoomDraw { get; private set; }
        /// <summary>The roll has come to rest on the pick the room drew.</summary>
        public bool RoomDrawSettled => RoomDraw && rollDone >= rollSteps;
        /// <summary>How long the roll takes; RollBoards below is the fewest boards that pass.</summary>
        public const double RollMs = 2600;
        const int RollBoards = 10;
        int rollSteps, rollDone;
        double rollStart;
        SongDefinition rollReveal;

        /// <summary>
        /// The pick has been taken back and the room has not said so yet: what the room still says
        /// of it is not a pick to wait on (MultiDirector). Not for longer than UnpickSeconds: a
        /// room that keeps the pick is believed.
        /// </summary>
        public bool RoomUnpicking => unpickedAt >= 0 && Time.realtimeSinceStartupAsDouble - unpickedAt < UnpickSeconds;
        public const double UnpickSeconds = 5;
        double unpickedAt = -1;

        /// <summary>The player's song pick is with the room and can still be taken back: the room has not drawn.</summary>
        public bool CanUnpickForRoom
            => Switcher.MultiPick && RoomWaiting && !RoomCourse && !RoomDraw && Phase == State.Browsing && !Switcher.IsInputBlocked
                && MultiSession.Room != null && MultiSession.Room.Phase == Multi.Proto.Phase.SongSelect;

        /// <summary>Takes the song pick back from the room; the wheel takes the player's keys again.</summary>
        public bool UnpickForRoom()
        {
            if (!CanUnpickForRoom) return false;
            MultiSession.UnpickSong();
            RoomWaiting = false;
            unpickedAt = Time.realtimeSinceStartupAsDouble;
            Play(Sound.Ka);
            return true;
        }

        /// <summary>The room says the player has no pick: nothing is on its way any more.</summary>
        public void RoomUnpicked() => unpickedAt = -1;

        void ResetRoom()
        {
            RoomWaiting = RoomCourse = RoomDraw = false;
            unpickedAt = -1;
            rollSteps = rollDone = 0;
            rollReveal = null;
        }

        /// <summary>
        /// The room has drawn: the wheel becomes the picks, a board each in the members' order, and
        /// rolls from the first to `winner`, fast at first and slowing to rest as a thrown wheel
        /// does.
        /// </summary>
        /// <param name="reveal">
        /// The song drawn when it was nobody's pick (all left it to chance); the board the roll
        /// rests on then turns into it.
        /// </param>
        public void ShowRoomDraw(IReadOnlyList<RoomPick> picks, int winner, SongDefinition reveal)
        {
            if (picks.Count == 0) return;
            if (Phase != State.Browsing) ExitCourseSelect();
            ClearSearchState();
            IsDrawing = false;
            RoomWaiting = true;
            RoomCourse = false;
            RoomDraw = true;
            folders = Array.Empty<SongFolder>();
            parents = Array.Empty<int>();
            open.Clear();
            items.Clear();
            foreach (var pick in picks)
            {
                var item = pick.Song != null ? SongItem(pick.Song, -1) : new WheelItem { Kind = ItemKind.Random };
                item.Pick = pick;
                items.Add(item);
            }
            Focused = 0;
            winner = Mathf.Clamp(winner, 0, items.Count - 1);
            // Whole turns of the wheel, then on to the winner; a single pick has nowhere to roll.
            rollSteps = items.Count < 2 ? 0 : (RollBoards + items.Count - 1) / items.Count * items.Count + winner;
            rollDone = 0;
            rollStart = -1;
            rollReveal = reveal;
            WheelRebuilt?.Invoke();
            if (rollSteps == 0) SettleDraw();
        }

        /// <summary>Each frame of the roll: the boards that should have passed by now do, one slide each.</summary>
        void TickDraw(double nowMs)
        {
            if (rollDone >= rollSteps) return;
            if (rollStart < 0) rollStart = nowMs;
            double u = Math.Min(1, (nowMs - rollStart) / RollMs);
            int due = u >= 1 ? rollSteps : (int)Math.Floor(rollSteps * (1 - (1 - u) * (1 - u) * (1 - u)));
            if (due <= rollDone) return;
            // One board a frame keeps every slide seen; a slow frame catches up over the next ones.
            rollDone++;
            Play(Sound.Ka);
            Navigate(1);
            if (rollDone >= rollSteps) SettleDraw();
        }

        /// <summary>
        /// The roll has come to rest: the don, and the board it rests on turns into the revealed
        /// song when that was nobody's pick, keeping whose board it is.
        /// </summary>
        void SettleDraw()
        {
            Play(Sound.Don);
            if (rollReveal == null || items[Focused].Song == rollReveal) return;
            var pick = items[Focused].Pick;
            items[Focused] = SongItem(rollReveal, -1);
            items[Focused].Pick = pick;
            WheelRebuilt?.Invoke();
        }

        /// <summary>
        /// Waits for the room without sending anything: the room already has this player's choice
        /// (a reconnect, a screen opened late).
        /// </summary>
        public void HoldForRoom() => RoomWaiting = true;

        /// <summary>
        /// The focused song is the player's pick for the room's draw, with the course they last
        /// chose as their wish for it; the course itself is taken once the song is drawn.
        /// </summary>
        void PickForRoom()
        {
            if (MultiDirector.Pick(FocusedSong, MultiDirector.PreferredCourse())) { RoomWaiting = true; unpickedAt = -1; return; }
            MultiDirector.Ensure().Toast(MultiText.Get("pick.notShareable"));
        }

        /// <summary>The course decided on for the room's drawn song goes to the room.</summary>
        void DecideForRoom(SongInfo info)
        {
            if (!RoomCourse) return;
            MultiSession.PickCourse(info.Course(cursors[0].Selected).Course);
            MultiSession.SetReady(true);
            RoomWaiting = true;
        }

        /// <summary>ランダム in a room: any song, on the course the player last chose.</summary>
        void LeaveToChance()
        {
            MultiSession.PickSong("", "", MultiDirector.PreferredCourse());
            RoomWaiting = true;
            unpickedAt = -1;
        }

        /// <summary>
        /// The room has drawn its song: it alone is on the wheel, with its courses open on the one
        /// the room gave this player. The folders come back with the next visit (Load).
        /// </summary>
        public void ShowRoomSong(SongDefinition song, string course)
        {
            if (Phase != State.Browsing) ExitCourseSelect();
            ClearSearchState();
            IsDrawing = false;
            RoomWaiting = false;
            RoomDraw = false;
            RoomCourse = true;
            folders = Array.Empty<SongFolder>();
            parents = Array.Empty<int>();
            open.Clear();
            items.Clear();
            items.Add(SongItem(song, -1));
            Focused = 0;
            WheelRebuilt?.Invoke();
            int difficulty = MultiDirector.DifficultyOf(course);
            if (difficulty >= 0) Switcher.LastDifficulty[0] = difficulty;
            EnterCourseSelect();
        }
    }
}
