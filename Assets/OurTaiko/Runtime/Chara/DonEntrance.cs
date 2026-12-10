using UnityEngine;

namespace OurTaiko.Chara
{
    /// <summary>
    /// A seat's Don coming onto a screen from where the player picked it: the login panel shows
    /// each account's Don standing still on a pedestal, and the one the player joins as leaps from
    /// there to the seat's place on the screen under the panel, alive. The panel says where its
    /// Don stood (Leave) as it closes; the screen's own Don for that seat takes it (Take) when it
    /// comes on and moves along Leap from there to its place. Nothing taken: the Don comes on as
    /// the screen has it by itself.
    /// </summary>
    public static class DonEntrance
    {
        /// <summary>How long the leap lasts, and how far above the straight line its top is (layout units).</summary>
        public const double Ms = 520;
        const float Height = 240;
        /// <summary>A place nobody took within this many frames was for a screen that has no Don to leap.</summary>
        const int KeptFrames = 3;

        struct Start
        {
            public Vector2 Screen;
            public float PixelsPerUnit;
            public int Frame;
            public bool Set;
        }

        static readonly Start[] starts = new Start[2];

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            starts[0] = starts[1] = default;
        }

        /// <summary>
        /// The seat's Don stood at `screen` (screen pixels), drawn at `pixelsPerUnit` screen pixels
        /// to a layout unit of draw scale 1, and is leaving for the screen underneath.
        /// </summary>
        public static void Leave(int seat, Vector2 screen, float pixelsPerUnit)
        {
            starts[Mathf.Clamp(seat, 0, 1)] = new Start { Screen = screen, PixelsPerUnit = pixelsPerUnit, Frame = Time.frameCount, Set = true };
        }

        /// <summary>
        /// Where the seat's Don starts from in `layout` (a screen's Viewport1920x1080: from its top
        /// left, y down) and the draw scale it has there.
        /// </summary>
        /// <returns>False when it left nowhere just now.</returns>
        public static bool Take(int seat, RectTransform layout, out Vector2 from, out float scale)
        {
            from = default; scale = 1;
            seat = Mathf.Clamp(seat, 0, 1);
            var start = starts[seat];
            starts[seat] = default;
            if (!start.Set || layout == null || Time.frameCount - start.Frame > KeptFrames) return false;
            var canvas = layout.GetComponentInParent<Canvas>();
            canvas = canvas != null ? canvas.rootCanvas : null;
            if (canvas == null) return false;
            var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(layout, start.Screen, camera, out var local)) return false;
            var rect = layout.rect;
            from = new Vector2(local.x - rect.xMin, rect.yMax - local.y);
            // Screen pixels per unit of the layout, from two of its points a unit apart.
            Vector2 a = RectTransformUtility.WorldToScreenPoint(camera, layout.TransformPoint(Vector3.zero));
            Vector2 b = RectTransformUtility.WorldToScreenPoint(camera, layout.TransformPoint(Vector3.up));
            float unit = Mathf.Abs(b.y - a.y);
            scale = unit > 0 ? start.PixelsPerUnit / unit : 1;
            return true;
        }

        /// <summary>
        /// A screen's Don on its way from where it left to its place on the screen: drawn over the
        /// rest of what it shares a parent with until it lands.
        /// </summary>
        public sealed class Arrival
        {
            readonly DonView view;
            readonly Vector2 from, to;
            readonly float fromScale, toScale;
            readonly double startedAt;
            readonly int home;

            Arrival(DonView view, Vector2 from, float fromScale, Vector2 to, double now)
            {
                this.view = view; this.from = from; this.fromScale = fromScale; this.to = to;
                toScale = view.drawScale;
                startedAt = now;
                home = view.transform.GetSiblingIndex();
                view.transform.SetAsLastSibling();
                Update(now);
            }

            /// <summary>
            /// The seat's Don `view`, whose place is `to` of its parent, if it left somewhere just
            /// now (Leave); null when it did not, and the screen brings it on its own way.
            /// </summary>
            public static Arrival Begin(DonView view, int seat, Vector2 to, double now)
            {
                if (view == null || !Take(seat, view.transform.parent as RectTransform, out var from, out float scale)) return null;
                return new Arrival(view, from, scale, to, now);
            }

            /// <summary>
            /// Moves the Don to where it is at `now` (ms, the clock Begin was given).
            /// </summary>
            /// <returns>False once it has landed: it is at its place, in its own size and order.</returns>
            public bool Update(double now)
            {
                if (view == null) return false;
                double ms = now - startedAt;
                var spot = Leap(from, to, ms);
                view.MoveTo(spot.x, spot.y);
                view.drawScale = Mathf.Lerp(fromScale, toScale, Mathf.Clamp01((float)(ms / Ms)));
                if (ms < Ms) return true;
                view.drawScale = toScale;
                view.transform.SetSiblingIndex(home);
                return false;
            }
        }

        /// <summary>
        /// Where the Don is `ms` into its leap from `from` to `to` (y down): across evenly, up and
        /// over in an arc.
        /// </summary>
        public static Vector2 Leap(Vector2 from, Vector2 to, double ms)
        {
            float u = Mathf.Clamp01((float)(ms / Ms));
            var spot = Vector2.Lerp(from, to, u);
            spot.y -= Height * 4 * u * (1 - u);
            return spot;
        }
    }
}
