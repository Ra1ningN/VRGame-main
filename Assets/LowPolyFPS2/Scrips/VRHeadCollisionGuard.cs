using Unity.XR.CoreUtils;
using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(CharacterController))]
[DefaultExecutionOrder(1000)]
public sealed class VRHeadCollisionGuard : MonoBehaviour
{
    [SerializeField, Min(0.05f)] private float headRadius = 0.18f;
    [SerializeField, Range(1, 4)] private int correctionPasses = 2;
    [SerializeField, Min(0.05f)] private float maximumCorrectionPerPass = 0.35f;

    private readonly Collider[] overlaps = new Collider[24];
    private CharacterController characterController;
    private Transform headTransform;
    private SphereCollider collisionProbe;
    private int environmentMask;
    private bool configuredForLocalPlayer;

    public void ConfigureForLocalPlayer(XROrigin xrOrigin)
    {
        characterController = GetComponent<CharacterController>();
        headTransform = ResolveHeadTransform(xrOrigin);
        environmentMask = BuildCollisionMask(gameObject.layer);
        EnsureCollisionProbe();

        configuredForLocalPlayer = characterController != null && headTransform != null;
        enabled = configuredForLocalPlayer;

        if (!configuredForLocalPlayer)
            Debug.LogWarning("VR head collision protection could not find the local CharacterController or XR camera.", this);
    }

    public void ConfigureForRemotePlayer()
    {
        configuredForLocalPlayer = false;
        enabled = false;
    }

    void LateUpdate()
    {
        if (!configuredForLocalPlayer || characterController == null ||
            !characterController.enabled || headTransform == null || collisionProbe == null)
        {
            return;
        }

        for (int pass = 0; pass < correctionPasses; pass++)
        {
            Vector3 headPosition = headTransform.position;
            int overlapCount = Physics.OverlapSphereNonAlloc(
                headPosition,
                headRadius,
                overlaps,
                environmentMask,
                QueryTriggerInteraction.Ignore);

            Vector3 correction = Vector3.zero;
            for (int index = 0; index < overlapCount; index++)
            {
                Collider other = overlaps[index];
                overlaps[index] = null;

                if (other == null || other == characterController || other.transform.IsChildOf(transform))
                    continue;

                if (!Physics.ComputePenetration(
                        collisionProbe,
                        headPosition,
                        Quaternion.identity,
                        other,
                        other.transform.position,
                        other.transform.rotation,
                        out Vector3 direction,
                        out float distance))
                {
                    continue;
                }

                direction.y = 0f;
                if (direction.sqrMagnitude > 0.0001f)
                    correction += direction.normalized * distance;
            }

            correction = Vector3.ClampMagnitude(correction, maximumCorrectionPerPass);
            if (correction.sqrMagnitude < 0.000001f)
                break;

            characterController.Move(correction);
        }
    }

    void OnDestroy()
    {
        if (collisionProbe != null)
            Destroy(collisionProbe.gameObject);
    }

    void EnsureCollisionProbe()
    {
        if (collisionProbe != null)
        {
            collisionProbe.radius = headRadius;
            return;
        }

        GameObject probeObject = new GameObject("VR Head Collision Probe");
        probeObject.hideFlags = HideFlags.HideAndDontSave;
        probeObject.layer = LayerMask.NameToLayer("Ignore Raycast");
        probeObject.transform.SetParent(transform, false);

        collisionProbe = probeObject.AddComponent<SphereCollider>();
        collisionProbe.radius = headRadius;
        collisionProbe.isTrigger = true;
        collisionProbe.enabled = true;
    }

    static Transform ResolveHeadTransform(XROrigin xrOrigin)
    {
        if (xrOrigin != null && xrOrigin.Camera != null)
            return xrOrigin.Camera.transform;

        Camera camera = xrOrigin != null
            ? xrOrigin.GetComponentInChildren<Camera>(true)
            : null;
        return camera != null ? camera.transform : null;
    }

    static int BuildCollisionMask(int playerLayer)
    {
        int mask = 0;
        for (int layer = 0; layer < 32; layer++)
        {
            if (!Physics.GetIgnoreLayerCollision(playerLayer, layer))
                mask |= 1 << layer;
        }

        return mask;
    }
}
