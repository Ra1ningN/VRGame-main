using System;
using System.Collections;
using System.Collections.Generic;
using Mirror;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace VRFPSKit
{
    /// <summary>
    /// Teleports player once Damageable health reaches 0
    /// </summary>
    [RequireComponent(typeof(Damageable))]
    public class PlayerRespawner : NetworkBehaviour
    {
        public ItemDropsOnDeath itemDropsOnDeath = ItemDropsOnDeath.DropAllItems;
        public enum ItemDropsOnDeath
        {
            KeepItems,
            DropHeldItems,
            DropAllItems
        }
        
        private void Death()
        {
            if (!isOwned) return;
            
            Respawn();
            
            // Drop items on death depending on configuration
            if(itemDropsOnDeath == ItemDropsOnDeath.DropHeldItems)
                foreach(var handInteractor in GetComponentsInChildren<XRDirectInteractor>())
                    handInteractor.interactionManager.CancelInteractorSelection((IXRSelectInteractor)handInteractor);
            
            if(itemDropsOnDeath == ItemDropsOnDeath.DropAllItems)
                foreach(var playerInteractor in GetComponentsInChildren<XRBaseInteractor>())
                    playerInteractor.interactionManager.CancelInteractorSelection((IXRSelectInteractor)playerInteractor);
        }

        private void Respawn()
        {
            Vector3 spawnPosition = Vector3.zero;
            if (NetworkManager.singleton.GetStartPosition() is { } netSpawnPosition)
                spawnPosition = netSpawnPosition.position;
            
            transform.position = spawnPosition;
            GetComponent<Damageable>().CMD_RequestResetHealth();
        }
        
        private void Awake()
        {
            GetComponent<Damageable>().DeathEvent += Death;
        }
    }
}