using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>
    /// Song select's score table (the cabinet's board on the player's side, above the Don): how many
    /// charts of a folder have each score rank and each crown as their best, on a board in the
    /// colours of the courses it counts. The six boards come from one sheet
    /// (Tools/score-table/build_sheet.py), twice the size they are drawn at, with the rank icons
    /// and the crowns already on them; the numbers are the score counter's digits (score_number),
    /// as on the judgement counter.
    /// Drawn in code on the 1920x1080 stage; SongSelectScene says each frame which counts, if any,
    /// it should show, and the board fades between them.
    /// </summary>
    public sealed class ScoreTableView
    {
        /// <summary>The sheet the build script writes: three boards to a row.</summary>
        const float SheetWidth = 1924, SheetHeight = 756;
        static readonly Vector2 SheetBoard = new Vector2(636, 372), SheetBoardPitch = new Vector2(640, 376);
        const float SheetMargin = 2;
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
        public const float DigitHeight = 30;
        const float DigitPitch = 30f / 64;
        public const double FadeMs = 150;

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

        readonly RectTransform root;
        readonly CanvasGroup group;
        readonly Image board;
        readonly Sprite[] boards = new Sprite[SheetOrder.Length];
        readonly Sprite[] digits;
        readonly RectTransform[] numbers = new RectTransform[Numbers];
        readonly List<Image>[] images = new List<Image>[Numbers];
        readonly string[] texts = new string[Numbers];
        ScoreTally shown;
        ScoreTallyCourses shownCourses;
        double drawnAt = double.NaN;
        float alpha;

        public RectTransform Root => root;
        public float Alpha => alpha;
        /// <summary>The counts on the board, null while it is away.</summary>
        public ScoreTally Shown => alpha > 0 ? shown : null;
        /// <summary>The courses of the board in use.</summary>
        public ScoreTallyCourses Courses => shownCourses;
        public Sprite Board => board.sprite;
        /// <summary>Number `index` as drawn ("" before the first counts).</summary>
        public string Text(int index) => texts[index] ?? "";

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

            root = SkinUi.Rect("ScoreTable", stage, Width, Height);
            root.SetSiblingIndex(order);
            root.TopLeft(Left, Top);
            group = root.gameObject.AddComponent<CanvasGroup>();
            group.blocksRaycasts = group.interactable = false;
            board = SkinUi.Image("Board", root, boards[0], Width, Height);
            board.rectTransform.TopLeft(0, 0);
            for (int i = 0; i < Numbers; i++)
            {
                numbers[i] = SkinUi.Rect("Number" + i, root);
                numbers[i].Center(ColumnX[Cells[i].Column], RowY[Cells[i].Row]);
                images[i] = new List<Image>();
            }
            group.alpha = 0;
            root.gameObject.SetActive(false);
        }

        /// <summary>A sheet cell given by its top-left corner, as a sprite of its own.</summary>
        static Sprite Cut(Texture2D texture, Vector2 scale, float left, float top, Vector2 size)
            => Sprite.Create(texture, new Rect(left * scale.x, (SheetHeight - top - size.y) * scale.y, size.x * scale.x, size.y * scale.y),
                new Vector2(0.5f, 0.5f), 100, 0, SpriteMeshType.FullRect);

        /// <summary>
        /// Shows `tally` (null: nothing) on the board of `courses` at time `now` in ms: the board
        /// fades out, takes the new counts and fades in with them.
        /// </summary>
        public void Show(ScoreTally tally, ScoreTallyCourses courses, double now)
        {
            float step = double.IsNaN(drawnAt) ? 1 : (float)((now - drawnAt) / FadeMs);
            drawnAt = now;
            bool same = tally != null && tally == shown && courses == shownCourses;
            alpha = Mathf.MoveTowards(alpha, same ? 1 : 0, Mathf.Max(0, step));
            if (alpha <= 0 && !same)
            {
                shown = tally;
                shownCourses = courses;
                if (tally != null) Fill(tally, courses);
            }
            group.alpha = alpha;
            bool active = alpha > 0 || shown != null;
            if (root.gameObject.activeSelf != active) root.gameObject.SetActive(active);
        }

        void Fill(ScoreTally tally, ScoreTallyCourses courses)
        {
            board.sprite = boards[(int)courses];
            for (int i = 0; i < Numbers; i++)
            {
                string text = Count(tally, i).ToString();
                if (texts[i] == text) continue;
                texts[i] = text;
                var list = images[i];
                while (list.Count < text.Length) list.Add(SkinUi.Image("Digit" + list.Count, numbers[i], null));
                for (int k = 0; k < list.Count; k++)
                {
                    bool used = k < text.Length;
                    list[k].gameObject.SetActive(used);
                    if (!used) continue;
                    var digit = digits[text[k] - '0'];
                    list[k].sprite = digit;
                    list[k].rectTransform.sizeDelta = digit.rect.size * (DigitHeight / digit.rect.height);
                    list[k].rectTransform.anchoredPosition = new Vector2((k - (text.Length - 1) / 2f) * DigitPitch * DigitHeight, 0);
                }
            }
        }

        /// <summary>Lets go of the boards cut from the sheet; the table's objects go with their scene.</summary>
        public void Dispose()
        {
            foreach (var sprite in boards) Object.Destroy(sprite);
        }
    }
}
