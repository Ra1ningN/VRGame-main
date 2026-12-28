using System.Collections.Generic;
using UnityEngine;

[DefaultExecutionOrder(200)]
[DisallowMultipleComponent]
[RequireComponent(typeof(PlayerHealth))]
[RequireComponent(typeof(NetworkAvatarPresentation))]
public class PlayerHitboxRig : MonoBehaviour
{
    [Header("Hitbox Proportions")]
    [Min(0.05f)] public float headRadius = 0.19f;
    [Min(0.1f)] public float torsoWidth = 0.56f;
    [Min(0.1f)] public float torsoDepth = 0.34f;
    [Min(0f)] public float torsoVerticalPadding = 0.12f;
    [Min(0.03f)] public float upperArmRadius = 0.11f;
    [Min(0.03f)] public float forearmRadius = 0.095f;
    [Min(0.03f)] public float thighRadius = 0.14f;
    [Min(0.03f)] public float calfRadius = 0.11f;
    [Min(0f)] public float segmentEndPadding = 0.04f;

    readonly List<Collider> hitboxColliders = new List<Collider>();
    readonly List<SegmentHitbox> segmentHitboxes = new List<SegmentHitbox>();

    PlayerHealth playerHealth;
    Transform avatarRoot;
    Transform headBone;
    Transform neckBone;
    Transform pelvisBone;
    SphereCollider headCollider;
    BoxCollider torsoCollider;
    bool built;

    public bool HasBuiltHitboxes => built;

    sealed class SegmentHitbox
    {
        public Transform start;
        public Transform end;
        public CapsuleCollider collider;
        public float baseRadius;
    }

    void Awake()
    {
        playerHealth = GetComponent<PlayerHealth>();
    }

    void OnEnable()
    {
        if (playerHealth == null)
            playerHealth = GetComponent<PlayerHealth>();

        if (playerHealth != null)
            playerHealth.DeadStateChanged += HandleDeadStateChanged;
    }

    void Start()
    {
        BuildHitboxes();
    }

    void OnDisable()
    {
        if (playerHealth != null)
            playerHealth.DeadStateChanged -= HandleDeadStateChanged;
    }

    void LateUpdate()
    {
        if (!built || playerHealth == null || playerHealth.isDead)
            return;

        UpdateHitboxTransforms();
    }

    void BuildHitboxes()
    {
        Transform visualRoot = transform.Find("AvatarVisual");
        if (visualRoot == null)
            return;

        avatarRoot = visualRoot.Find("AvatarModel");
        if (avatarRoot == null)
            return;

        headBone = FindBone("Bip001 Head", "Head");
        neckBone = FindBone("Bip001 Neck", "Neck");
        pelvisBone = FindBone("Bip001 Pelvis", "Pelvis");
        Transform leftUpperArm = FindBone("Bip001 L UpperArm", "LeftUpperArm");
        Transform leftForearm = FindBone("Bip001 L Forearm", "LeftForearm");
        Transform leftHand = FindBone("Bip001 L Hand", "LeftHand");
        Transform rightUpperArm = FindBone("Bip001 R UpperArm", "RightUpperArm");
        Transform rightForearm = FindBone("Bip001 R Forearm", "RightForearm");
        Transform rightHand = FindBone("Bip001 R Hand", "RightHand");
        Transform leftThigh = FindBone("Bip001 L Thigh", "LeftThigh");
        Transform leftCalf = FindBone("Bip001 L Calf", "LeftCalf");
        Transform leftFoot = FindBone("Bip001 L Foot", "LeftFoot");
        Transform rightThigh = FindBone("Bip001 R Thigh", "RightThigh");
        Transform rightCalf = FindBone("Bip001 R Calf", "RightCalf");
        Transform rightFoot = FindBone("Bip001 R Foot", "RightFoot");

        if (headBone == null || neckBone == null || pelvisBone == null ||
            leftUpperArm == null || leftForearm == null || leftHand == null ||
            rightUpperArm == null || rightForearm == null || rightHand == null ||
            leftThigh == null || leftCalf == null || leftFoot == null ||
            rightThigh == null || rightCalf == null || rightFoot == null)
        {
            Debug.LogWarning("PlayerHitboxRig could not find every required avatar bone.", this);
            return;
        }

        GameObject hitboxRootObject = new GameObject("CombatHitboxes");
        hitboxRootObject.transform.SetParent(transform, false);

        headCollider = CreateHitboxObject<SphereCollider>(
            hitboxRootObject.transform,
            "Hitbox_Head",
            PlayerHitRegion.Head);
        torsoCollider = CreateHitboxObject<BoxCollider>(
            hitboxRootObject.transform,
            "Hitbox_Torso",
            PlayerHitRegion.Torso);

        AddSegment(hitboxRootObject.transform, "Hitbox_LeftUpperArm", leftUpperArm, leftForearm, upperArmRadius);
        AddSegment(hitboxRootObject.transform, "Hitbox_LeftForearm", leftForearm, leftHand, forearmRadius);
        AddSegment(hitboxRootObject.transform, "Hitbox_RightUpperArm", rightUpperArm, rightForearm, upperArmRadius);
        AddSegment(hitboxRootObject.transform, "Hitbox_RightForearm", rightForearm, rightHand, forearmRadius);
        AddSegment(hitboxRootObject.transform, "Hitbox_LeftThigh", leftThigh, leftCalf, thighRadius);
        AddSegment(hitboxRootObject.transform, "Hitbox_LeftCalf", leftCalf, leftFoot, calfRadius);
        AddSegment(hitboxRootObject.transform, "Hitbox_RightThigh", rightThigh, rightCalf, thighRadius);
        AddSegment(hitboxRootObject.transform, "Hitbox_RightCalf", rightCalf, rightFoot, calfRadius);

        DisableLegacyHitCollider("Body");
        DisableLegacyHitCollider("Head");
        built = true;
        UpdateHitboxTransforms();
        SetHitboxesEnabled(!playerHealth.isDead);
    }

    T CreateHitboxObject<T>(Transform parent, string objectName, PlayerHitRegion region)
        where T : Collider
    {
        GameObject hitboxObject = new GameObject(objectName);
        hitboxObject.layer = gameObject.layer;
        hitboxObject.transform.SetParent(parent, false);

        PlayerHitbox hitbox = hitboxObject.AddComponent<PlayerHitbox>();
        hitbox.Configure(playerHealth, region);

        T hitboxCollider = hitboxObject.AddComponent<T>();
        hitboxCollider.isTrigger = true;
        hitboxColliders.Add(hitboxCollider);
        return hitboxCollider;
    }

    void AddSegment(
        Transform parent,
        string objectName,
        Transform start,
        Transform end,
        float baseRadius)
    {
        CapsuleCollider capsule = CreateHitboxObject<CapsuleCollider>(
            parent,
            objectName,
            PlayerHitRegion.Limb);
        capsule.direction = 2;
        segmentHitboxes.Add(new SegmentHitbox
        {
            start = start,
            end = end,
            collider = capsule,
            baseRadius = baseRadius
        });
    }

    void UpdateHitboxTransforms()
    {
        float avatarScale = GetAvatarScale();

        Transform headTransform = headCollider.transform;
        headTransform.SetPositionAndRotation(headBone.position, avatarRoot.rotation);
        headTransform.localScale = Vector3.one;
        headCollider.center = Vector3.zero;
        headCollider.radius = Mathf.Max(0.05f, headRadius * avatarScale);

        Transform torsoTransform = torsoCollider.transform;
        float torsoHeight = Vector3.Distance(pelvisBone.position, neckBone.position) +
                            Mathf.Max(0f, torsoVerticalPadding) * avatarScale;
        torsoTransform.SetPositionAndRotation(
            Vector3.Lerp(pelvisBone.position, neckBone.position, 0.5f),
            avatarRoot.rotation);
        torsoTransform.localScale = Vector3.one;
        torsoCollider.center = Vector3.zero;
        torsoCollider.size = new Vector3(
            Mathf.Max(0.1f, torsoWidth * avatarScale),
            Mathf.Max(0.1f, torsoHeight),
            Mathf.Max(0.1f, torsoDepth * avatarScale));

        foreach (SegmentHitbox segment in segmentHitboxes)
            UpdateSegment(segment, avatarScale);
    }

    void UpdateSegment(SegmentHitbox segment, float avatarScale)
    {
        if (segment.start == null || segment.end == null || segment.collider == null)
            return;

        Vector3 startPosition = segment.start.position;
        Vector3 endPosition = segment.end.position;
        Vector3 direction = endPosition - startPosition;
        float length = direction.magnitude;
        if (length < 0.01f)
            return;

        Vector3 normalizedDirection = direction / length;
        Vector3 rotationUp = Mathf.Abs(Vector3.Dot(normalizedDirection, avatarRoot.up)) > 0.95f
            ? avatarRoot.forward
            : avatarRoot.up;
        Transform segmentTransform = segment.collider.transform;
        segmentTransform.SetPositionAndRotation(
            Vector3.Lerp(startPosition, endPosition, 0.5f),
            Quaternion.LookRotation(normalizedDirection, rotationUp));
        segmentTransform.localScale = Vector3.one;

        float radius = Mathf.Max(0.03f, segment.baseRadius * avatarScale);
        segment.collider.center = Vector3.zero;
        segment.collider.radius = radius;
        segment.collider.height = Mathf.Max(
            radius * 2f,
            length + Mathf.Max(0f, segmentEndPadding) * avatarScale);
    }

    float GetAvatarScale()
    {
        if (avatarRoot == null)
            return 1f;

        Vector3 scale = avatarRoot.lossyScale;
        return Mathf.Max(0.01f, (Mathf.Abs(scale.x) + Mathf.Abs(scale.y) + Mathf.Abs(scale.z)) / 3f);
    }

    Transform FindBone(params string[] candidateNames)
    {
        if (avatarRoot == null)
            return null;

        foreach (Transform candidate in avatarRoot.GetComponentsInChildren<Transform>(true))
        {
            foreach (string candidateName in candidateNames)
            {
                if (candidate.name.Equals(candidateName, System.StringComparison.OrdinalIgnoreCase))
                    return candidate;
            }
        }

        return null;
    }

    void DisableLegacyHitCollider(string childName)
    {
        Transform legacyTransform = transform.Find(childName);
        if (legacyTransform == null)
            return;

        Collider legacyCollider = legacyTransform.GetComponent<Collider>();
        if (legacyCollider != null && legacyCollider.isTrigger)
            legacyCollider.enabled = false;
    }

    void HandleDeadStateChanged(PlayerHealth health, bool dead)
    {
        SetHitboxesEnabled(!dead);
    }

    void SetHitboxesEnabled(bool enabledState)
    {
        foreach (Collider hitboxCollider in hitboxColliders)
        {
            if (hitboxCollider != null)
                hitboxCollider.enabled = enabledState;
        }
    }
}
