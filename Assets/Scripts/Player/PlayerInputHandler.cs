using UnityEngine;
using UnityEngine.InputSystem;

namespace HeroFangame.Player
{
    /// <summary>
    /// Wraps the "HeroCombat" action map from the project's InputActionAsset
    /// and exposes simple properties/events for the other player scripts.
    /// Looks the map up by name so it works regardless of whether a generated
    /// C# wrapper class exists for the asset.
    /// </summary>
    public class PlayerInputHandler : MonoBehaviour
    {
        [SerializeField] private InputActionAsset inputActions;
        [SerializeField] private string actionMapName = "HeroCombat";

        private InputActionMap map;
        private InputAction moveAction;
        private InputAction punchAction;
        private InputAction flightAction;
        private InputAction heatVisionAction;
        private InputAction freezeBreathAction;
        private InputAction grabAction;
        private InputAction flareBlastAction;

        public Vector2 MoveInput { get; private set; }
        public bool HeatVisionHeld { get; private set; }
        public bool HeatVisionPressed { get; private set; }
        public bool FreezeBreathHeld { get; private set; }
        public bool FreezeBreathPressed { get; private set; }
        public bool FlightHeld { get; private set; }
        public bool FlightPressed { get; private set; }

        /// <summary>
        /// While set (e.g. during the Flare Blast charge), no input reaches
        /// the other player scripts: nothing is held, pressed or raised.
        /// </summary>
        public bool Suppressed { get; set; }

        public event System.Action OnPunch;
        public event System.Action OnGrab;
        public event System.Action OnFlareBlast;

        private void Awake()
        {
            if (inputActions == null)
            {
                Debug.LogError("PlayerInputHandler: no InputActionAsset assigned.", this);
                return;
            }

            map = inputActions.FindActionMap(actionMapName, throwIfNotFound: true);

            moveAction = map.FindAction("Move");
            punchAction = map.FindAction("Punch");
            flightAction = map.FindAction("Flight");
            heatVisionAction = map.FindAction("HeatVision");
            freezeBreathAction = map.FindAction("FreezeBreath");
            grabAction = map.FindAction("Grab");
            flareBlastAction = map.FindAction("FlareBlast");
        }

        private void OnEnable()
        {
            map?.Enable();

            if (punchAction != null) punchAction.performed += HandlePunch;
            if (grabAction != null) grabAction.performed += HandleGrab;
            if (flareBlastAction != null) flareBlastAction.performed += HandleFlareBlast;
        }

        private void OnDisable()
        {
            if (punchAction != null) punchAction.performed -= HandlePunch;
            if (grabAction != null) grabAction.performed -= HandleGrab;
            if (flareBlastAction != null) flareBlastAction.performed -= HandleFlareBlast;

            map?.Disable();
        }

        private void Update()
        {
            if (Suppressed)
            {
                MoveInput = Vector2.zero;
                HeatVisionHeld = HeatVisionPressed = false;
                FreezeBreathHeld = FreezeBreathPressed = false;
                FlightHeld = FlightPressed = false;
                return;
            }

            MoveInput = moveAction != null ? moveAction.ReadValue<Vector2>() : Vector2.zero;
            HeatVisionHeld = heatVisionAction != null && heatVisionAction.IsPressed();
            FreezeBreathHeld = freezeBreathAction != null && freezeBreathAction.IsPressed();
            HeatVisionPressed = heatVisionAction != null && heatVisionAction.WasPressedThisFrame();
            FreezeBreathPressed = freezeBreathAction != null && freezeBreathAction.WasPressedThisFrame();
            FlightHeld = flightAction != null && flightAction.IsPressed();
            FlightPressed = flightAction != null && flightAction.WasPressedThisFrame();
        }

        private void HandlePunch(InputAction.CallbackContext ctx)
        {
            if (!Suppressed) OnPunch?.Invoke();
        }

        private void HandleGrab(InputAction.CallbackContext ctx)
        {
            if (!Suppressed) OnGrab?.Invoke();
        }

        private void HandleFlareBlast(InputAction.CallbackContext ctx)
        {
            if (!Suppressed) OnFlareBlast?.Invoke();
        }
    }
}
