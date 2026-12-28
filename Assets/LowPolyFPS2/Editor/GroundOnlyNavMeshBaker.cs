using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

public static class GroundOnlyNavMeshBaker
{
    const string MenuPath = "Tools/Low Poly FPS 2/Rebuild Ground-Only NavMesh";
    const float ElevatedSurfaceHeight = 2f;

    static readonly string[] ObstacleRootNames =
    {
        "Buildings",
        "Mountains",
        "Nature",
        "Props",
        "Walls"
    };

    [MenuItem(MenuPath)]
    public static void RebuildGroundOnlyNavMesh()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (!scene.IsValid() || string.IsNullOrEmpty(scene.path))
        {
            Debug.LogError("Open the battle scene before rebuilding its NavMesh.");
            return;
        }

        if (scene.isDirty)
        {
            Debug.LogError("Save the active scene before rebuilding its NavMesh.");
            return;
        }

        string report = RebuildActiveScene(scene);
        Debug.Log(report);
    }

    public static string RebuildActiveScene(Scene scene)
    {
        string scenePath = scene.path;
        int notWalkableArea = NavMesh.GetAreaFromName("Not Walkable");
        if (notWalkableArea < 0)
            notWalkableArea = 1;

        GameObject[] targets = scene.GetRootGameObjects()
            .Where(root => ObstacleRootNames.Contains(root.name))
            .SelectMany(root => root.GetComponentsInChildren<MeshRenderer>(true))
            .Select(renderer => renderer.gameObject)
            .Distinct()
            .ToArray();
        Dictionary<GameObject, int> originalAreas = new Dictionary<GameObject, int>(targets.Length);

        try
        {
            foreach (GameObject target in targets)
            {
                originalAreas[target] = GameObjectUtility.GetNavMeshArea(target);
                GameObjectUtility.SetNavMeshArea(target, notWalkableArea);
            }

            UnityEditor.AI.NavMeshBuilder.BuildNavMesh();
            AssetDatabase.SaveAssets();
        }
        finally
        {
            foreach (KeyValuePair<GameObject, int> pair in originalAreas)
            {
                if (pair.Key != null)
                    GameObjectUtility.SetNavMeshArea(pair.Key, pair.Value);
            }
        }

        EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
        NavMeshTriangulation triangulation = NavMesh.CalculateTriangulation();
        int vertexCount = triangulation.vertices.Length;
        int elevatedVertexCount = triangulation.vertices.Count(vertex => vertex.y > ElevatedSurfaceHeight);
        if (vertexCount == 0)
            throw new System.InvalidOperationException("NavMesh rebuild produced no walkable surface.");

        return $"Ground-only NavMesh rebuilt: {vertexCount} vertices, " +
               $"{elevatedVertexCount} above {ElevatedSurfaceHeight:0.#}m, " +
               $"{targets.Length} obstacle meshes excluded.";
    }
}
