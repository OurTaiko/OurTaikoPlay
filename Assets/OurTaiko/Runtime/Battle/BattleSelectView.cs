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

        public BattleSelectView(RectTransform viewport, Side seat)
        {
            second = seat.Index() == 1;
            progress = new BattleProgress(seat.ToString());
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
            if (progress.Stage == 11) info.Put(art, "stage_ex", 531, 658);
            else info.Number(art, "stage_digits", progress.Stage, progress.Stage < 10 ? 532 : 541, 658, 19);
            if (boss)
            {
                float hp = progress.BossHp / (float)progress.BossMax;
                info.Put(art, "boss_life_back", 628, 661);
                info.Put(art, "boss_life_fill", 696 - 136 * hp, 656, center: false, fill: hp,
                    frame: hp > .65f ? 0 : hp > .32f ? 1 : 2);
                info.Put(art, "boss_life_frame", 628, 661);
            }
            info.Put(art, "stone_token", 431, 660);
            info.Number(art, "card_digits", Mathf.Min(progress.Stones, 999), 440, 659, 14);
            info.Put(art, "don_normal", left + (second ? -10 : 10), 528 + bob, scale: .64f, mirror: second);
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
