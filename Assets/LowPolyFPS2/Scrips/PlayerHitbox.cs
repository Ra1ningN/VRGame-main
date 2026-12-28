using UnityEngine;

public enum PlayerHitRegion
{
    Head,
    Torso,
    Limb
}

[DisallowMultipleComponent]
public class PlayerHitbox : MonoBehaviour
{
    [SerializeField] PlayerHealth owner;
    [SerializeField] PlayerHitRegion region = PlayerHitRegion.Torso;

    public PlayerHealth Owner => owner != null ? owner : GetComponentInParent<PlayerHealth>();
    public PlayerHitRegion Region => region;

    public void Configure(PlayerHealth hitboxOwner, PlayerHitRegion hitRegion)
    {
        owner = hitboxOwner;
        region = hitRegion;
    }
}
