using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;

namespace HouseBuildingSimulator
{
    /// <summary>
    /// Central Game Manager — composition root for runtime.
    /// Responsibilities:
    /// - bootstrap initial scene state (e.g. center camera on grid)
    /// - manage lifecycle of registered IGameModule modules
    /// - provide a simple service locator (RegisterService / GetService)
    /// - expose events for other systems (OnGameStarted, OnGameStopping)
    /// 
    /// Keep this object in the scene (one instance). It intentionally uses a simple singleton pattern
    /// because there should be a single authoritative manager during runtime.
    /// </summary>
    [DisallowMultipleComponent]
    public class GameManager : Singleton<GameManager>
    {
        [Header("References (optional, auto-find if null)")]
        [Tooltip("Reference to GridManager (if null, will try to FindObjectOfType)")]
        public GridManager gridManager;

        [Tooltip("Reference to CameraController (if null, will try to FindObjectOfType)")]
        public CameraController cameraController;

        [Header("Initial Camera Settings")]
        public bool overrideCameraDefaults = true;
        [Tooltip("Place the camera at the center of the grid at the start of the game")]
        public bool centerOfGridOnStart = true;
        public float initialPitch = 45f;
        public float initialYaw = 0f;
        public float initialDistance = 30f;
        public Vector3 pivotOffset = Vector3.zero;
        public string pivotName = "CameraPivot";

        // events
        public event Action OnGameStarted;
        public event Action OnGameStopping;

        // modules & services
        private readonly List<IGameModule> modules = new List<IGameModule>();
        private readonly Dictionary<Type, object> services = new Dictionary<Type, object>();

        // state
        private bool started = false;
        private GameObject pivotGO;

        #region Unity lifecycle

        protected override void Awake()
        {
            base.Awake();

            // auto-find GridManager/CameraController if not assigned (optional)
            if (gridManager == null) gridManager = FindObjectOfType<GridManager>();
            if (cameraController == null) cameraController = FindObjectOfType<CameraController>();

            // auto-register all IGameModule present in scene (they will get Init called in Start())
            var modulesInScene = FindObjectsOfType<MonoBehaviour>().OfType<IGameModule>().ToList();
            foreach (var m in modulesInScene)
            {
                // avoid registering the same module twice
                RegisterModule(m);
            }
        }

        private void Start()
        {
            // perform initial composition: set camera pivot to grid center
            if (gridManager == null)
            {
                Debug.LogWarning("[GameManager] GridManager not assigned and not found in scene. Camera centering skipped.");
            }
            else
            {
                Vector2Int centerCell = new Vector2Int();
                if (centerOfGridOnStart)
                {
                    if (gridManager.useBounds)
                    {
                        int cx = Mathf.FloorToInt((gridManager.width - 1) / 2.0f);
                        int cy = Mathf.FloorToInt((gridManager.height - 1) / 2.0f);
                        centerCell = new Vector2Int(cx, cy);
                    }
                    else
                    {
                        int cx = Mathf.FloorToInt((gridManager.renderWidth - 1) / 2.0f);
                        int cy = Mathf.FloorToInt((gridManager.renderHeight - 1) / 2.0f);
                        centerCell = new Vector2Int(cx, cy);
                    }
                }
                Vector3 centerWorld = gridManager.CellToWorld(centerCell) + pivotOffset;

                pivotGO = new GameObject(pivotName);
                pivotGO.transform.position = centerWorld;
                pivotGO.transform.SetParent(gridManager.transform, true);

                // configure camera
                if (cameraController != null)
                {
                    if (overrideCameraDefaults)
                    {
                        cameraController.pitch = initialPitch;
                        cameraController.yaw = initialYaw;
                        cameraController.distance = Mathf.Clamp(initialDistance, cameraController.minDistance, cameraController.maxDistance);
                    }

                    // Set the camera target. keepWorldPosition=false so camera adopts pitch/yaw/distance relative to pivot.
                    cameraController.SetTarget(pivotGO.transform, keepWorldPosition: false);

                    // Snap camera transform immediately to the target position
                    Quaternion desiredRot = Quaternion.Euler(cameraController.pitch, cameraController.yaw, 0f);
                    Vector3 desiredPos = pivotGO.transform.position + (desiredRot * new Vector3(0f, 0f, -cameraController.distance));
                    cameraController.transform.position = desiredPos;
                    cameraController.transform.rotation = desiredRot;
                }
                else
                {
                    Debug.LogWarning("[GameManager] CameraController not assigned and not found in scene. Camera setup skipped.");
                }
            }

            foreach (var m in modules)
            {
                m.Init(this);
            }
            started = true;
            OnGameStarted?.Invoke();
        }

        private void Update()
        {
            if (!started) return;

            float dt = Time.deltaTime;
            // tick modules in deterministic order
            for (int i = 0; i < modules.Count; i++)
            {
                try { modules[i].Tick(dt); }
                catch (Exception e) { Debug.LogError($"[GameManager] Module Tick exception: {e}"); }
            }

            // Optionally, here you may put global per-frame logic (debug keys, global state checks, etc.)
        }

        protected override void OnDestroy()
        {
            // shutdown sequence
            OnGameStopping?.Invoke();

            for (int i = modules.Count - 1; i >= 0; i--)
            {
                try { modules[i].Shutdown(); }
                catch (Exception e) { Debug.LogError($"[GameManager] Module Shutdown exception: {e}"); }
            }

            modules.Clear();
            services.Clear();

            // call base to allow Singleton to clear the static Instance safely
            base.OnDestroy();
        }

        #endregion

        #region Module & service API

        /// <summary>
        /// Register a module to be managed by GameManager.
        /// If GameManager already started, Init(module) is called immediately.
        /// Order of registration defines tick order.
        /// </summary>
        public void RegisterModule(IGameModule module)
        {
            if (module == null) throw new ArgumentNullException(nameof(module));
            if (modules.Contains(module)) return;
            modules.Add(module);
            // If game already started, initialize immediately
            if (started)
            {
                try { module.Init(this); }
                catch (Exception e) { Debug.LogError($"[GameManager] Module Init exception: {e}"); }
            }
        }

        /// <summary>
        /// Unregister module (calls Shutdown if running).
        /// </summary>
        public void UnregisterModule(IGameModule module)
        {
            if (module == null) return;
            if (modules.Contains(module))
            {
                try { module.Shutdown(); } catch { }
                modules.Remove(module);
            }
        }

        /// <summary>
        /// Register a service instance (simple Service Locator).
        /// Call RegisterService&lt;IWhatever&gt;(myImpl).
        /// </summary>
        public void RegisterService<T>(T service) where T : class
        {
            var t = typeof(T);
            services[t] = service;
        }

        /// <summary>
        /// Resolve a previously registered service.
        /// </summary>
        public T GetService<T>() where T : class
        {
            object o;
            if (services.TryGetValue(typeof(T), out o))
                return o as T;
            return null;
        }

        #endregion

        #region Utility

        /// <summary>
        /// Returns the pivot GameObject created for the camera (or null).
        /// </summary>
        public GameObject GetCameraPivot()
        {
            return pivotGO;
        }

        #endregion
    }

    /// <summary>
    /// Example of a simple module that logs lifecycle events.
    /// Put this on any GameObject and register it with GameManager to participate.
    /// </summary>
    public class SampleModule : MonoBehaviour, IGameModule
    {
        private GameManager gm;

        private void Awake()
        {
            // self-register if GameManager exists
            if (GameManager.Instance != null)
            {
                GameManager.Instance.RegisterModule(this);
            }
        }

        public void Init(GameManager manager)
        {
            gm = manager;
            Debug.Log("[SampleModule] Init");
            // e.g. cache services: var grid = gm.GetService<GridManager>() ?? manager.gridManager;
        }

        public void Tick(float deltaTime)
        {
            // called each frame
        }

        public void Shutdown()
        {
            Debug.Log("[SampleModule] Shutdown");
        }
    }
}
