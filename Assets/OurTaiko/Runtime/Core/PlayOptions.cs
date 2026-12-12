using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace OurTaiko
{
    public enum RandomMode { Off, Kimagure, Detarame }

    /// <summary>
    /// The badge of one option that changes the play (mod_baisaku / mod_speed_x*, mod_doron, mod_abekobe,
    /// mod_kimagure, mod_detarame).
    /// </summary>
    public enum OptionBadge { Speed, Doron, Abekobe, Kimagure, Detarame }

    /// <summary>
    /// The local player's 演奏オプション (scores.h PlayerData modifier_* / neiro_index). Saved as JSON next to
    /// the scores, the role scores_manager.save_player_data plays when the option panel closes.
    /// </summary>
    [Serializable]
    public sealed class PlayOptions
    {
        public const int DefaultSpeed = 10, MinSpeed = 1, MaxSpeed = 40, Mute = -1;
        /// <summary>One Nijiiro badge per speed value (mod_speed_x1_1 .. mod_speed_x4), in this order.</summary>
        public static readonly int[] SpeedBadgeValues = { 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 25, 30, 35, 40 };

        public bool auto;
        public int speed = DefaultSpeed; // tenths: 10 = x1.0
        public bool display;             // ドロン: notes are not drawn
        public bool inverse;             // あべこべ
        public RandomMode random;        // ランダム
        public int neiro;                // hit-sound set; Mute (-1) = 無音

        [NonSerialized] string path;
        static PlayOptions shared, second;

        /// <summary>
        /// 1P's options, from options.json. Tests replace it with an unsaved instance so they never touch
        /// the player's options.
        /// </summary>
        public static PlayOptions Shared
        {
            get => shared ??= Load(System.IO.Path.Combine(GamePaths.Root, "options.json"));
            set => shared = value;
        }
        /// <summary>2P's own options (the same panel, opened by 2P), kept apart from 1P's.</summary>
        public static PlayOptions Second
        {
            get => second ??= Load(System.IO.Path.Combine(GamePaths.Root, "options_2p.json"));
            set => second = value;
        }
        /// <summary>The options of a seat (0 1P, 1 2P); a lone player's are their side's (SceneSwitcher.Lead).</summary>
        public static PlayOptions ForSeat(int seat) => seat == 1 ? Second : Shared;

        /// <summary>
        /// The options saved in a file, out-of-range values put right; the defaults when it is missing or
        /// unreadable. Save writes back to the same file.
        /// </summary>
        public static PlayOptions Load(string path)
        {
            var options = new PlayOptions();
            try
            {
                if (File.Exists(path)) JsonUtility.FromJsonOverwrite(File.ReadAllText(path), options);
            }
            catch (Exception error) { Log.Warn("Settings", "Ignoring unreadable options file: " + error.Message); }
            options.path = path;
            options.speed = Math.Max(MinSpeed, Math.Min(MaxSpeed, options.speed));
            if (!Enum.IsDefined(typeof(RandomMode), options.random)) options.random = RandomMode.Off;
            if (options.neiro < Mute) options.neiro = 0;
            return options;
        }

        /// <summary>Writes only options that came from a file path; unsaved instances stay in memory.</summary>
        public void Save()
        {
            if (string.IsNullOrEmpty(path)) return;
            string directory = System.IO.Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            string temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonUtility.ToJson(this, true));
            if (File.Exists(path)) File.Delete(path);
            File.Move(temporary, path);
        }

        /// <summary>modifier.cpp speed_step: 0.1 steps up to 2.0, then 3.0 and 4.0, wrapping at both ends.</summary>
        public static int StepSpeed(int value, int direction)
        {
            if (direction > 0)
            {
                if (value >= 40) return 1;
                if (value >= 30) return 40;
                if (value >= 20) return 30;
                return value + 1;
            }
            if (value <= 1) return 40;
            if (value <= 20) return value - 1;
            if (value <= 30) return 20;
            return 30;
        }

        /// <summary>What one play was played with: an unsaved copy, so later changes on the option panel leave it be.</summary>
        public PlayOptions Copy()
        {
            var copy = (PlayOptions)MemberwiseClone();
            copy.path = null;
            return copy;
        }

        /// <summary>Takes every option of `other`; where this one is saved, if anywhere, does not change.</summary>
        public void CopyFrom(PlayOptions other)
        {
            auto = other.auto; speed = other.speed; display = other.display; inverse = other.inverse;
            random = other.random; neiro = other.neiro;
        }

        /// <summary>
        /// The badges of the options that change the play, in the cabinet's order: speed, ドロン, あべこべ,
        /// ランダム (Player::draw_modifiers, result_player.lua). Speed has one only above x1.0. Auto and the
        /// hit sound have none.
        /// </summary>
        public List<OptionBadge> Badges()
        {
            var badges = new List<OptionBadge>();
            if (SpeedBadge(speed) >= 0) badges.Add(OptionBadge.Speed);
            if (display) badges.Add(OptionBadge.Doron);
            if (inverse) badges.Add(OptionBadge.Abekobe);
            if (random == RandomMode.Kimagure) badges.Add(OptionBadge.Kimagure);
            else if (random == RandomMode.Detarame) badges.Add(OptionBadge.Detarame);
            return badges;
        }

        /// <summary>Index into SpeedBadgeValues of the badge for a speed: the nearest lower value, or -1 at x1.0 and below.</summary>
        public static int SpeedBadge(int speed)
        {
            int best = -1;
            for (int i = 0; i < SpeedBadgeValues.Length; i++)
                if (SpeedBadgeValues[i] <= speed) best = i;
            return speed > DefaultSpeed ? best : -1;
        }
    }

    /// <summary>
    /// tja.cpp apply_modifiers, run on the parsed chart before play: inverse, then random, then speed.
    /// ドロン only marks notes hidden; bar lines stay visible (the original also hid them).
    /// </summary>
    public static class ChartModifiers
    {
        /// <summary>
        /// Each don / ka note independently changes colour with this chance (not the original's
        /// objects/5 x level pick, which also counted bar lines and rolls).
        /// </summary>
        public const double KimagureChance = 0.3, DetarameChance = 0.5;

        /// <summary>The notes ランダム flipped in each prepared chart, for the play's record (PlayRecord.Flipped).</summary>
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TaikoChart, List<int>> flippedNotes
            = new System.Runtime.CompilerServices.ConditionalWeakTable<TaikoChart, List<int>>();
        /// <summary>
        /// The notes ランダム flipped when Apply prepared this chart (indexes into its Notes); none before that.
        /// </summary>
        public static IReadOnlyList<int> FlippedIn(TaikoChart chart)
            => flippedNotes.TryGetValue(chart, out var flipped) ? flipped : (IReadOnlyList<int>)Array.Empty<int>();

        /// <summary>A recorded play's chart again: the same options, and ランダム's flips as they fell.</summary>
        public static void Apply(TaikoChart chart, Online.PlayRecord record)
        {
            var flipped = new HashSet<int>(record.Flipped);
            double speed = record.Speed / (double)PlayOptions.DefaultSpeed;
            for (int i = 0; i < chart.Notes.Count; i++)
            {
                var note = chart.Notes[i];
                if (record.Display) note.Display = false;
                if (record.Inverse) note.Kind = Swap(note.Kind);
                if (flipped.Contains(i)) note.Kind = Swap(note.Kind);
                note.ScrollX *= speed;
            }
            foreach (var bar in chart.Bars) bar.ScrollX *= speed;
            NoteMoji.Assign(chart);
            flippedNotes.Remove(chart);
            flippedNotes.Add(chart, new List<int>(record.Flipped));
        }

        /// <summary>
        /// Changes a parsed chart by the options, drawing ランダム's flips from `random` and keeping them
        /// for FlippedIn.
        /// </summary>
        public static void Apply(TaikoChart chart, PlayOptions options, System.Random random)
        {
            var flips = new List<int>();
            double chance = options.random == RandomMode.Kimagure ? KimagureChance
                : options.random == RandomMode.Detarame ? DetarameChance : 0;
            double speed = options.speed / (double)PlayOptions.DefaultSpeed;
            for (int i = 0; i < chart.Notes.Count; i++)
            {
                var note = chart.Notes[i];
                if (options.display) note.Display = false;
                if (options.inverse) note.Kind = Swap(note.Kind);
                if (chance > 0 && Swap(note.Kind) != note.Kind && random.NextDouble() < chance) { note.Kind = Swap(note.Kind); flips.Add(i); }
                note.ScrollX *= speed;
            }
            flippedNotes.Remove(chart);
            flippedNotes.Add(chart, flips);
            foreach (var bar in chart.Bars) bar.ScrollX *= speed;
            // apply_modifiers ends with modifier_moji, so the text follows swapped colours.
            NoteMoji.Assign(chart);
        }

        static NoteKind Swap(NoteKind kind) => kind switch
        {
            NoteKind.Don => NoteKind.Ka,
            NoteKind.Ka => NoteKind.Don,
            NoteKind.BigDon => NoteKind.BigKa,
            NoteKind.BigKa => NoteKind.BigDon,
            _ => kind,
        };
    }
}
