using UnityEngine;

namespace OurTaiko.World
{
    /// <summary>
    /// The hall's eye: behind the player and turned by them, never through a wall; or at one of a cabinet's views
    /// while they watch it.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public sealed class WorldCamera : MonoBehaviour
    {
        /// <summary>The place of the 3D renderer in the pipeline's list; the first one is every other scene's.</summary>
        public const int Renderer = 1;
        public const float FieldOfView = 56;
        const float Lowest = -12, Highest = 60, Nearest = 1.2f, Farthest = 5.5f, Usual = 3.1f, LookHeight = 1.42f, LookOver = 0.45f, Skin = 0.18f;
        /// <summary>How far down it looks across the hall, and before a cabinet, whose board is to be seen; and how it turns of itself, degrees a second.</summary>
        const float Across = 10, Before = -4, Itself = 70;
        /// <summary>What the eye takes to get to a view and back.</summary>
        const float Seconds = 0.55f;

        Transform followed, view;
        float? toYaw, toPitch;
        float yaw, pitch = Across, wanted = Usual, distance = Usual, moved = 1;
        Vector3 fromPlace;
        Quaternion fromTurn;

        Camera eye;
        /// <summary>Found when first asked for: the hall may ask in its own Awake.</summary>
        public Camera Eye => eye != null ? eye : eye = GetComponent<Camera>();
        public float Yaw => yaw;
        /// <summary>How far the eye now is from whom it follows: from very near they are not drawn.</summary>
        public float Distance => distance;
        public bool IsWatching => view != null;

        /// <summary>Follows somebody, from behind them.</summary>
        public void Follow(Transform who, float facing)
        {
            followed = who; yaw = facing; pitch = Across; toYaw = toPitch = null; view = null; moved = 1; distance = wanted;
            Now();
        }

        /// <summary>Degrees to the right and up.</summary>
        public void Turn(float right, float up)
        {
            if (right == 0 && up == 0) return;
            toYaw = toPitch = null;
            yaw = Mathf.Repeat(yaw + right, 360);
            pitch = Mathf.Clamp(pitch - up, Lowest, Highest);
        }

        /// <summary>Looks up at the boards before a cabinet, or across the hall again, until it is turned by hand; to a side as well, if one is given.</summary>
        public void Look(bool atCabinet, float? towards = null)
        {
            toPitch = atCabinet ? Before : Across;
            toYaw = towards;
        }

        /// <summary>Nearer (below 1) or farther.</summary>
        public void Zoom(float by) => wanted = Mathf.Clamp(wanted * by, Nearest, Farthest);

        /// <summary>Goes to a view and stays; null: back behind the player.</summary>
        public void Watch(Transform place)
        {
            if (place == view) return;
            view = place; moved = 0;
            (fromPlace, fromTurn) = (transform.position, transform.rotation);
        }

        /// <summary>Puts the eye where it is going at once.</summary>
        public void Now() { moved = 1; LateUpdate(); }

        void LateUpdate()
        {
            if (followed == null) return;
            float step = Itself * Time.unscaledDeltaTime;
            if (toYaw is { } side) yaw = Mathf.Repeat(Mathf.MoveTowardsAngle(yaw, side, step * Mathf.Clamp(Mathf.Abs(Mathf.DeltaAngle(yaw, side)) / 15, 0.1f, 2)), 360);
            if (toPitch is { } down) pitch = Mathf.MoveTowards(pitch, down, step * Mathf.Clamp(Mathf.Abs(pitch - down) / 15, 0.1f, 1));
            var turn = Quaternion.Euler(pitch, yaw, 0);
            var look = followed.position + Vector3.up * LookHeight;
            // In at once when something is between, out again gently.
            float room = Physics.SphereCast(look, Skin, turn * Vector3.back, out var hit, wanted, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ? Mathf.Max(hit.distance, 0.25f) : wanted;
            distance = room < distance ? room : Mathf.MoveTowards(distance, room, 6 * Time.unscaledDeltaTime);
            // With a wall behind the player there is no room to look past them, but over them there is.
            look.y += LookOver * Mathf.Clamp01(1 - distance / Usual);
            var place = look + turn * Vector3.back * distance;
            // Never into the floor.
            place.y = Mathf.Max(place.y, 0.25f);
            if (view != null) (place, turn) = (view.position, view.rotation);
            if (moved < 1)
            {
                moved = Mathf.Min(1, moved + Time.unscaledDeltaTime / Seconds);
                float part = Mathf.SmoothStep(0, 1, moved);
                place = Vector3.Lerp(fromPlace, place, part); turn = Quaternion.Slerp(fromTurn, turn, part);
            }
            transform.SetPositionAndRotation(place, turn);
        }
    }
}
