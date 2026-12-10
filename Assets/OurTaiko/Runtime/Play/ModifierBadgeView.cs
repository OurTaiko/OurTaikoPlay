using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>
    /// Player::draw_modifiers with Nijiiro's mod_badge_grid (x 170, y 77, 44 x 44 cells, 3 columns),
    /// in cabinet order: speed, doron, abekobe, random. Rows use whole-number slot / 3; the original's
    /// float division slid the second and third badges down. Autoplay adds the song select's mod_auto
    /// badge first (modifier.cpp lists auto first) instead of replacing the nameplate with auto_icon.
    /// </summary>
    [RequireComponent(typeof(RectTransform))]
    public sealed class ModifierBadgeView : MonoBehaviour
    {
        const float GridX = 170, GridY = 77, Cell = 44;
        const int Columns = 3;

        [Tooltip("mod_speed_x1_1 .. mod_speed_x4, in PlayOptions.SpeedBadgeValues order.")]
        public Sprite[] speed;
        public Sprite auto, doron, abekobe, kimagure, detarame;
        [Tooltip("2P (Player::draw_modifiers with is_2p): the grid is flipped inside the mirrored score cover, rows stacking upward.")]
        public bool flipped;
        [Tooltip("When flipped, a badge's top is this minus its 1P top and its height (both score covers' tops plus the cover height, from this view's top).")]
        public float flipSum;

        readonly List<Image> badges = new List<Image>();
        OptionBadgeArt art;

        public int Count { get; private set; }

        public void Show(PlayOptions options, bool autoPlay)
        {
            var sprites = new List<Sprite>();
            if (autoPlay) sprites.Add(auto);
            art ??= new OptionBadgeArt { speed = speed, doron = doron, abekobe = abekobe, kimagure = kimagure, detarame = detarame };
            foreach (var badge in options.Badges()) sprites.Add(art.Of(badge, options.speed));
            sprites.RemoveAll(s => s == null);
            Count = sprites.Count;
            while (badges.Count < sprites.Count) badges.Add(SkinUi.Image("Badge" + badges.Count, transform, null));
            for (int i = 0; i < badges.Count; i++)
            {
                bool shown = i < sprites.Count;
                badges[i].enabled = shown;
                if (!shown) continue;
                badges[i].sprite = sprites[i];
                badges[i].rectTransform.sizeDelta = sprites[i].rect.size;
                float top = GridY + i / Columns * Cell;
                if (flipped) top = flipSum - top - sprites[i].rect.height;
                badges[i].rectTransform.TopLeft(GridX + i % Columns * Cell, top);
            }
        }
    }
}
