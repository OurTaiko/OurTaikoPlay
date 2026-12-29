using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace OurTaiko.World
{
    /// <summary>
    /// The whole screen behind the hall's plates, for fingers and the mouse: a finger that comes down in the lower
    /// left is the stick, wherever it came down; any other finger and the mouse turn the eye. A press that did not
    /// move is a tap on what is there, one that lasts (or the right button) asks for more of it.
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class HallPad : Graphic, IPointerDownHandler, IDragHandler, IPointerUpHandler, IScrollHandler
    {
        /// <summary>The stick's reach in the canvas's units, the part of it that does nothing, and beyond which one runs.</summary>
        const float Reach = 120, Idle = 0.16f, RunsFrom = 0.97f;
        const float HoldSeconds = 0.45f, Still = 14;

        /// <summary>Tapped, and held or pressed with the right button, at a place on the screen.</summary>
        public event Action<Vector2> Tapped, Held;
        /// <summary>The stick's parts, moved under the finger; shown while fingers are used.</summary>
        public RectTransform stick, knob;

        int steering = int.MinValue, turning = int.MinValue;
        Vector2 centre, pressedAt;
        float pressedSince;
        bool stayed, held;

        /// <summary>x right, y ahead; up to 1 long.</summary>
        public Vector2 Walk { get; private set; }
        public bool Run { get; private set; }
        /// <summary>What the eye was dragged by since last asked, in the canvas's units.</summary>
        public Vector2 TakeTurn() { var turned = turnedBy; turnedBy = Vector2.zero; return turned; }
        public float TakeScroll() { float by = scrolled; scrolled = 0; return by; }
        Vector2 turnedBy;
        float scrolled;
        /// <summary>Whether the last to come was a finger.</summary>
        public bool IsTouch { get; private set; }

        protected override void Awake()
        {
            base.Awake();
            // The stick is there to be found before the first touch.
            IsTouch = Application.isMobilePlatform;
        }

        // It is there to be pressed, not seen.
        protected override void OnPopulateMesh(VertexHelper vertices) => vertices.Clear();

        float Scale => canvas != null ? canvas.scaleFactor : 1;

        public void OnPointerDown(PointerEventData e)
        {
            IsTouch = e is UnityEngine.InputSystem.UI.ExtendedPointerEventData { pointerType: UnityEngine.InputSystem.UI.UIPointerType.Touch };
            if (IsTouch && steering == int.MinValue && e.position.x < Screen.width * 0.42f && e.position.y < Screen.height * 0.62f)
            {
                steering = e.pointerId; centre = e.position; Steer(e.position);
                return;
            }
            if (turning != int.MinValue) return;
            turning = e.pointerId; pressedAt = e.position; pressedSince = Time.unscaledTime; stayed = true; held = false;
        }

        public void OnDrag(PointerEventData e)
        {
            if (e.pointerId == steering) { Steer(e.position); return; }
            if (e.pointerId != turning) return;
            if (stayed && (e.position - pressedAt).magnitude < Still * Scale) return;
            stayed = false;
            turnedBy += e.delta / Scale;
        }

        public void OnPointerUp(PointerEventData e)
        {
            if (e.pointerId == steering) { Release(); return; }
            if (e.pointerId != turning) return;
            turning = int.MinValue;
            if (!stayed || held) return;
            if (e.button == PointerEventData.InputButton.Right) Held?.Invoke(e.position); else Tapped?.Invoke(e.position);
        }

        public void OnScroll(PointerEventData e) => scrolled += Mathf.Sign(e.scrollDelta.y) * Mathf.Min(1, Mathf.Abs(e.scrollDelta.y));

        void Update()
        {
            if (turning == int.MinValue || !stayed || held || !IsTouch || Time.unscaledTime - pressedSince < HoldSeconds) return;
            held = true;
            Held?.Invoke(pressedAt);
        }

        void Steer(Vector2 at)
        {
            var off = (at - centre) / (Reach * Scale);
            Run = off.magnitude > RunsFrom;
            var reached = Vector2.ClampMagnitude(off, 1);
            Walk = reached.magnitude < Idle ? Vector2.zero : reached;
            if (stick == null) return;
            stick.position = centre; knob.anchoredPosition = reached * Reach * 0.62f;
        }

        void Release()
        {
            steering = int.MinValue; Walk = Vector2.zero; Run = false;
            if (knob == null) return;
            knob.anchoredPosition = Vector2.zero; stick.anchoredPosition = home;
        }

        Vector2 home;
        /// <summary>Where the stick rests while no finger is on it.</summary>
        public void Rest(Vector2 anchored) { home = anchored; if (steering == int.MinValue) Release(); }

        protected override void OnDisable()
        {
            base.OnDisable();
            Release(); turning = int.MinValue; turnedBy = Vector2.zero; scrolled = 0;
        }
    }
}
