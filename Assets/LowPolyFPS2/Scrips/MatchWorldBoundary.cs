using System.Collections.Generic;
using Mirror;
using UnityEngine;

[DisallowMultipleComponent]
public class MatchWorldBoundary : MonoBehaviour
{
    private const string BoundaryRootName = "RuntimeMatchBoundaries";

    [Header("Terrain Perimeter")]
    public bool createSolidPerimeter = true;
    public float wallThickness = 0.8f;
    public float wallHeight = 12f;
    public float wallBottomOffset = -3f;

    [Header("Fall Recovery")]
    public float fallRecoveryMargin = 8f;
    public float fallCheckInterval = 0.2f;

    public bool IsReady { get; private set; }
    public Bounds PlayableBounds { get; private set; }

    private readonly List<GameObject> runtimeWalls = new();
    private float fallRecoveryHeight;
    private float nextFallCheckTime;

    void Start()
    {
        TryInitialize();
    }

    void Update()
    {
        if (!IsReady)
        {
            TryInitialize();
            if (!IsReady)
                return;
        }

        if (!NetworkServer.active || Time.unscaledTime < nextFallCheckTime)
            return;

        nextFallCheckTime = Time.unscaledTime + Mathf.Max(0.05f, fallCheckInterval);
        RecoverFallenPlayers();
    }

    void OnDestroy()
    {
        runtimeWalls.Clear();
    }

    public bool TryInitialize()
    {
        if (IsReady)
            return true;

        Terrain terrain = FindPlayableTerrain();
        if (terrain == null || terrain.terrainData == null)
            return false;

        Vector3 terrainPosition = terrain.transform.position;
        Vector3 terrainSize = terrain.terrainData.size;
        PlayableBounds = new Bounds(
            terrainPosition + new Vector3(terrainSize.x, terrainSize.y, terrainSize.z) * 0.5f,
            terrainSize);
        fallRecoveryHeight = terrainPosition.y - Mathf.Max(1f, fallRecoveryMargin);

        if (createSolidPerimeter)
            CreatePerimeter(terrainPosition, terrainSize);

        IsReady = true;
        return true;
    }

    Terrain FindPlayableTerrain()
    {
        Terrain[] terrains = FindObjectsOfType<Terrain>();
        Terrain bestTerrain = null;
        float bestArea = 0f;

        foreach (Terrain terrain in terrains)
        {
            if (terrain == null || terrain.terrainData == null || !terrain.gameObject.activeInHierarchy)
                continue;

            Vector3 size = terrain.terrainData.size;
            float area = size.x * size.z;
            if (bestTerrain == null || area > bestArea)
            {
                bestTerrain = terrain;
                bestArea = area;
            }
        }

        return bestTerrain;
    }

    void CreatePerimeter(Vector3 terrainPosition, Vector3 terrainSize)
    {
        Transform existingRoot = transform.Find(BoundaryRootName);
        GameObject root = existingRoot != null
            ? existingRoot.gameObject
            : new GameObject(BoundaryRootName);
        root.transform.SetParent(transform, false);

        float thickness = Mathf.Max(0.1f, wallThickness);
        float height = Mathf.Max(2f, wallHeight);
        float bottom = terrainPosition.y + wallBottomOffset;
        float centerY = bottom + height * 0.5f;
        float minX = terrainPosition.x;
        float maxX = terrainPosition.x + terrainSize.x;
        float minZ = terrainPosition.z;
        float maxZ = terrainPosition.z + terrainSize.z;
        float centerX = (minX + maxX) * 0.5f;
        float centerZ = (minZ + maxZ) * 0.5f;

        CreateWall(root.transform, "West", new Vector3(minX - thickness * 0.5f, centerY, centerZ),
            new Vector3(thickness, height, terrainSize.z + thickness * 2f));
        CreateWall(root.transform, "East", new Vector3(maxX + thickness * 0.5f, centerY, centerZ),
            new Vector3(thickness, height, terrainSize.z + thickness * 2f));
        CreateWall(root.transform, "South", new Vector3(centerX, centerY, minZ - thickness * 0.5f),
            new Vector3(terrainSize.x, height, thickness));
        CreateWall(root.transform, "North", new Vector3(centerX, centerY, maxZ + thickness * 0.5f),
            new Vector3(terrainSize.x, height, thickness));
    }

    void CreateWall(Transform root, string wallName, Vector3 worldPosition, Vector3 size)
    {
        Transform existing = root.Find(wallName);
        GameObject wall = existing != null ? existing.gameObject : new GameObject(wallName);
        wall.layer = gameObject.layer;
        wall.transform.SetParent(root, true);
        wall.transform.SetPositionAndRotation(worldPosition, Quaternion.identity);
        wall.transform.localScale = Vector3.one;

        BoxCollider collider = wall.GetComponent<BoxCollider>();
        if (collider == null)
            collider = wall.AddComponent<BoxCollider>();

        collider.isTrigger = false;
        collider.center = Vector3.zero;
        collider.size = size;

        if (!runtimeWalls.Contains(wall))
            runtimeWalls.Add(wall);
    }

    [Server]
    void RecoverFallenPlayers()
    {
        foreach (PlayerHealth player in FindObjectsOfType<PlayerHealth>())
        {
            if (player == null || player.isDead || player.transform.position.y >= fallRecoveryHeight)
                continue;

            player.HandleOutOfBounds();
        }
    }
}
