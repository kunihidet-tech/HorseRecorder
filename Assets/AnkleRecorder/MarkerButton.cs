using System;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AnkleRecorder
{
    // Capture at pointer-down, before selection changes or any application work.
    // Pointer-up/click must not record a second event.
    public sealed class MarkerButton : Button
    {
        public event Action<long, DateTime> Pressed;

        public override void OnPointerDown(PointerEventData eventData)
        {
            long ticks = Recording.Now;
            DateTime utc = DateTime.UtcNow;
            bool accepted = eventData.button == PointerEventData.InputButton.Left && IsActive() && IsInteractable();
            base.OnPointerDown(eventData);
            if (accepted) Pressed?.Invoke(ticks, utc);
        }

        public override void OnSubmit(BaseEventData eventData) { /* Physical pointer-down only. */ }
    }
}
