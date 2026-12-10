using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>
    /// A pause drawer button under a mouse or finger. The first tap on a row only gives it the focus;
    /// a tap on the row that has the focus acts. A repeating button (a setup row's arrow) acts as it
    /// is pressed and, while held, again with the settings overlay's quickening steps.
    /// Keyboard and drum confirmation call onClick directly and are not affected.
    /// </summary>
    public sealed class PauseMenuButton : Button
    {
        /// <summary>Gives the button's row the focus and says whether it had it already, so the tap may act.</summary>
        public Func<bool> Focus;
        public bool Repeats;

        bool held;
        float heldAt, nextAt;

        bool Takes(PointerEventData eventData) =>
            eventData.button == PointerEventData.InputButton.Left && IsActive() && IsInteractable();

        public override void OnPointerDown(PointerEventData eventData)
        {
            base.OnPointerDown(eventData);
            if (!Repeats || !Takes(eventData) || (Focus != null && !Focus())) return;
            held = true;
            heldAt = Time.unscaledTime;
            nextAt = heldAt + SettingsOverlay.RepeatDelay;
            onClick.Invoke();
        }

        public override void OnPointerUp(PointerEventData eventData)
        {
            base.OnPointerUp(eventData);
            held = false;
        }

        public override void OnPointerExit(PointerEventData eventData)
        {
            base.OnPointerExit(eventData);
            held = false;
        }

        /// <summary>A repeating button has already acted on its press.</summary>
        public override void OnPointerClick(PointerEventData eventData)
        {
            if (Repeats || !Takes(eventData)) return;
            if (Focus == null || Focus()) base.OnPointerClick(eventData);
        }

        protected override void OnDisable()
        {
            base.OnDisable();
            held = false;
        }

        void Update()
        {
            if (!held) return;
            if (!IsInteractable()) { held = false; return; }
            float now = Time.unscaledTime;
            if (now < nextAt) return;
            nextAt = now + SettingsOverlay.RepeatInterval(now - heldAt);
            onClick.Invoke();
        }
    }
}
