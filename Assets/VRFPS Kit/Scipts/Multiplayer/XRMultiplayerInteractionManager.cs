using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Mirror;
using UnityEditor;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace VRFPSKit
{
    [RequireComponent(typeof(XRInteractionManager))]
    public class XRMultiplayerInteractionManager : NetworkBehaviour
    {
        public bool logLocalInteractions = false;
        public bool logNetworkInteractionReproduction = false;
        
        private XRInteractionManager _interactionManager;

        #region Interaction Syncing
        public readonly SyncList<XRNetworkInteraction> NetworkInteractions = new();
        //Track newly started & ended interactions to exclude from local reproduction
        private readonly List<XRNetworkInteraction> LocallyNewlyStartedInteractions = new();
        private readonly List<XRNetworkInteraction> LocallyNewlyEndedInteractions = new();

        public readonly List<XRNetworkInteraction> LocalActiveInteractions = new();
        
        private async void SceneInteractorSelectEnter(SelectEnterEventArgs args)
        {
            FixClientKinematicInteractable(args.interactableObject);
            
            //Try to convert interactor & interactable to their network counterparts
            XRNetworkInteractionObject networkInteractor =
                (XRNetworkInteractionObject)(XRBaseInteractor)args.interactorObject;
            XRNetworkInteractionObject networkInteractable =
                (XRNetworkInteractionObject)(XRBaseInteractable)args.interactableObject;
            //If not possible, return
            if (networkInteractor.Equals(default(XRNetworkInteractionObject)) ||
                networkInteractable.Equals(default(XRNetworkInteractionObject))) return;

            XRNetworkInteraction interaction = new XRNetworkInteraction(networkInteractor, networkInteractable);
            
            if (!LocalActiveInteractions.Contains(interaction))
                LocalActiveInteractions.Add(interaction);
            
            //If interaction already is started on server, no need to sync it
            if (NetworkInteractions.Contains(interaction)) return;
            
            if(logLocalInteractions) Debug.Log($"Syncing new local interaction {interaction}");
            
            if (isServer)
                NetworkInteractionEnter(interaction);
            else
            {
                CMD_NetworkInteractionEnter(interaction);
                
                LocallyNewlyStartedInteractions.Add(interaction);
                await Task.Delay(500);
                LocallyNewlyStartedInteractions.Remove(interaction);
            }
        }

        [Command(requiresAuthority = false)]
        private void CMD_NetworkInteractionEnter(XRNetworkInteraction interaction) => NetworkInteractionEnter(interaction);

        [Server]
        private void NetworkInteractionEnter(XRNetworkInteraction interaction)
        {
            if (NetworkInteractions.Contains(interaction)) return;
            if (interaction.IsNull()) return;
            
            NetworkInteractions.Add(interaction);

            XRNetworkInteractionObject netInteractor = interaction.Interactor;
            XRNetworkInteractionObject netInteractable = interaction.Interactable;
            ClaimClientAuthority(netInteractable.parentIdentity, netInteractor.parentIdentity.connectionToClient);
        }

        private async void SceneInteractorSelectExit(SelectExitEventArgs args)
        {
            //Try to convert interactor & interactable to their network counterparts
            XRNetworkInteractionObject networkInteractor =
                (XRNetworkInteractionObject)(XRBaseInteractor)args.interactorObject;
            XRNetworkInteractionObject networkInteractable =
                (XRNetworkInteractionObject)(XRBaseInteractable)args.interactableObject;
            //If not possible, return
            if (networkInteractor.Equals(default(XRNetworkInteractionObject)) ||
                networkInteractable.Equals(default(XRNetworkInteractionObject))) return;
            
            XRNetworkInteraction interaction = new XRNetworkInteraction(networkInteractor, networkInteractable);

            if (LocalActiveInteractions.Contains(interaction))
                LocalActiveInteractions.Remove(interaction);
            
            //If interaction already is ended on server, no need to sync it
            if (!NetworkInteractions.Contains(interaction)) return;
            
            if(logLocalInteractions) Debug.Log($"Syncing ended local interaction {interaction}");
            
            if (isServer)
                NetworkInteractionExit(interaction);
            else
            {
                CMD_NetworkInteractionExit(interaction);
                TryTransferRigidbodyToServer(args.interactableObject);
                
                LocallyNewlyEndedInteractions.Add(interaction);
                await Task.Delay(500);
                LocallyNewlyEndedInteractions.Remove(interaction);
            }
        }

        [Command(requiresAuthority = false)]
        private void CMD_NetworkInteractionExit(XRNetworkInteraction interaction) => NetworkInteractionExit(interaction);

        [Server]
        private void NetworkInteractionExit(XRNetworkInteraction interaction)
        {
            if (!NetworkInteractions.Contains(interaction)) return;
            if (interaction.IsNull()) return;
            
            NetworkInteractions.Remove(interaction);
            
            NetworkIdentity interactableIdentity = interaction.Interactable.parentIdentity;
            
            //Don't give server authority if interactable is held by another owned interactor
            //Happens when for example a child interactable is released
            if (NetworkInteractions.FindAll(listInteraction => 
                    listInteraction.Interactable.parentIdentity == interactableIdentity).Count > 0)
                return; //If any network interaction has the same parent identity, return
            
            ClaimServerAuthority(interactableIdentity);
        }

        private void LocallyReproduceNetworkInteractions()
        {
            List<XRNetworkInteraction> newNetworkInteractionsToRecreate = NetworkInteractions
                .Except(LocalActiveInteractions)
                .Except(LocallyNewlyEndedInteractions).ToList();
            foreach (var newInteraction in newNetworkInteractionsToRecreate)
                try { LocallyReproduceInteraction(newInteraction); } 
                catch (Exception e) { Debug.LogWarning("Failed to locally recreate network interaction. Error: " + e); }
            
            List<XRNetworkInteraction> endedNetworkInteractionsToCancel = LocalActiveInteractions
                .Except(NetworkInteractions)
                .Except(LocallyNewlyStartedInteractions).ToList();
            foreach (var canceledInteraction in endedNetworkInteractionsToCancel)
                try { LocallyCancelInteraction(canceledInteraction); } 
                catch (Exception e) { Debug.LogWarning("Failed to locally cancel network interaction. Error: " + e); }
        }

        private void LocallyReproduceInteraction(XRNetworkInteraction interaction)
        {
            LocalActiveInteractions.Add(interaction);
            
            if (interaction.IsNull()) return;
            
            IXRSelectInteractor interactor = (XRBaseInteractor)interaction.Interactor;
            IXRSelectInteractable interactable = (XRBaseInteractable)interaction.Interactable;
            
            //Make interactor & interactable ready for new interaction by canceling any previous ones
            _interactionManager.CancelInteractorSelection(interactor);
            //Cancel interaction if interactable is being grabbed by another client
            if(NetworkInteractions.Any(networkInteraction => 
                    networkInteraction.Interactable.parentIdentity == interaction.Interactable.parentIdentity && //try finding interactions with the current interactable
                    networkInteraction.Interactor.parentIdentity.connectionToClient != interaction.Interactor.parentIdentity.connectionToClient)) //Make sure it is being interacted by another client
                _interactionManager.CancelInteractableSelection(interactable);
            
            //Don't reproduce the interaction if it is already active
            if (interactor.IsSelecting(interactable)) return;

            if(logNetworkInteractionReproduction) Debug.Log($"Locally reproducing network interaction {interaction}");
            //Recreate the network interaction
            _interactionManager.SelectEnter(interactor, interactable);
        }

        private void LocallyCancelInteraction(XRNetworkInteraction interaction)
        {
            LocalActiveInteractions.Remove(interaction);
            
            if (interaction.IsNull()) return;
            
            IXRSelectInteractor interactor = (XRBaseInteractor)interaction.Interactor;
            IXRSelectInteractable interactable = (XRBaseInteractable)interaction.Interactable;
            
            //Don't cancel the interaction if it is already not active
            if (!interactor.IsSelecting(interactable)) return;
            
            if(logNetworkInteractionReproduction) Debug.Log($"Locally cancelling network interaction {interaction}");
            //Locally cancel the network interaction
            _interactionManager.SelectExit(interactor, interactable);
        }
        #endregion
        
        #region Client Authority Transferring
        public readonly SyncDictionary<NetworkIdentity, SyncDirection> IdentitySyncDirection = new();
        
        /// <summary>
        /// </summary>
        /// <param name="identityToClaim">The net id that the player is going to claim</param>
        /// <param name="owner"></param>
        [Server]
        private void ClaimClientAuthority(NetworkIdentity identityToClaim, NetworkConnectionToClient owner)
        {
            if (owner == null) { ClaimServerAuthority(identityToClaim); return; }
            //No need to claim if client already owns it
            if (identityToClaim.connectionToClient == owner) return;
            
            //Reclaim any potential authority from previous clients
            identityToClaim.RemoveClientAuthority();
            //Give authority to client who owns the player
            identityToClaim.AssignClientAuthority(owner);
            
            //Find all selected interactables with network identities and claim them
            foreach (var interactedNetworkObject in GetInteractedNetworkObjects(identityToClaim))
                ClaimClientAuthority(interactedNetworkObject, owner);
            
            SyncDirection newAuthoritySyncDirection = SyncDirection.ClientToServer;
            //Is owner the host? Then use ServerToClient sync dir
            if (isServer && owner.identity.isLocalPlayer) 
                newAuthoritySyncDirection = SyncDirection.ServerToClient;
            IdentitySyncDirection[identityToClaim] = newAuthoritySyncDirection;
        }
        
        /// <summary>
        /// </summary>
        /// <param name="identityToClaim">The net id that the player is going to claim</param>
        [Server]
        private void ClaimServerAuthority(NetworkIdentity identityToClaim)
        {
            //No need to claim if client already owns it
            if (identityToClaim.connectionToClient == null) return;
            
            //Reclaim any potential authority from previous clients
            identityToClaim.RemoveClientAuthority();
            
            //Find all selected interactables with network identities and claim them
            foreach (var interactedNetworkObject in GetInteractedNetworkObjects(identityToClaim))
                ClaimServerAuthority(interactedNetworkObject);
            
            IdentitySyncDirection[identityToClaim] = SyncDirection.ServerToClient;
        }

        [Server]
        private List<NetworkIdentity> GetInteractedNetworkObjects(NetworkIdentity interactorIdentity)
        {
            List<NetworkIdentity> interactedNetworkObjects = new ();
            
            //Find all selected interactables with network identities
            foreach (XRBaseInteractor interactor in interactorIdentity.GetComponentsInChildren<XRBaseInteractor>())
                foreach (XRBaseInteractable interactable in interactor.interactablesSelected)
                    if (interactable.GetComponent<NetworkIdentity>() is NetworkIdentity interactableIdentity)
                        interactedNetworkObjects.Add(interactableIdentity);
            
            return interactedNetworkObjects;
        }
        /// <summary>
        /// Change sync direction of all net behaviours on identity
        /// like NetworkTransforms, NetworkRigidbodies, and player made net scripts
        /// </summary>
        private void RefreshSyncDirections()
        {
            foreach (var identity in IdentitySyncDirection.Keys)
            {
                if(identity == null) continue;
                
                SyncDirection direction = IdentitySyncDirection[identity];
                foreach (var netBehaviour in identity.NetworkBehaviours)
                    netBehaviour.syncDirection = direction;
            }
        }
        #endregion
        
        private void Update()
        {
            //Clear all null entries in interactions
            LocalActiveInteractions.RemoveAll(interaction => interaction.IsNull());
            if(isServer)
                NetworkInteractions.RemoveAll(interaction => interaction.IsNull());
            
            LocallyReproduceNetworkInteractions();
            RefreshSyncDirections();
        }
        
        private void Awake()
        {
            _interactionManager = GetComponent<XRInteractionManager>();

            //All interactors in the scene should call SceneInteractorSelectEnter() when an interaction begins
            _interactionManager.interactorRegistered +=
                args => ((XRBaseInteractor)args.interactorObject).selectEntered.AddListener(SceneInteractorSelectEnter);
            _interactionManager.interactorUnregistered +=
                args => ((XRBaseInteractor)args.interactorObject).selectEntered.RemoveListener(
                    SceneInteractorSelectEnter);

            //All interactors call scene exit events
            _interactionManager.interactorRegistered +=
                args => ((XRBaseInteractor)args.interactorObject).selectExited.AddListener(SceneInteractorSelectExit);
            _interactionManager.interactorUnregistered +=
                args => ((XRBaseInteractor)args.interactorObject).selectExited
                    .RemoveListener(SceneInteractorSelectExit);
            
            _interactionManager.selectFilters.Add(new XRSocketReattachCooldownFilter());
        }
        
        /// <summary>
        /// Authority check that works on both server & client, as opposed to Mirror's
        /// NetworkIdentity.isOwned which only works client side
        /// </summary>
        /// <param name="netIdentity">The Network Identity you want to determine authority of</param>
        /// <returns>Returns true if we have authority</returns>
        public static bool HasAuthority(NetworkIdentity netIdentity)
        {
            //Client side, check .isOwned for client authority
            if(netIdentity.isOwned) return true;
            //Server side, check if there is an owning client connection. If null, identity is owned by server
            if (NetworkServer.active) 
                return netIdentity.connectionToClient == null;

            return false;
        }

        #region Temporary Fixes
        private async void TryTransferRigidbodyToServer(IXRSelectInteractable interactable)
        {
            if (interactable is not XRGrabInteractable grabbable) return;
            
            NetworkIdentity identity = grabbable.GetComponent<NetworkIdentity>();
            Rigidbody rb = grabbable.GetComponent<Rigidbody>();
            
            if (!identity) return;
            if (!rb) return;
            
            //Wait until the next frame so throw can begin
            await Task.Delay(1);
            
            CMD_TransferRigidbodyToServer(identity, rb.velocity);
        }
        
        [Command(requiresAuthority = false)]
        private void CMD_TransferRigidbodyToServer(NetworkIdentity identity, Vector3 clientVelocity)
        {
            //If there is a rigidbody on identity, transfer properties (like velocity) to server
            Rigidbody rb = identity.GetComponent<Rigidbody>();
            
            if (!rb) return;
            
            rb.isKinematic = false;
            rb.velocity = clientVelocity;
        }

        private async void FixClientKinematicInteractable(IXRSelectInteractable interactable)
        {
            if (interactable is not XRGrabInteractable grabbable) return;

            //TODO still being set to kinematic by network rb
            FixClientWasKinematicThrowState(grabbable);

            //Disable NetworkRigidbodyUnreliable until we have authority (since it keeps making the interactable kinematic)
            grabbable.GetComponents<NetworkRigidbodyUnreliable>()
                .Where(networkRigidbody => networkRigidbody && networkRigidbody.target == grabbable.transform).ToList()
                .ForEach(networkRigidbody => { networkRigidbody.enabled = false; });

            grabbable.GetComponent<Rigidbody>().isKinematic = false;
            
            while (!grabbable.GetComponent<NetworkRigidbodyUnreliable>().authority && 
                   grabbable.interactorsSelecting.Count > 0)
                await Task.Delay(5);
            
            //Reenable NetworkRigidbodyUnreliable since we have authority
            grabbable.GetComponents<NetworkRigidbodyUnreliable>()
                .Where(networkRigidbody => networkRigidbody && networkRigidbody.target == grabbable.transform).ToList()
                .ForEach(networkRigidbody => { networkRigidbody.enabled = true; });
        }

        /// <summary>
        /// Problem: when we grab an object (on client), XRGrabInteractable registers rigidbody as
        /// being kinematic since NetworkRigidbody component needs rigidbody to be kinematic
        /// whenever we dont own it (on the client). This results in things like throwing objects
        /// Not working since XRGrabInteractable thinks the rigidbody always has been kinematic
        ///    
        /// Solution: Using reflection, we change the "wasKinematic" bool of the XRGrabInteractable
        /// whenever we grab it to always be false*/
        /// </summary>
        /// <param name="grabbable"></param>
        private void FixClientWasKinematicThrowState(XRGrabInteractable grabbable)
        {
            
            FieldInfo wasKinematicField = typeof(XRGrabInteractable).GetField("m_WasKinematic", 
                BindingFlags.NonPublic | BindingFlags.Instance);
            
            //Ensure the wasKinematic field was found
            if (wasKinematicField == null)
            { 
                Debug.LogError("Field m_WasKinematic could not be found through reflection on " +
                               "XRGrabInteractable. Are you using a newer version of the XR Interaction Toolkit?" +
                               "This will likely result in grabables staying kinematic after releasing them.");
                return;
            }
            
            //Override the kinematic state, that was wrongly set by NetworkRigidbody component
            //not yet being owned, with the proper wasKinematic state
            //TODO this overrides all kinematic states, kinematic objects need to be tracked
            wasKinematicField.SetValue(grabbable, false);
        }
        #endregion
    }
}
