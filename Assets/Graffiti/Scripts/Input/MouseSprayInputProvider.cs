using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace Graffiti
{
    /// <summary>
    /// V0.1 input: mouse aims, left button sprays, wheel = brush size, Shift + wheel = virtual spray distance.
    /// A press that starts over UI never paints until it is released.
    /// </summary>
    public class MouseSprayInputProvider : MonoBehaviour, ISprayInputProvider, IVirtualDistanceProvider, IFreshActivation
    {
        [Tooltip("Virtual nozzle-to-surface distance in metres.")]
        [SerializeField] float virtualDistance = 0.3f;
        [Tooltip("Distance change per wheel notch (metres).")]
        public float distanceStep = 0.025f;

        bool pressStartedOverUI;
        bool needsRelease;

        public string ProviderName => "Mouse";
        public bool IsAvailable => Mouse.current != null;

        /// <summary>A button already held when this provider becomes active must be released first.</summary>
        public void RequireFreshActivation()
        {
            needsRelease = true;
        }

        public float VirtualDistance
        {
            get => virtualDistance;
            set => virtualDistance = value;
        }

        public SprayInputState ReadState(Camera camera, SprayNozzleSettings nozzle)
        {
            var mouse = Mouse.current;
            if (mouse == null || camera == null) return SprayInputState.Invalid;

            Vector2 pos = mouse.position.ReadValue();
            bool insideView = pos.x >= 0 && pos.y >= 0 && pos.x <= Screen.width && pos.y <= Screen.height;
            bool overUI = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();

            if (mouse.leftButton.wasPressedThisFrame) pressStartedOverUI = overUI;
            if (!mouse.leftButton.isPressed)
            {
                pressStartedOverUI = false;
                needsRelease = false;
            }

            float wheel = mouse.scroll.ReadValue().y;
            float notches = Mathf.Abs(wheel) > 0.01f ? Mathf.Sign(wheel) * Mathf.Max(1f, Mathf.Abs(wheel) / 120f) : 0f;
            bool shift = Keyboard.current != null && Keyboard.current.shiftKey.isPressed;
            bool ctrl = Keyboard.current != null && Keyboard.current.ctrlKey.isPressed;

            float sizeDelta = 0f;
            if (!overUI && notches != 0f && !ctrl)
            {
                if (shift) virtualDistance += notches * distanceStep;
                else sizeDelta = notches;
            }
            virtualDistance = nozzle.ClampDistance(virtualDistance);

            Ray ray = camera.ScreenPointToRay(pos);
            return new SprayInputState
            {
                valid = insideView,
                blockedByUI = overUI || pressStartedOverUI,
                hasScreenPosition = true,
                screenPosition = pos,
                aimRay = ray,
                nozzlePosition = ray.origin,
                nozzleRotation = Quaternion.LookRotation(ray.direction),
                virtualNozzle = true,
                trigger = mouse.leftButton.isPressed && !needsRelease,
                pressure = mouse.leftButton.isPressed && !needsRelease ? 1f : 0f,
                sprayDistance = virtualDistance,
                brushSizeDelta = sizeDelta
            };
        }
    }
}
