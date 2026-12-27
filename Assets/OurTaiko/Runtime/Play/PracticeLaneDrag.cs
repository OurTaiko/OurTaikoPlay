using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace OurTaiko
{
    /// <summary>
    /// The paused practice lane under a finger (or the mouse button): it reports how far the finger went
    /// across, in the units of the area it is on. One finger drags; others are ignored until it lifts.
    /// </summary>
    public sealed class PracticeLaneDrag : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        /// <summary>The finger moved this far to the right since the last report.</summary>
        public Action<float> Dragged;
        /// <summary>The finger was lifted.</summary>
        public Action Dropped;

        int? finger;
        float last;

        bool Reads(PointerEventData eventData, Vector2 screen, out float x)
        {
            bool found = RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)transform, screen, eventData.pressEventCamera, out var local);
            x = local.x;
            return found;
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (finger.HasValue || eventData.button != PointerEventData.InputButton.Left) return;
            // From the press, so that the stretch before it counted as a drag is not lost and what was
            // touched stays under the finger.
            if (Reads(eventData, eventData.pressPosition, out last)) finger = eventData.pointerId;
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (finger != eventData.pointerId || !Reads(eventData, eventData.position, out float x)) return;
            float distance = x - last;
            last = x;
            if (distance != 0) Dragged?.Invoke(distance);
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            if (finger != eventData.pointerId) return;
            finger = null;
            Dropped?.Invoke();
        }

        void OnDisable() => finger = null;
    }
}
