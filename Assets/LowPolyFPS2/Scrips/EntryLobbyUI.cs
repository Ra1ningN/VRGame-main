using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Mirror;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;

public class EntryLobbyUI : MonoBehaviour
{
    private const float RefreshInterval = 0.25f;
    private const int RoomDiscoveryPort = 47777;
    private const string DiscoveryPrefix = "VG_ROOM";

    [Header("Layout")]
    public Vector2 mainPanelSize = new Vector2(520f, 360f);
    public Vector2 lobbyPanelSize = new Vector2(760f, 520f);
    public Vector2 teamTableSize = new Vector2(660f, 260f);
    public Vector2 lobbyButtonsSize = new Vector2(660f, 72f);
    public float lobbyButtonSpacing = 20f;
    public float panelItemSpacing = 18f;
    public int panelPaddingLeft = 24;
    public int panelPaddingRight = 24;
    public int panelPaddingTop = 24;
    public int panelPaddingBottom = 24;
    public float roomDiscoveryTimeout = 6f;

    private Canvas canvas;
    private GameObject mainPanel;
    private GameObject lobbyPanel;
    private TMP_InputField roomInput;
    private TMP_Text roomText;
    private TMP_Text statusText;
    private TMP_Text redTeamText;
    private TMP_Text blueTeamText;
    private Button serverButton;
    private Button clientButton;
    private Button startGameButton;
    private Button cancelButton;
    private float nextRefreshTime;
    private string currentRoomCode = "0000";
    private Coroutine roomBroadcastRoutine;
    private Coroutine roomDiscoveryRoutine;
    private UdpClient roomBroadcastUdp;
    private UdpClient roomDiscoveryUdp;

    void Awake()
    {
        if (Application.isPlaying)
            DontDestroyOnLoad(gameObject);

        InitializeUi();
    }

    void OnEnable()
    {
        InitializeUi();
    }

    void OnDestroy()
    {
        StopRoomDiscovery();
        StopRoomBroadcast();
    }

    void Update()
    {
        if (!Application.isPlaying)
            return;

        if (Time.time < nextRefreshTime)
            return;

        nextRefreshTime = Time.time + RefreshInterval;
        Refresh();
    }

    void InitializeUi()
    {
        DisableMirrorHud();
        EnsureEventSystem();

        if (!BindExistingUi())
            BuildUi();

        if (Application.isPlaying)
            WireButtonListeners();
    }

    bool BindExistingUi()
    {
        Transform canvasTransform = transform.Find("EntryLobbyCanvas");
        if (canvasTransform == null)
            return false;

        canvas = canvasTransform.GetComponent<Canvas>();
        mainPanel = FindChildByName(transform, "MainPanel")?.gameObject;
        lobbyPanel = FindChildByName(transform, "LobbyPanel")?.gameObject;
        roomInput = FindChildByName(transform, "RoomInput")?.GetComponent<TMP_InputField>();
        roomText = FindChildByName(transform, "RoomText")?.GetComponent<TMP_Text>();
        statusText = FindChildByName(transform, "StatusText")?.GetComponent<TMP_Text>();
        redTeamText = FindChildByName(transform, "RedTeamListText")?.GetComponent<TMP_Text>();
        blueTeamText = FindChildByName(transform, "BlueTeamListText")?.GetComponent<TMP_Text>();
        serverButton = FindChildByName(transform, "ServerButton")?.GetComponent<Button>();
        clientButton = FindChildByName(transform, "ClientButton")?.GetComponent<Button>();
        startGameButton = FindChildByName(transform, "Enter GameButton")?.GetComponent<Button>();
        cancelButton = FindChildByName(transform, "CancelButton")?.GetComponent<Button>();

        return canvas != null &&
               mainPanel != null &&
               lobbyPanel != null &&
               roomInput != null &&
               roomText != null &&
               statusText != null &&
               redTeamText != null &&
               blueTeamText != null &&
               serverButton != null &&
               clientButton != null &&
               startGameButton != null &&
               cancelButton != null;
    }

    Transform FindChildByName(Transform root, string childName)
    {
        foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
        {
            if (child != null && child.name == childName)
                return child;
        }

        return null;
    }

    void WireButtonListeners()
    {
        if (serverButton != null)
        {
            serverButton.onClick.RemoveListener(StartServerRoom);
            serverButton.onClick.AddListener(StartServerRoom);
        }

        if (clientButton != null)
        {
            clientButton.onClick.RemoveListener(StartClientRoom);
            clientButton.onClick.AddListener(StartClientRoom);
        }

        if (startGameButton != null)
        {
            startGameButton.onClick.RemoveListener(StartGame);
            startGameButton.onClick.AddListener(StartGame);
        }

        if (cancelButton != null)
        {
            cancelButton.onClick.RemoveListener(CancelConnection);
            cancelButton.onClick.AddListener(CancelConnection);
        }
    }

    void BuildUi()
    {
        GameObject canvasObject = new GameObject("EntryLobbyCanvas");
        canvasObject.transform.SetParent(transform, false);

        canvas = canvasObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 5000;

        CanvasScaler scaler = canvasObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        canvasObject.AddComponent<GraphicRaycaster>();

        GameObject root = CreatePanel("Root", canvasObject.transform, new Color(0.03f, 0.04f, 0.05f, 0.88f));
        Stretch(root.GetComponent<RectTransform>());

        mainPanel = CreateVerticalPanel("MainPanel", root.transform, mainPanelSize, new Color(0.08f, 0.1f, 0.12f, 0.95f));
        AddText(mainPanel.transform, "MINI FPS", 42, FontStyles.Bold, TextAlignmentOptions.Center);
        AddText(mainPanel.transform, "Host defines a 4-digit room. Client enters that room number.", 22, FontStyles.Normal, TextAlignmentOptions.Center);

        serverButton = AddButton(mainPanel.transform, "Server", new Color(0.55f, 0.1f, 0.1f, 1f));

        roomInput = AddInput(mainPanel.transform, "4-digit room number, e.g. 1111");

        clientButton = AddButton(mainPanel.transform, "Client", new Color(0.08f, 0.22f, 0.55f, 1f));

        statusText = AddText(mainPanel.transform, "", 20, FontStyles.Normal, TextAlignmentOptions.Center);
        statusText.gameObject.name = "StatusText";

        lobbyPanel = CreateVerticalPanel("LobbyPanel", root.transform, lobbyPanelSize, new Color(0.08f, 0.1f, 0.12f, 0.95f));
        lobbyPanel.SetActive(false);

        roomText = AddText(lobbyPanel.transform, "Room: -", 28, FontStyles.Bold, TextAlignmentOptions.Center);
        roomText.gameObject.name = "RoomText";

        GameObject table = CreateHorizontal("TeamTable", lobbyPanel.transform, teamTableSize.x, teamTableSize.y, lobbyButtonSpacing);
        GameObject redColumn = CreateVerticalPanel("RedColumn", table.transform, new Vector2(320f, 250f), new Color(0.35f, 0.06f, 0.06f, 0.8f));
        GameObject blueColumn = CreateVerticalPanel("BlueColumn", table.transform, new Vector2(320f, 250f), new Color(0.05f, 0.12f, 0.38f, 0.8f));

        AddText(redColumn.transform, "RED", 30, FontStyles.Bold, TextAlignmentOptions.Center);
        redTeamText = AddText(redColumn.transform, "Waiting...", 22, FontStyles.Normal, TextAlignmentOptions.TopLeft);
        redTeamText.gameObject.name = "RedTeamListText";
        AddText(blueColumn.transform, "BLUE", 30, FontStyles.Bold, TextAlignmentOptions.Center);
        blueTeamText = AddText(blueColumn.transform, "Waiting...", 22, FontStyles.Normal, TextAlignmentOptions.TopLeft);
        blueTeamText.gameObject.name = "BlueTeamListText";

        GameObject lobbyButtons = CreateHorizontal("LobbyButtons", lobbyPanel.transform, lobbyButtonsSize.x, lobbyButtonsSize.y, lobbyButtonSpacing);
        startGameButton = AddButton(lobbyButtons.transform, "Enter Game", new Color(0.18f, 0.48f, 0.18f, 1f));

        cancelButton = AddButton(lobbyButtons.transform, "Cancel", new Color(0.22f, 0.22f, 0.22f, 1f));
    }

    void StartServerRoom()
    {
        NetworkManager manager = NetworkManager.singleton;
        if (manager == null)
        {
            SetStatus("No NetworkManager found.");
            return;
        }

        currentRoomCode = NormalizeRoomCode(roomInput != null ? roomInput.text : "", "1111");
        if (!IsFourDigitRoomCode(currentRoomCode))
        {
            SetStatus("Enter a 4-digit room number.");
            return;
        }

        manager.networkAddress = "localhost";
        manager.StartHost();
        TeamDeathmatchManager match = TeamDeathmatchManager.Instance;
        if (match != null && NetworkServer.active)
            match.ResetMatch();

        StartRoomBroadcast();
        SetStatus($"Server room {currentRoomCode} created.");
        ShowLobby();
    }

    void StartClientRoom()
    {
        NetworkManager manager = NetworkManager.singleton;
        if (manager == null)
        {
            SetStatus("No NetworkManager found.");
            return;
        }

        string input = roomInput != null ? roomInput.text : "";
        string roomCode = NormalizeRoomCode(input, "");
        if (IsFourDigitRoomCode(roomCode))
        {
            StartRoomDiscovery(roomCode);
            ShowLobby();
            return;
        }

        string address = NormalizeRoomAddress(input);

        manager.networkAddress = address;
        manager.StartClient();
        SetStatus($"Joining {address}...");
        ShowLobby();
    }

    void StartGame()
    {
        if (!NetworkServer.active)
            return;

        TeamDeathmatchManager manager = TeamDeathmatchManager.Instance;
        if (manager == null)
            manager = FindObjectOfType<TeamDeathmatchManager>();

        if (manager == null)
        {
            SetStatus("No TeamDeathmatchManager found.");
            return;
        }

        manager.StartGame();
        StopRoomBroadcast();
        StopRoomDiscovery();
        HideAll();
    }

    void CancelConnection()
    {
        NetworkManager manager = NetworkManager.singleton;
        if (manager == null)
        {
            ShowMain();
            return;
        }

        bool leftClientRoom = !NetworkServer.active && (NetworkClient.isConnected || NetworkClient.active);
        if (NetworkServer.active && NetworkClient.isConnected)
            manager.StopHost();
        else if (NetworkClient.isConnected || NetworkClient.active)
        {
            if (manager is GameNetworkManager gameManager)
                gameManager.LeaveCurrentSession();
            else
                manager.StopClient();
        }
        else if (NetworkServer.active)
            manager.StopServer();

        StopRoomDiscovery();
        StopRoomBroadcast();
        ShowMain();
        SetStatus(leftClientRoom ? "Left room." : "");
    }

    void Refresh()
    {
        DisableMirrorHud();

        TeamDeathmatchManager match = TeamDeathmatchManager.Instance;
        if (match != null && match.gameStarted)
        {
            HideAll();
            return;
        }

        bool connected = NetworkServer.active || NetworkClient.active || NetworkClient.isConnected;
        if (!connected)
        {
            ShowMain();
            return;
        }

        ShowLobby();
        RefreshLobbyText();
    }

    void RefreshLobbyText()
    {
        bool isServer = NetworkServer.active;

        if (roomText != null)
        {
            if (isServer)
                roomText.text = $"Room: {currentRoomCode}";
            else
                roomText.text = $"Room: {currentRoomCode}";
        }

        if (startGameButton != null)
            startGameButton.gameObject.SetActive(isServer);

        List<string> redPlayers = new List<string>();
        List<string> bluePlayers = new List<string>();

        foreach (PlayerHealth player in FindObjectsOfType<PlayerHealth>())
        {
            if (player == null)
                continue;

            string label = $"Player {player.netId}";
            if (player.isLocalPlayer)
                label += " (You)";

            if (player.team == PlayerTeam.Red)
                redPlayers.Add(label);
            else
                bluePlayers.Add(label);
        }

        redTeamText.text = redPlayers.Count > 0 ? string.Join("\n", redPlayers) : "Waiting...";
        blueTeamText.text = bluePlayers.Count > 0 ? string.Join("\n", bluePlayers) : "Waiting...";
    }

    string GetLocalRoomCode()
    {
        string fallback = "localhost";

        try
        {
            foreach (IPAddress address in Dns.GetHostEntry(Dns.GetHostName()).AddressList)
            {
                if (address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address))
                    return address.ToString();
            }
        }
        catch
        {
            return fallback;
        }

        return fallback;
    }

    void StartRoomBroadcast()
    {
        StopRoomBroadcast();
        roomBroadcastRoutine = StartCoroutine(RoomBroadcastRoutine());
    }

    void StopRoomBroadcast()
    {
        if (roomBroadcastRoutine == null)
            return;

        StopCoroutine(roomBroadcastRoutine);
        roomBroadcastRoutine = null;
        if (roomBroadcastUdp != null)
        {
            roomBroadcastUdp.Close();
            roomBroadcastUdp = null;
        }
    }

    IEnumerator RoomBroadcastRoutine()
    {
        UdpClient udp = null;
        IPEndPoint endPoint = new IPEndPoint(IPAddress.Broadcast, RoomDiscoveryPort);
        WaitForSeconds wait = new WaitForSeconds(1f);
        bool broadcastReady = true;

        try
        {
            roomBroadcastUdp = new UdpClient();
            roomBroadcastUdp.EnableBroadcast = true;
            udp = roomBroadcastUdp;
        }
        catch
        {
            broadcastReady = false;
        }

        if (!broadcastReady || udp == null)
        {
            SetStatus("Room broadcast failed.");
            roomBroadcastRoutine = null;
            yield break;
        }

        while (NetworkServer.active)
        {
            string message = $"{DiscoveryPrefix}|{currentRoomCode}|{GetLocalRoomCode()}";
            byte[] data = Encoding.UTF8.GetBytes(message);

            try
            {
                udp.Send(data, data.Length, endPoint);
            }
            catch
            {
                SetStatus("Room broadcast failed.");
            }

            yield return wait;
        }

        udp.Close();
        roomBroadcastUdp = null;
        roomBroadcastRoutine = null;
    }

    void StartRoomDiscovery(string roomCode)
    {
        StopRoomDiscovery();
        currentRoomCode = roomCode;
        roomDiscoveryRoutine = StartCoroutine(RoomDiscoveryRoutine(roomCode));
    }

    void StopRoomDiscovery()
    {
        if (roomDiscoveryRoutine == null)
            return;

        StopCoroutine(roomDiscoveryRoutine);
        roomDiscoveryRoutine = null;
        if (roomDiscoveryUdp != null)
        {
            roomDiscoveryUdp.Close();
            roomDiscoveryUdp = null;
        }
    }

    IEnumerator RoomDiscoveryRoutine(string roomCode)
    {
        SetStatus($"Searching room {roomCode}...");

        UdpClient udp = null;
        float deadline = Time.realtimeSinceStartup + Mathf.Max(1f, roomDiscoveryTimeout);
        bool discoveryReady = true;

        try
        {
            roomDiscoveryUdp = new UdpClient();
            roomDiscoveryUdp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            roomDiscoveryUdp.Client.Bind(new IPEndPoint(IPAddress.Any, RoomDiscoveryPort));
            udp = roomDiscoveryUdp;
        }
        catch
        {
            discoveryReady = false;
        }

        if (!discoveryReady || udp == null)
        {
            SetStatus("Room search failed. Try host IP or localhost.");
            roomDiscoveryRoutine = null;
            yield break;
        }

        while (Time.realtimeSinceStartup < deadline)
        {
            while (udp.Available > 0)
            {
                IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                byte[] data = udp.Receive(ref remote);
                string message = Encoding.UTF8.GetString(data);

                if (TryParseRoomBroadcast(message, roomCode, remote, out string address))
                {
                    udp.Close();
                    roomDiscoveryUdp = null;
                    roomDiscoveryRoutine = null;
                    ConnectToAddress(address);
                    yield break;
                }
            }

            yield return null;
        }

        udp.Close();
        roomDiscoveryUdp = null;
        roomDiscoveryRoutine = null;
        SetStatus($"Room {roomCode} not found. Same PC can use localhost.");
    }

    bool TryParseRoomBroadcast(string message, string wantedRoomCode, IPEndPoint remote, out string address)
    {
        address = "";
        string[] parts = message.Split('|');
        if (parts.Length < 3)
            return false;

        if (parts[0] != DiscoveryPrefix || parts[1] != wantedRoomCode)
            return false;

        address = parts[2];
        if (string.IsNullOrWhiteSpace(address) && remote != null)
            address = remote.Address.ToString();

        address = NormalizeRoomAddress(address);
        return !string.IsNullOrWhiteSpace(address);
    }

    void ConnectToAddress(string address)
    {
        NetworkManager manager = NetworkManager.singleton;
        if (manager == null)
        {
            SetStatus("No NetworkManager found.");
            return;
        }

        manager.networkAddress = address;
        manager.StartClient();
        SetStatus($"Joining room {currentRoomCode}...");
        ShowLobby();
    }

    string NormalizeRoomCode(string rawCode, string emptyFallback)
    {
        string value = rawCode ?? "";
        value = value.Trim();
        value = value.Replace("Room", "");
        value = value.Replace("room", "");
        value = value.Replace("ROOM", "");
        value = value.Replace(":", "");
        value = value.Trim();

        string digits = "";
        foreach (char c in value)
        {
            if (char.IsDigit(c))
                digits += c;
        }

        if (digits.Length == 0)
            return emptyFallback;

        return digits.Length > 4 ? digits.Substring(0, 4) : digits;
    }

    bool IsFourDigitRoomCode(string roomCode)
    {
        if (string.IsNullOrWhiteSpace(roomCode) || roomCode.Length != 4)
            return false;

        foreach (char c in roomCode)
        {
            if (!char.IsDigit(c))
                return false;
        }

        return true;
    }

    string NormalizeRoomAddress(string rawAddress)
    {
        string address = rawAddress ?? "";
        address = address.Trim();
        address = address.Replace("房间号", "");
        address = address.Replace("房间", "");
        address = address.Replace("Room", "");
        address = address.Replace("room", "");
        address = address.Replace("ROOM", "");
        address = address.Replace("：", ":");
        address = address.Trim(':', ' ', '\t', '\n', '\r');

        if (string.IsNullOrWhiteSpace(address))
            return "localhost";

        int slashIndex = address.IndexOf('/');
        if (slashIndex >= 0)
            address = address.Substring(0, slashIndex);

        int portIndex = address.IndexOf(':');
        if (portIndex > 0)
            address = address.Substring(0, portIndex);

        address = address.Trim();
        if (string.IsNullOrWhiteSpace(address))
            return "localhost";

        if (address == "127.0.0.1" ||
            address.Equals("local", System.StringComparison.OrdinalIgnoreCase) ||
            address.Equals("localhost", System.StringComparison.OrdinalIgnoreCase))
        {
            return "localhost";
        }

        foreach (string localAddress in GetLocalIPv4Addresses())
        {
            if (address == localAddress)
                return "localhost";
        }

        return address;
    }

    List<string> GetLocalIPv4Addresses()
    {
        List<string> addresses = new List<string>();

        try
        {
            foreach (IPAddress address in Dns.GetHostEntry(Dns.GetHostName()).AddressList)
            {
                if (address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address))
                    addresses.Add(address.ToString());
            }
        }
        catch
        {
            return addresses;
        }

        return addresses;
    }

    void ShowMain()
    {
        if (mainPanel != null)
            mainPanel.SetActive(true);

        if (lobbyPanel != null)
            lobbyPanel.SetActive(false);

        if (canvas != null)
            canvas.gameObject.SetActive(true);
    }

    void ShowLobby()
    {
        if (mainPanel != null)
            mainPanel.SetActive(false);

        if (lobbyPanel != null)
            lobbyPanel.SetActive(true);

        if (canvas != null)
            canvas.gameObject.SetActive(true);
    }

    void HideAll()
    {
        if (canvas != null)
            canvas.gameObject.SetActive(false);
    }

    void SetStatus(string status)
    {
        if (statusText != null)
            statusText.text = status;
    }

    GameObject CreatePanel(string name, Transform parent, Color color)
    {
        GameObject panel = new GameObject(name);
        panel.transform.SetParent(parent, false);
        Image image = panel.AddComponent<Image>();
        image.color = color;
        return panel;
    }

    GameObject CreateVerticalPanel(string name, Transform parent, Vector2 size, Color color)
    {
        GameObject panel = CreatePanel(name, parent, color);
        RectTransform rect = panel.GetComponent<RectTransform>();
        rect.sizeDelta = size;
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);

        VerticalLayoutGroup layout = panel.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(panelPaddingLeft, panelPaddingRight, panelPaddingTop, panelPaddingBottom);
        layout.spacing = panelItemSpacing;
        layout.childControlWidth = true;
        layout.childControlHeight = false;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;

        return panel;
    }

    GameObject CreateHorizontal(string name, Transform parent, float width, float height, float spacing)
    {
        GameObject row = new GameObject(name);
        row.transform.SetParent(parent, false);
        RectTransform rect = row.AddComponent<RectTransform>();
        rect.sizeDelta = new Vector2(width, height);

        HorizontalLayoutGroup layout = row.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = spacing;
        layout.childControlWidth = false;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = true;

        return row;
    }

    TMP_Text AddText(Transform parent, string text, int size, FontStyles style, TextAlignmentOptions alignment)
    {
        GameObject textObject = new GameObject("Text");
        textObject.transform.SetParent(parent, false);
        TextMeshProUGUI label = textObject.AddComponent<TextMeshProUGUI>();
        label.text = text;
        label.fontSize = size;
        label.fontStyle = style;
        label.alignment = alignment;
        label.color = Color.white;
        label.raycastTarget = false;

        RectTransform rect = label.GetComponent<RectTransform>();
        rect.sizeDelta = new Vector2(0f, size * 2.2f);
        return label;
    }

    Button AddButton(Transform parent, string label, Color color)
    {
        GameObject buttonObject = CreatePanel(label + "Button", parent, color);
        RectTransform rect = buttonObject.GetComponent<RectTransform>();
        rect.sizeDelta = new Vector2(0f, 58f);

        Button button = buttonObject.AddComponent<Button>();
        ColorBlock colors = button.colors;
        colors.normalColor = color;
        colors.highlightedColor = color * 1.2f;
        colors.pressedColor = color * 0.8f;
        colors.selectedColor = color;
        button.colors = colors;

        TMP_Text text = AddText(buttonObject.transform, label, 24, FontStyles.Bold, TextAlignmentOptions.Center);
        Stretch(text.GetComponent<RectTransform>());

        return button;
    }

    TMP_InputField AddInput(Transform parent, string placeholder)
    {
        GameObject inputObject = CreatePanel("RoomInput", parent, new Color(0.95f, 0.95f, 0.95f, 1f));
        RectTransform rect = inputObject.GetComponent<RectTransform>();
        rect.sizeDelta = new Vector2(0f, 58f);

        TMP_InputField input = inputObject.AddComponent<TMP_InputField>();

        TextMeshProUGUI text = AddInputText(inputObject.transform, "", new Color(0.05f, 0.05f, 0.05f, 1f));
        TextMeshProUGUI placeholderText = AddInputText(inputObject.transform, placeholder, new Color(0.35f, 0.35f, 0.35f, 0.75f));

        input.textComponent = text;
        input.placeholder = placeholderText;
        input.textViewport = inputObject.GetComponent<RectTransform>();
        input.caretColor = Color.black;
        input.selectionColor = new Color(0.2f, 0.45f, 1f, 0.35f);

        return input;
    }

    TextMeshProUGUI AddInputText(Transform parent, string text, Color color)
    {
        GameObject textObject = new GameObject("InputText");
        textObject.transform.SetParent(parent, false);
        TextMeshProUGUI label = textObject.AddComponent<TextMeshProUGUI>();
        label.text = text;
        label.fontSize = 22;
        label.alignment = TextAlignmentOptions.MidlineLeft;
        label.color = color;
        label.raycastTarget = false;

        RectTransform rect = label.GetComponent<RectTransform>();
        Stretch(rect);
        rect.offsetMin = new Vector2(18f, 0f);
        rect.offsetMax = new Vector2(-18f, 0f);
        return label;
    }

    void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    void EnsureEventSystem()
    {
        EventSystem eventSystem = null;
        EventSystem[] eventSystems = FindObjectsOfType<EventSystem>(true);

        foreach (EventSystem candidate in eventSystems)
        {
            if (candidate == null)
                continue;

            if (eventSystem == null)
            {
                eventSystem = candidate;
                eventSystem.enabled = true;
                continue;
            }

            candidate.enabled = false;
            foreach (BaseInputModule duplicateModule in candidate.GetComponents<BaseInputModule>())
                duplicateModule.enabled = false;
        }

        if (eventSystem == null)
        {
            GameObject eventSystemObject = new GameObject("EventSystem");
            eventSystem = eventSystemObject.AddComponent<EventSystem>();
        }

        if (EventSystem.current != eventSystem)
            EventSystem.current = eventSystem;

        foreach (StandaloneInputModule oldInputModule in eventSystem.GetComponents<StandaloneInputModule>())
        {
            oldInputModule.enabled = false;
            if (Application.isPlaying)
                Destroy(oldInputModule);
            else
                DestroyImmediate(oldInputModule);
        }

        InputSystemUIInputModule inputModule = eventSystem.GetComponent<InputSystemUIInputModule>();
        if (inputModule != null)
        {
            inputModule.enabled = false;
            if (Application.isPlaying)
                Destroy(inputModule);
            else
                DestroyImmediate(inputModule);
        }

        XRUIInputModule xrInputModule = eventSystem.GetComponent<XRUIInputModule>();
        if (xrInputModule == null)
            xrInputModule = eventSystem.gameObject.AddComponent<XRUIInputModule>();

        xrInputModule.enableXRInput = true;
        xrInputModule.enableMouseInput = false;
        xrInputModule.enableTouchInput = false;
        xrInputModule.enableGamepadInput = false;
        xrInputModule.enableJoystickInput = false;
        xrInputModule.enableBuiltinActionsAsFallback = false;
        xrInputModule.enabled = true;
    }

    void DisableMirrorHud()
    {
        NetworkManagerHUD hud = FindObjectOfType<NetworkManagerHUD>();
        if (hud != null)
            hud.enabled = false;
    }

}
