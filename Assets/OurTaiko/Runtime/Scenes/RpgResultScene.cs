using OurTaiko.Battle;
using UnityEngine;

namespace OurTaiko
{
    // Adapted from PyTaikoGreen's BattleResultBoard, in its 1280x720 coordinates and 60 Hz timing.
    public sealed class RpgResultScene : MonoBehaviour
    {
        public RectTransform stage;

        SceneSwitcher switcher;
        BattleResultSummary summary;
        BattleView.Layer board;
        BattleView.Art art;
        readonly PackAudio audio = new(key => Resources.Load<TextAsset>("EnsoBattle/sound/" + key));
        float frames, powerAt, fightAt, chestAt, revealEnd;
        bool started, leaving;
        public bool Ready => started && frames >= revealEnd;
        public int Damage => summary?.Round.Damage ?? 0;

        void Awake()
        {
            art = new BattleView.Art("result");
            switcher = SceneSwitcher.EnsureInstance();
            summary = switcher.PendingBattleResult;
            board = new BattleView.Layer(stage, "RPG Result Board");
            var touch = SkinUi.Image("Continue", board.Root, null, 1280, 720);
            touch.rectTransform.TopLeft(0, 0);
            touch.color = Color.clear;
            touch.raycastTarget = true;
            touch.gameObject.AddComponent<PointerRelay>().Clicked = Confirm;
            if (summary != null)
            {
                var round = summary.Round;
                powerAt = 50 + 30 * (1 + summary.After.Bond - summary.Before.Bond);
                fightAt = powerAt + 60;
                chestAt = fightAt + (round.IsBoss ? 90 : 60);
                revealEnd = chestAt + (round.Chests == 0 ? 0 : 25 * round.Chests + 20);
            }
            Draw();
        }

        void Update()
        {
            if (leaving || switcher.IsInputBlocked) return;
            if (!started)
            {
                started = true;
                audio.Music("battle_bgm");
                if (summary != null) audio.Effect("vo_call");
            }
            float previous = frames;
            frames += Time.unscaledDeltaTime * 60;
            if (summary != null)
            {
                if (previous < powerAt + 40 && frames >= powerAt + 40) audio.Effect("se_kime");
                if (previous < fightAt + 40 && frames >= fightAt + 40)
                    audio.Effect(summary.Round.IsBoss && summary.Round.BossHp == 0 ? "se_boss_win" : "se_kime");
                for (int i = 0; i < summary.Round.Chests; i++)
                    if (previous < chestAt + 25 * i && frames >= chestAt + 25 * i) audio.Effect("se_treasure");
            }
            Draw();
            if (InputManager.GetKeyDown(InputKey.Back) || frames >= revealEnd + 600) Leave();
            else if (InputManager.GetKeyDown(InputKey.Confirm) || InputManager.PlayerKeyDown(InputKey.LeftDon)
                || InputManager.PlayerKeyDown(InputKey.RightDon)) Confirm();
        }

        public void Confirm()
        {
            if (leaving || switcher.IsInputBlocked || !started) return;
            if (!Ready) { frames = revealEnd; Draw(); }
            else Leave();
        }

        void Leave()
        {
            leaving = true;
            audio.Dispose();
            switcher.SwitchScene(summary == null ? SceneSwitcher.RpgSelectScene : SceneSwitcher.StoryRoomScene);
        }

        void OnDestroy() => audio.Dispose();

        float Ramp(float at, float duration) => Mathf.Clamp01((frames - at) / duration);
        float Count(float at) => 1 - Mathf.Pow(1 - Ramp(at, 40), 2);

        void Draw()
        {
            var round = summary?.Round;
            board.Begin();
            board.Put(art, "stage", frame: (round?.Stage ?? 1) - 1);
            board.Put(art, "header_band", 638, 47);
            board.Put(art, "title", 182, 45);
            if (round != null)
            {
                board.Put(art, "song_count", 323, 44, frame: Mathf.Clamp(summary.SongNumber - 1, 0, 3));
                board.Put(art, "stage_plate", 110, 115);
                if (round.Stage == 11) board.Put(art, "stage_ex", 133, 107);
                else board.Number(art, "stage_digits", round.Stage, 138, 107, 10);
                float fade = Ramp(0, 10);
                board.Put(art, (round.IsBoss ? "panel_boss" : "panel_enemy") + (summary.Seat == 1 ? "_2p" : ""),
                    round.IsBoss ? 646 : 645, round.IsBoss ? 380 : 345, opacity: fade);
                board.Put(art, "difficulty", 620, 212, frame: round.Difficulty, opacity: fade);
                DrawBond(fade);
                DrawPower(round, fade);
                DrawFight(round, fade);
                DrawRewards(round, fade);
            }
            if (Ready) board.Put(art, "skip_hint", 1082, 688, opacity: .6f + .4f * Mathf.Cos(frames / 20));
            board.End();
        }

        void DrawBond(float fade)
        {
            var before = summary.Before;
            var after = summary.After;
            int gained = after.Bond - before.Bond;
            int step = Mathf.Clamp(Mathf.FloorToInt((frames - 30) / 30), 0, gained);
            float from = step == 0 ? Gauge(before) : 0;
            float to = step < gained ? 1 : Gauge(after);
            float fill = Mathf.Lerp(from, to, Ramp(30 + step * 30, 30));
            board.Put(art, "bond_panel", 491, 288, opacity: fade);
            board.Put(art, "partner", 369, 282, scale: .62f, opacity: fade);
            board.Put(art, "exp_gauge_back", 550, 329, opacity: fade);
            board.Put(art, fill >= 1 ? "exp_gauge_full" : "exp_gauge_fill", 440, 321, center: false, fill: fill, opacity: fade);
            board.Put(art, "exp_gauge_frame", 550, 329, opacity: fade);
            board.Number(art, step > 0 ? "bond_digits_up" : "bond_digits", before.Bond + step, 644, 298, 24, fade);
            if (step > 0 && frames < 30 + step * 30 + 80)
                board.Put(art, "levelup_text", 550, 327, opacity: fade * (1 - Ramp(30 + step * 30 + 45, 35)));
        }

        static float Gauge(BattleProgress progress) => progress.NextExperience == 0
            ? 1 : Mathf.Clamp01(progress.Experience / (float)progress.NextExperience);

        void DrawPower(BattleRound round, float fade)
        {
            board.Put(art, "power_box", 491, 404, opacity: fade);
            board.Number(art, "count_digits", (int)(round.Power * Count(powerAt)), 633, 403, 23, fade);
            int increase = summary.After.BestPower - summary.Before.BestPower;
            if (increase <= 0 || frames < powerAt + 40) return;
            float reveal = Ramp(powerAt + 40, 15);
            float y = 369 + 47 * (1 - reveal) - 3 * Mathf.Sin(frames / 20);
            board.Put(art, "best_bubble", 560, y, scale: .934f, opacity: fade * reveal);
            board.Number(art, "best_digits", increase, 659, y + 1, 15, fade * reveal);
            board.Put(art, "best_plus", 661 - 15 * increase.ToString().Length, y + 1, opacity: fade * reveal);
        }

        void DrawFight(BattleRound round, float fade)
        {
            float shown = Count(fightAt);
            if (!round.IsBoss)
            {
                board.Put(art, "kills_box", 491, 480, opacity: fade);
                board.Number(art, "count_digits", (int)(round.Kills * shown), 633, 493, 23, fade);
                return;
            }
            float start = round.InitialBossHp / (float)round.BossMax;
            float hp = Mathf.Lerp(round.InitialBossHp, round.BossHp, shown) / round.BossMax;
            board.Put(art, "damage_box", 491, 527, opacity: fade);
            board.Number(art, "damage_digits", (int)(round.Damage * shown), 645, 562, 20, fade);
            board.Put(art, "boss_gauge_back", 429, 525, opacity: fade);
            board.Put(art, "boss_gauge_lost", 319, 517, center: false, fill: start, opacity: fade);
            board.Put(art, "boss_gauge_fill", 319, 517, center: false, fill: hp, frame: hp > .5f ? 0 : hp > .2f ? 1 : 2, opacity: fade);
            board.Put(art, "boss_life_frame", 427, 518, opacity: fade);
            if (hp > 0) board.Put(art, "boss_gauge_marker", 319 + 220 * hp, 524, opacity: fade);
            if (shown >= 1)
                board.Put(art, round.BossHp == 0 ? "boss_clear_text" : "boss_replay_text", 403, 493, opacity: fade);
        }

        void DrawRewards(BattleRound round, float fade)
        {
            float dy = round.IsBoss ? 68 : 0;
            board.Put(art, "reward_back", 849, 343 + dy, opacity: fade);
            board.Put(art, "stone_label", 848, 194 + dy, opacity: fade);
            int opened = 0;
            for (int i = 0; i < round.Chests; i++)
            {
                float x = 773 + i * 78, y = 273 + dy, at = chestAt + 25 * i;
                if (frames < at) { board.Put(art, "chest_closed", x, y, opacity: fade); continue; }
                opened++;
                board.Put(art, "chest_glow_small", x, y, opacity: fade * (.65f + .35f * Mathf.Cos((frames - at) / 16)));
                board.Put(art, "chest_open_small", x, y, opacity: fade);
                board.Put(art, "chest_stones", x, y - 30 - 10 * Ramp(at, 10), opacity: fade);
            }
            int awarded = Mathf.Min(opened, summary.After.Stones - summary.Before.Stones);
            board.Number(art, "stone_digits", summary.Before.Stones + awarded, 826, 357 + dy, 25, fade);
        }
    }
}
