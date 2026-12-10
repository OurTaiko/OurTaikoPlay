using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko.Battle
{
    /// <summary>The three move slots from PyTaikoGreen's battle-specific course selector.</summary>
    internal sealed class RpgSkillPicker
    {
        /// <summary>What a slot can be set to: the unlocked moves, Random, None.</summary>
        System.Collections.Generic.List<int> choices;
        readonly BattleProgress progress;
        readonly BattleView.Art art;
        readonly BattleView.Layer layer;
        /// <summary>Draws the series' partner on `layer`; nothing here plays a sound.</summary>
        readonly BattlePainter onLayer;
        readonly RectTransform touch;
        readonly int[] slots = new int[3];
        readonly bool second;
        int active;
        float openedAt;

        public bool IsOpen => layer.Root.gameObject.activeSelf;

        public RpgSkillPicker(RectTransform viewport, Side seat)
        {
            progress = BattleProgress.For(seat);
            art = new BattleView.Art(progress.Series, "select");
            second = seat.Index() == 1;
            layer = new BattleView.Layer(viewport, "RPG Special Moves");
            onLayer = new BattlePainter(layer, art, null, null);
            touch = SkinUi.Rect("Slot Input", layer.Root, 1280, 720);
            touch.TopLeft(0, 0);
            Hit(78, 48, () => Move(-1));
            Hit(126, 202, Confirm);
            Hit(328, 48, () => Move(1));
            layer.Root.gameObject.SetActive(false);
        }

        /// <summary>An unseen control for touch in the active slot's row, `x` from the row's left.</summary>
        void Hit(float x, float width, System.Action action)
        {
            var image = SkinUi.Image("Skill Control", touch, null, width, 48);
            image.rectTransform.TopLeft(x, 0);
            image.color = Color.clear;
            image.raycastTarget = true;
            image.gameObject.AddComponent<PointerRelay>().Clicked = action;
        }

        public void Open()
        {
            active = 0;
            choices = BattleMoves.SlotItems(progress.Series, progress.Moves, progress.EventMoveGiven);
            for (int i = 0; i < slots.Length; i++) slots[i] = progress.SkillAt(i);
            openedAt = Time.unscaledTime;
            layer.Root.gameObject.SetActive(true);
            layer.Root.SetAsLastSibling();
        }

        /// <summary>
        /// The frame's input while open: Back closes, ka changes the active slot's move, don sets it.
        /// </summary>
        /// <returns>Whether the picker is open, so that nothing else takes the input.</returns>
        public bool HandleInput()
        {
            if (!IsOpen) return false;
            if (SceneSwitcher.EnsureInstance().IsInputBlocked) return true;
            if (InputManager.GetKeyDown(InputKey.Back)) layer.Root.gameObject.SetActive(false);
            else if (InputManager.PlayerKeyDown(InputKey.LeftKa) || InputManager.GetKeyDown(InputKey.MenuLeft)) Move(-1);
            else if (InputManager.PlayerKeyDown(InputKey.RightKa) || InputManager.GetKeyDown(InputKey.MenuRight)) Move(1);
            else if (InputManager.PlayerKeyDown(InputKey.LeftDon) || InputManager.PlayerKeyDown(InputKey.RightDon)
                || InputManager.GetKeyDown(InputKey.Confirm)) Confirm();
            return true;
        }

        void Move(int delta)
        {
            int current = Mathf.Max(0, choices.IndexOf(slots[active]));
            slots[active] = choices[(current + delta + choices.Count) % choices.Count];
        }

        /// <summary>Saves the active slot's move and goes on to the next slot; closes after the last.</summary>
        void Confirm()
        {
            progress.SetSkill(active, slots[active]);
            active++;
            if (active == slots.Length) layer.Root.gameObject.SetActive(false);
        }

        public void Draw()
        {
            if (!IsOpen) return;
            layer.Root.SetAsLastSibling();
            float time = Time.unscaledTime - openedAt;
            float x = second ? 850 : 0;
            float y = (second ? -8 : 0) + Mathf.Lerp(648, 0, (time - .05f) / .32f);
            layer.Begin();
            float partner = x + (second ? 308.5f : 93.5f);
            progress.Series.Partner.DrawOnSelect(onLayer, partner, y + 227, null, second);
            layer.Put(art, "skill_panel_top", x + 213, y + 281);
            layer.Put(art, "skill_panel_body", x + 213, y + 544, scaleY: 57.75f);
            layer.Put(art, "skill_title", x + 212, y + 330);
            layer.Put(art, "skill_badge", x + 70, y + 330, frame: second ? 1 : 0);
            // skill_picker.lua draw_counter: the chosen item's number over how many there are.
            int number = choices.IndexOf(slots[active]) + 1, total = choices.Count;
            layer.Put(art, "skill_digits", x + 198, y + 363.5f, frame: number % 10);
            if (number >= 10) layer.Put(art, "skill_digits", x + 184, y + 363.5f, frame: number / 10);
            layer.Put(art, "skill_slash", x + 214.5f, y + 363.5f);
            if (total >= 10)
            {
                layer.Put(art, "skill_digits", x + 228.5f, y + 363.5f, frame: total / 10);
                layer.Put(art, "skill_digits", x + 242.5f, y + 363.5f, frame: total % 10);
            }
            else layer.Put(art, "skill_digits", x + 228.5f, y + 363.5f, frame: total);
            layer.Put(art, "skill_preview", x + 213, y + 464, frame: slots[active]);
            for (int i = 0; i < slots.Length; i++)
            {
                float row = y + 583 + i * 48;
                layer.Put(art, "skill_slot_label", x + 74, row, frame: i);
                layer.Put(art, i < active ? "skill_row" : "skill_row_open", x + 230, row, opacity: i < active ? .6f : 1);
                if (i == active)
                {
                    layer.Put(art, "skill_row_cursor", x + 230, row, opacity: .75f + .25f * Mathf.Cos(time * 5));
                    layer.Put(art, "skill_arrow", x + 114, row, mirror: true);
                    layer.Put(art, "skill_arrow", x + 350, row);
                }
                layer.Put(art, "skill_name", x + 223, row, frame: slots[i]);
            }
            layer.End();
            touch.TopLeft(x, y + 559 + active * 48);
            touch.SetAsLastSibling();
        }
    }
}
