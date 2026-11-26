using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace ParticleWorld
{
    /// <summary>
    /// Desktop free-fly camera for Play mode (stand-in until the VR rig).
    /// Hold right mouse to look; WASD / arrows move, E / Q up and down,
    /// Shift = fast, scroll wheel = change speed.
    /// </summary>
    [AddComponentMenu("Particle World/Fly Camera")]
    public class FlyCamera : MonoBehaviour
    {
        [Min(0.01f)] public float speed = 1.5f;
        [Min(1f)] public float fastMultiplier = 4f;
        [Min(0.001f)] public float lookSensitivity = 0.12f;

        float _yaw, _pitch;

        void OnEnable()
        {
            Vector3 e = transform.eulerAngles;
            _yaw = e.y;
            _pitch = e.x > 180f ? e.x - 360f : e.x;
        }

        void Update()
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            Mouse mouse = Mouse.current;
            if (kb == null)
                return;

            if (mouse != null)
            {
                if (mouse.rightButton.isPressed)
                {
                    Vector2 d = mouse.delta.ReadValue();
                    _yaw += d.x * lookSensitivity;
                    _pitch = Mathf.Clamp(_pitch - d.y * lookSensitivity, -89f, 89f);
                    transform.rotation = Quaternion.Euler(_pitch, _yaw, 0f);
                }
                float scroll = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(scroll) > 0.01f)
                    speed = Mathf.Clamp(speed * (scroll > 0 ? 1.2f : 1f / 1.2f), 0.05f, 50f);
            }

            Vector3 move = Vector3.zero;
            if (kb.wKey.isPressed || kb.upArrowKey.isPressed) move += Vector3.forward;
            if (kb.sKey.isPressed || kb.downArrowKey.isPressed) move += Vector3.back;
            if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) move += Vector3.right;
            if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) move += Vector3.left;
            if (kb.eKey.isPressed) move += Vector3.up;
            if (kb.qKey.isPressed) move += Vector3.down;
            if (move == Vector3.zero)
                return;

            float s = speed * (kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed ? fastMultiplier : 1f);
            transform.Translate(move.normalized * (s * Time.deltaTime), Space.Self);
#endif
        }
    }
}
