using UnityEngine;

namespace HouseBuildingSimulator
{
    /// <summary>
    /// Lightweight generic MonoBehaviour singleton.
    /// Derive: public class GameManager : Singleton<GameManager> { ... }
    /// Keeps explicit scene authoring (doesn't create instance automatically).
    /// </summary>
    public abstract class Singleton<T> : MonoBehaviour where T : MonoBehaviour
    {
        public static T Instance { get; private set; }

        protected virtual void Awake()
        {
            if (Instance == null)
            {
                Instance = this as T;
                DontDestroyOnLoad(gameObject);
            }
            else if (Instance != this)
            {
                Debug.LogWarning($"[Singleton<{typeof(T).Name}>] Another instance exists — destroying duplicate.");
                Destroy(gameObject);
            }
        }

        /// <summary>
        /// Ensure derived classes can rely on base clearing the static Instance on destroy.
        /// Derived classes that override OnDestroy should call base.OnDestroy() at the end.
        /// </summary>
        protected virtual void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
        }

        public static bool Exists() => Instance != null;
    }
}
