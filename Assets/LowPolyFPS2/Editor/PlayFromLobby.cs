using UnityEditor;
using UnityEditor.SceneManagement;

[InitializeOnLoad]
public static class PlayFromLobby
{
    const string LobbyScenePath = "Assets/LowPolyFPS2/Scenes/LowPolyFPS2_Lobby.unity";

    static PlayFromLobby()
    {
        EditorApplication.delayCall += ConfigurePlayModeStartScene;
    }

    static void ConfigurePlayModeStartScene()
    {
        SceneAsset lobbyScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(LobbyScenePath);
        if (lobbyScene != null && EditorSceneManager.playModeStartScene != lobbyScene)
            EditorSceneManager.playModeStartScene = lobbyScene;
    }
}
