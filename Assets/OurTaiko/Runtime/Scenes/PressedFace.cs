using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>
    /// While the pointer holds its object, a face sits lower and its fill, when it has one to
    /// colour, takes the pressed colour. With a gate, it only answers while the gate can be pressed.
    /// </summary>
    public sealed class PressedFace : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerExitHandler
    {
        public RectTransform face;
        /// <summary>The image that takes the pressed colour; none when something else colours it.</summary>
        public Image fill;
        public Color pressed;
        /// <summary>How far the face sinks, in its parent's pixels.</summary>
        public float sink;
        /// <summary>A Button on the same object: while it is not interactable the face stays up.</summary>
        public Selectable gate;
        Color released;

        /// <summary>Whether the face is down now.</summary>
        public bool Held { get; private set; }

        /// <summary>
        /// Makes `root` take the pointer (through a clear image, unless it has one already, which
        /// is cleared) and sink `face` while held.
        /// </summary>
        public static PressedFace On(RectTransform root, RectTransform face, Image fill, Color pressed, float sink)
        {
            if (!root.TryGetComponent<Image>(out var hit)) hit = root.gameObject.AddComponent<Image>();
            hit.sprite = null;
            hit.color = Color.clear;
            hit.raycastTarget = true;
            var press = root.gameObject.AddComponent<PressedFace>();
            press.face = face;
            press.fill = fill;
            press.pressed = pressed;
            press.sink = sink;
            return press;
        }

        public void OnPointerDown(PointerEventData eventData) => Hold(true);
        public void OnPointerUp(PointerEventData eventData) => Hold(false);
        public void OnPointerExit(PointerEventData eventData) => Hold(false);
        void OnDisable() => Hold(false);

        void Hold(bool hold)
        {
            if (hold == Held) return;
            if (hold && gate != null && !gate.IsInteractable()) return;
            Held = hold;
            if (fill != null)
            {
                if (hold) released = fill.color;
                fill.color = hold ? pressed : released;
            }
            face.anchoredPosition += new Vector2(0, hold ? -sink : sink);
        }
    }
}
