using System;
using UnityEngine;
using UnityEngine.UI;
using State = OurTaiko.SongSelectManager.State;

namespace OurTaiko
{
    /// <remarks>
    /// Song select: the wheel follows a swipe row by row (WheelSwipe). While it moves the boards sit
    /// evenly (the gap around the open board eases away as it closes), and the focus walks to the board nearest the
    /// centre; once it comes to rest it slides onto that board and opens it like a ka.
    /// </remarks>
    public sealed partial class SongSelectScene
    {
        WheelSwipe swipe;
        /// <summary>
        /// The boards are laid out by the swipe (set when it starts, cleared when it settles);
        /// swipeStepping: the swipe itself is moving the focus just now (Manager.Scroll).
        /// </summary>
        bool swipeLayout, swipeStepping;
        double swipeStartedAt;

        public bool IsSwiping => swipeLayout;

        void BindSwipe()
        {
            // Swipes that start between boards land on the wheel itself.
            if (wheel.GetComponent<Graphic>() == null)
            {
                var catcher = wheel.gameObject.AddComponent<Image>();
                catcher.color = Color.clear;
            }
            swipe = wheel.GetComponent<WheelSwipe>();
            if (swipe == null) swipe = wheel.gameObject.AddComponent<WheelSwipe>();
            swipe.pitch = view.rowPitch;
            swipe.CanSwipe = () => Manager.Phase == State.Browsing && Manager.AcceptsInput()
                && (view.search == null || !view.search.BlocksInput);
        }

        /// <summary>
        /// Each frame: while the swipe moves, the boards take its layout, the focus walks by every
        /// whole row passed, and the wheel settles once the momentum is spent.
        /// </summary>
        void StepSwipe(double now)
        {
            swipe.Tick();
            var momentum = swipe.Momentum;
            if (!momentum.Active && !swipeLayout) return;
            if (!swipe.CanSwipe()) { StopSwipe(); return; }
            if (!swipeLayout)
            {
                // The boards blend from wherever they are into the swipe's layout.
                swipeLayout = true; swipeStartedAt = now;
                foreach (var board in visuals.Values)
                {
                    board.MoveFrom = board.Position; board.CrossFrom = board.Cross; board.MoveStart = -1;
                }
                var focused = FocusedBoard;
                if (focused.OpenStart >= 0) CloseBoard(focused, now);
                ReserveGap(0);
                StopPreview();
            }
            int rows = (int)Math.Round(momentum.Offset);
            if (rows != 0)
            {
                momentum.Shift(rows);
                swipeStepping = true;
                try { Manager.Scroll(rows); }
                finally { swipeStepping = false; }
            }
            LayOutSwipe(now, momentum.Offset);
            if (!momentum.Active) SettleSwipe();
        }

        /// <summary>Navigator::set_positions shifted by the part-row offset (the gap eases away, ReserveGap).</summary>
        void LayOutSwipe(double now, double offset)
        {
            var items = Manager.Items;
            int count = items.Count, focused = Manager.Focused;
            double blend = SkinUi.CubicOut((now - swipeStartedAt) / MoveMs);
            for (int i = 0; i < count; i++)
            {
                double row = i - focused;
                if (row > count / 2.0) row -= count;
                else if (row < -count / 2.0) row += count;
                row -= offset;
                double position = view.wheelCentre.y + row * view.rowPitch;
                double cross = view.wheelCentre.x + row * view.rowCurve;
                var board = BoardOf(items[i]);
                board.Position = board.MoveFrom + (position - board.MoveFrom) * blend;
                board.Cross = board.CrossFrom + (cross - board.CrossFrom) * blend;
            }
        }

        /// <summary>The swipe is over: the wheel slides onto the focused board and opens it after the usual hold.</summary>
        void SettleSwipe()
        {
            swipeLayout = false;
            ReserveGap(1);
            SetPositions(false, MoveMs);
            OpenFocused(OpenHoldMs);
        }

        /// <summary>The swipe stops where it is and the wheel settles on the focused board.</summary>
        void StopSwipe()
        {
            if (swipe == null) return;
            swipe.Stop();
            if (swipeLayout) SettleSwipe();
        }

        /// <summary>Keys, taps, folders and the course panel take the wheel from the swipe; they lay it out themselves.</summary>
        void CancelSwipe()
        {
            if (swipe != null) swipe.Stop();
            if (swipeLayout) ReserveGap(1);
            swipeLayout = false;
        }
    }
}
