using System;
using OurTaiko.Battle;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko
{
    // One song of 演奏バトル: the support level its chart is thinned to (RpgSupportChart; 0 plays the
    // chart as written). PlayRequest.EnsoBattle carries it.
    public sealed class BattleMatch
    {
        public int SupportLevel;
    }

    // 演奏バトル (PlayRequest.EnsoBattle) in Play.RPG (PlayScene.ChooseMode registers it): one player's
    // song as a fight. Every judged note strikes the stage's enemies or its boss (BattleRound), drawn
    // over the lane by BattleView in place of the lane's own hit effects, gauge and score. Standard
    // judge windows apply. The song's end is the fight's: the battle's own banner instead of the
    // lane's ending, the campaign advanced by a played (not オート) round, and Result.RPG after it.
    // Back returns to the battle's song list.
    public sealed class BattleMode : PlayMode
    {
        // YataiDON draws the battle HUD and flights after the lane and its counters, before pause.
        const int HudOrder = 140;
        // After the song the fight's ending plays for as long as YataiDON waits before its result
        // (the banner, or a beaten boss's finish); the music fades out at its start.
        const float EndSeconds = 8.533f, FadeSeconds = 2.1f;
        readonly PlayScene scene;
        readonly SceneSwitcher switcher;
        readonly BattleMatch match;
        BattleProgress progress, before;
        // The beaten boss's prize, asked for when the song ends; null when nothing can come.
        BattlePrizeClaim prize;
        BattleView view;
        Sprite laneCover;
        float endedAt;
        bool ended, resultShown, tracked;
        public BattleRound Round { get; private set; }

        internal BattleMode(PlayScene scene, SceneSwitcher switcher, BattleMatch match)
        {
            this.scene = scene;
            this.switcher = switcher;
            this.match = match ?? new BattleMatch();
        }

        internal override bool StandardWindows => true;
        // Practice has no fight.
        internal override bool OffersModeSwitch => false;
        // The battle's stage is the backdrop.
        internal override bool Backdrop => false;
        internal override bool OwnEnding => true;

        internal override TaikoChart Chart(SongDefinition song, string course, string side, TaikoChart prepared)
        {
            var chart = prepared ?? PlayScene.PrepareChart(song, course, side, switcher.Lead.Index());
            RpgSupportChart.Apply(chart, match.SupportLevel);
            return chart;
        }

        // The lanes are prepared: the fight takes the place of the lane's gauge, score and effects.
        internal override void Prepared()
        {
            var viewport = PlayfieldMask.FindViewport(scene.gameObject.scene);
            if (viewport == null) throw new InvalidOperationException("Play.RPG needs a playfield viewport");
            int difficulty = switcher.Request?.Seats[0].Course switch { "Easy" => 0, "Normal" => 1, "Hard" => 2, "Edit" or "Ura" => 4, _ => 3 };
            progress = BattleProgress.For(switcher.Lead);
            before = progress.Snapshot();
            Round = new BattleRound(progress.Stage, progress.Bond, difficulty,
                progress.Replays ? progress.BossMax : progress.BossHp, progress.BossMax,
                slots: progress.Slots(), moves: progress.Moves, eventMove: progress.EventMoveGiven, orbs: progress.OrbCost > 0,
                series: progress.Series);

            foreach (Transform root in viewport)
                if (root.name is "Backdrop" or "Dancers" or "BackgroundMovie" || root.name.StartsWith("Stage", StringComparison.Ordinal))
                    root.gameObject.SetActive(false);
            var lane = scene.firstLane;
            lane.soulGauge.gameObject.SetActive(false);
            if (lane.scoreCounter != null) lane.scoreCounter.gameObject.SetActive(false);
            if (lane.judgment != null) lane.judgment.gameObject.SetActive(false);
            var cover = lane.transform.Find("PlayerCover")?.GetComponent<Image>();
            if (cover != null)
            {
                laneCover = BattleView.LaneCover(progress.Series, switcher.Lead.Index());
                if (laneCover != null) cover.sprite = laneCover;
            }
            if (lane.judgeCounter != null) lane.judgeCounter.gameObject.SetActive(false);
            if (lane.gogo != null && lane.gogo.fire != null) lane.gogo.fire.color = Color.clear;

            var judge = (RectTransform)lane.noteLayer.parent.parent.Find("JudgeCircle");
            var hud = scene.resultPanel.GetComponentInParent<Canvas>();
            hud.sortingOrder = HudOrder;
            view = new BattleView(viewport, (RectTransform)hud.transform, judge, lane.hitRing.image.material, Round, before.BestPower);
            view.CountsOrbs = progress.OrbCost > 0;
            scene.Lane1.UseBattleHitEffects(view);
            scene.Session.Judged += Judged;
        }

        void Judged(int index, Judgment judgment)
        {
            var note = scene.Session.Chart.Notes[index];
            if (judgment != Judgment.Roll && note.Kind is not (NoteKind.Don or NoteKind.BigDon or NoteKind.Ka or NoteKind.BigKa)) return;
            var (damage, crit) = Round.Hit(judgment, scene.ChartTime);
            view.Hit((float)scene.ChartTime, damage, judgment, crit, note.IsKa, note.IsBigNote);
        }

        internal override void Played(double time)
        {
            Round.Advance(time);
            view.SetGogo((float)time, scene.Session.IsGogo(time));
            Draw();
        }

        void Draw()
        {
            var shift = JudgeShift.At(scene.Session.Chart.JudgeMoves, scene.ChartTime);
            view.Draw((float)scene.ChartTime, new Vector2((float)shift.X, (float)shift.Y));
        }

        // Only completed human plays advance the campaign. Scores are kept within the mode.
        internal override void Finished()
        {
            ended = true;
            endedAt = Time.unscaledTime;
            tracked = !scene.Lane1.AutoPlay;
            if (tracked)
            {
                progress.Complete(Round);
                // A boss beaten for the first time may give something: the site says what.
                if (Round.IsBoss && !before.Beaten(Round.Stage) && progress.Beaten(Round.Stage))
                    prize = Online.BossPrizes.Ask(switcher.Lead, progress.Series, Round.Stage);
            }
            view.EndRound((float)scene.ChartTime, scene.Session.Bad == 0 && scene.Session.MinesHit == 0);
        }

        // After the song: the end banner plays on while the music fades, then Result.RPG.
        internal override void Update()
        {
            if (!ended || resultShown || switcher.IsInputBlocked) return;
            float elapsed = Time.unscaledTime - endedAt;
            scene.TickSong();
            Draw();
            scene.music.SetAudioFade(1 - Mathf.Clamp01(elapsed / FadeSeconds));
            if (elapsed < EndSeconds) return;
            scene.music.StopAudio();
            resultShown = true;
            switcher.ShowBattleResult(Round, before, progress, tracked, prize);
        }

        internal override bool Back()
        {
            scene.LeavePlay(() => SceneSwitcher.EnsureInstance().SwitchScene(SceneSwitcher.RpgSelectScene));
            return true;
        }

        internal override void Release()
        {
            if (scene.Session != null) scene.Session.Judged -= Judged;
            // Left before the result: its board will not show the prize.
            if (!resultShown) prize?.Close();
            view?.Dispose();
            if (laneCover != null) UnityEngine.Object.Destroy(laneCover);
        }
    }
}
