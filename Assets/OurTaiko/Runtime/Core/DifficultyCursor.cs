using System.Collections.Generic;
using System.Linq;

namespace OurTaiko
{
    /// <summary>
    /// Course-select cursor of the original single-player song select
    /// (src/objects/song_select/player.cpp + difficulty_selection.h). The RPG selector uses
    /// the NEIRO position for its special-move panel.
    /// </summary>
    public sealed class DifficultyCursor
    {
        const int UraPresses = 10;
        readonly List<Difficulty> courses;
        int uraToggle;
        readonly bool hasSkills;

        public Difficulty Selected { get; private set; }
        public bool IsUra { get; private set; }
        public List<Difficulty> Visible => VisibleCourses(courses, IsUra);

        public DifficultyCursor(IEnumerable<Difficulty> courses, bool preferUra, int lastDifficulty, bool hasSkills = false)
        {
            this.hasSkills = hasSkills;
            this.courses = courses.OrderBy(d => d).ToList();
            IsUra = UraMode(this.courses, preferUra);
            Selected = Initial(VisibleCourses(this.courses, IsUra), lastDifficulty);
        }

        /// <summary>Whether the shared column shows Ura: the song has it, and it is preferred or there is no Oni.</summary>
        public static bool UraMode(IList<Difficulty> courses, bool preferred)
            => courses.Contains(Difficulty.Ura) && (preferred || !courses.Contains(Difficulty.Oni));

        /// <summary>The courses that show as columns. Oni and Edit share a column; a standalone Edit is always visible.</summary>
        public static List<Difficulty> VisibleCourses(IList<Difficulty> courses, bool ura)
        {
            ura = UraMode(courses, ura);
            return courses.Where(d => !(d == Difficulty.Oni && ura) && !(d == Difficulty.Ura && !ura)).ToList();
        }

        /// <summary>
        /// Where the cursor starts: the highest visible course not above `last` (Edit counts as Oni),
        /// else the lowest visible one; Back when `last` is below Easy or no course is visible.
        /// </summary>
        public static Difficulty Initial(IList<Difficulty> visible, int last)
        {
            if (last < (int)Difficulty.Easy) return Difficulty.Back;
            var desired = (Difficulty)System.Math.Min(last, (int)Difficulty.Oni);
            var pick = Difficulty.Back;
            foreach (var d in visible)
                if (d >= Difficulty.Easy && d <= Difficulty.Ura && (d > Difficulty.Oni ? Difficulty.Oni : d) <= desired) pick = d;
            if (pick == Difficulty.Back)
                foreach (var d in visible)
                    if (d >= Difficulty.Easy && d <= Difficulty.Ura) return d;
            return pick;
        }

        /// <summary>
        /// One step left: through the courses, then Neiro (with skills), Modifier and Back, where it
        /// stays.
        /// </summary>
        public void Left()
        {
            var visible = Visible;
            if (Selected == Difficulty.Modifier) Selected = Difficulty.Back;
            else if (Selected == Difficulty.Neiro) Selected = Difficulty.Modifier;
            else if (Selected == Difficulty.Back) { }
            else if (visible.Count == 0) Selected = Difficulty.Modifier;
            else if (!visible.Contains(Selected)) Selected = visible[0];
            else if (Selected == visible[0]) Selected = hasSkills ? Difficulty.Neiro : Difficulty.Modifier;
            else Selected = visible[visible.IndexOf(Selected) - 1];
        }

        /// <summary>One step right. Returns true when a right press on Oni/Edit flips the column: every tenth one, counted across leaving the card and coming back until a flip.</summary>
        public bool Right()
        {
            var visible = Visible;
            bool hasUra = courses.Contains(Difficulty.Ura), hasOni = courses.Contains(Difficulty.Oni);
            if ((Selected == Difficulty.Oni || Selected == Difficulty.Ura) && hasUra && hasOni)
            {
                uraToggle = (uraToggle + 1) % UraPresses;
                if (uraToggle == 0) return TryToggleUra();
            }
            else if (Selected == Difficulty.Modifier && hasSkills) Selected = Difficulty.Neiro;
            else if (Selected == Difficulty.Modifier || Selected == Difficulty.Neiro) { if (visible.Count > 0) Selected = visible[0]; }
            else if (Selected == Difficulty.Back) Selected = Difficulty.Modifier;
            else if (visible.Count > 0)
            {
                int index = visible.IndexOf(Selected);
                if (index >= 0 && index == visible.Count - 1) return false;
                Selected = index < 0 ? visible[0] : visible[index + 1];
            }
            return false;
        }

        /// <summary>song_select_2p: when one player flips the Oni/Ura column the other follows, so both see the same cards.</summary>
        public void SyncUra(bool ura)
        {
            if (IsUra == ura || !courses.Contains(Difficulty.Oni) || !courses.Contains(Difficulty.Ura)) return;
            uraToggle = 0;
            IsUra = ura;
            if (Selected == Difficulty.Oni || Selected == Difficulty.Ura) Selected = ura ? Difficulty.Ura : Difficulty.Oni;
        }

        /// <summary>Flips the Oni/Ura column and puts the cursor on it; false when the song lacks either course.</summary>
        public bool TryToggleUra()
        {
            if (!courses.Contains(Difficulty.Oni) || !courses.Contains(Difficulty.Ura)) return false;
            uraToggle = 0;
            IsUra = !IsUra;
            Selected = IsUra ? Difficulty.Ura : Difficulty.Oni;
            return true;
        }
    }
}
