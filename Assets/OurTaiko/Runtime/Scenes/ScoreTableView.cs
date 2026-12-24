using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>
    /// Song select's score table (the cabinet's board on the player's side, above the Don): how many
    /// charts of a folder have each score rank and each crown as their best, on a board in the
    /// colours of the courses it counts. The six boards come bare from one sheet
    /// (Tools/score-table/build_sheet.py), twice the size they are drawn at; the rank icons, the
    /// crowns and the sparkles are drawn on them here from the marks on the same sheet, and the
    /// numbers are the score counter's digits (score_number), as on the judgement counter.
    /// Shown for one level (a search that asks for one), it is the level board instead: the same
    /// board with the level beside a star at the top and a row for each crown, the charts of
    /// that level with it out of all there are.
    /// Drawn in code on the 1920x1080 stage; SongSelectScene says each frame which counts, if any,
    /// it should show, and the board fades between them.
    /// </summary>
    public sealed class ScoreTableView
    {
        /// <summary>The sheet the build script writes: three boards to a row, and under them a row of marks.</summary>
        const float SheetWidth = 1924, SheetHeight = 852;
        static readonly Vector2 SheetBoard = new Vector2(636, 372), SheetBoardPitch = new Vector2(640, 376);
        const float SheetMargin = 2;
        static readonly Vector2 SheetMark = new Vector2(96, 96);
        const float SheetMarkPitch = 100, SheetMarksTop = 754;
        /// <summary>
        /// The marks in the sheet's order: first the ten things the table counts, in the order of
        /// its numbers (Count). A rank's or a crown's cell has the middle of its outline at its middle.
        /// </summary>
        enum Mark { Kiwami, GoldMiyabi, PinkMiyabi, PurpleMiyabi, WhiteSui, BronzeSui, SilverSui, Clear, FullCombo, Donderful, Sparkle, Star, Slash }
        const int Marks = 13;
        /// <summary>A mark's cell as drawn: half the sheet's, like the boards.</summary>
        const float MarkSize = 48;
        /// <summary>The sheet's boards in order: Easy, Normal, Hard, Oni, Ura, Oni and Ura.</summary>
        static readonly ScoreTallyCourses[] SheetOrder =
        {
            ScoreTallyCourses.Easy, ScoreTallyCourses.Normal, ScoreTallyCourses.Hard,
            ScoreTallyCourses.Oni, ScoreTallyCourses.Ura, ScoreTallyCourses.OniAndUra,
        };

        /// <summary>The board on the stage (the skin's 212x124 at (17, 211) of 1280x720, on whole pixels).</summary>
        public const float Left = 26, Top = 317, Width = 318, Height = 186;
        /// <summary>
        /// Where the numbers sit on the board, each centred on its column and row: the highest rank
        /// alone in the last column of the first row, three ranks to each of the next two rows,
        /// then the crowns.
        /// </summary>
        static readonly float[] ColumnX = { 82.5f, 173.5f, 272.5f }, RowY = { 34, 73, 111, 154.5f };
        /// <summary>
        /// The height of a digit's cell: the skin's 15 px glyphs at the stage's scale, in
        /// score_number's cells. The digits are as far apart as on the score counter (DigitPitch
        /// of the height), their outlines overlapping.
        /// </summary>
        /// <summary>Its left edge beside a lone 2P: as far from the right of the stage as Left is from the left.</summary>
        public const float LeftOf2P = 1920 - Left - Width;
        public const float DigitHeight = 30;
        const float DigitPitch = 30f / 64;
        public const double FadeMs = 150;

        /// <summary>
        /// The level board, on the same board: a row for each crown, the last on the pale bar
        /// the board has and the others on bars drawn like it. In a row the crown, the charts with
        /// it ending at CountRight, a slash, and all the charts starting at TotalLeft. At the top
        /// the star and the level after it. The crowns are the table's own marks.
        /// </summary>
        public const int LevelRows = 3;
        static readonly float[] LevelRowY = { 72, 111, 150 };
        const float BarLeft = 14, BarWidth = 289, BarHeight = 37.5f, BarRadius = 13;
        static readonly Color BarColor = new Color(1, 1, 1, 0.5f);
        const float SlashSize = 44, CrownX = 39, CountRight = 154, SlashX = 179, TotalLeft = 204;
        const float HeaderY = 35, StarX = 228, LevelLeft = 256;

        /// <summary>
        /// Where the middles of the table's ten icons go, in the order of its numbers, and of the
        /// two sparkles beside the highest rank: where the skin's small ones were
        /// (build_sheet.py's RANK_ICONS, CROWN_Y and SPARKLE_AT, halved), on whole pixels: a mark
        /// half a pixel off is drawn between the screen's pixels and its outline goes pale.
        /// </summary>
        static readonly Vector2[] IconAt =
        {
            new Vector2(224, 36),
            new Vector2(39, 74), new Vector2(132, 74), new Vector2(225, 72),
            new Vector2(39, 111), new Vector2(131, 112), new Vector2(224, 112),
            new Vector2(39, 149), new Vector2(132, 149), new Vector2(224, 149),
        };
        static readonly Vector2[] SparkleAt = { new Vector2(197, 22), new Vector2(250, 51) };

        /// <summary>The numbers in drawing order: each one's column and row.</summary>
        public const int Numbers = 10;
        static readonly (int Column, int Row)[] Cells =
        {
            (2, 0), (0, 1), (1, 1), (2, 1), (0, 2), (1, 2), (2, 2), (0, 3), (1, 3), (2, 3),
        };

        /// <summary>What number `index` counts in `tally`: Kiwami, the three Miyabi and the three Sui from the best down, then the three crowns.</summary>
        public static int Count(ScoreTally tally, int index) => index switch
        {
            0 => tally[ScoreRank.Kiwami],
            1 => tally[ScoreRank.GoldMiyabi], 2 => tally[ScoreRank.PinkMiyabi], 3 => tally[ScoreRank.PurpleMiyabi],
            4 => tally[ScoreRank.WhiteSui], 5 => tally[ScoreRank.BronzeSui], 6 => tally[ScoreRank.SilverSui],
            7 => tally[Crown.Clear], 8 => tally[Crown.FullCombo], _ => tally[Crown.DonderfulCombo],
        };

        /// <summary>What row `row` of the level board counts in `tally`: the charts whose best has exactly the clear, the full combo, the donderful combo.</summary>
        public static int LevelCount(ScoreTally tally, int row)
            => tally[row == 0 ? Crown.Clear : row == 1 ? Crown.FullCombo : Crown.DonderfulCombo];

        /// <summary>A number in score digits, drawn again only when it changes.</summary>
        sealed class Number
        {
            public RectTransform Rect;
            /// <summary>Where the digits lie from Rect: -1 to its right, 0 about it, 1 to its left.</summary>
            public int Align;
            public string Text;
            public readonly List<Image> Digits = new List<Image>();
        }

        readonly RectTransform root;
        readonly CanvasGroup group;
        readonly Image board;
        readonly Sprite[] boards = new Sprite[SheetOrder.Length], marks = new Sprite[Marks];
        readonly Sprite[] digits;
        readonly GameObject table, levelBoard;
        readonly Number[] numbers = new Number[Numbers], counts = new Number[LevelRows], totals = new Number[LevelRows];
        readonly Number level;
        ScoreTally shown;
        ScoreTallyCourses shownCourses;
        int shownLevel;
        double drawnAt = double.NaN;
        float alpha;

        public RectTransform Root => root;
        public float Alpha => alpha;
        /// <summary>The counts on the board, null while it is away.</summary>
        public ScoreTally Shown => alpha > 0 ? shown : null;
        /// <summary>The courses of the board in use.</summary>
        public ScoreTallyCourses Courses => shownCourses;
        /// <summary>The level the board is for, 0 when it is the table of ranks and crowns.</summary>
        public int Level => shownLevel;
        public Sprite Board => board.sprite;
        /// <summary>Number `index` as drawn ("" before the first counts).</summary>
        public string Text(int index) => numbers[index].Text ?? "";
        /// <summary>The level board's row `row` as drawn, "with/all" ("" before the first counts).</summary>
        public string LevelText(int row) => counts[row].Text == null ? "" : counts[row].Text + "/" + totals[row].Text;
        /// <summary>The level at the top of the level board as drawn.</summary>
        public string LevelNumber => level.Text ?? "";

        /// <summary>The board on the stage, away until Show gives it counts.</summary>
        /// <param name="order">Where among the stage's children the board is drawn.</param>
        /// <param name="sheet">The whole sheet as one sprite.</param>
        /// <param name="digits">score_number frames 0-9.</param>
        public ScoreTableView(RectTransform stage, int order, Sprite sheet, Sprite[] digits)
        {
            this.digits = digits;
            // The sheet may be imported smaller than it was drawn.
            var texture = sheet.texture;
            var scale = new Vector2(texture.width / SheetWidth, texture.height / SheetHeight);
            for (int i = 0; i < SheetOrder.Length; i++)
                boards[(int)SheetOrder[i]] = Cut(texture, scale, SheetMargin + SheetBoardPitch.x * (i % 3), SheetMargin + SheetBoardPitch.y * (i / 3), SheetBoard);
            for (int i = 0; i < Marks; i++) marks[i] = Cut(texture, scale, SheetMargin + SheetMarkPitch * i, SheetMarksTop, SheetMark);

            root = SkinUi.Rect("ScoreTable", stage, Width, Height);
            root.SetSiblingIndex(order);
            Place(false);
            group = root.gameObject.AddComponent<CanvasGroup>();
            group.blocksRaycasts = group.interactable = false;
            board = SkinUi.Image("Board", root, boards[0], Width, Height);
            board.rectTransform.TopLeft(0, 0);
            var tableRect = SkinUi.Rect("Table", root, Width, Height);
            tableRect.TopLeft(0, 0);
            table = tableRect.gameObject;
            foreach (var at in SparkleAt) NewMark("Sparkle", tableRect, Mark.Sparkle, at.x, at.y);
            for (int i = 0; i < Numbers; i++) NewMark("Icon" + i, tableRect, (Mark)i, IconAt[i].x, IconAt[i].y);
            for (int i = 0; i < Numbers; i++)
                numbers[i] = NewNumber("Number" + i, tableRect, ColumnX[Cells[i].Column], RowY[Cells[i].Row], 0);

            var levelRect = SkinUi.Rect("Level", root, Width, Height);
            levelRect.TopLeft(0, 0);
            levelBoard = levelRect.gameObject;
            // The last row's bar is the board's own.
            for (int row = 0; row < LevelRows - 1; row++)
            {
                var bar = SettingsShapes.Box("Bar" + row, levelRect, BarColor, BarRadius);
                bar.rectTransform.sizeDelta = new Vector2(BarWidth, BarHeight);
                bar.rectTransform.Center(BarLeft + BarWidth / 2, LevelRowY[row]);
            }
            for (int row = 0; row < LevelRows; row++)
            {
                NewMark("Crown" + row, levelRect, Mark.Clear + row, CrownX, LevelRowY[row]);
                counts[row] = NewNumber("Count" + row, levelRect, CountRight, LevelRowY[row], 1);
                NewMark("Slash" + row, levelRect, Mark.Slash, SlashX, LevelRowY[row], SlashSize);
                totals[row] = NewNumber("Total" + row, levelRect, TotalLeft, LevelRowY[row], -1);
            }
            NewMark("Star", levelRect, Mark.Star, StarX, HeaderY);
            level = NewNumber("LevelNumber", levelRect, LevelLeft, HeaderY, -1);
            levelBoard.SetActive(false);
            group.alpha = 0;
            root.gameObject.SetActive(false);
        }

        /// <summary>Puts the table on the right of the stage (a lone 2P's side) or on the left.</summary>
        public void Place(bool right) => root.TopLeft(right ? LeftOf2P : Left, Top);

        /// <summary>A sheet cell given by its top-left corner, as a sprite of its own.</summary>
        static Sprite Cut(Texture2D texture, Vector2 scale, float left, float top, Vector2 size)
            => Sprite.Create(texture, new Rect(left * scale.x, (SheetHeight - top - size.y) * scale.y, size.x * scale.x, size.y * scale.y),
                new Vector2(0.5f, 0.5f), 100, 0, SpriteMeshType.FullRect);

        /// <summary>A mark with the middle of its cell at (x, y) of the board.</summary>
        void NewMark(string name, RectTransform parent, Mark mark, float x, float y, float size = MarkSize)
            => SkinUi.Image(name, parent, marks[(int)mark], size, size).rectTransform.Center(x, y);

        static Number NewNumber(string name, RectTransform parent, float x, float y, int align)
        {
            var number = new Number { Rect = SkinUi.Rect(name, parent), Align = align };
            number.Rect.Center(x, y);
            return number;
        }

        /// <summary>
        /// Shows `tally` (null: nothing) on the board of `courses` at time `now` in ms: the board
        /// fades out, takes the new counts and fades in with them. With a `level` it is the level
        /// board, whose tally must have counted every chart of that level (ScoreTally.Total).
        /// </summary>
        public void Show(ScoreTally tally, ScoreTallyCourses courses, double now, int level = 0)
        {
            float step = double.IsNaN(drawnAt) ? 1 : (float)((now - drawnAt) / FadeMs);
            drawnAt = now;
            bool same = tally != null && tally == shown && courses == shownCourses && level == shownLevel;
            alpha = Mathf.MoveTowards(alpha, same ? 1 : 0, Mathf.Max(0, step));
            if (alpha <= 0 && !same)
            {
                shown = tally;
                shownCourses = courses;
                shownLevel = level;
                if (tally != null) Fill(tally, courses, level);
            }
            group.alpha = alpha;
            bool active = alpha > 0 || shown != null;
            if (root.gameObject.activeSelf != active) root.gameObject.SetActive(active);
        }

        void Fill(ScoreTally tally, ScoreTallyCourses courses, int ofLevel)
        {
            bool byLevel = ofLevel > 0;
            board.sprite = boards[(int)courses];
            table.SetActive(!byLevel);
            levelBoard.SetActive(byLevel);
            if (!byLevel)
            {
                for (int i = 0; i < Numbers; i++) Write(numbers[i], Count(tally, i));
                return;
            }
            Write(level, ofLevel);
            for (int row = 0; row < LevelRows; row++)
            {
                Write(counts[row], LevelCount(tally, row));
                Write(totals[row], tally.Total);
            }
        }

        void Write(Number number, int value)
        {
            string text = value.ToString();
            if (number.Text == text) return;
            number.Text = text;
            var list = number.Digits;
            while (list.Count < text.Length) list.Add(SkinUi.Image("Digit" + list.Count, number.Rect, null));
            float pitch = DigitPitch * DigitHeight;
            // The middle of the first digit: the digits about the place, to its right from where
            // a digit's ink begins, or to its left up to where it ends (the ink is a pitch wide).
            float first = number.Align == 0 ? -(text.Length - 1) / 2f * pitch
                : number.Align < 0 ? pitch / 2 : -(text.Length - 1) * pitch - pitch / 2;
            for (int k = 0; k < list.Count; k++)
            {
                bool used = k < text.Length;
                list[k].gameObject.SetActive(used);
                if (!used) continue;
                var digit = digits[text[k] - '0'];
                list[k].sprite = digit;
                list[k].rectTransform.sizeDelta = digit.rect.size * (DigitHeight / digit.rect.height);
                list[k].rectTransform.anchoredPosition = new Vector2(first + k * pitch, 0);
            }
        }

        /// <summary>Lets go of the boards and marks cut from the sheet; the table's objects go with their scene.</summary>
        public void Dispose()
        {
            foreach (var sprite in boards) Object.Destroy(sprite);
            foreach (var sprite in marks) Object.Destroy(sprite);
        }
    }
}
