using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using OurTaiko.Battle;
using TMPro;
using UnityEngine;
using static OurTaiko.Battle.BattleMath;

namespace OurTaiko
{
    /// <summary>
    /// The battle's result board: the bond gauge filling through its level-ups, the battle power and
    /// the fight (enemies beaten, or the boss's life) counting up, the chests opening into まほう石, the
    /// window for a special move they unlocked, マオウ's event (the white chests opening into ふしぎ玉
    /// and the window of the reward those paid for), and the jingle and Don's line for what the song
    /// achieved. Ported from PyTaikoGreen's battle_result.lua, GPL-3.0, in its 1280x720 pixels and
    /// 60 fps frames. A boss's first-defeat prize (a costume or a title) is the site's to give, and its
    /// word comes some time after the song (BattlePrizeClaim): its window is the board's last, and
    /// opens only if the prize has come by then.
    /// </summary>
    public sealed class RpgResultScene : MonoBehaviour
    {
        const float PanelIn = 10, StartAt = 30, LevelFrames = 30, CountFrames = 40, StepWait = 20, ChestStep = 25, PlayerWait = 600;
        const float PrizeX = 879, PrizeY = 426, PrizeEnemyDy = -64, BossRewardDy = 68, ChestY = 273;
        const float MoveFrames = 150, CompleteFrames = 240, BannerAt = 104, BossBannerX = 403, BossBannerY = 493, OrbSwap = 15;
        static readonly float[] ChestX = { 773, 851, 929 };
        /// <summary>The reward window's light shafts: x, y, width, height scale, the frame it starts, alpha, in front.</summary>
        static readonly (float X, float Y, float Sx, float Sy, float At, float Alpha, bool Front)[] WindowShafts =
        {
            (-151.65f, 24, 4.801f, .832f, 21, .75f, false), (187.15f, -93.8f, .688f, .466f, 21, 1, true),
            (-241.05f, -47.6f, .828f, .446f, 26, 1, true),
        };
        /// <summary>A shaft's streaks: x, width, the frames it rises from, turns at and ends, its y and height at each.</summary>
        static readonly float[][] Streaks =
        {
            new[] { 0, .75f, 0, 57, 94, 392.3f, 25, -402.6f, 1, 1, 1 },
            new[] { 47.35f, .312f, 34, 89, 134, 210.3f, 70, -422.65f, 1, 1, 1 },
            new[] { 71.35f, .75f, 59, 95, 137, 283.3f, -145, -409.25f, .151f, .904f, .151f },
        };
        /// <summary>A level-up's sparkles: x and y from the flash, scale, and the frame it starts.</summary>
        static readonly float[][] LevelSparkles = { new[] { -59f, -63, 1, 5 }, new[] { 52f, -43, .917f, 6 }, new[] { 22f, 65, .667f, 7 }, new[] { -76f, 3, .833f, 8 } };
        /// <summary>
        /// The complete banner's sparkles: the sprite, x and y from the banner, and by how many
        /// frames its 100-frame twinkle is offset.
        /// </summary>
        static readonly (string Key, float X, float Y, float At)[] BannerSparkles =
        {
            ("complete_sparkle", 2.35f, -41.65f, 10), ("chest_sparkle", 31, -48.65f, 25), ("chest_sparkle", -27, -49.65f, 0),
            ("chest_sparkle", -113, 34.95f, 20), ("complete_sparkle", 95.35f, 33.3f, 0),
        };

        public RectTransform stage;
        [Tooltip("The UI material that adds to what is behind it, for the board's glows.")]
        public Material additive;

        /// <summary>A stretch of the bond gauge: one level, from and to how full, and whether it ends in a level-up.</summary>
        struct Segment { public int Level; public float From, To; public bool Up; }

        SceneSwitcher switcher;
        BattleResultSummary summary;
        BattleView.Layer board, top;
        BattleView.Art art, selectArt;
        BattlePainter o, front;
        /// <summary>
        /// A reward window's words: what kind of reward, its name where a picture does not say it,
        /// and the rows of the tip under it.
        /// </summary>
        sealed class Words
        {
            public TextMeshProUGUI Kind, Name;
            public readonly List<TextMeshProUGUI> Tip = new();
            public void Hide()
            {
                Kind.enabled = false;
                if (Name != null) Name.enabled = false;
                foreach (var row in Tip) row.enabled = false;
            }
        }
        Words moveWords, orbWords, prizeWords;
        const float PlateX = 285, PlateY = 157;
        /// <summary>The player's nameplate on the board.</summary>
        public NameplateView Plate { get; private set; }
        CanvasGroup plateFade;
        /// <summary>The series whose board this is: its pictures, words and sounds.</summary>
        BattleSeries series;
        PackAudio audio;
        readonly HashSet<string> played = new();
        readonly List<Segment> segments = new();
        float frames, expAt, powerAt, fightAt, chestAt, moveAt = -1, moveLength, endAt;
        /// <summary>
        /// マオウ's event: when the stones' panel gives way to the ふしぎ玉's, when its chests open, and
        /// when the window of the reward they paid for comes (-1: none).
        /// </summary>
        float orbSwapAt = -1, orbAt, orbPrizeAt = -1;
        /// <summary>
        /// When the window of what the boss gave on its first defeat comes (-1: none). It is the
        /// board's last part, and is only added when its time (prizeSlot) is reached with a prize
        /// there; `claim` is the prize still to be decided.
        /// </summary>
        float prizeAt = -1, prizeSlot = -1;
        BattlePrizeClaim claim;
        RectTransform wordsRoot;
        const float PrizeFrames = 120;
        /// <summary>The middle of the damage box's window for the boss's picture (121x70, drawn from twice that).</summary>
        const float PortraitX = 602.5f, PortraitY = 502;
        /// <summary>The label key of the prize window's kind line, by the kind of prize.</summary>
        static readonly Dictionary<string, string> PrizeKinds = new()
        {
            [BattlePrize.Song] = "ai_reward_song", [BattlePrize.Costume] = "battle_reward_costume", [BattlePrize.Title] = "ai_reward_title",
        };
        /// <summary>Whether the board shows a prize window for this song.</summary>
        public bool HasPrize => prizeAt >= 0;
        bool started, leaving, skipped, tracked, moveComplete, best, outcomePlayed;
        int moveId;
        string jingle, line;

        public bool Ready => started && frames >= endAt;
        public int Damage => summary?.Round.Damage ?? 0;
        /// <summary>The special move this song's stones unlocked (BattleMoves), -1 when none.</summary>
        public int UnlockedMove => moveAt >= 0 ? moveId : -1;
        /// <summary>The event reward this song's ふしぎ玉 paid for: 1 ハッチャケファイヤー, 2 the EX stage, 0 none.</summary>
        public int OrbReward => orbPrizeAt >= 0 ? summary.After.OrbRewardGiven : 0;

        void Awake()
        {
            switcher = SceneSwitcher.EnsureInstance();
            summary = switcher.PendingBattleResult;
            series = summary != null ? summary.Round.Series : BattleProgress.For(switcher.Lead).Series;
            audio = new PackAudio(key => series.Load<TextAsset>("result_sound/" + key));
            art = new BattleView.Art(series, "result");
            selectArt = new BattleView.Art(series, "select");
            board = new BattleView.Layer(stage, "RPG Result Board");
            var words = SkinUi.Rect("RPG Result Words", stage, 1280, 720);
            words.pivot = new Vector2(0, 1);
            words.TopLeft(0, 0);
            words.localScale = Vector3.one * 1.5f;
            top = new BattleView.Layer(stage, "RPG Result Front");
            o = new BattlePainter(board, art, additive, audio);
            front = new BattlePainter(top, art, additive, audio);
            var touch = SkinUi.Image("Continue", top.Root, null, 1280, 720);
            touch.rectTransform.TopLeft(0, 0);
            touch.color = Color.clear;
            touch.raycastTarget = true;
            touch.gameObject.AddComponent<PointerRelay>().Clicked = Confirm;
            // nameplate_pos: the player's plate over the board's top-left corner, coming in with it.
            // The board is in the skin's 1280x720; a plate is laid out in the stage's 1920x1080.
            var prefab = Resources.Load<NameplateView>(NameplateView.Resource);
            if (summary != null && prefab != null)
            {
                Plate = Instantiate(prefab, stage, false);
                Plate.Place(PlateX * 1.5f, PlateY * 1.5f);
                plateFade = Plate.gameObject.AddComponent<CanvasGroup>();
                plateFade.blocksRaycasts = false;
                plateFade.alpha = 0;
            }
            if (summary != null) Begin(words);
            Draw();
        }

        /// <summary>How full the bond gauge is (0..1); full when there is no next level to fill towards.</summary>
        static float Fill(BattleProgress progress) => progress.NextExperience > 0 ? Mathf.Clamp01(progress.Experience / (float)progress.NextExperience) : 1;

        /// <summary>begin: when each part of the board plays, in frames.</summary>
        void Begin(RectTransform words)
        {
            var round = summary.Round;
            BattleProgress before = summary.Before, after = summary.After;
            tracked = summary.Tracked;
            float t = StartAt;
            if (tracked)
            {
                if (after.Bond == before.Bond) segments.Add(new Segment { Level = before.Bond, From = Fill(before), To = Fill(after) });
                else
                {
                    segments.Add(new Segment { Level = before.Bond, From = Fill(before), To = 1, Up = true });
                    for (int level = before.Bond + 1; level < after.Bond; level++) segments.Add(new Segment { Level = level, To = 1, Up = true });
                    segments.Add(new Segment { Level = after.Bond, To = Fill(after) });
                }
                expAt = t;
                t += segments.Count * LevelFrames + StepWait;
            }
            powerAt = t;
            t += CountFrames + StepWait;
            fightAt = t;
            t += CountFrames + StepWait;
            if (round.IsBoss) t += 30;
            if (tracked)
            {
                chestAt = t;
                t += round.Chests * ChestStep + (round.Chests > 0 ? StepWait : 0);
                if (after.Moves > before.Moves)
                {
                    moveAt = t;
                    moveComplete = after.MoveCost < 0;
                    moveId = BattleMoves.SlotItems(after.Series, after.Moves, false)[after.Moves - 1];
                    moveLength = moveComplete ? CompleteFrames : MoveFrames;
                    t += moveLength;
                    moveWords = MakeWords(words, "battle_reward_move", null, "battle_tip_move");
                }
                if (before.OrbCost > 0)
                {
                    orbSwapAt = t;
                    orbAt = t + OrbSwap;
                    t = orbAt + after.OrbsFound.Count * ChestStep + StepWait;
                    if (after.OrbRewardGiven > 0)
                    {
                        orbPrizeAt = t;
                        t += MoveFrames;
                        // The first reward is a move, shown by its picture; the second opens the EX
                        // stage, named here (upstream gives a song with it, which this game has not).
                        orbWords = after.OrbRewardGiven == 1
                            ? MakeWords(words, "battle_reward_move", null, "battle_tip_move")
                            : MakeWords(words, null, "battle_stage_" + series.ExStage, series.Event.ExTip);
                    }
                }
            }
            if (tracked && summary.Prize != null)
            {
                claim = summary.Prize;
                prizeSlot = t;
                wordsRoot = words;
            }
            endAt = t;
            best = tracked && round.Power > before.BestPower;
            if (!tracked) return;
            // outcome_of: the jingle and Don's line after the last count-up.
            var outcome = round.IsBoss && round.InitialBossHp > 0 && round.BossHp == 0 ? BossOutcome(round)
                : after.Stage > before.Stage ? BattleOutcome.NewStage : best ? BattleOutcome.BestPower : BattleOutcome.None;
            if (outcome == BattleOutcome.None) return;
            var fanfare = series.Fanfare(outcome);
            jingle = fanfare.Jingle;
            line = fanfare.Line;
        }

        /// <summary>
        /// The prize's window opens at its time if the site's word has come; a prize that comes
        /// later is no longer the board's, and is shown as any other reward.
        /// </summary>
        void DecidePrize()
        {
            if (claim == null || frames < prizeSlot) return;
            var prize = claim.Prize;
            if (prize != null)
            {
                prizeAt = prizeSlot;
                endAt += PrizeFrames;
                prizeWords = MakeWords(wordsRoot, PrizeKinds[prize.Kind], null, null, prize.Name);
                claim.Shown();
            }
            else claim.Close();
            claim = null;
        }

        /// <summary>Which boss the round's stage has: the EX stage's, the last stage's or another.</summary>
        BattleOutcome BossOutcome(BattleRound round)
            => round.Stage == series.ExStage ? BattleOutcome.ExBoss : round.Stage >= series.LastStage ? BattleOutcome.LastBoss : BattleOutcome.Boss;

        void Update()
        {
            if (leaving || switcher.IsInputBlocked) return;
            if (!started)
            {
                started = true;
                audio.Music("battle_bgm");
                if (summary != null) audio.Effect("vo_call");
            }
            frames += Time.unscaledDeltaTime * 60;
            DecidePrize();
            if (summary != null) Sounds();
            Draw();
            if (InputManager.GetKeyDown(InputKey.Back) || frames >= endAt + PlayerWait) Leave();
            else if (InputManager.GetKeyDown(InputKey.Confirm) || InputManager.PlayerKeyDown(InputKey.LeftDon)
                || InputManager.PlayerKeyDown(InputKey.RightDon)) Confirm();
        }

        /// <summary>once: true the first time `at` is reached; a skip to the end passes the rest silently.</summary>
        bool Once(string key, float at) => frames >= at && played.Add(key) && !skipped;

        /// <summary>
        /// A reward window's words, made hidden, from the series' result/labels in the player's
        /// language (English where a label lacks it).
        /// </summary>
        /// <param name="kind">The label key of the kind line; null writes EX.</param>
        /// <param name="name">The label key of the name; null for a reward its picture names.</param>
        /// <param name="tip">The label key of the tip, a row for each of its lines; null for none.</param>
        /// <param name="named">Gives the name as it is instead of a label.</param>
        Words MakeWords(RectTransform parent, string kind, string name, string tip, string named = null)
        {
            var labels = JObject.Parse(series.Load<TextAsset>("result/labels").text);
            string language = L10n.Language == "zh-Hans" ? "zh" : L10n.Language;
            string Label(string key) => (string)labels[key][language] ?? (string)labels[key]["en"];
            var made = new Words { Kind = SkinUi.Text("Reward Kind", parent, 26) };
            made.Kind.text = kind != null ? Label(kind) : "EX";
            if (name != null || named != null)
            {
                made.Name = SkinUi.Text("Reward Name", parent, 30);
                made.Name.text = named ?? Label(name);
                made.Name.Squeeze(250);
            }
            foreach (string row in tip != null ? Label(tip).Split('\n') : System.Array.Empty<string>())
            {
                var text = SkinUi.Text("Reward Tip", parent, 20);
                text.color = Color.black;
                text.text = row;
                text.UseUiFont();
                made.Tip.Add(text);
            }
            made.Hide();
            return made;
        }

        void Play(string sound) => audio.Effect(sound);

        /// <summary>The board's sounds and voices, each once as the frame of its part is reached.</summary>
        void Sounds()
        {
            var round = summary.Round;
            for (int i = 0; i < segments.Count; i++)
            {
                float at = expAt + i * LevelFrames;
                if (Once("exp" + i, at)) Play("num_up");
                if (segments[i].Up)
                {
                    if (Once("lvup" + i, at + LevelFrames)) { Play("se_lvup"); if (i == 0) Play("vo_lvup"); }
                }
                else if (Once("exp_end" + i, at + LevelFrames)) Play("se_gauge_kime");
            }
            if (Once("power", powerAt)) Play("num_up");
            if (Once("power_end", powerAt + CountFrames)) { Play("se_gauge_kime"); Play("se_power_up"); }
            if (Once("fight", fightAt)) { Play("num_up"); Play("vo_dondon"); }
            if (Once("fight_end", fightAt + CountFrames))
            {
                Play("se_gauge_kime");
                if (round.IsBoss)
                {
                    bool won = round.BossHp == 0;
                    Play(won ? "se_boss_win" : "vo_boss_fail");
                    if (won) { Play("vo_boss_win"); audio.Jingle(series.Fanfare(BossOutcome(round)).Win); }
                }
            }
            if (tracked)
            {
                for (int i = 0; i < round.Chests; i++)
                    if (Once("chest" + i, chestAt + i * ChestStep)) { Play("se_treasure"); Play("se_gohoubi_light"); Play("se_treasure_small"); }
                if (moveAt >= 0 && Once("reward", moveAt)) { Play("se_reward_window"); Play("vo_reward_get"); }
                if (moveComplete && Once("complete", moveAt + BannerAt)) { Play("se_complete"); Play("se_gohoubi_stamp"); }
                var found = summary.After.OrbsFound;
                for (int i = 0; orbSwapAt >= 0 && i < found.Count; i++)
                    if (Once("orb_chest" + i, orbAt + i * ChestStep))
                    {
                        Play("se_treasure"); Play("se_gohoubi_light");
                        Play(found[i] >= 5 ? "se_treasure_big" : "se_treasure_small");
                    }
                if (orbPrizeAt >= 0 && Once("orb_prize", orbPrizeAt)) { Play("se_reward_window"); Play("vo_reward_get"); }
                if (prizeAt >= 0 && Once("prize", prizeAt)) { Play("se_reward_window"); Play("vo_reward_get"); }
            }
            if (jingle != null && frames >= endAt && !outcomePlayed)
            {
                outcomePlayed = true;
                audio.Jingle(jingle);
                Play(line);
            }
        }

        /// <summary>decide: the first press skips to the end of the count-ups, the next leaves.</summary>
        public void Confirm()
        {
            if (leaving || switcher.IsInputBlocked || !started) return;
            if (!Ready)
            {
                // The prize's window is decided where the skip passes it, and is then skipped too.
                frames = endAt;
                DecidePrize();
                frames = endAt;
                skipped = true;
                Draw();
            }
            else Leave();
        }

        void Leave()
        {
            leaving = true;
            LetPrizeGo();
            audio.Dispose();
            switcher.SwitchScene(summary == null ? SceneSwitcher.RpgSelectScene : SceneSwitcher.StoryRoomScene);
        }

        void OnDestroy()
        {
            LetPrizeGo();
            audio.Dispose();
        }

        /// <summary>Left before the prize's window: it is shown as any other reward.</summary>
        void LetPrizeGo()
        {
            claim?.Close();
            claim = null;
        }

        /// <summary>0 to 1 over `length` frames from `at`; Blend goes from a to b by it, Bulge is 0 at both ends and 1 in the middle.</summary>
        static float Ramp(float t, float at, float length) => Mathf.Clamp01((t - at) / length);
        static float Blend(float a, float b, float u) => a + (b - a) * u;
        static float Bulge(float u) => 1 - Mathf.Abs(2 * u - 1);
        /// <summary>pop: a number lands at 1.4 times its size and settles.</summary>
        static float Pop(float t, float at)
        {
            if (t < at) return 0;
            float u = t - at;
            return u < 6 ? Blend(1.4f, .9f, u / 6) : u < 10 ? Blend(.9f, 1, (u - 6) / 4) : 1;
        }

        /// <summary>number: digits ending at `right`.</summary>
        /// <returns>The x left of the first.</returns>
        float Number(string key, int value, float right, float y, float step, float fade = 1, float s = 1)
        {
            value = Mathf.Max(0, value);
            float x = right;
            do
            {
                o.Spr(key, x, y, frame: value % 10, s: s, fade: fade);
                value /= 10;
                x -= step;
            } while (value > 0);
            return x;
        }

        /// <summary>bar: a gauge squeezed to `u` of its width from its left end.</summary>
        void Bar(string key, float left, float y, float width, float u, float fade, int frame = 0)
        {
            if (u > 0) o.Spr(key, left + width * u * .5f, y, sx: u, sy: 1, fade: fade, frame: frame);
        }

        void Draw()
        {
            var round = summary?.Round;
            board.Begin();
            top.Begin();
            if (plateFade != null) plateFade.alpha = started ? Ramp(frames, 0, PanelIn) : 0;
            moveWords?.Hide();
            orbWords?.Hide();
            prizeWords?.Hide();
            int stageNumber = round?.Stage ?? 1;
            o.Spr("stage", 640, 360, frame: series.ResultBackdrop(stageNumber));
            o.Spr("header_band", 638, 47);
            o.Spr("title", 182, 45);
            if (round != null)
            {
                o.Spr("song_count", 323, 44, frame: Mathf.Clamp(summary.SongNumber - 1, 0, 3));
                o.Spr("stage_plate", 110, 115);
                if (stageNumber == series.ExStage) o.Spr("stage_ex", 133, 107);
                else Number("stage_digits", stageNumber, 138, 107, 10);
            }
            if (Ready) o.Spr("skip_hint", 1082, 688, fade: .6f + .4f * Mathf.Cos(frames / 20));
            if (round != null && started)
            {
                float fade = Ramp(frames, 0, PanelIn);
                string side = summary.Seat == 1 ? "_2p" : "";
                if (round.IsBoss) o.Spr("panel_boss" + side, 646, 380, fade: fade);
                else o.Spr("panel_enemy" + side, 645, 345, fade: fade);
                o.Spr("difficulty", 620, 212, frame: Mathf.Clamp(round.Difficulty, 0, 4), fade: fade);
                DrawBond(fade);
                DrawPower(round, fade);
                DrawFight(round, fade);
                if (prizeAt >= 0 && frames >= prizeAt)
                    DrawWindow(fade, frames - prizeAt, round.IsBoss, prizeWords, false, 0);
                else if (orbPrizeAt >= 0 && frames >= orbPrizeAt)
                    DrawWindow(fade, frames - orbPrizeAt, round.IsBoss, orbWords, false, series.EventMove);
                else if (moveAt >= 0 && frames >= moveAt && frames < moveAt + moveLength)
                    DrawWindow(fade, frames - moveAt, round.IsBoss, moveWords, moveComplete, moveId);
                else if (orbSwapAt >= 0 && frames >= orbSwapAt)
                {
                    float u = Ramp(frames, orbSwapAt, OrbSwap);
                    if (u < 1) DrawReward(round, fade * (1 - u), false);
                    DrawReward(round, fade * u, true);
                }
                else if (tracked) DrawReward(round, fade, false);
            }
            board.End();
            top.End();
        }

        /// <summary>
        /// The bond panel: the partner, the gauge filling through its segments and the level, and
        /// after a level-up its flash, glow, text and sparkles.
        /// </summary>
        void DrawBond(float fade)
        {
            o.Spr("bond_panel", 491, 288, fade: fade);
            o.Spr("partner", 369, 282, s: .62f, fade: fade);
            o.Spr("exp_gauge_back", 550, 329, fade: fade);
            int level = summary.Before.Bond;
            float fill = 0, upAt = -1;
            if (tracked)
            {
                float t = frames - expAt;
                int index = Mathf.Clamp(Mathf.FloorToInt(t / LevelFrames), 0, segments.Count - 1);
                var segment = segments[index];
                level = segment.Level;
                fill = Blend(segment.From, segment.To, EaseOut(Ramp(t, index * LevelFrames, LevelFrames)));
                if (t >= LevelFrames)
                    for (int i = index - 1; i >= 0; i--)
                        if (segments[i].Up) { upAt = expAt + (i + 1) * LevelFrames; break; }
                if (t < 0) { level = summary.Before.Bond; fill = segments[0].From; }
            }
            Bar(fill >= 1 ? "exp_gauge_full" : "exp_gauge_fill", 440, 329, 220, fill, fade);
            o.Spr("exp_gauge_frame", 550, 329, fade: fade);
            Number(upAt >= 0 ? "bond_digits_up" : "bond_digits", level, 644, 298, 24, fade, upAt >= 0 ? Pop(frames, upAt) : 1);
            if (upAt < 0) return;
            float u = frames - upAt;
            o.Spr("bond_glow", 637, 297, add: true, fade: fade * (1 - Ramp(u, 0, 20)));
            float flash = Ramp(u, 0, 15);
            o.Spr("levelup_flash", 375, 292, add: true, s: Blend(1, 1.3f, flash), fade: fade * (1 - flash));
            o.Spr("levelup_gauge", 550, 329, sx: .995f, sy: 1.1f, fade: fade);
            o.Spr("levelup_glow", 550, 327, fade: fade * (.6f + .4f * Mathf.Cos(u / 10)));
            if (u >= 25) o.Spr("levelup_shine", 550, 329, sx: 1.032f, sy: 1.1f, add: true, fade: fade);
            o.Spr("levelup_text", 550, 327, s: Pop(frames, upAt), fade: fade);
            foreach (var s in LevelSparkles)
            {
                float v = u - s[3];
                if (v >= 0 && v < 80) o.Spr("levelup_sparkle", 374 + s[0], 292 + s[1], s: s[2], add: true, fade: fade * Bulge(v % 40 / 40));
            }
        }

        /// <summary>The battle power counting up, then the bubble with how far it passed the best one.</summary>
        void DrawPower(BattleRound round, float fade)
        {
            float u = EaseOut(Ramp(frames, powerAt, CountFrames));
            o.Spr("power_box", 491, 404, fade: fade);
            Number("count_digits", Mathf.FloorToInt(round.Power * u), 633, 403, 23, fade);
            if (!best || frames < powerAt + CountFrames) return;
            float t = frames - powerAt - CountFrames;
            float y = 369 + Blend(47, 0, EaseOut(Ramp(t, 0, 15))) - 3 * Mathf.Sin(t / 20);
            float shown = fade * Ramp(t, 0, 15);
            o.Spr("best_bubble", 560, y, s: .934f, fade: shown);
            float left = Number("best_digits", round.Power - summary.Before.BestPower, 659, y + 1, 15, shown);
            o.Spr("best_plus", left + 2, y + 1, fade: shown);
        }

        /// <summary>
        /// The enemies beaten counting up; for a boss the damage, its life falling from where the
        /// song found it, and then the banner: beaten, or to be fought again.
        /// </summary>
        void DrawFight(BattleRound round, float fade)
        {
            float u = EaseOut(Ramp(frames, fightAt, CountFrames));
            if (!round.IsBoss)
            {
                o.Spr("kills_box", 491, 480, fade: fade);
                Number("count_digits", Mathf.FloorToInt(round.Kills * u), 633, 493, 23, fade);
                return;
            }
            o.Spr("damage_box", 491, 527, fade: fade);
            // The box's window beside the life bar shows the stage's boss, as the original game
            // does (boss_portrait_<stage>, this game's own pictures; YataiDON's skin leaves the
            // window black). A series without one keeps the window as the box draws it.
            o.Spr("boss_portrait_" + round.Stage, PortraitX, PortraitY, .5f, fade: fade);
            Number("damage_digits", Mathf.FloorToInt(round.Damage * u), 645, 562, 20, fade);
            float max = Mathf.Max(1, round.BossMax);
            float before = round.InitialBossHp / max, now = Blend(round.InitialBossHp, round.BossHp, u) / max;
            o.Spr("boss_gauge_back", 429, 525, fade: fade);
            Bar("boss_gauge_lost", 319, 525, 220, before, fade);
            Bar("boss_gauge_fill", 319, 525, 220, now, fade, now > .5f ? 0 : now > .2f ? 1 : 2);
            o.Spr("boss_life_frame", 427, 518, fade: fade);
            if (now > 0) o.Spr("boss_gauge_marker", 319 + 220 * now, 524, fade: fade);
            float t = frames - fightAt - CountFrames;
            if (t < 0) return;
            // draw_boss_banner: beaten, or to be fought again.
            if (round.BossHp == 0)
            {
                float w = t < 16 ? Mathf.Min(t / 7, (16 - t) / 9) : t < 21 ? 0 : Bulge((t - 21) % 70 / 70);
                o.Spr("boss_clear_burst", BossBannerX, BossBannerY + 1, sx: 1 + .059f * w, sy: 1 + .077f * w, fade: fade);
                o.Spr("boss_clear_text", BossBannerX, BossBannerY - 1, s: 1 + .04f * Bulge(Ramp(t, 0, 15)), fade: fade);
            }
            else
            {
                float w = t < 19 ? t / 19 * .25f : Bulge((t - 19) % 71 / 71);
                o.Spr("boss_replay_cloud", BossBannerX - 1, BossBannerY - 8, s: 1 + .035f * w, fade: fade * Ramp(t, 0, 6));
                if (t >= 6) o.Spr("boss_replay_text", BossBannerX, BossBannerY - 10, fade: fade);
            }
        }

        /// <summary>
        /// draw_reward: the chests opening into stones (or the white chests into ふしぎ玉), and what is
        /// held over what the next reward asks for.
        /// </summary>
        void DrawReward(BattleRound round, float fade, bool orbs)
        {
            BattleProgress before = summary.Before, after = summary.After;
            float dy = round.IsBoss ? BossRewardDy : 0;
            string pre = orbs ? "orb_" : "";
            float at0 = orbs ? orbAt : chestAt;
            float gotAt = orbs ? orbPrizeAt : moveAt;
            bool got = gotAt >= 0 && frames >= gotAt;
            bool complete = orbs ? after.OrbsDone && (gotAt < 0 || got) : after.MoveCost < 0 && (gotAt < 0 || got);
            o.Spr("reward_back", 849, 343 + dy, fade: fade);
            if (complete) { o.Spr("reward_complete", 850, 352 + dy, fade: fade); return; }
            o.Spr(orbs ? "orb_label" : "stone_label", 848, 194 + dy, fade: fade);
            int count = orbs ? before.Orbs : before.Stones;
            int chests = orbs ? after.OrbsFound.Count : round.Chests;
            for (int i = 0; i < chests && i < ChestX.Length; i++)
            {
                float at = at0 + i * ChestStep, x = ChestX[i], y = ChestY + dy;
                if (frames < at) { o.Spr(pre + "chest_closed", x, y, fade: fade); continue; }
                // A stone chest holds what the series' chests do; a white chest says how many ふしぎ玉 it held.
                int n = orbs ? after.OrbsFound[i] : after.Series.ChestStones;
                count += n;
                float t = frames - at;
                float glow = t < 72 ? Blend(1, .578f, t / 72) : .578f + .422f * Bulge((t - 72) % 104 / 104);
                if (n >= 5)
                {
                    o.Spr(pre + "chest_glow", x, y, fade: fade * glow);
                    o.Spr(pre + "chest_open", x, y - 4, fade: fade);
                }
                else
                {
                    o.Spr(pre + "chest_glow_small", x, y, fade: fade * glow);
                    o.Spr(pre + "chest_open_small", x, y, fade: fade);
                    if (n >= 3)
                    {
                        float rays = t < 32 ? 1 - t / 32 : t < 52 ? (t - 32) / 20 : 1 - .22f * Bulge((t - 52) % 104 / 104);
                        o.Spr("chest_rays", x, y, fade: fade * rays);
                    }
                }
                o.Spr(orbs ? "orb_chest_orbs" : "chest_stones", x, y - (30 + 10 * EaseOut(Ramp(t, 0, 10))),
                    frame: n >= 5 ? 2 : n >= 3 ? 1 : 0, s: Pop(frames, at), fade: fade);
                if (t < 20) o.Spr("chest_sparkle", x + 30, y - 30, s: 1 + t / 20, fade: fade * (1 - t / 20));
            }
            int cost = orbs ? before.OrbCost : before.MoveCost;
            if (got) { count = orbs ? after.Orbs : after.Stones; cost = orbs ? after.OrbCost : after.MoveCost; }
            Number("stone_digits", count, 826, 357 + dy, 25, fade);
            o.Spr("stone_slash", 862, 357 + dy, fade: fade);
            if (cost >= 0) Number("stone_digits", cost, 940, 357 + dy, 25, fade);
            if (orbs) o.Spr("orb_next_box", 849, 446 + dy, fade: fade * .891f);
            else o.Spr("next_box", 849, 448 + dy, fade: fade);
        }

        /// <summary>
        /// draw_window: the window that announces a reward: the move by its picture or the reward by
        /// name, and the tip under it.
        /// </summary>
        void DrawWindow(float fade, float t, bool boss, Words words, bool complete, int move)
        {
            float grow = Ramp(t, 0, 16), settle = Ramp(t, 16, 3);
            float sx = Blend(Blend(1, 1.25f, grow), 1, settle), sy = Blend(Blend(.14f, 1.25f, grow), 1, settle);
            float a = fade * grow;
            float cy = PrizeY + (boss ? 0 : PrizeEnemyDy) + Blend(8, 0, grow);
            void Part(BattlePainter p, string key, float ox, float oy, float s = 1, float px = float.NaN, float py = float.NaN, float alpha = 1)
                => p.Spr(key, PrizeX + ox * sx, cy + oy * sy, sx: (float.IsNaN(px) ? s : px) * sx, sy: (float.IsNaN(py) ? s : py) * sy, fade: alpha * a);
            void Label(TextMeshProUGUI text, float oy, float alpha)
            {
                text.enabled = alpha > 0;
                text.alpha = alpha;
                text.rectTransform.Center(PrizeX, cy + oy * sy);
            }
            void Shafts(BattlePainter p, bool inFront)
            {
                foreach (var shaft in WindowShafts)
                {
                    if (shaft.Front != inFront || t < shaft.At) continue;
                    float l = (t - shaft.At) % 138;
                    foreach (var s in Streaks)
                    {
                        if (l < s[2] || l > s[4]) continue;
                        bool rise = l <= s[3];
                        float u = rise ? (l - s[2]) / (s[3] - s[2]) : (l - s[3]) / (s[4] - s[3]);
                        float y = rise ? Blend(s[5], s[6], u) : Blend(s[6], s[7], u);
                        float ys = rise ? Blend(s[8], s[9], u) : Blend(s[9], s[10], u);
                        Part(p, "window_streak", shaft.X + s[0] * shaft.Sx, shaft.Y + y * shaft.Sy, px: s[1] * shaft.Sx, py: ys * shaft.Sy,
                            alpha: shaft.Alpha * (rise ? u : 1 - u));
                    }
                }
            }
            float breath = t < 21 ? 1 : 1 - .7f * Bulge((t - 21) % 94 / 94);
            Shafts(o, false);
            Part(o, "reward_window_glow", 0, 0, alpha: t < 21 ? 1 : .6f + .4f * Bulge((t - 21) % 94 / 94));
            Part(o, "reward_window", 0, 0);
            float h = t % 130;
            foreach (var (word, x, at) in new[] { ("reward_new", -110f, 0f), ("reward_get", 2f, 22f), ("reward_got", 118f, 40f) })
            {
                float u = h - at;
                Part(o, word, x, -123 - (u >= 0 && u < 21 ? 7 * (1 - Mathf.Abs(u - 10) / 10) : 0));
            }
            float plate = t < 12 ? 1 : t < 17 ? Blend(1, 1.222f, (t - 12) / 5) : Blend(1.222f, 1, Ramp(t, 17, 3));
            if (t >= 21) Part(o, "reward_plate_glow", 1, -16, alpha: breath);
            Part(o, "reward_plate", 0, -15, plate);
            Label(words.Kind, -32, a * Ramp(t, 12, 8));
            if (words.Name != null) Label(words.Name, -2, a * Ramp(t, 12, 8));
            else top.Sprite(selectArt, "skill_name", PrizeX, cy - 2 * sy, sx, sy, 0, Ramp(t, 12, 8) * a, null, frame: move);
            bool banner = complete && t >= BannerAt;
            if (!banner)
                for (int i = 0; i < words.Tip.Count; i++) Label(words.Tip[i], 80 + (i - (words.Tip.Count - 1) / 2f) * 26, a * Ramp(t, 17, 3));
            Shafts(front, true);
            if (!banner) return;
            float v = t - BannerAt;
            float stamp = v < 5 ? Blend(1, 1.83f, v / 5) : v < 14 ? Blend(1.715f, .915f, (v - 6) / 8) : Blend(.943f, 1, Ramp(v, 14, 2));
            Part(front, "complete_banner", -1, 85, stamp, alpha: Ramp(v, 0, 5));
            foreach (var k in BannerSparkles)
                Part(front, k.Key, k.X - 1, k.Y + 85, alpha: Ramp(v, 0, 5) * Bulge((v - k.At + 50) % 100 / 100));
        }
    }
}
