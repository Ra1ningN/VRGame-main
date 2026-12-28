using System;
using System.Collections;
using System.Collections.Generic;
using Mirror;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Serialization;

namespace VRFPSKit
{
    /// <summary>
    /// Simply tracks health, allowing for further behaviour extention by composition
    /// </summary>
    public class Damageable : NetworkBehaviour
    {
        [SyncVar] public float health;
        [HideInInspector] public float startHealth;

        #region Events
        //Events will be called both on server & clients
        public event Action<float> DamageEvent;
        public static event Action<Damageable, float> GlobalDamageEvent;
        
        public event Action DeathEvent;
        public static event Action<Damageable> GlobalDeathEvent;
        
        public event Action ResetHealthEvent;
        #endregion

        [Server]
        public void TakeDamage(float damage)
        {
            health -= damage;
            DamageEvent?.Invoke(damage);

            if (health <= 0)
                DeathEvent?.Invoke();
        }

        [Command]
        public void CMD_RequestResetHealth() => ResetHealth();

        [Server]
        public void ResetHealth()
        {
            health = startHealth;
            ResetHealthEvent?.Invoke();
        }
        
        private void Awake()
        {
            startHealth = health;

            //Hook global events
            DamageEvent += (damage) => GlobalDamageEvent?.Invoke(this, damage);
            DeathEvent += () => GlobalDeathEvent?.Invoke(this);
            
            //Hook RPC calls to events so they can be called on clients too
            DamageEvent += (damage) => { if (isServer) RPC_ClientDamageEvent(damage); };
            DeathEvent += () => { if (isServer) RPC_ClientDeathEvent(); };
            ResetHealthEvent += () => { if (isServer) RPC_ClientResetHealthEvent(); };
        }

        [ClientRpc] private void RPC_ClientDamageEvent(float damage) { if (!isServer) DamageEvent?.Invoke(damage); }
        [ClientRpc] private void RPC_ClientDeathEvent() { if (!isServer) DeathEvent?.Invoke(); }
        [ClientRpc] private void RPC_ClientResetHealthEvent() { if (!isServer) ResetHealthEvent?.Invoke(); }
    }
}