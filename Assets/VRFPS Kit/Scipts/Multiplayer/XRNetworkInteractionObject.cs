using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Mirror;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace VRFPSKit
{
    /// <summary>
    /// Can represent either an Interactor or an Interactable with a Network identity in it's parents.
    /// Fully serializable so it can be transferred over the network
    /// </summary>
    public struct XRNetworkInteractionObject
    {
        public NetworkIdentity parentIdentity;
        
        //Tracks an interactor/interactable component by its object sibling path
        public string childSiblingIndexPath;
        //Track name path so we can verify and fall back on that if child index search fails
        public string childObjectNamePath;

        public XRNetworkInteractionObject(NetworkIdentity parentIdentity, string childSiblingIndexPath, string childObjectNamePath)
        {
            this.parentIdentity = parentIdentity;
            this.childSiblingIndexPath = childSiblingIndexPath;
            this.childObjectNamePath = childObjectNamePath;
        }

        public static implicit operator XRBaseInteractor(XRNetworkInteractionObject interactionObject)
        {
            Transform interactorObject = GetChildFromPath(interactionObject.parentIdentity.transform, interactionObject.childSiblingIndexPath, interactionObject.childObjectNamePath);
            if (!interactorObject) return null;
            
            XRBaseInteractor interactor = interactorObject.GetComponent<XRBaseInteractor>();
            return interactor;
        }

        public static implicit operator XRBaseInteractable(XRNetworkInteractionObject interactionObject)
        {
            Transform interactableObject = GetChildFromPath(interactionObject.parentIdentity.transform, interactionObject.childSiblingIndexPath, interactionObject.childObjectNamePath);
            if (!interactableObject) return null;
            
            XRBaseInteractable interactable = interactableObject.GetComponent<XRBaseInteractable>();
            return interactable;
        }

        public static implicit operator XRNetworkInteractionObject(XRBaseInteractor interactor)
        {
            NetworkIdentity networkIdentity = interactor.GetComponentInParent<NetworkIdentity>();
            if (!networkIdentity) return default;

            GetChildPath(interactor.transform, networkIdentity.transform, 
                out string indexPath, 
                out string namePath);
            
            return new XRNetworkInteractionObject(networkIdentity, indexPath, namePath);
        }

        public static implicit operator XRNetworkInteractionObject(XRBaseInteractable interactable)
        {
            NetworkIdentity networkIdentity = interactable.GetComponentInParent<NetworkIdentity>();
            if (!networkIdentity) return default;

            GetChildPath(interactable.transform, networkIdentity.transform, 
                out string indexPath, 
                out string namePath);
            
            return new XRNetworkInteractionObject(networkIdentity, indexPath, namePath);
        }

        private static void GetChildPath(Transform child, Transform parent, out string indexPath, out string namePath)
        {
            indexPath = String.Empty;
            namePath = String.Empty;
            
            if (!child.IsChildOf(parent)) throw new Exception($"Child '{child.gameObject.name}' isn't a child of parent '{parent.gameObject.name}', invalid parameters!");
            if (child.Equals(parent)) return;
            
            
            //Iterate upwards from child until currentChildAncestor equals parent
            Transform currentChildAncestor = child.parent;
            indexPath = child.GetSiblingIndex().ToString();
            namePath = child.name;
            while (!currentChildAncestor.Equals(parent))
            {
                indexPath = currentChildAncestor.GetSiblingIndex() + "/" + indexPath;
                namePath = currentChildAncestor.name + "/" + namePath;
                
                currentChildAncestor = currentChildAncestor.parent;
            }
        }
        private static Transform GetChildFromPath(Transform parent, string childSiblingIndexPath, string childNamePath)
        {
            if (childSiblingIndexPath.Equals(String.Empty)) return parent;
            
            int[] childSiblingIndexes = childSiblingIndexPath
                .Split('/')                 // Split the string into substrings
                .Select(int.Parse)          // Convert each substring to an integer
                .ToArray();                 // Convert the result to an int[] array
            string[] childNames = childNamePath.Split('/');
            if (childSiblingIndexes.Length != childNames.Length) { Debug.LogError("Invalid parameters: childIndexPath and childNamePath were not of the same size! returning"); return parent; }
            
            //Iterate downwards from parent until we have followed the whole child path
            Transform currentChild = parent;
            for (int pathIndex = 0; pathIndex < childSiblingIndexes.Length; pathIndex++)
            {
                int siblingIndex = childSiblingIndexes[pathIndex];
                string expectedChildName = childNames[pathIndex];
                
                Transform nextChild = currentChild.GetChild(siblingIndex);
                if (!string.Equals(nextChild.name, expectedChildName, StringComparison.InvariantCultureIgnoreCase) && nextChild != null)
                {
                    //If finding child by sibling index didn't work, fall back to finding it by it's expected name
                    Debug.LogWarning($"Child name of object '{nextChild.name}' did not match expected name '{expectedChildName}', " +
                                     $"please do not modify interaction objects during runtime! Trying to find child '{expectedChildName}' by name");
                    nextChild = currentChild.Find(expectedChildName);
                }
                if (nextChild == null)
                {
                    Debug.LogError($"Could not find child '{expectedChildName}' in interaction object '{childNamePath}'! Returning null");
                    return null;
                }
                
                currentChild = nextChild;
            }


            return currentChild;
        }

        public bool IsNull() => parentIdentity == null;
        
        //Used to debug child paths
        public override string ToString() => parentIdentity.gameObject.name + "/" + childObjectNamePath;
    }
}
