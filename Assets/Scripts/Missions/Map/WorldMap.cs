using System;
using System.Collections.Generic;
using UnityEngine;

// Bản đồ khu phố: chụp từ trên xuống một lần thành ảnh, đổi toạ độ thế giới sang toạ độ bản đồ,
// và mở/đóng bản đồ lớn bằng phím (mặc định M). Dùng chung cho bản đồ lớn và minimap.
public class WorldMap : MonoBehaviour
{
    private const int UI_LAYER = 5;
    private const int MAP_KEY_ACTION = 6;
    private const KeyCode ALTERNATE_TOGGLE_KEY = KeyCode.Tab; // phím phụ cố định, không gán lại

    public static WorldMap Instance { get; private set; }

    public event EventHandler OnMapOpened;
    public event EventHandler OnMapClosed;

    [SerializeField] private TrostMapAuthoring trostMapAuthoring;
    [SerializeField] private int mapTextureWidth = 1024;
    [SerializeField] private float captureCameraHeight = 300f;

    private Rect worldRect;
    private Texture2D mapTexture;
    private GameManager gameManager;
    private bool isMapOpen;

    private void Awake()
    {
        if (Instance != null)
        {
            Debug.LogError("There is more than one WorldMap instance");
        }
        Instance = this;

        worldRect = trostMapAuthoring.floorRect;
        int mapTextureHeight = Mathf.RoundToInt(mapTextureWidth * worldRect.height / worldRect.width);
        mapTexture = new Texture2D(mapTextureWidth, mapTextureHeight, TextureFormat.RGB24, false);
        mapTexture.name = "WorldMapTexture";
    }

    private void Start()
    {
        gameManager = FindFirstObjectByType<GameManager>();

        CaptureMapTexture();
    }

    private void OnDestroy()
    {
        if (mapTexture != null)
        {
            Destroy(mapTexture);
        }
        if (Instance == this)
        {
            Instance = null;
        }
    }

    private void Update()
    {
        if (!IsGamePlaying())
        {
            if (isMapOpen) CloseMap();
            return;
        }

        bool alternateKeyPressed = IsAlternateToggleKeyFree() && GameInput.GetKeyDownRaw(ALTERNATE_TOGGLE_KEY);
        if (GameInput.GetKeyDown(KeyCode.M) || alternateKeyPressed)
        {
            if (isMapOpen) CloseMap();
            else OpenMap();
        }
    }

    // Chụp bản đồ: tạm ẩn titan và người chơi, tắt sương mù (nhìn từ trên cao sẽ bị phủ trắng),
    // render một lần vào RenderTexture rồi chép sang Texture2D để ảnh không bị mất.
    private void CaptureMapTexture()
    {
        RenderTexture renderTexture = RenderTexture.GetTemporary(mapTexture.width, mapTexture.height, 24);
        Camera captureCamera = CreateCaptureCamera(renderTexture);
        List<Renderer> hiddenRendererList = HideMovingRenderers();
        bool fogBeforeCapture = RenderSettings.fog;
        RenderSettings.fog = false;

        captureCamera.Render();

        RenderSettings.fog = fogBeforeCapture;
        foreach (Renderer hiddenRenderer in hiddenRendererList)
        {
            hiddenRenderer.enabled = true;
        }

        RenderTexture previousActive = RenderTexture.active;
        RenderTexture.active = renderTexture;
        mapTexture.ReadPixels(new Rect(0, 0, mapTexture.width, mapTexture.height), 0, 0);
        mapTexture.Apply();
        RenderTexture.active = previousActive;

        captureCamera.targetTexture = null;
        RenderTexture.ReleaseTemporary(renderTexture);
        Destroy(captureCamera.gameObject);
    }

    private Camera CreateCaptureCamera(RenderTexture renderTexture)
    {
        GameObject cameraGameObject = new GameObject("WorldMapCaptureCamera");
        cameraGameObject.transform.SetParent(transform, false);
        cameraGameObject.transform.position = new Vector3(worldRect.center.x, trostMapAuthoring.groundY + captureCameraHeight, worldRect.center.y);
        cameraGameObject.transform.rotation = Quaternion.Euler(90f, 0f, 0f);

        Camera camera = cameraGameObject.AddComponent<Camera>();
        camera.enabled = false;
        camera.orthographic = true;
        camera.orthographicSize = worldRect.height / 2f;
        camera.aspect = worldRect.width / worldRect.height;
        camera.nearClipPlane = 1f;
        camera.farClipPlane = captureCameraHeight + 200f;
        camera.cullingMask = ~(1 << UI_LAYER);
        camera.targetTexture = renderTexture;
        return camera;
    }

    private List<Renderer> HideMovingRenderers()
    {
        List<Renderer> hiddenRendererList = new List<Renderer>();
        foreach (Titan titan in Titan.All)
        {
            if (titan == null) continue;
            HideRenderers(titan.gameObject, hiddenRendererList);
        }

        ODMController odmController = FindFirstObjectByType<ODMController>();
        if (odmController != null)
        {
            HideRenderers(odmController.gameObject, hiddenRendererList);
        }
        return hiddenRendererList;
    }

    private void HideRenderers(GameObject target, List<Renderer> hiddenRendererList)
    {
        foreach (Renderer targetRenderer in target.GetComponentsInChildren<Renderer>())
        {
            if (!targetRenderer.enabled) continue;

            targetRenderer.enabled = false;
            hiddenRendererList.Add(targetRenderer);
        }
    }

    // Tab nhường cho hành động khác nếu người chơi đã gán Tab trong Cài đặt
    private bool IsAlternateToggleKeyFree()
    {
        for (int action = 0; action < GameSettings.DefaultKeys.Length; action++)
        {
            if (GameSettings.KeyOf(action) == ALTERNATE_TOGGLE_KEY) return false;
        }
        return true;
    }

    private bool IsGamePlaying()
    {
        return gameManager != null && gameManager.Current == GameManager.State.Playing;
    }

    private void OpenMap()
    {
        isMapOpen = true;
        OnMapOpened?.Invoke(this, EventArgs.Empty);
    }

    private void CloseMap()
    {
        isMapOpen = false;
        OnMapClosed?.Invoke(this, EventArgs.Empty);
    }

    public Texture GetMapTexture()
    {
        return mapTexture;
    }

    public float GetMapAspect()
    {
        return worldRect.width / worldRect.height;
    }

    public Rect GetWorldRect()
    {
        return worldRect;
    }

    public Vector2 WorldToMapNormalized(Vector3 worldPosition)
    {
        return new Vector2(
            (worldPosition.x - worldRect.xMin) / worldRect.width,
            (worldPosition.z - worldRect.yMin) / worldRect.height);
    }

    public Vector3 GetGatePosition()
    {
        return trostMapAuthoring.gate.position;
    }

    public Transform[] GetSupplyDepots()
    {
        return trostMapAuthoring.depots;
    }

    public string GetToggleKeysText()
    {
        string mapKeyText = GameSettings.KeyName(GameSettings.KeyOf(MAP_KEY_ACTION));
        if (!IsAlternateToggleKeyFree()) return mapKeyText;

        return mapKeyText + "/" + GameSettings.KeyName(ALTERNATE_TOGGLE_KEY);
    }

    public bool IsMapOpen()
    {
        return isMapOpen;
    }
}
