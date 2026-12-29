using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using State = OurTaiko.SongSelectManager.State;
using ItemKind = OurTaiko.SongSelectManager.ItemKind;
using WheelItem = OurTaiko.SongSelectManager.WheelItem;

namespace OurTaiko
{
    /// <remarks>Song select: drawing the wheel, its boards, the course panel and the overlays each frame.</remarks>
    public sealed partial class SongSelectScene
    {
        // ---------------------------------------------------------------- drawing

        /// <summary>
        /// The background strip a genre wears.
        /// The genre strips stop at 9 while the boards go to 12: the deep blue board 10 (Fanmade's
        /// folder) wears the blue strip 1, any other past the end the last strip.
        /// </summary>
        public static int BackgroundFrame(int genre, int strips) =>
            genre < strips ? Math.Max(0, genre) : genre == 10 && strips > 1 ? 1 : strips - 1;

        Sprite GenreStrip(int genre)
        {
            int index = BackgroundFrame(genre, genreBackgrounds.Length);
            if (genreBackgrounds[index] == null)
                genreBackgrounds[index] = genreBinder.LoadSprite(GenreFolder + index);
            return genreBackgrounds[index];
        }

        void DrawBackground(double now)
        {
            // navigator background: 2880-px genre strip, 1920 px per 15 s; the new genre fades in over 200 ms.
            float move = (float)(now % BackgroundLoopMs / BackgroundLoopMs * 1920);
            float change = (float)Clamp01((now - genreChangedAt) / GenreFadeMs);
            var previous = GenreStrip(previousGenre);
            var current = GenreStrip(currentGenre);
            for (int i = 0; i < 2; i++)
            {
                backgroundTiles[i].sprite = previous;
                backgroundTiles[i + 2].sprite = current;
                backgroundTiles[i + 2].Alpha(change);
                backgroundTiles[i].rectTransform.anchoredPosition = backgroundPositions[i] + Vector2.left * move;
                backgroundTiles[i + 2].rectTransform.anchoredPosition = backgroundPositions[i + 2] + Vector2.left * move;
            }
        }

        /// <summary>Moves a board along its slide and works out how far its select_on / select_off has it open.</summary>
        void AdvanceBoard(Board board, bool focused, double now)
        {
            if (board.MoveStart >= 0)
            {
                double p = SkinUi.CubicOut((now - board.MoveStart) / board.MoveDuration);
                board.Position = board.MoveFrom + (board.MoveTo - board.MoveFrom) * p;
                board.Cross = board.CrossFrom + (board.CrossTo - board.CrossFrom) * p;
                if (now - board.MoveStart >= board.MoveDuration) board.MoveStart = -1;
            }
            var clip = ClipOf(board);
            board.Frame = BoardFrame(board, clip, focused, now);
            board.Open = OpenAmount(clip, board.Frame);
        }

        LumenClip ClipOf(Board board) => board.Kind == ItemKind.Song ? songBoard : folderClip;
        double CloseMsOf(Board board) => board.Kind == ItemKind.Song ? CloseMs : FolderCloseMs;

        /// <summary>How far the clip's board centre has grown from its closed sy at a frame (-1: closed).</summary>
        public static double OpenAmount(LumenClip clip, double frame)
            => frame < 0 ? 0 : Clamp01((clip.Get("instance_board_center", frame, "sy", 0.2168) - 0.2168) / (1 - 0.2168));

        /// <summary>
        /// The focused board leaves: select_off from where the board is. One still in its hold just
        /// stays closed, one part-way open shrinks from its current size instead of jumping to the
        /// fully open start of select_off.
        /// </summary>
        void CloseBoard(Board board, double now)
        {
            var clip = ClipOf(board);
            double open = OpenAmount(clip, BoardFrame(board, clip, true, now));
            board.OpenStart = -1; board.CloseStart = -1;
            if (open <= 0) return;
            double from = clip.Label("select_off").GetValueOrDefault(30);
            board.CloseStart = now - (CloseFrame(clip, from, CloseMsOf(board) * 0.06, open) - from) / 0.06;
        }

        /// <summary>The first select_off frame at which the board is no more open than open.</summary>
        public static double CloseFrame(LumenClip clip, double from, double span, double open)
        {
            double frame = from;
            while (frame < from + span && OpenAmount(clip, frame) > open) frame += 0.25;
            return frame;
        }

        /// <summary>
        /// The frame of the board's clip (anim/song_board or anim/folder_board) for its select_on,
        /// after the pre-growth hold (OpenHoldMs), or select_off; -1 while it sits closed.
        /// </summary>
        double BoardFrame(Board board, LumenClip clip, bool focused, double now)
        {
            if (focused && board.OpenStart >= 0)
            {
                double t = now - board.OpenStart - board.Hold;
                return t >= 0 ? clip.Label("select_on").GetValueOrDefault(5) + Math.Min(t, OpenGrowMs) * 0.06 : -1;
            }
            if (board.CloseStart >= 0)
            {
                double e = now - board.CloseStart;
                if (e < CloseMsOf(board)) return clip.Label("select_off").GetValueOrDefault(30) + e * 0.06;
                board.CloseStart = -1;
            }
            return -1;
        }

        /// <summary>
        /// Navigator::set_positions' gap of expandGap either side of the open board, given room only
        /// as far as the boards are open: a board closing keeps its gap while it shrinks, and the
        /// focused board takes over what the others let go of (all of it once they are closed), so
        /// the rows never close in on a board that is still open. While a swipe lays the wheel out
        /// the focused board's reserved gap eases away, and back when it settles.
        /// </summary>
        void LayOutGaps(double now)
        {
            gaps.Clear();
            var items = Manager.Items;
            double others = 0;
            for (int i = 0; i < items.Count; i++)
            {
                if (i == Manager.Focused) continue;
                var board = BoardOf(items[i]);
                if (board.Open > 0) { gaps.Add((board.Position, board.Open)); others += board.Open; }
            }
            var focused = FocusedBoard;
            gaps.Add((focused.Position, FocusedGap(focused.Open, others, GapReserve(now))));
        }

        /// <summary>
        /// The focused board's share of the gap: as far as it is open, and at least the room the
        /// closing boards have let go of (up to the reserve).
        /// </summary>
        public static double FocusedGap(double open, double othersOpen, double reserve)
            => Math.Max(open, Math.Min(reserve, Math.Max(0, 1 - othersOpen)));

        /// <summary>How far the gaps (row, 0..1) push a board on the given row: away from each, by gap px at most.</summary>
        public static double GapShift(double position, IReadOnlyList<(double At, double Weight)> gaps, double gap)
        {
            double shift = 0;
            foreach (var (at, weight) in gaps) shift += Math.Sign(position - at) * weight * gap;
            return shift;
        }

        /// <summary>
        /// Eases the room the focused board keeps for itself (GapReserve) to `to` over MoveMs:
        /// 0 while a swipe lays the wheel out, 1 otherwise.
        /// </summary>
        void ReserveGap(double to)
        {
            double now = Now;
            if (gapReserveTo == to) return;
            gapReserveFrom = GapReserve(now); gapReserveTo = to; gapReserveStart = now;
        }

        double GapReserve(double now)
            => gapReserveFrom + (gapReserveTo - gapReserveFrom) * SkinUi.CubicOut((now - gapReserveStart) / MoveMs);

        /// <summary>
        /// How far above its middle the black frame of a board's panel begins: the panel pictures
        /// (song and folder alike) keep PanelMargin px of shadow around the frame.
        /// </summary>
        static float FrameTop(Vector2 panelSize) => panelSize.y / 2 - PanelMargin;
        const float PanelMargin = 18;

        void DrawBoard(Board board, bool focused, double now)
        {
            double position = board.Position + GapShift(board.Position, gaps, view.expandGap);
            if (board.Kind != ItemKind.Song) { DrawFolderBoard(board, position, now); return; }
            bool hidden = focused && Manager.Phase != State.Browsing;
            if (hidden || position <= -400 || position >= 1480) { ReleaseView(board); return; }
            AcquireView(board);
            board.Root.gameObject.SetActive(true);
            board.Group.alpha = (float)BoardFade(board, now);
            board.Root.anchoredPosition = new Vector2((float)board.Cross, -(float)position) + board.RootOffset;

            // select_on / select_off of the song board clip (anim/song_board): board centre sy and
            // the song_kanban_info alpha.
            double frame = board.Frame;
            double pb = board.Open, ia = 0;
            if (frame >= 0) ia = Clamp01(songBoard.Get("song_kanban_info", frame, "a", pb >= 1 ? 1 : 0));
            var expansion = Vector2.up * (float)(board.View.expansionHeight * pb);
            board.Panel.rectTransform.sizeDelta = board.PanelSize + expansion;
            board.Glow.rectTransform.sizeDelta = board.GlowSize + expansion;
            double pulse = glowClip.Get("#12@0", now * 0.06 % Math.Max(1, glowClip.Last - glowClip.First + 1), "a", 1);
            board.Glow.Alpha((float)(pb * pulse));
            var origin = board.View.originTitle;
            var titleOffset = board.View.titleOpenOffset * (float)pb;
            if (origin.text.Length > 0) titleOffset += board.View.originClosedOffset * (float)(1 - pb);
            board.Title.rectTransform.anchoredPosition = board.TitlePosition + titleOffset;
            origin.rectTransform.anchoredPosition = board.Slot.OriginPosition + titleOffset;
            board.Contents.alpha = (float)ia;
            board.Subtitle.Alpha((float)ia);
            DrawPlates(board, now);
            DrawCrown(board, (float)pb, (float)(pb > 0 ? ia : 1));
            DrawScoreRank(board, (float)pb, (float)(pb > 0 ? ia : 1));
            Balloons?.Show(board, board.Balloon, board.Root, FrameTop(board.PanelSize + expansion), board.Group.alpha * (float)ia);
        }

        /// <summary>
        /// draw_folder_board / draw_back_board: the genre folder grows into folder_graphic with its two
        /// characters, its server and the song count balloon (anim/folder_board, labels select_on 5 / select_off 30); もどる
        /// only grows and glows.
        /// </summary>
        void DrawFolderBoard(Board board, double position, double now)
        {
            if (position <= -400 || position >= 1480) { ReleaseView(board); return; }
            AcquireView(board);
            var slot = board.FolderSlot;
            var item = slot.View;
            board.Root.gameObject.SetActive(true);
            board.Group.alpha = (float)BoardFade(board, now);
            board.Root.anchoredPosition = new Vector2((float)board.Cross, -(float)position) + board.RootOffset;
            double frame = board.Frame;
            double pb = board.Open, chAlpha = 0, chOffset = 340, introAlpha = 0;
            if (frame >= 0)
            {
                chAlpha = Clamp01(folderClip.Get("instance_character_l", frame, "a", 0));
                chOffset = -folderClip.Get("instance_character_l", frame, "tx", -340);
                introAlpha = Clamp01(folderClip.Get("text_kanban_intro_genre", frame, "a", 0));
            }
            var expansion = Vector2.up * (float)(item.expansionHeight * pb);
            item.panelOpen.rectTransform.sizeDelta = item.panelClosed.rectTransform.sizeDelta = slot.PanelSize + expansion;
            item.glow.rectTransform.sizeDelta = slot.GlowSize + expansion;
            double pulse = glowClip.Get("#12@0", now * 0.06 % Math.Max(1, glowClip.Last - glowClip.First + 1), "a", 1);
            item.glow.Alpha((float)(pb * pulse));
            if (board.Kind == ItemKind.Back)
            {
                item.title.rectTransform.anchoredPosition = slot.TitlePosition;
                return;
            }
            // ランダム grows as もどる does, on its one board; open, its label rises over the count
            // of the songs it draws from.
            if (board.Kind == ItemKind.Random)
            {
                item.title.rectTransform.anchoredPosition = slot.TitlePosition + item.titleOpenOffset * (float)pb;
                item.count.rectTransform.anchoredPosition = slot.CountPosition + item.countOpenOffset * (float)pb;
                item.count.Alpha((float)introAlpha);
                return;
            }
            // Closed: bar_genre; growing: folder_graphic with the closed look fading out over it.
            item.panelOpen.Alpha(pb > 0 ? 1 : 0);
            item.panelClosed.Alpha((float)(1 - pb));
            float slide = (float)(450 - chOffset);
            item.charaLeft.Alpha((float)chAlpha);
            item.charaRight.Alpha((float)chAlpha);
            item.charaLeft.rectTransform.anchoredPosition = new Vector2(-480 + slide, item.charaLeft.rectTransform.anchoredPosition.y);
            item.charaRight.rectTransform.anchoredPosition = new Vector2(480 - slide, item.charaRight.rectTransform.anchoredPosition.y);
            item.title.rectTransform.anchoredPosition = slot.TitlePosition + item.titleOpenOffset * (float)pb;
            item.count.rectTransform.anchoredPosition = slot.CountPosition + item.countOpenOffset * (float)pb;
            item.count.Alpha((float)introAlpha);
            Balloons?.Show(board, board.Balloon, board.Root, FrameTop(slot.PanelSize + expansion), board.Group.alpha * (float)introAlpha);
            // The picture may finish loading while the board is on screen.
            DrawFolderCover(item, pb > 0 && board.Folder >= 0 ? Manager.Folders[board.Folder].Cover : null, slot.PanelSize + expansion);
        }

        /// <summary>
        /// A playlist's picture fills the open board under the fading closed look, cropped to cover
        /// it whatever its proportions; null hides it.
        /// </summary>
        static void DrawFolderCover(FolderBoardView item, Sprite picture, Vector2 boardSize)
        {
            item.coverMask.gameObject.SetActive(picture != null);
            if (picture == null) return;
            var area = boardSize - item.coverInset;
            float aspect = picture.rect.width / picture.rect.height;
            item.coverMask.rectTransform.sizeDelta = area;
            item.cover.sprite = picture;
            item.cover.rectTransform.sizeDelta = area.x / area.y > aspect ? new Vector2(area.x, area.x / aspect) : new Vector2(area.y * aspect, area.y);
        }

        void DrawPlates(Board board, double now)
        {
            if (board.Contents.alpha <= 0) return;
            // song_kanban_info 'ura': a 180-frame loop cross-fading the oni and ura chips.
            double f = uraLoop.First + now * 0.06 % Math.Max(1, uraLoop.Last - uraLoop.First + 1);
            float ura = (float)uraLoop.Get("ura/text_course_ura", f, "a", 0);
            float oni = (float)uraLoop.Get("oni/text_course_oni", f, "a", 1);
            bool both = board.Info.Has(Difficulty.Oni) && board.Info.Has(Difficulty.Ura);
            foreach (var plate in board.Plates)
                plate.Group.alpha = !both ? 1 : plate.Difficulty == Difficulty.Ura ? ura : plate.Difficulty == Difficulty.Oni ? oni : 1;
        }

        /// <summary>
        /// SetCrown / SearchAnyCrown: the highest crowned course; 72 px at (-425,-114) open,
        /// 0.75 scale at (-425,-27) closed.
        /// </summary>
        void DrawCrown(Board board, float p, float fade)
        {
            Crown best = Crown.None; Difficulty course = Difficulty.Easy;
            foreach (var info in board.Courses)
            {
                var record = SongScores.Get(board.Song, info.Difficulty);
                if (record != null && record.crown != Crown.None) { best = record.crown; course = info.Difficulty; }
            }
            if (best == Crown.None) { board.Crown.enabled = false; return; }
            var set = best == Crown.DonderfulCombo ? crownDonderful : best == Crown.FullCombo ? crownFullCombo : crownClear;
            board.Crown.sprite = set[(int)course];
            board.Crown.rectTransform.sizeDelta = board.CrownSize * (0.75f + 0.25f * p);
            board.Crown.rectTransform.anchoredPosition = board.CrownPosition + board.View.crownOpenOffset * p;
            board.Crown.Alpha(fade);
        }

        void DrawCoursePanel(double now)
        {
            float fade = (float)CourseFade;
            var group = coursePanel.GetComponent<CanvasGroup>();
            group.alpha = fade;
            var board = FocusedBoard;
            var cursor = Manager.Cursor;
            var selected = cursor.Selected;
            int column = selected >= Difficulty.Easy ? Math.Min((int)Difficulty.Oni, (int)selected) : -1;
            mark.enabled = column >= 0;
            if (column >= 0) mark.sprite = courseMarks[(int)selected];

            double ura = uraChangedAt < 0 ? -1 : now - uraChangedAt;
            if (ura >= UraChangeMs) { uraChangedAt = -1; ura = -1; }
            bool oniShowsUra = cursor.IsUra;
            if (ura >= 0 && ura < UraSwapMs) oniShowsUra = !oniShowsUra;
            for (int i = 0; i < 4; i++)
                FillCard(cards[i], board, i == 3 && oniShowsUra ? Difficulty.Ura : (Difficulty)i, i == 3 && ura >= 0);
            uraChange.enabled = ura >= 0;
            if (ura >= 0)
            {
                var cells = uraChangeToUraSide ? UraFrames(ref uraToUraCells, uraChangeToUra) : UraFrames(ref uraToOniCells, uraChangeToOni);
                uraChange.sprite = cells[Math.Min(UraCells - 1, (int)(ura / UraChangeMs * UraCells))];
            }
            auto.enabled = Manager.AutoPlay;
            uraButton.Show(Manager.HasUraSwitch && !Manager.IsOptionPanelOpen, cursor.IsUra);

            // draw_selector: the course frame / button glow under the boards, the 1P bubble above; a lone 2P's are 2P's.
            float x = column >= 0 ? cards[column].Board.rectTransform.anchoredPosition.x
                : (selected == Difficulty.Modifier ? option : back).rectTransform.anchoredPosition.x;
            bool hideForUra = column == 3 && ura >= 0;
            frame.enabled = column >= 0 && !hideForUra;
            glow.enabled = column < 0;
            balloon.enabled = !hideForUra;
            float cardX = cards[0].Board.rectTransform.anchoredPosition.x;
            frame.rectTransform.anchoredPosition = framePosition + Vector2.right * (x - cardX);
            glow.rectTransform.anchoredPosition = glowPosition + Vector2.right * (x - back.rectTransform.anchoredPosition.x);
            var second = switcher.Seated.Count == 2 ? Manager.CursorOf(1) : null;
            // selector.lua: while both bubbles sit on the same slot they part by 40 px each way.
            float part = second != null && CourseSlot(second.Selected) == CourseSlot(selected) ? 40 : 0;
            balloon.rectTransform.anchoredPosition = balloonPosition + Vector2.right * (x - cardX - part);
            if (Mirrored && view.frame2P != null && view.balloon2P != null)
            {
                frame.enabled = glow.enabled = balloon.enabled = false;
                DrawSecondCursor(cursor, 1, cardX, ura, 0);
            }
            // A seat that has decided keeps its cursor on the course, half faded like the original's fade on ready.
            else DrawSecondCursor(second, Manager.IsReady(1) || Manager.IsOptionPanelOpenFor(1) ? 0.5f : 1, cardX, ura, part);
        }

        /// <summary>
        /// The slot of the course panel a cursor sits on. Oni and Ura share a column; Back and
        /// Modifier are their buttons.
        /// </summary>
        static int CourseSlot(Difficulty difficulty) => difficulty >= Difficulty.Easy ? Math.Min((int)Difficulty.Oni, (int)difficulty) : (int)difficulty;

        /// <summary>
        /// 2P's cursor by 1P's rules: difficulty_select_bar2 on a card, the button glow on もどる /
        /// オプション, and 2p_balloon above.
        /// </summary>
        void DrawSecondCursor(DifficultyCursor cursor, float fade, float cardX, double ura, float part)
        {
            var frame2 = view.frame2P; var balloon2 = view.balloon2P; var glow2 = view.glow2P;
            if (frame2 == null || balloon2 == null) return;
            if (cursor == null) { frame2.enabled = balloon2.enabled = false; if (glow2 != null) glow2.enabled = false; return; }
            var selected = cursor.Selected;
            int column = selected >= Difficulty.Easy ? Math.Min((int)Difficulty.Oni, (int)selected) : -1;
            float x = column >= 0 ? cards[column].Board.rectTransform.anchoredPosition.x
                : (selected == Difficulty.Modifier ? option : back).rectTransform.anchoredPosition.x;
            bool hideForUra = column == 3 && ura >= 0;
            // Alpha() also switches a graphic on, so the fade comes first and what is shown after.
            frame2.Alpha(fade); balloon2.Alpha(fade);
            if (glow2 != null) glow2.Alpha(fade);
            frame2.enabled = column >= 0 && !hideForUra;
            balloon2.enabled = !hideForUra;
            if (glow2 != null)
            {
                glow2.enabled = column < 0;
                glow2.rectTransform.anchoredPosition = glow2PPosition + Vector2.right * (x - back.rectTransform.anchoredPosition.x);
            }
            frame2.rectTransform.anchoredPosition = frame2PPosition + Vector2.right * (x - cardX);
            balloon2.rectTransform.anchoredPosition = balloon2PPosition + Vector2.right * (x - cardX + part);
        }

        /// <summary>The UraCells cells of an Oni／Ura change sheet (340x400, ten a row), cut once and kept in `cells`.</summary>
        Sprite[] UraFrames(ref Sprite[] cells, Texture2D sheet)
        {
            if (cells != null) return cells;
            cells = new Sprite[UraCells];
            for (int i = 0; i < UraCells; i++)
            {
                var rect = new Rect(i % 10 * 340, sheet.height - (i / 10 + 1) * 400, 340, 400);
                // FullRect: the default Tight mesh traces every cell's pixels, about 4.7 s for the two sheets on scene load.
                cells[i] = Sprite.Create(sheet, rect, new Vector2(0.5f, 0.5f), 100, 0, SpriteMeshType.FullRect);
            }
            return cells;
        }

        void FillCoursePanel(Board board)
        {
            backboard.sprite = backboards[board.Genre];
            header.text = board.Info.Title;
            header.Squeeze(1000);
            headerOrigin.ShowSecondTitle(board.Info, 1000);
            headerSub.text = board.Info.Subtitle;
            headerSub.Squeeze(1000);
        }

        void DrawScoreRank(Board board, float p, float fade)
        {
            var view = board.View.scoreRank;
            if (view == null) return;
            ScoreRank rank = ScoreRank.None;
            Difficulty course = Difficulty.Easy;
            // SearchAnyCrown walks upward in difficulty; rank and crown are independent.
            foreach (var info in board.Courses)
            {
                ScoreRank candidate = SongScores.Rank(board.Song, info.Difficulty);
                if (candidate > 0 && (rank == 0 || info.Difficulty > course)) { rank = candidate; course = info.Difficulty; }
            }
            // While selecting a course, prefer its record if it has an earned rank.
            if (board.Song == Manager.FocusedSong && Manager.Phase != State.Browsing && Manager.Cursor != null)
            {
                var selected = Manager.Cursor.Selected;
                if ((int)selected >= 0 && (int)selected <= 4 && board.Info.Has(selected))
                {
                    ScoreRank candidate = SongScores.Rank(board.Song, selected);
                    if (candidate > 0) { rank = candidate; course = selected; }
                }
            }
            view.Show(rank, course);
            view.group.alpha = fade;
            view.transform.localScale = Vector3.one * (0.75f + 0.25f * p);
            ((RectTransform)view.transform).anchoredPosition = board.RankPosition + board.View.rankOpenOffset * p;
        }

        void FillCard(CourseCard card, Board board, Difficulty difficulty, bool changing)
        {
            var info = board.Info.Course(difficulty);
            bool has = info != null;
            card.Board.sprite = courseBoards[(int)difficulty];
            card.Board.color = new Color(1, 1, 1, has ? 1 : 0.4f);
            bool details = has && !changing;
            card.Name.enabled = has;
            card.Name.text = ChipName(difficulty);
            foreach (var image in new[] { card.Crown, card.Star, card.Level, card.Bar }) image.enabled = details;
            card.Branch.enabled = details && info.IsBranching;
            for (int k = 0; k < card.Dots.Length; k++) card.Dots[k].enabled = details && k < Math.Min(10, info.Level);
            if (!details) { card.Rank?.Show(0); return; }
            var record = SongScores.Get(board.Song, difficulty);
            card.Rank?.Show(SongScores.Rank(board.Song, difficulty), difficulty);
            card.Crown.sprite = smallCrowns[(int)(record?.crown ?? Crown.None)];
            card.Level.sprite = smallStars[Mathf.Clamp(info.Level, 1, 11)];
        }
    }
}
