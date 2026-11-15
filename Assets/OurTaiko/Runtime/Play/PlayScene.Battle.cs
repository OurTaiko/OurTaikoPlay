using System;
using OurTaiko.Battle;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko
{
    public sealed partial class PlayScene
    {
        // YataiDON draws the battle HUD and flights after the lane and its counters, before pause.
        const int BattleHudOrder = 140;
        BattleRound battleRound;
        BattleProgress battleProgress, battleBefore;
        BattleView battleView;
        Sprite battleLaneCover;
        float battleEndAt;
        public bool IsBattle => gameObject.scene.name == SceneSwitcher.RpgPlayScene;
        public BattleRound Battle => battleRound;

        void AddBattle()
        {
            var viewport = PlayfieldMask.FindViewport(gameObject.scene);
            if (viewport == null) throw new InvalidOperationException("Play.RPG needs a playfield viewport");
            int difficulty = switcher.SelectedCourse switch { "Easy" => 0, "Normal" => 1, "Hard" => 2, "Edit" or "Ura" => 4, _ => 3 };
            battleProgress = new BattleProgress(switcher.Lead.ToString());
            var progress = battleProgress;
            battleBefore = progress.Snapshot();
            battleRound = new BattleRound(progress.Stage, progress.Bond, difficulty,
                progress.Cleared ? progress.BossMax : progress.BossHp, progress.BossMax,
                skillsEnabled: progress.SkillAt(0) != BattleProgress.EmptySkill || progress.SkillAt(1) != BattleProgress.EmptySkill
                    || progress.SkillAt(2) != BattleProgress.EmptySkill);

            foreach (Transform root in viewport)
                if (root.name is "Backdrop" or "Footer" or "FestivalBackground" or "FestivalLights" or "BackgroundMovie"
                    || root.name.StartsWith("HeaderPattern", StringComparison.Ordinal))
                    root.gameObject.SetActive(false);
            if (dancers != null) dancers.gameObject.SetActive(false);
            var lane = firstLane;
            lane.soulGauge.gameObject.SetActive(false);
            if (lane.scoreCounter != null) lane.scoreCounter.gameObject.SetActive(false);
            if (lane.judgment != null) lane.judgment.gameObject.SetActive(false);
            var cover = lane.transform.Find("PlayerCover")?.GetComponent<Image>();
            if (cover != null)
            {
                battleLaneCover = BattleView.LaneCover(switcher.Lead.Index());
                if (battleLaneCover != null) cover.sprite = battleLaneCover;
            }
            if (lane.judgeCounter != null) lane.judgeCounter.gameObject.SetActive(false);
            if (lane.gogo != null && lane.gogo.fire != null) lane.gogo.fire.color = Color.clear;

            var judge = (RectTransform)lane.noteLayer.parent.parent.Find("JudgeCircle");
            var hud = resultPanel.GetComponentInParent<Canvas>();
            hud.sortingOrder = BattleHudOrder;
            battleView = new BattleView(viewport, (RectTransform)hud.transform, judge, lane.hitRing.image.material, battleRound);
            Lane1.UseBattleHitEffects(battleView);
            Session.Judged += BattleJudged;
        }

        void BattleJudged(int index, Judgment judgment)
        {
            var note = Session.Chart.Notes[index];
            if (judgment != Judgment.Roll && note.Kind is not (NoteKind.Don or NoteKind.BigDon or NoteKind.Ka or NoteKind.BigKa)) return;
            var (damage, crit) = battleRound.Hit(judgment, ChartTime);
            battleView.Hit((float)ChartTime, damage, judgment, crit, note.IsKa, note.IsBigNote);
        }

        void TickBattle()
        {
            battleRound?.Advance(ChartTime);
            DrawBattleEffects();
        }

        void DrawBattleEffects()
        {
            if (battleView == null) return;
            var shift = JudgeShift.At(Session.Chart.JudgeMoves, ChartTime);
            battleView.Draw((float)ChartTime, new Vector2((float)shift.X, (float)shift.Y));
        }

        void FinishBattle()
        {
            battleEndAt = Time.unscaledTime;
            // Only completed human plays advance the campaign. Scores are kept within the mode.
            if (!autoPlay && !IsReplay) battleProgress.Complete(battleRound);
            battleView.EndRound((float)ChartTime, Session.Bad == 0 && Session.MinesHit == 0);
        }

        bool UpdateBattleResult()
        {
            if (!IsFinished || battleView == null || switcher == null || switcher.IsInputBlocked) return false;
            float now = Time.unscaledTime;
            if (!resultShown)
            {
                TickSong();
                float elapsed = now - battleEndAt;
                DrawBattleEffects();
                music.SetAudioFade(1 - Mathf.Clamp01(elapsed / 2.1f));
                if (elapsed < 2.1f) return true;
                music.StopAudio();
                resultShown = true;
                switcher.ShowBattleResult(battleRound, battleBefore, battleProgress);
            }
            return true;
        }

        void ReleaseBattle()
        {
            if (battleRound == null) return;
            if (Session != null) Session.Judged -= BattleJudged;
            battleView?.Dispose();
            if (battleLaneCover != null) Destroy(battleLaneCover);
        }
    }
}
