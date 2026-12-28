using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Mirror;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace VRFPSKit
{    
    /// <summary>
    /// Script that makes sure that all player owned interactors claim network authority
    /// over network grabbables that are grabbed
    /// </summary>
    [Obsolete("Script has been replaced by XRMultiplayerInteractionManager, attach it to your XRInteractionManager")]
    public class XRMultiplayerInteractor : NetworkBehaviour
    {
        #region Client Authority
        /// <summary>
        /// Method that properly resign authority of a Grabbable Object to our client
        /// </summary>
        /// <param name="releasedIdentity">Identity containing XRGrabInteractable</param>
        [Client]
        public void ClientReleaseGrabbable(NetworkIdentity releasedIdentity)
        {
            //If there is a rigidbody on identity, transfer properties (like velocity) to server
            Rigidbody rb = releasedIdentity.GetComponent<Rigidbody>();
            
            if (!rb) return;
            
            CMD_TransferRigidbodyToServer(releasedIdentity, rb.velocity);
        }
        #endregion
        
        #region Network Calls
        [Command]
        private void CMD_TransferRigidbodyToServer(NetworkIdentity identity, Vector3 clientVelocity)
        {
            Rigidbody rb = identity.GetComponent<Rigidbody>();

            if (!rb)
                return;
            
            rb.isKinematic = false;
            rb.velocity = clientVelocity;
        }
        #endregion
        
        #region Grab Event Handling

        /// <summary>
        /// Called whenever one of the local players interactors lets go of anything
        /// </summary>
        /// <param name="args">event arguments</param>
        [Client]
        private async void InteractorExitEvent(SelectExitEventArgs args)
        {
            XRBaseInteractable releasedInteractable = args.interactableObject as XRBaseInteractable;
            
            //Null check
            if (releasedInteractable == null) return;
            

            //Try to find a network identity component on interactable object or its parents
            NetworkIdentity releasedIdentity = releasedInteractable.GetComponentInParent<NetworkIdentity>();
        
            //If no net id was found, it isn't a network object.
            //There isn't any authority to resign
            if(releasedIdentity == null) return;

            
            //If another interactable is found on the parent,
            //that means the main interactable hasn't yet been released.
            //Our client authority should not be resigned yet if a child object is released
            if (releasedInteractable.transform.parent != null)
            {
                //GetComponentInParent includes components on self, hence why we start from our parent and search upwards
                XRGrabInteractable parentInteractable =
                    releasedInteractable.transform.parent.GetComponentInParent<XRGrabInteractable>();
                
                //A parent interactable was found, return
                if (parentInteractable) return;
            }
            

            //wait and see if it was selected the next coming frames
            await Task.Delay(20);
            //Don't resign authority if releasedInteractable was just transferred to another one of our interactors
            //Example: when transferring interactable from left hand to right hand
            if (releasedInteractable.isSelected)
            {
                NetworkIdentity newInteractorIdentity = releasedInteractable.interactorsSelecting[0].transform.GetComponentInParent<NetworkIdentity>();

                //If object was transferred one of our other owned interactors, no need to resign client authority
                if (newInteractorIdentity && newInteractorIdentity.isOwned) return;
            }
            
            
            //Wait until next frame, so throw has began before we release on network
            await Task.Delay(1);
            
            //If all checks pass, begin network release
            ClientReleaseGrabbable(releasedIdentity);
        }
        #endregion

        private void Start()
        {
            Debug.LogError("XRMultiplayerInteractor has been replaced by the XRMultiplayerInteractionManager! " +
                           "Please remove this script from your player and add the XRMultiplayerInteractionManager script " +
                           "to your XRInteractionManager in every scene. Network interactions will not work until you do this!");
        }

        [Obsolete("Will be removed in the future, use XRMultiplayerInteractionManager.HasAuthority() instead")]
        public static bool HasAuthority(NetworkIdentity netIdentity)
        {
            return XRMultiplayerInteractionManager.HasAuthority(netIdentity);
        }
    }
}