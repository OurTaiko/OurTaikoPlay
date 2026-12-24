using System;
using System.Collections.Generic;
using UnityEngine;
using OurTaiko.World.Proto;

namespace OurTaiko.World
{
    /// <summary>
    /// The player's own feet: goes where the stick points, or by itself along a way (HallGrid) to a place it was sent
    /// to. Walls and furniture stop it; other people do not, so that nobody can stand in anybody's way.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public sealed class HallWalker : MonoBehaviour
    {
        public const float Radius = 0.27f;
        /// <summary>Metres a second, until the server names its own (Limits).</summary>
        public float walkSpeed = 2.5f, runSpeed = 4.5f;
        /// <summary>How quickly it gets to its speed (m/s²) and turns (degrees a second).</summary>
        const float Gain = 14, Turn = 640;
        /// <summary>One that is sent farther than this runs.</summary>
        const float RunsFrom = 4;

        CharacterController body;
        HallGrid grid;
        readonly List<Vector3> way = new List<Vector3>();
        Vector3 velocity;
        float endYaw, stuck;
        Action arrived;

        /// <summary>Metres a second it really moved by in the last frame.</summary>
        public float Speed { get; private set; }
        public float Yaw => transform.eulerAngles.y;
        public Vector3 Position => transform.position;
        /// <summary>Whether it is on its way to where it was sent.</summary>
        public bool IsSent => way.Count > 0;
        public Gait Gait => Speed < 0.2f ? Gait.Standing : Speed > (walkSpeed + runSpeed) / 2 ? Gait.Running : Gait.Walking;

        /// <summary>Set up when first asked for: the hall places it in its own Awake.</summary>
        CharacterController Body
        {
            get
            {
                if (body != null) return body;
                body = GetComponent<CharacterController>();
                body.radius = Radius; body.height = 1.6f; body.center = new Vector3(0, 0.82f, 0);
                body.stepOffset = 0.05f; body.skinWidth = 0.02f; body.slopeLimit = 0; body.minMoveDistance = 0;
                return body;
            }
        }

        /// <summary>Stands there now.</summary>
        public void Place(Vector3 at, float yaw)
        {
            Halt();
            // A CharacterController that is on takes itself back.
            Body.enabled = false;
            transform.SetPositionAndRotation(new Vector3(at.x, 0, at.z), Quaternion.Euler(0, yaw, 0));
            Body.enabled = true;
        }

        /// <summary>Goes there by itself, until the player steers again. False when there is no way.</summary>
        public bool Send(Vector3 to, float yaw, Action whenThere)
        {
            Halt();
            grid ??= new HallGrid();
            if ((to - transform.position).sqrMagnitude < 0.01f) way.Add(to);
            else way.AddRange(grid.Way(transform.position, to));
            endYaw = yaw; arrived = whenThere;
            return way.Count > 0;
        }

        public void Halt()
        {
            way.Clear(); arrived = null; velocity = Vector3.zero; stuck = 0; Speed = 0;
        }

        /// <summary>One frame.</summary>
        /// <param name="wish">Where to, over the floor (x, z); its length up to 1 is how fast.</param>
        public void Step(Vector3 wish, bool run, float seconds)
        {
            if (seconds <= 0) return;
            if (wish.sqrMagnitude > 0.02f) { way.Clear(); arrived = null; }
            else wish = Vector3.zero;
            if (way.Count > 0)
            {
                var left = Flat(way[0] - transform.position);
                float reach = velocity.magnitude * seconds + 0.02f;
                if (left.magnitude <= Mathf.Max(reach, way.Count > 1 ? 0.12f : 0.03f)) way.RemoveAt(0);
                if (way.Count == 0) { Arrive(); return; }
                left = Flat(way[0] - transform.position);
                float whole = left.magnitude;
                for (int i = 1; i < way.Count; i++) whole += (way[i] - way[i - 1]).magnitude;
                run = whole > (Speed > walkSpeed + 0.5f ? 1 : RunsFrom);
                wish = left.normalized * Mathf.Clamp(whole * 2, 0.35f, 1);
            }
            velocity = Vector3.MoveTowards(velocity, Vector3.ClampMagnitude(wish, 1) * (run ? runSpeed : walkSpeed), Gain * seconds);
            var before = transform.position;
            if (velocity.sqrMagnitude > 1e-6f)
            {
                Body.Move(velocity * seconds);
                var at = transform.position;
                transform.position = new Vector3(Mathf.Clamp(at.x, -HallPlan.WalkX, HallPlan.WalkX), 0, Mathf.Clamp(at.z, -HallPlan.WalkZ, HallPlan.WalkZ));
            }
            var moved = Flat(transform.position - before);
            Speed = moved.magnitude / seconds;
            if (wish != Vector3.zero) transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(wish), Turn * seconds);
            // Sent against something the grid does not know of: it gives up where it is.
            stuck = way.Count > 0 && Speed < 0.1f ? stuck + seconds : 0;
            if (stuck > 1) Halt();
        }

        void Arrive()
        {
            var then = arrived;
            Halt();
            transform.rotation = Quaternion.Euler(0, endYaw, 0);
            then?.Invoke();
        }

        static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0, v.z);
    }
}
