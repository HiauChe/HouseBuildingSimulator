using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace HouseBuildingSimulator
{
    /// <summary>
    /// Interface for game modules that want to participate in GameManager lifecycle.
    /// Implement this in modules that need Init/Tick/Shutdown.
    /// </summary>
    public interface IGameModule
    {
        /// <summary>Called once when GameManager starts (use this to cache services etc.)</summary>
        void Init(GameManager manager);

        /// <summary>Called each frame from GameManager.Update (pass Time.deltaTime)</summary>
        void Tick(float deltaTime);

        /// <summary>Called when GameManager is destroyed / application quits</summary>
        void Shutdown();
    }
}