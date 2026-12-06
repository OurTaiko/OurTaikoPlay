using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;

namespace OurTaiko.Battle
{
    internal sealed class BattleSelectView
    {
        readonly BattleView.Art art = new("select");
        readonly BattleView.Layer sky, info;
        readonly TextMeshProUGUI partner, stage;
        readonly BattleProgress progress;
        readonly bool second;

        // The player's Don stands beside the partner, towards the wheel, and she overlaps its edge
        // as a puchichara would: 130 of the screen's 1280 pixels from her (measured on a picture of
        // the original the owner gave), on the floor line of PyTaikoGreen's chara_3d (y 610). That
        // skin_config's x (110 and 1160) would put the Don behind her, all but hidden. In this
        // screen's 1920x1080.
        public static readonly Vector2 Don1P = new Vector2(334.5f, 915), Don2P = new Vector2(1608, 915);
        // What is drawn over the player's Don: the partner, her card and the stage's box.
        public Transform Front => info.Root;

        public BattleSelectView(RectTransform viewport, Side seat)
        {
            second = seat.Index() == 1;
            progress = BattleProgress.For(seat);
            sky = new BattleView.Layer(viewport, "Enso Battle Sky");
            sky.Root.SetAsFirstSibling();
            info = new BattleView.Layer(viewport, "Enso Battle Select");
            var labels = SkinUi.Rect("RPG Stage Labels", viewport, 1280, 720);
            labels.pivot = new Vector2(0, 1);
            labels.TopLeft(0, 0);
            labels.localScale = Vector3.one * 1.5f;
            partner = SkinUi.Text("Partner", labels, 18);
            stage = SkinUi.Text("Stage Name", labels, 16);
            var data = Resources.Load<TextAsset>("EnsoBattle/select/labels");
            if (data != null)
            {
                var labelsByKey = JObject.Parse(data.text);
                partner.text = Pick(labelsByKey["battle_partner_amitie"]);
                stage.text = Pick(labelsByKey["battle_stage_" + progress.Stage]);
                stage.Squeeze(140);
            }
            stage.rectTransform.Center(627, progress.BossMax > 0 ? 646.3f : 657.3f);
        }

        static string Pick(JToken translations)
        {
            string language = L10n.Language;
            return (string)translations?[language] ?? (string)translations?["en"] ?? "";
        }

        const float TokenX = 431, TokenY = 660;
        static readonly float[] CurrentOnesX = { 427, 433, 440 }, GoalOnesX = { 473.5f, 478.5f, 485.5f };

        // draw_token: what is held over what the next reward asks for, or that all are given.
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
            float px = (second ? 1202 : 93) + slide;
            float bob = Mathf.Sin(time * 5) * 3;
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
            // During マオウ's event the stones' token moves up for the ふしぎ玉's below it.
            if (progress.OrbCost > 0 || progress.OrbsDone)
            {
                Token("stone", progress.Stones, progress.MoveCost, TokenY - 14);
                Token("orb", progress.Orbs, progress.OrbCost, TokenY + 24);
            }
            else Token("stone", progress.Stones, progress.MoveCost, TokenY);
            info.Put(art, "partner_body", px, 535 + bob, mirror: second);
            info.Put(art, "partner_front", px, 535 + bob * 1.6f, mirror: second);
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
