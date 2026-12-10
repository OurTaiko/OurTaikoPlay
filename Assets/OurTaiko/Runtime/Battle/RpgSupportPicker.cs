using System;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko.Battle
{
    /// <summary>
    /// The support levels a battle offers on the course select: on confirming a course from 1 to 3
    /// the player picks one of its three levels or, the last choice, none. The level is kept in
    /// SceneSwitcher.BattleSupportLevel (RpgSupportChart applies it).
    /// </summary>
    internal sealed class RpgSupportPicker
    {
        readonly BattleView.Art art;
        readonly BattleView.Layer layer;
        readonly SongSelectManager manager;
        readonly Side side;
        readonly Image[] buttons = new Image[4];
        int course, cursor = 3;
        bool choosing, confirmed, visible;
        float changedAt, chosenAt;
        public bool IsChoosing => choosing;
        public RpgSupportPicker(RectTransform viewport, SongSelectManager manager, Side side, BattleSeries series)
        {
            art = new BattleView.Art(series, "support");
            this.manager = manager;
            this.side = side;
            layer = new BattleView.Layer(viewport, "RPG Support Levels");
            layer.Root.gameObject.AddComponent<CanvasGroup>().blocksRaycasts = true;
            for (int i = 0; i < buttons.Length; i++)
            {
                int choice = i;
                var button = SkinUi.Image("Support Level", layer.Root, null, 78, 244);
                button.color = Color.clear;
                button.gameObject.AddComponent<PointerRelay>().Clicked = () => { cursor = choice; Confirm(); };
                buttons[i] = button;
            }
            manager.BattleSupportRequested = Open;
        }

        /// <summary>
        /// The course select asks before it confirms a course (BattleSupportRequested): true when the
        /// choice of a level opens and the confirm waits for it; false for a course without levels, and
        /// for the confirm this picker itself makes once a level is chosen.
        /// </summary>
        bool Open()
        {
            if (confirmed) { confirmed = false; return false; }
            course = (int)manager.Cursor.Selected;
            SceneSwitcher.EnsureInstance().BattleSupportLevel = 0;
            if (course < 1 || course > 3) return false;
            cursor = 3;
            choosing = true;
            chosenAt = Time.unscaledTime;
            layer.Root.SetAsLastSibling();
            return true;
        }

        /// <summary>
        /// Keeps the level under the cursor (0 for the last choice, else 2, 6 or 10 by the course plus
        /// the cursor) and confirms the course.
        /// </summary>
        void Confirm()
        {
            SceneSwitcher.EnsureInstance().BattleSupportLevel = cursor == 3 ? 0 : (course == 1 ? 2 : course == 2 ? 6 : 10) + cursor;
            choosing = false;
            confirmed = true;
            manager.Confirm();
        }

        public bool HandleInput()
        {
            if (!choosing) return false;
            if (InputManager.GetKeyDown(InputKey.Back)) choosing = false;
            else if (InputManager.PlayerKeyDown(InputKey.LeftKa) || InputManager.GetKeyDown(InputKey.MenuLeft)) cursor = Mathf.Max(0, cursor - 1);
            else if (InputManager.PlayerKeyDown(InputKey.RightKa) || InputManager.GetKeyDown(InputKey.MenuRight)) cursor = Mathf.Min(3, cursor + 1);
            else if (InputManager.PlayerKeyDown(InputKey.LeftDon) || InputManager.PlayerKeyDown(InputKey.RightDon) || InputManager.GetKeyDown(InputKey.Confirm)) Confirm();
            return true;
        }

        /// <summary>How far up the box has come `frame` frames after it shows: past its place, then back down to it.</summary>
        static float SlideIn(float frame)
        {
            if (frame < 5) return Mathf.Lerp(0, -124, frame / 5);
            if (frame < 15) return Mathf.Lerp(-124, -373, (frame - 5) / 10);
            return Mathf.Lerp(-373, -356, (frame - 15) / 6);
        }

        public void Draw()
        {
            int selected = manager.Cursor == null ? -1 : (int)manager.Cursor.Selected;
            bool shown = manager.Phase == SongSelectManager.State.CourseSelect && selected >= 0 && selected < 4
                && !manager.IsOptionPanelOpen;
            if (shown != visible) { visible = shown; changedAt = Time.unscaledTime; }
            float frame = (Time.unscaledTime - changedAt) * 60;
            layer.Root.gameObject.SetActive(shown || frame < 20);
            if (!layer.Root.gameObject.activeSelf) return;
            layer.Root.SetAsLastSibling();
            if (shown) course = selected;
            float x = side.Index() == 1 ? 836 : 0;
            float y = shown ? SlideIn(frame) : Mathf.Lerp(-356, 0, frame / 20);
            float fade = shown ? Mathf.Lerp(.2f, 1, frame / 5) : 1 - Mathf.Clamp01((frame - 15) / 5);
            layer.Begin();
            layer.Root.GetComponent<CanvasGroup>().alpha = fade;
            if (choosing)
            {
                layer.Put(art, "gray_filter", 0, 0, center: false, scaleX: 80, scaleY: 45, opacity: .4f * Mathf.Clamp01((Time.unscaledTime - chosenAt) * 2));
                layer.Put(art, "box_bg", dx: x, dy: y);
                layer.Put(art, "box_bg_blur", dx: x, dy: y);
            }
            layer.Put(art, choosing ? "box_2" : "box_1", dx: x, dy: y);
            if (choosing)
            {
                layer.Put(art, "subdiff_select_text", dx: x, dy: y);
                layer.Put(art, side.Index() == 1 ? "2p" : "1p", dx: x, dy: y);
            }
            int count = course == 0 ? 1 : 4;
            int[] offsets = { -117, -39, 38, 116 };
            string[] keys = { "subdiff_easy", "subdiff_normal", "subdiff_hard", "subdiff_oni" };
            for (int i = 0; i < 4; i++)
            {
                float dx = x + (count == 1 ? 0 : offsets[i]);
                if (i < count)
                {
                    if (choosing && i == cursor) layer.Put(art, "subdiff_selector", dx: dx, dy: y);
                    layer.Put(art, keys[course], dx: dx, dy: y, frame: i);
                }
                buttons[i].rectTransform.TopLeft(180 + dx, 793 + y);
                buttons[i].raycastTarget = shown && choosing && i < count;
                buttons[i].transform.SetAsLastSibling();
            }
            layer.Put(art, "bottom_text", dx: x, dy: y);
            layer.End();
        }
    }
}
