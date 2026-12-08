using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace Graffiti
{
    /// <summary>
    /// Orbit camera for the 3D demo: right mouse drag (or arrow keys) to orbit, Ctrl + wheel to zoom,
    /// middle drag to pan. Optional slow auto-orbit for attract mode.
    /// </summary>
    public class OrbitCameraController : MonoBehaviour
    {
        public Vector3 target = new Vector3(0f, 0.9f, 0f);
        public float distance = 6.5f;
        public float yaw = -35f;
        public float pitch = 14f;
        public Vector2 pitchLimits = new Vector2(-5f, 70f);
        public Vector2 distanceLimits = new Vector2(2.5f, 14f);
        public float rotateSpeed = 0.25f;
        public float keyRotateSpeed = 70f;
        public float zoomStep = 0.08f;
        public float panSpeed = 0.004f;
        public bool autoOrbit;
        public float autoOrbitSpeed = 6f;
        [Range(0f, 30f)] public float smoothing = 12f;

        float curYaw, curPitch, curDistance;
        Vector3 curTarget;

        void Start()
        {
            curYaw = yaw;
            curPitch = pitch;
            curDistance = distance;
            curTarget = target;
            Apply();
        }

        void Update()
        {
            var mouse = Mouse.current;
            var kb = Keyboard.current;
            bool overUI = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();

            if (mouse != null)
            {
                Vector2 delta = mouse.delta.ReadValue();
                if (mouse.rightButton.isPressed)
                {
                    yaw += delta.x * rotateSpeed;
                    pitch -= delta.y * rotateSpeed;
                }
                if (mouse.middleButton.isPressed)
                {
                    target -= (transform.right * delta.x + transform.up * delta.y) * panSpeed * distance * 0.2f;
                }
                float wheel = mouse.scroll.ReadValue().y;
                if (!overUI && kb != null && kb.ctrlKey.isPressed && Mathf.Abs(wheel) > 0.01f)
                    distance *= 1f - Mathf.Sign(wheel) * zoomStep;
            }

            if (kb != null)
            {
                float dt = Time.unscaledDeltaTime;
                if (kb.leftArrowKey.isPressed) yaw += keyRotateSpeed * dt;
                if (kb.rightArrowKey.isPressed) yaw -= keyRotateSpeed * dt;
                if (kb.upArrowKey.isPressed) pitch += keyRotateSpeed * 0.5f * dt;
                if (kb.downArrowKey.isPressed) pitch -= keyRotateSpeed * 0.5f * dt;
                if (kb.oKey.wasPressedThisFrame) autoOrbit = !autoOrbit;
            }
            if (autoOrbit) yaw += autoOrbitSpeed * Time.unscaledDeltaTime;

            pitch = Mathf.Clamp(pitch, pitchLimits.x, pitchLimits.y);
            distance = Mathf.Clamp(distance, distanceLimits.x, distanceLimits.y);

            float k = smoothing <= 0f ? 1f : 1f - Mathf.Exp(-smoothing * Time.unscaledDeltaTime);
            curYaw = Mathf.LerpAngle(curYaw, yaw, k);
            curPitch = Mathf.Lerp(curPitch, pitch, k);
            curDistance = Mathf.Lerp(curDistance, distance, k);
            curTarget = Vector3.Lerp(curTarget, target, k);
            Apply();
        }

        void Apply()
        {
            Quaternion rot = Quaternion.Euler(curPitch, curYaw, 0f);
            transform.SetPositionAndRotation(curTarget - rot * Vector3.forward * curDistance, rot);
        }
    }
}
