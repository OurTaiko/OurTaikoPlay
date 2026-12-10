using System;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// The option badges the play's lane and the result board show for PlayOptions.Badges(): both use
    /// game/lane mod_* from HudAtlas. Those are Nijiiro's 40 x 40 badges (result/score mod_baisaku's
    /// frames, mod_doron .. mod_detarame) without their empty top row and right and bottom edges, so a
    /// badge drawn 39 x 38 one pixel below the skin's 40 x 40 place looks the same.
    /// </summary>
    [Serializable]
    public sealed class OptionBadgeArt
    {
        [Tooltip("mod_speed_x1_1 .. mod_speed_x4, in PlayOptions.SpeedBadgeValues order.")]
        public Sprite[] speed;
        public Sprite doron, abekobe, kimagure, detarame;

        /// <summary>The badge's picture; null when the art lacks it. Speed takes the badge of the played speed.</summary>
        public Sprite Of(OptionBadge badge, int speedValue)
        {
            switch (badge)
            {
                case OptionBadge.Speed:
                    int frame = PlayOptions.SpeedBadge(speedValue);
                    return speed != null && frame >= 0 && frame < speed.Length ? speed[frame] : null;
                case OptionBadge.Doron: return doron;
                case OptionBadge.Abekobe: return abekobe;
                case OptionBadge.Kimagure: return kimagure;
                case OptionBadge.Detarame: return detarame;
                default: return null;
            }
        }
    }
}
