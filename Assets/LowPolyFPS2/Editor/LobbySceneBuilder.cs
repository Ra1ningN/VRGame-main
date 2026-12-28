using System.Collections.Generic;
using System.Linq;
using kcp2k;
using Mirror;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.InputSystem.XR;
using UnityEngine.SceneManagement;
using Unity.XR.CoreUtils;
using UnityEngine.XR.Interaction.Toolkit.UI;

public static class LobbySceneBuilder
{
    private const string LobbyScenePath = "Assets/LowPolyFPS2/Scenes/LowPolyFPS2_Lobby.unity";
    private const string DemoScenePath = "Assets/LowPolyFPS2/Scenes/LowPolyFPS2_Demo.unity";
    private const string LobbyPlayerPrefabPath = "Assets/LowPolyFPS2/Prefabs/Player/PlayerWait.prefab";
    private const string GamePlayerPrefabPath = "Assets/LowPolyFPS2/Prefabs/Player/Player.prefab";
    private const string AssaultRiflePrefabPath = "Assets/LowPolyFPS2/Prefabs/Weapon/AssaultRifle1_01 1.prefab";

    [MenuItem("Tools/LowPolyFPS2/Rebuild Lobby Scene")]
    public static void RebuildLobbySceneMenu()
    {
        if (!EditorUtility.DisplayDialog(
                "Rebuild Lobby Scene",
                "This will replace the current generated lobby scene. Use this only if you want a clean generated template.",
                "Rebuild",
                "Cancel"))
        {
            return;
        }

        BuildLobbyScene();
    }

    [MenuItem("Tools/LowPolyFPS2/Upgrade Active Lobby Scene")]
    public static void UpgradeActiveLobbySceneMenu()
    {
        if (SceneManager.GetActiveScene().path != LobbyScenePath)
        {
            EditorUtility.DisplayDialog("Upgrade Lobby Scene", "Open LowPolyFPS2_Lobby first, then run this menu again.", "OK");
            return;
        }

        CreateOrUpdateVisibleLobbyWalls();
        CreateOrUpdatePlatformSafety();
        CreateLobbyXrRigIfMissing();
        CreateOrFixNetworkManager();
        CreateOrFixLobbyScreen();
        CreateOrFixEventSystem();
        EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
        EnsureBuildSettings();
    }

    [MenuItem("Tools/LowPolyFPS2/Ensure Lobby XR Rig")]
    public static void EnsureLobbyXrRigMenu()
    {
        CreateLobbyXrRigIfMissing();
        EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
    }

    [MenuItem("Tools/LowPolyFPS2/Remove Generated Spawn Pods")]
    public static void RemoveGeneratedSpawnPodsMenu()
    {
        int removed = DestroyObjectsWithPrefixes("LobbySpawnPod_");
        if (removed > 0)
        {
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
        }
    }

    [MenuItem("Tools/LowPolyFPS2/Clean Active Demo Lobby UI")]
    public static void CleanActiveDemoLobbyUiMenu()
    {
        if (SceneManager.GetActiveScene().path != DemoScenePath)
        {
            EditorUtility.DisplayDialog("Clean Demo Lobby UI", "Open LowPolyFPS2_Demo first, then run this menu again.", "OK");
            return;
        }

        if (CleanActiveDemoLobbyUi())
            EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
    }

    [MenuItem("Tools/LowPolyFPS2/Ensure Build Settings")]
    public static void EnsureBuildSettingsMenu()
    {
        EnsureBuildSettings();
    }

    static void EnsureLobbySceneExists()
    {
        if (Application.isPlaying)
            return;

        EnsureBuildSettings();
    }

    static void ClearGeneratedLobbyObjects()
    {
        string[] generatedPrefixes =
        {
            "Lobby Floor",
            "Lobby Center Pad",
            "Lobby Wall ",
            "LobbyGuardRail_",
            "Lobby_AirWall_",
            "LobbySpawnPod_",
            "LobbySpawn_",
            "Lobby Front Feature Wall",
            "Lobby Screen Header Rail",
            "Lobby Waiting Bench",
            "LobbyRoomScreen",
            "LobbyRoomScreen_Frame",
            "Room1_",
            "Room2_",
            "Room3_",
            "Room4_"
        };

        List<GameObject> toDestroy = new List<GameObject>();
        Scene activeScene = SceneManager.GetActiveScene();
        foreach (GameObject root in activeScene.GetRootGameObjects())
            CollectGeneratedObjects(root.transform, generatedPrefixes, toDestroy);

        foreach (GameObject target in toDestroy.Distinct())
            Object.DestroyImmediate(target);
    }

    static int DestroyObjectsWithPrefixes(params string[] prefixes)
    {
        List<GameObject> toDestroy = new List<GameObject>();
        Scene activeScene = SceneManager.GetActiveScene();
        foreach (GameObject root in activeScene.GetRootGameObjects())
            CollectGeneratedObjects(root.transform, prefixes, toDestroy);

        int count = 0;
        foreach (GameObject target in toDestroy.Distinct())
        {
            Object.DestroyImmediate(target);
            count++;
        }

        return count;
    }

    static void CollectGeneratedObjects(Transform root, string[] generatedPrefixes, List<GameObject> toDestroy)
    {
        foreach (string prefix in generatedPrefixes)
        {
            if (root.name.StartsWith(prefix))
            {
                toDestroy.Add(root.gameObject);
                return;
            }
        }

        for (int i = 0; i < root.childCount; i++)
            CollectGeneratedObjects(root.GetChild(i), generatedPrefixes, toDestroy);
    }

    static bool CleanActiveDemoLobbyUi()
    {
        Scene activeScene = SceneManager.GetActiveScene();
        bool changed = false;

        foreach (EntryLobbyUI oldLobby in UnityEngine.Object.FindObjectsOfType<EntryLobbyUI>(true))
        {
            if (oldLobby.gameObject.scene != activeScene)
                continue;

            UnityEngine.Object.DestroyImmediate(oldLobby.gameObject);
            changed = true;
        }

        EventSystem[] systems = UnityEngine.Object.FindObjectsOfType<EventSystem>(true)
            .Where(system => system.gameObject.scene == activeScene)
            .ToArray();

        EventSystem keep = systems.FirstOrDefault();
        foreach (EventSystem system in systems.Skip(1))
        {
            UnityEngine.Object.DestroyImmediate(system.gameObject);
            changed = true;
        }

        if (keep == null)
        {
            GameObject eventSystemObject = new GameObject("EventSystem");
            keep = eventSystemObject.AddComponent<EventSystem>();
            changed = true;
        }

        if (keep != null)
        {
            foreach (StandaloneInputModule oldModule in keep.GetComponents<StandaloneInputModule>())
            {
                UnityEngine.Object.DestroyImmediate(oldModule);
                changed = true;
            }

            InputSystemUIInputModule inputModule = keep.GetComponent<InputSystemUIInputModule>();
            if (inputModule == null)
            {
                inputModule = keep.gameObject.AddComponent<InputSystemUIInputModule>();
                changed = true;
            }

            inputModule.AssignDefaultActions();
        }

        if (changed)
            EditorSceneManager.MarkSceneDirty(activeScene);

        return changed;
    }

    static void BuildLobbyScene()
    {
        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        CreateLighting();
        CreateLobbyEnvironment();
        CreateLobbyXrRigIfMissing();
        CreateOrFixNetworkManager();
        CreateOrFixLobbyScreen();
        CreateOrFixEventSystem();

        EditorSceneManager.SaveScene(scene, LobbyScenePath);
        AssetDatabase.Refresh();
        EnsureBuildSettings();
    }

    static void CreateLighting()
    {
        if (GameObject.Find("Lobby Directional Light") != null)
            return;

        GameObject lightObject = new GameObject("Lobby Directional Light");
        Light light = lightObject.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 1.2f;
        lightObject.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
    }

    static void CreateLobbyEnvironment()
    {
        CreateCube("Lobby Floor", new Vector3(0f, -0.05f, 0f), new Vector3(14f, 0.1f, 10f), new Color(0.16f, 0.17f, 0.18f));
        CreateCube("Lobby Center Pad", new Vector3(0f, 0.01f, 0f), new Vector3(4.4f, 0.04f, 3.2f), new Color(0.09f, 0.11f, 0.13f));

        CreateVisibleLobbyWalls();

        CreateOrUpdatePlatformSafety();
        CreateLobbySpawnPoint(1, new Vector3(-3.8f, 0.08f, 2.4f), Quaternion.Euler(0f, 140f, 0f));
        CreateLobbySpawnPoint(2, new Vector3(3.8f, 0.08f, 2.4f), Quaternion.Euler(0f, 220f, 0f));
        CreateLobbySpawnPoint(3, new Vector3(-3.8f, 0.08f, -1.8f), Quaternion.Euler(0f, 40f, 0f));
        CreateLobbySpawnPoint(4, new Vector3(3.8f, 0.08f, -1.8f), Quaternion.Euler(0f, -40f, 0f));

        CreateCube("Lobby Front Feature Wall", new Vector3(0f, 1.35f, -4.92f), new Vector3(5.8f, 2.7f, 0.18f), new Color(0.1f, 0.105f, 0.11f));
        CreateCube("Lobby Screen Header Rail", new Vector3(0f, 2.82f, -4.72f), new Vector3(6.4f, 0.12f, 0.18f), new Color(0.04f, 0.045f, 0.05f));
        CreateCube("Lobby Waiting Bench Left", new Vector3(-2.9f, 0.32f, 1.05f), new Vector3(1.7f, 0.28f, 0.42f), new Color(0.2f, 0.21f, 0.22f));
        CreateCube("Lobby Waiting Bench Right", new Vector3(2.9f, 0.32f, 1.05f), new Vector3(1.7f, 0.28f, 0.42f), new Color(0.2f, 0.21f, 0.22f));
    }

    static void CreateVisibleLobbyWalls()
    {
        Color wallColor = new Color(0.12f, 0.135f, 0.16f);
        CreateCube("Lobby Wall North", new Vector3(0f, 1.5f, 5f), new Vector3(14f, 3f, 0.25f), wallColor);
        CreateCube("Lobby Wall South", new Vector3(0f, 1.5f, -5f), new Vector3(14f, 3f, 0.25f), wallColor);
        CreateCube("Lobby Wall West", new Vector3(-7f, 1.5f, 0f), new Vector3(0.25f, 3f, 10f), wallColor);
        CreateCube("Lobby Wall East", new Vector3(7f, 1.5f, 0f), new Vector3(0.25f, 3f, 10f), wallColor);
    }

    static void CreateOrUpdateVisibleLobbyWalls()
    {
        Color wallColor = new Color(0.12f, 0.135f, 0.16f);
        CreateOrUpdateVisibleWall("Lobby Wall North", new Vector3(0f, 1.5f, 5f), new Vector3(14f, 3f, 0.25f), wallColor);
        CreateOrUpdateVisibleWall("Lobby Wall South", new Vector3(0f, 1.5f, -5f), new Vector3(14f, 3f, 0.25f), wallColor);
        CreateOrUpdateVisibleWall("Lobby Wall West", new Vector3(-7f, 1.5f, 0f), new Vector3(0.25f, 3f, 10f), wallColor);
        CreateOrUpdateVisibleWall("Lobby Wall East", new Vector3(7f, 1.5f, 0f), new Vector3(0.25f, 3f, 10f), wallColor);
    }

    static void CreateOrUpdateVisibleWall(string name, Vector3 position, Vector3 scale, Color color)
    {
        GameObject wall = GameObject.Find(name);
        if (wall == null)
        {
            CreateCube(name, position, scale, color);
            return;
        }

        wall.transform.position = position;
        wall.transform.localScale = scale;

        Collider collider = wall.GetComponent<Collider>();
        if (collider == null)
            wall.AddComponent<BoxCollider>();

        Renderer renderer = wall.GetComponent<Renderer>();
        if (renderer != null)
            renderer.enabled = true;
    }

    static void CreateOrUpdatePlatformSafety()
    {
        CreateOrUpdateAirWall("Lobby_AirWall_North", new Vector3(0f, 2f, 5.35f), new Vector3(14.5f, 4f, 0.45f));
        CreateOrUpdateAirWall("Lobby_AirWall_South", new Vector3(0f, 2f, -5.35f), new Vector3(14.5f, 4f, 0.45f));
        CreateOrUpdateAirWall("Lobby_AirWall_West", new Vector3(-7.35f, 2f, 0f), new Vector3(0.45f, 4f, 10.5f));
        CreateOrUpdateAirWall("Lobby_AirWall_East", new Vector3(7.35f, 2f, 0f), new Vector3(0.45f, 4f, 10.5f));
    }

    static void CreateLobbySpawnPoint(int index, Vector3 position, Quaternion rotation)
    {
        GameObject spawn = new GameObject($"LobbySpawn_{index}");
        spawn.transform.position = position;
        spawn.transform.rotation = rotation;
        spawn.AddComponent<NetworkStartPosition>();
    }

    static GameObject CreateCube(string name, Vector3 position, Vector3 scale, Color color)
    {
        GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube.name = name;
        cube.transform.position = position;
        cube.transform.localScale = scale;

        Renderer renderer = cube.GetComponent<Renderer>();
        Shader shader = Shader.Find("Standard");
        if (shader == null)
            shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
            shader = Shader.Find("Sprites/Default");

        if (shader != null)
        {
            Material material = new Material(shader);
            material.color = color;
            renderer.sharedMaterial = material;
        }

        return cube;
    }

    static GameObject CreateOrUpdateAirWall(string name, Vector3 position, Vector3 scale)
    {
        GameObject wall = GameObject.Find(name);
        if (wall == null)
            wall = new GameObject(name);

        wall.transform.position = position;
        wall.transform.localScale = scale;
        BoxCollider collider = wall.GetComponent<BoxCollider>();
        if (collider == null)
            collider = wall.AddComponent<BoxCollider>();

        collider.size = Vector3.one;
        return wall;
    }

    static void CreateLobbyXrRigIfMissing()
    {
        GameObject existingRig = GameObject.Find("LobbyXRRig");
        if (existingRig != null)
        {
            if (existingRig.GetComponent<LobbyXRLocomotion>() == null)
                existingRig.AddComponent<LobbyXRLocomotion>();
            if (existingRig.GetComponent<XRControllerRuntimeSupport>() == null)
                existingRig.AddComponent<XRControllerRuntimeSupport>();

            Camera existingCamera = existingRig.GetComponentInChildren<Camera>(true);
            if (existingCamera != null)
                existingCamera.transform.localPosition = Vector3.zero;

            ConfigureFloorTrackedOrigin(existingRig, existingCamera);
            return;
        }

        GameObject rig = new GameObject("LobbyXRRig");
        rig.transform.position = new Vector3(0f, 0.05f, 2.3f);
        rig.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
        CharacterController controller = rig.AddComponent<CharacterController>();
        controller.height = 1.8f;
        controller.radius = 0.35f;
        controller.center = new Vector3(0f, 0.9f, 0f);
        rig.AddComponent<LobbyXRLocomotion>();
        rig.AddComponent<XRControllerRuntimeSupport>();

        GameObject cameraObject = new GameObject("Main Camera");
        cameraObject.tag = "MainCamera";
        cameraObject.transform.SetParent(rig.transform, false);
        cameraObject.transform.localPosition = Vector3.zero;
        Camera camera = cameraObject.AddComponent<Camera>();
        camera.nearClipPlane = 0.03f;
        camera.stereoTargetEye = StereoTargetEyeMask.Both;
        cameraObject.AddComponent<AudioListener>();
        cameraObject.AddComponent<TrackedPoseDriver>();
        ConfigureFloorTrackedOrigin(rig, camera);
    }

    static void ConfigureFloorTrackedOrigin(GameObject rig, Camera camera)
    {
        XROrigin origin = rig.GetComponent<XROrigin>();
        if (origin == null)
            origin = rig.AddComponent<XROrigin>();

        origin.Camera = camera;
        origin.CameraFloorOffsetObject = rig;
        origin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Floor;
        origin.CameraYOffset = 0f;
    }

    static void CreateOrFixNetworkManager()
    {
        GameNetworkManager gameManager = Object.FindObjectOfType<GameNetworkManager>(true);
        NetworkManager manager = gameManager != null ? gameManager : Object.FindObjectOfType<NetworkManager>(true);
        GameObject managerObject = manager != null ? manager.gameObject : new GameObject("NetworkManager");

        if (gameManager == null)
        {
            if (manager != null)
                Object.DestroyImmediate(manager);

            gameManager = managerObject.AddComponent<GameNetworkManager>();
            manager = gameManager;
        }

        KcpTransport transport = managerObject.GetComponent<KcpTransport>();
        if (transport == null)
            transport = managerObject.AddComponent<KcpTransport>();

        GameObject lobbyPlayerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(LobbyPlayerPrefabPath);
        GameObject gamePlayerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(GamePlayerPrefabPath);

        manager.transport = transport;
        manager.offlineScene = LobbyScenePath;
        manager.onlineScene = "";
        manager.autoCreatePlayer = true;
        manager.playerPrefab = lobbyPlayerPrefab;
        gameManager.lobbyPlayerPrefab = lobbyPlayerPrefab;
        gameManager.gamePlayerPrefab = gamePlayerPrefab;
        gameManager.lobbyScenePath = LobbyScenePath;
        gameManager.gameScenePath = DemoScenePath;
        AddSpawnPrefabIfPresent(manager, AssaultRiflePrefabPath);
    }

    static void CreateOrFixLobbyScreen()
    {
        GameObject screen = GameObject.Find("LobbyRoomScreen");
        if (screen == null)
        {
            screen = new GameObject("LobbyRoomScreen");
            screen.transform.position = new Vector3(0f, 1.5f, -4.58f);
            screen.transform.rotation = Quaternion.identity;

            GameObject screenFrame = CreateCube("LobbyRoomScreen_Frame", screen.transform.position + new Vector3(0f, 0f, -0.08f), new Vector3(3.4f, 2.05f, 0.08f), new Color(0.01f, 0.012f, 0.015f));
            screenFrame.transform.SetParent(screen.transform, true);
        }

        if (screen.GetComponent<LobbyRoomScreen>() == null)
            screen.AddComponent<LobbyRoomScreen>();

        GameObject existingFrame = GameObject.Find("LobbyRoomScreen_Frame");
        if (existingFrame != null)
        {
            Renderer frameRenderer = existingFrame.GetComponent<Renderer>();
            if (frameRenderer != null)
                frameRenderer.enabled = false;

            Collider frameCollider = existingFrame.GetComponent<Collider>();
            if (frameCollider != null)
                frameCollider.enabled = false;
        }
    }

    static void CreateOrFixEventSystem()
    {
        EventSystem eventSystem = Object.FindObjectOfType<EventSystem>(true);
        GameObject eventSystemObject = eventSystem != null ? eventSystem.gameObject : new GameObject("EventSystem");

        if (eventSystem == null)
            eventSystem = eventSystemObject.AddComponent<EventSystem>();

        foreach (StandaloneInputModule oldModule in eventSystemObject.GetComponents<StandaloneInputModule>())
            Object.DestroyImmediate(oldModule);

        InputSystemUIInputModule inputModule = eventSystemObject.GetComponent<InputSystemUIInputModule>();
        if (inputModule != null)
            Object.DestroyImmediate(inputModule);

        XRUIInputModule xrInputModule = eventSystemObject.GetComponent<XRUIInputModule>();
        if (xrInputModule == null)
            xrInputModule = eventSystemObject.AddComponent<XRUIInputModule>();

        xrInputModule.enableXRInput = true;
        xrInputModule.enableMouseInput = false;
        xrInputModule.enableTouchInput = false;
        xrInputModule.enableGamepadInput = false;
        xrInputModule.enableJoystickInput = false;
        xrInputModule.enableBuiltinActionsAsFallback = false;
        xrInputModule.enabled = true;
    }

    static void AddSpawnPrefabIfPresent(NetworkManager manager, string path)
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null || manager.spawnPrefabs.Contains(prefab))
            return;

        manager.spawnPrefabs.Add(prefab);
    }

    static void EnsureBuildSettings()
    {
        List<EditorBuildSettingsScene> scenes = EditorBuildSettings.scenes.ToList();
        AddOrEnableScene(scenes, LobbyScenePath);
        AddOrEnableScene(scenes, DemoScenePath);
        scenes = scenes
            .OrderBy(scene => scene.path == LobbyScenePath ? 0 : scene.path == DemoScenePath ? 1 : 2)
            .ToList();

        EditorBuildSettings.scenes = scenes.ToArray();
    }

    static void AddOrEnableScene(List<EditorBuildSettingsScene> scenes, string path)
    {
        EditorBuildSettingsScene scene = scenes.FirstOrDefault(item => item.path == path);
        if (scene != null)
        {
            scene.enabled = true;
            return;
        }

        scenes.Add(new EditorBuildSettingsScene(path, true));
    }
}
