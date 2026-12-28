using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace VRFPSKit
{
    public struct XRNetworkInteraction
    {
        public XRNetworkInteractionObject Interactor;
        public XRNetworkInteractionObject Interactable;

        public XRNetworkInteraction(XRNetworkInteractionObject interactor, XRNetworkInteractionObject interactable)
        {
            Interactor = interactor;
            Interactable = interactable;
        }

        public bool IsNull() => Interactor.IsNull() || Interactable.IsNull();
        
        public override string ToString() => $"({Interactor})-({Interactable})";
    }
}
