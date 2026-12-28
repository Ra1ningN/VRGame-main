using System;
using System.Collections;
using System.Collections.Generic;
using Mirror;
using TMPro;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;

namespace VRFPSKit
{
    public class ConnectionStatusUI : MonoBehaviour
    {
        public TextMeshProUGUI connectionStatus;
        public TextMeshProUGUI subtitle;

        private bool _hasTriedConnecting;
        
        private NetworkAutoConnector _autoConnector;
        
        private void Start()
        {
            _autoConnector = NetworkManager.singleton.GetComponent<NetworkAutoConnector>();
            _autoConnector.autoConnectStart += ConnectStart;
            
            //Subtitle by default not visible
            subtitle.text = "";
            
            //Check if autoConnector is missing
            if (!_autoConnector || !_autoConnector.enabled)
            {
                connectionStatus.text = "Waiting For Manual Network Start";
                subtitle.text = "Couldn't Find NetworkAutoConnector Component on the NetworkManager";
            }
        }

        private void ConnectStart()
        {
            _hasTriedConnecting = true;
            
            //Text if we are connecting as client
            if (NetworkManager.singleton.mode == NetworkManagerMode.ClientOnly)
            {
                connectionStatus.text =  "Connecting...";
                subtitle.text = $"Network Address; {NetworkManager.singleton.networkAddress}";
                return;
            }
                
            //Text if we are hosting
            connectionStatus.text = "Hosting...";
        }
        
        void Update()
        {
            if (!_hasTriedConnecting)
            {
                //Otherwise, we are just waiting to connect
                connectionStatus.text = NetworkAutoConnector.ShouldHost() ? 
                    $"Starting Automatic Host in {_autoConnector.networkStartDelay} seconds" : 
                    $"Starting Automatic Connect in {_autoConnector.networkStartDelay} seconds";
                return;
            }
            
            if (NetworkManager.singleton.isNetworkActive) return;
            
            //If we tried to connect, and now are offline, connection failed
            ConnectionFailed();
        }
        
        private void ConnectionFailed()
        {
            connectionStatus.text = "Connection Failed";
            subtitle.text = $"IP Address: {NetworkManager.singleton.networkAddress} " +
                            "\n 1. Check Logs for errors. " +
                            "\n 2. Consult Network Troubleshooting Guide in Docs. " +
                            "\n 3. Reach out in the support Discord";
        }
    }
}