using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace OurTaiko
{
    /// <summary>Hands a click or tap on its object to whoever set Clicked.</summary>
    public sealed class PointerRelay : MonoBehaviour, IPointerClickHandler
    {
        public Action Clicked;
        public void OnPointerClick(PointerEventData eventData) => Clicked?.Invoke();
    }
}
