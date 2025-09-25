using UnityEngine;
using UnityEngine.EventSystems;

namespace HouseBuildingSimulator
{
    /// <summary>
    /// Universal camera controller for HouseBuildingSimulator.
    /// Supports:
    /// - Orbit around a target (right mouse by default)
    /// - Mouse pan (middle mouse)
    /// - Edge pan (screen edges)
    /// - Keyboard pan (WASD / Arrows)
    /// - Zoom (mouse wheel)
    /// - Collision avoidance (spherecast between pivot and camera)
    /// - Smooth damping
    /// 
    /// Designed to be flexible for build-mode / free-mode usage.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public class CameraController : MonoBehaviour, IGameModule
    {
        [Header("Target / Modes")]
        [Tooltip("Optional target. If null, an internal pivot is used and moved by pan/keyboard.")]
        public Transform target;

        [Tooltip("Enable orbiting using mouse.")]
        public bool enableOrbit = true;

        [Tooltip("Enable mouse pan with middle button.")]
        public bool enableMousePan = true;

        [Tooltip("Enable edge panning when mouse is at screen edges.")]
        public bool enableEdgePan = true;

        [Tooltip("Enable keyboard movement (WASD / Arrows).")]
        public bool enableKeyboardMovement = true;

        [Header("Speeds")]
        public float orbitSpeed = 180f;
        public float mousePanSpeed = 0.5f;       // scale for mouse-drag pan
        public float keyboardMoveSpeed = 10f;    // units per second for WASD
        public float edgePanSpeed = 8f;          // units per second for edge pan
        public float zoomSpeed = 10f;

        [Header("Zoom / Distance")]
        public float distance = 10f;
        public float minDistance = 2f;
        public float maxDistance = 50f;

        [Header("Angles (degrees)")]
        public float pitch = 30f;   // x rotation
        public float yaw = 0f;      // y rotation
        public float minPitch = -10f;
        public float maxPitch = 80f;

        [Header("Collision")]
        [Tooltip("Avoid camera clipping into geometry by spherecasting from pivot to camera.")]
        public bool enableCollision = true;
        public LayerMask collisionLayers = ~0;
        public float collisionOffset = 0.2f;
        [Tooltip("Radius of the sphere used for collision checks.")]
        public float collisionSphereRadius = 0.25f;

        [Header("Smoothing")]
        [Tooltip("Smoothing time (seconds). 0 => immediate.")]
        public float smoothTime = 0.08f;

        [Header("Mouse Buttons / Inversion")]
        public int orbitMouseButton = 1; // right mouse
        public int panMouseButton = 2;   // middle mouse
        public bool invertOrbitY = false;
        public bool invertPanY = false;

        [Header("Edge Pan Settings")]
        [Tooltip("Edge size in pixels. If edgePanSizePercent > 0 then percent is used instead.")]
        public float edgePanSizePixels = 25f;
        [Tooltip("Edge size as screen percent (0..0.5). If > 0, percent is used instead of pixels.")]
        [Range(0f, 0.5f)]
        public float edgePanSizePercent = 0f;

        // internal state
        private Camera _cam;
        private Vector3 currentVelocity = Vector3.zero;
        private Quaternion desiredRotation;
        private Vector3 desiredPosition;
        private Vector3 pivotPosition; // world-space pivot used when target == null

        void Start()
        {
            _cam = GetComponent<Camera>();

            // initialize yaw/pitch from transform if not set explicitly
            Vector3 e = transform.eulerAngles;
            if (Mathf.Approximately(yaw, 0f) && Mathf.Approximately(pitch, 0f))
            {
                yaw = e.y;
                pitch = e.x;
            }

            // init pivot position (target or internal)
            pivotPosition = (target != null) ? target.position : Vector3.zero;

            // pivotPosition += new Vector3(50f, 0f, 0f);

            UpdateDesiredFromAngles();

            ApplyImmediate();
        }

        void LateUpdate()
        {
            float dt = Time.deltaTime;

            // If EventSystem says pointer is over UI, do not perform edge-pan.
            bool pointerOverUI = (EventSystem.current != null) && EventSystem.current.IsPointerOverGameObject();

            HandleInput(dt, pointerOverUI);
            UpdateDesiredFromAngles();
            ApplyCollision();
            ApplySmoothing();
        }

        public void Init(GameManager manager)
        {
            manager.RegisterService<CameraController>(this);
            // subscribe to events etc.
        }
        public void Tick(float dt) { /* e.g. smooth follow or input-driven movement */ }
        public void Shutdown() { }

        #region Input

        private void HandleInput(float dt, bool pointerOverUI)
        {
            bool shouldLockCursor = false;
            // Orbit
            if (enableOrbit && Input.GetMouseButton(orbitMouseButton))
            {
                float mx = Input.GetAxis("Mouse X");
                float my = Input.GetAxis("Mouse Y");
                float invert = invertOrbitY ? 1f : -1f;
                yaw += mx * orbitSpeed * dt;
                pitch += my * orbitSpeed * dt * invert;
                pitch = Mathf.Clamp(pitch, minPitch, maxPitch);
                shouldLockCursor = true;
            }

            // Mouse pan (drag)
            if (enableMousePan && Input.GetMouseButton(panMouseButton))
            {
                float mx = Input.GetAxis("Mouse X");
                float my = Input.GetAxis("Mouse Y");
                float inv = invertPanY ? -1f : 1f;

                Vector3 right = transform.right;
                Vector3 forward = Vector3.Cross(right, Vector3.up).normalized;
                Vector3 panDelta = (-right * mx + -forward * my * inv) * mousePanSpeed;

                ApplyPivotMovement(panDelta);
                shouldLockCursor = true;
            }

            if (shouldLockCursor)
            {
                Cursor.lockState = CursorLockMode.Locked;
            }
            else
            {
                Cursor.lockState = CursorLockMode.None;
            }

            // Edge pan (only if enabled and pointer not over UI)
            if (enableEdgePan && !pointerOverUI)
            {
                HandleEdgePan(dt);
            }

            // Keyboard movement (WASD / Arrows). Uses camera orientation for directions.
            if (enableKeyboardMovement)
            {
                float h = Input.GetAxis("Horizontal"); // A/D
                float v = Input.GetAxis("Vertical");   // W/S
                if (!Mathf.Approximately(h, 0f) || !Mathf.Approximately(v, 0f))
                {
                    Vector3 right = transform.right;
                    Vector3 forward = Vector3.Cross(right, Vector3.up).normalized;
                    Vector3 move = (right * h + forward * v) * keyboardMoveSpeed * dt;
                    ApplyPivotMovement(move);
                }
            }

            // Zoom
            float scroll = Input.GetAxis("Mouse ScrollWheel");
            if (!Mathf.Approximately(scroll, 0f))
            {
                float newDistance = distance - scroll * zoomSpeed;
                distance = Mathf.Clamp(newDistance, minDistance, maxDistance);
            }

            // Optional Q/E rotate
            if (Input.GetKey(KeyCode.Q)) yaw -= orbitSpeed * 0.5f * dt;
            if (Input.GetKey(KeyCode.E)) yaw += orbitSpeed * 0.5f * dt;
        }

        private void HandleEdgePan(float dt)
        {
            Vector3 mouse = Input.mousePosition;
            float leftThreshold = (edgePanSizePercent > 0f) ? Screen.width * edgePanSizePercent : edgePanSizePixels;
            float rightThreshold = Screen.width - leftThreshold;
            float bottomThreshold = (edgePanSizePercent > 0f) ? Screen.height * edgePanSizePercent : edgePanSizePixels;
            float topThreshold = Screen.height - bottomThreshold;

            Vector2 dir = Vector2.zero;

            if (mouse.x <= leftThreshold) dir.x = -1f;
            else if (mouse.x >= rightThreshold) dir.x = 1f;

            if (mouse.y <= bottomThreshold) dir.y = -1f;
            else if (mouse.y >= topThreshold) dir.y = 1f;

            if (dir.sqrMagnitude > 0.0001f)
            {
                // convert screen-edge direction into world move (camera's right and forward)
                Vector3 right = transform.right;
                Vector3 forward = Vector3.Cross(right, Vector3.up).normalized;

                Vector3 move = (right * dir.x + forward * dir.y) * edgePanSpeed * dt;
                ApplyPivotMovement(move);
            }
        }

        #endregion

        #region Movement / Pivot

        // Moves pivot (target.position if target exists) by worldDelta.
        private void ApplyPivotMovement(Vector3 worldDelta)
        {
            if (target != null)
                target.position += worldDelta;
            else
                pivotPosition += worldDelta;
        }

        private void UpdateDesiredFromAngles()
        {
            desiredRotation = Quaternion.Euler(pitch, yaw, 0f);
            Vector3 pivot = (target != null) ? target.position : pivotPosition;
            Vector3 offset = desiredRotation * new Vector3(0f, 0f, -distance);
            desiredPosition = pivot + offset;
        }

        #endregion

        #region Collision & Smoothing

        private void ApplyCollision()
        {
            if (!enableCollision) return;

            Vector3 pivot = (target != null) ? target.position : pivotPosition;
            Vector3 dir = (desiredPosition - pivot);
            float desiredDist = dir.magnitude;
            if (desiredDist <= Mathf.Epsilon) return;

            dir /= desiredDist;

            RaycastHit hit;
            // SphereCast from pivot toward desired camera position
            if (Physics.SphereCast(pivot, collisionSphereRadius, dir, out hit, desiredDist, collisionLayers, QueryTriggerInteraction.Ignore))
            {
                float hitDistance = Mathf.Max(0.01f, hit.distance - collisionOffset);
                desiredPosition = pivot + dir * hitDistance;
                distance = Vector3.Distance(pivot, desiredPosition);
            }
        }

        private void ApplySmoothing()
        {
            if (smoothTime <= Mathf.Epsilon)
            {
                transform.position = desiredPosition;
                transform.rotation = desiredRotation;
                return;
            }

            transform.position = Vector3.SmoothDamp(transform.position, desiredPosition, ref currentVelocity, smoothTime, Mathf.Infinity, Time.deltaTime);
            transform.rotation = Quaternion.Slerp(transform.rotation, desiredRotation, 1f - Mathf.Exp(-30f * Time.deltaTime));
        }

        private void ApplyImmediate()
        {
            transform.position = desiredPosition;
            transform.rotation = desiredRotation;
        }

        #endregion

        #region Public API

        /// <summary>
        /// Set camera target programmatically. If keepWorldPosition is true,
        /// camera will keep its current world transform and yaw/pitch/distance will be adjusted.
        /// </summary>
        public void SetTarget(Transform newTarget, bool keepWorldPosition = true)
        {
            if (newTarget == null)
            {
                // switch to internal pivot and preserve current world position by computing pivotPosition from camera transform
                Vector3 currentPivot = (transform.position - (Quaternion.Euler(pitch, yaw, 0f) * new Vector3(0f, 0f, -distance)));
                pivotPosition = currentPivot;
                target = null;
                return;
            }

            if (keepWorldPosition)
            {
                // recompute yaw/pitch/distance so camera looks from same world position towards newTarget
                Vector3 toCamera = transform.position - newTarget.position;
                distance = toCamera.magnitude;
                if (distance <= 0.001f) distance = Mathf.Max(1f, minDistance);
                Quaternion rot = Quaternion.LookRotation(-toCamera.normalized, Vector3.up);
                Vector3 e = rot.eulerAngles;
                pitch = e.x;
                yaw = e.y;
            }

            target = newTarget;
            pivotPosition = (target != null) ? target.position : pivotPosition;
            UpdateDesiredFromAngles();
        }

        /// <summary>
        /// Move camera pivot by world delta (useful for scripted movement).
        /// </summary>
        public void MoveBy(Vector3 worldDelta)
        {
            ApplyPivotMovement(worldDelta);
        }

        #endregion
    }
}
