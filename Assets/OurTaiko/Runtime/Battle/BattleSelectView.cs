using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;

namespace OurTaiko.Battle
{
    /// <summary>
    /// What the song select shows of one player's campaign: the sky behind, the partner with her card
    /// (bond, experience, best power), and the stage's box with its boss's life and the tokens.
    /// </summary>
    internal sealed class BattleSelectView
    {
        readonly BattleView.Art art;
        readonly BattleView.Layer sky, info;
        /// <summary>Draws the series' partner on `info`; nothing here plays a sound.</summary>
        readonly BattlePainter onInfo;
        readonly IBattlePartner partnerFigure;
        readonly TextMeshProUGUI partner, stage;
        readonly BattleProgress progress;
        readonly bool second;

        /// <summary>Where the partner stands once she has slid in, on the side of the leading player.</summary>
        const float Partner1PX = 93, Partner2PX = 1202;
        /// <summary>
        /// Where the player's Don stands in this screen's 1920x1080: beside the partner, towards the
        /// wheel, as far from her as her series says, on the floor line of PyTaikoGreen's chara_3d (y 610).
        /// </summary>
        public Vector2 DonSpot => new Vector2((second ? Partner2PX - partnerFigure.DonGap : Partner1PX + partnerFigure.DonGap) * 1.5f, 610 * 1.5f);
        /// <summary>What is drawn over the player's Don: the partner, her card and the stage's box.</summary>
        public Transform Front => info.Root;

        public BattleSelectView(RectTransform viewport, Side seat)
        {
            second = seat.Index() == 1;
            progress = BattleProgress.For(seat);
            art = new BattleView.Art(progress.Series, "select");
            sky = new BattleView.Layer(viewport, "Enso Battle Sky");
            sky.Root.SetAsFirstSibling();
            info = new BattleView.Layer(viewport, "Enso Battle Select");
            onInfo = new BattlePainter(info, art, null, null);
            partnerFigure = progress.Series.Partner;
            var labels = SkinUi.Rect("RPG Stage Labels", viewport, 1280, 720);
            labels.pivot = new Vector2(0, 1);
            labels.TopLeft(0, 0);
            labels.localScale = Vector3.one * 1.5f;
            partner = SkinUi.Text("Partner", labels, 18);
            stage = SkinUi.Text("Stage Name", labels, 16);
            var data = progress.Series.Load<TextAsset>("select/labels");
            if (data != null)
            {
                var labelsByKey = JObject.Parse(data.text);
                partner.text = Pick(labelsByKey[partnerFigure.NameLabel]);
                stage.text = Pick(labelsByKey["battle_stage_" + progress.Stage]);
                stage.Squeeze(140);
            }
            stage.rectTransform.Center(627, progress.BossMax > 0 ? 646.3f : 657.3f);
        }

        /// <summary>The label in the interface language, else in English, else empty.</summary>
        static string Pick(JToken translations)
        {
            string language = L10n.Language;
            return (string)translations?[language] ?? (string)translations?["en"] ?? "";
        }

        const float TokenX = 431, TokenY = 660;
        static readonly float[] CurrentOnesX = { 427, 433, 440 }, GoalOnesX = { 473.5f, 478.5f, 485.5f };

        /// <summary>draw_token: what is held over what the next reward asks for, or that all are given.</summary>
        void Token(string kind, int count, int cost, float y)
        {
            if (cost < 0) { info.Put(art, kind + "_complete", TokenX, y); return; }
            count = Mathf.Clamp(count, 0, 999); cost = Mathf.Min(cost, 999);
            info.Put(art, kind + "_token", TokenX, y);
            info.Number(art, "card_digits", count, CurrentOnesX[count.ToString().Length - 1], y - 1, 14);
            info.Put(art, "token_slash", 452.5f, y);
            info.Number(art, "token_digits", cost, GoalOnesX[cost.ToString().Length - 1], y, 12);
        }

        public void Draw(float time)
        {
            float scroll = time * 20 % 1920;
            sky.Begin();
            for (int tile = 0; tile < 5; tile++)
                if (tile * 640 - scroll > -640)
                    sky.Put(art, "sky", tile * 640 - scroll, 0, center: false, frame: tile % 3);
            sky.End();
            float slide = 202 * (1 - Mathf.Clamp01(time / .3f)) * (second ? 1 : -1);
            float left = (second ? 1184 : 101) + slide;
            float px = (second ? Partner2PX : Partner1PX) + slide;
            bool boss = progress.BossMax > 0;
            info.Begin();
            info.Put(art, "stage_box" + (boss ? "_boss" : ""), 640, 653);
            info.Put(art, "stage_thumb", 732, 652, frame: progress.Stage - 1);
            if (progress.Stage == progress.Series.ExStage) info.Put(art, "stage_ex", 531, 658);
            else info.Number(art, "stage_digits", progress.Stage, progress.Stage < 10 ? 532 : 541, 658, 19);
            if (boss)
            {
                float hp = (progress.Replays ? progress.BossMax : progress.BossHp) / (float)progress.BossMax;
                info.Put(art, "boss_life_back", 628, 661);
                info.Put(art, "boss_life_fill", 696 - 136 * hp, 656, center: false, fill: hp,
                    frame: hp > .65f ? 0 : hp > .32f ? 1 : 2);
                info.Put(art, "boss_life_frame", 628, 661);
            }
            // During the series' event the stones' token moves up for the ふしぎ玉's below it.
            if (progress.OrbCost > 0 || progress.OrbsDone)
            {
                Token("stone", progress.Stones, progress.MoveCost, TokenY - 14);
                Token("orb", progress.Orbs, progress.OrbCost, TokenY + 24);
            }
            else Token("stone", progress.Stones, progress.MoveCost, TokenY);
            partnerFigure.DrawOnSelect(onInfo, px, 535, time, second);
            info.Put(art, "card", left, 357, frame: second ? 1 : 0);
            info.Number(art, "card_digits", progress.Bond, left + 32, 330, 13);
            info.Put(art, "exp_back", left, 350);
            info.Put(art, "exp_fill", left - 61, 349, center: false,
                fill: progress.NextExperience == 0 ? 1 : Mathf.Clamp01(progress.Experience / (float)progress.NextExperience));
            info.Put(art, "exp_frame", left, 350);
            info.Number(art, "card_digits", Mathf.Min(progress.BestPower, 99999), left + 27, 400, 13.5f);
            info.End();
            partner.rectTransform.Center(left, 302);
        }
    }
}
