using UnityEngine;

namespace OurTaiko.Battle
{
    // アミティエ, the partner of 演奏バトル: she bobs beside the lane and strikes a pose while a
    // special plays, and on the song select she breathes over her card.
    internal sealed class Amitie : IBattlePartner
    {
        public string NameLabel => "battle_partner_amitie";

        // The player's Don overlaps her edge as a puchichara would: 130 of the screen's 1280 pixels
        // from her (measured on a picture of the original the owner gave). PyTaikoGreen's
        // skin_config x (110 and 1160) would put the Don behind her, all but hidden.
        public float DonGap => 130;

        // Her poses follow the cut-in: winding up until the special lands, then striking until the
        // cut-in ends (2.42 s, BattleCutin.Length).
        public void DrawInBattle(BattlePainter field, float time, float skillAge)
            => field.Layer.Put(field.Art, "amitie", dy: Mathf.Sin(time * 2.5f) * 2,
                frame: skillAge < BattleRound.SkillImpact ? 2 : skillAge < 2.42f ? 3 : 0);

        public void DrawOnSelect(BattlePainter select, float x, float y, float? time, bool mirror)
        {
            float bob = time is float t ? Mathf.Sin(t * 5) * 3 : 0;
            select.Layer.Put(select.Art, "partner_body", x, y + bob, mirror: mirror);
            select.Layer.Put(select.Art, "partner_front", x, y + bob * 1.6f, mirror: mirror);
        }
    }
}
