using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// Minimap tròn góc màn hình: người chơi luôn ở tâm, hướng bắc ở trên.
// Titan ngoài tầm nhìn của minimap được báo bằng vệt đỏ nhấp nháy ở viền theo hướng của titan.
public class MinimapUI : MonoBehaviour
{
    [SerializeField] private GameObject minimapVisual;
    [SerializeField] private RectTransform viewport;
    [SerializeField] private RawImage mapImage;
    [SerializeField] private RectTransform playerMarker;
    [SerializeField] private RectTransform gateMarker;
    [SerializeField] private RectTransform supplyMarkerTemplate;
    [SerializeField] private RectTransform titanMarkerTemplate;
    [SerializeField] private Image titanWarningTemplate;
    [SerializeField] private float viewRadiusMeters = 70f;
    [SerializeField] private float warningPulseSpeed = 5f;
    [SerializeField] private float warningMinAlpha = 0.2f;
    [SerializeField] private float warningMaxAlpha = 0.85f;

    private GameManager gameManager;
    private ODMController odmController;
    private float pixelsPerMeter;
    private readonly List<RectTransform> titanMarkerList = new List<RectTransform>();
    private readonly List<Image> titanWarningList = new List<Image>();
    private readonly List<RectTransform> supplyMarkerList = new List<RectTransform>();
    private readonly List<Transform> supplyDepotList = new List<Transform>();

    private void Awake()
    {
        // Font manga là font hệ thống tạo lúc chạy nên không lưu được trong prefab (giống SettingsMenu)
        foreach (Text text in GetComponentsInChildren<Text>(true))
        {
            text.font = MangaStyle.Font;
        }

        supplyMarkerTemplate.gameObject.SetActive(false);
        titanMarkerTemplate.gameObject.SetActive(false);
        titanWarningTemplate.gameObject.SetActive(false);
    }

    private void Start()
    {
        gameManager = FindFirstObjectByType<GameManager>();
        odmController = FindFirstObjectByType<ODMController>();

        pixelsPerMeter = viewport.rect.width / 2f / viewRadiusMeters;
        mapImage.texture = WorldMap.Instance.GetMapTexture();
        mapImage.rectTransform.sizeDelta = WorldMap.Instance.GetWorldRect().size * pixelsPerMeter;

        CreateSupplyMarkers();
        Hide();
    }

    private void Update()
    {
        if (!IsMinimapAvailable())
        {
            Hide();
            return;
        }

        Show();
        Vector3 playerPosition = odmController.cameraTransform.position;
        UpdateMapImage(playerPosition);
        UpdateStaticMarkers(playerPosition);
        UpdatePlayerMarker();
        UpdateTitanMarkers(playerPosition);
    }

    private void CreateSupplyMarkers()
    {
        foreach (Transform supplyDepot in WorldMap.Instance.GetSupplyDepots())
        {
            if (supplyDepot == null) continue;

            RectTransform supplyMarker = Instantiate(supplyMarkerTemplate, supplyMarkerTemplate.parent);
            supplyMarker.gameObject.SetActive(true);
            supplyMarkerList.Add(supplyMarker);
            supplyDepotList.Add(supplyDepot);
        }
    }

    private void UpdateMapImage(Vector3 playerPosition)
    {
        Vector2 worldCenter = WorldMap.Instance.GetWorldRect().center;
        Vector2 playerPositionXZ = new Vector2(playerPosition.x, playerPosition.z);
        mapImage.rectTransform.anchoredPosition = (worldCenter - playerPositionXZ) * pixelsPerMeter;
    }

    private void UpdateStaticMarkers(Vector3 playerPosition)
    {
        gateMarker.anchoredPosition = GetMinimapOffset(playerPosition, WorldMap.Instance.GetGatePosition());

        for (int i = 0; i < supplyMarkerList.Count; i++)
        {
            supplyMarkerList[i].anchoredPosition = GetMinimapOffset(playerPosition, supplyDepotList[i].position);
        }
    }

    private void UpdatePlayerMarker()
    {
        playerMarker.localRotation = Quaternion.Euler(0f, 0f, -odmController.cameraTransform.eulerAngles.y);
    }

    private void UpdateTitanMarkers(Vector3 playerPosition)
    {
        float viewportRadius = viewport.rect.width / 2f;
        float warningAlpha = GetWarningAlpha();
        int titanMarkerCount = 0;
        int titanWarningCount = 0;

        foreach (Titan titan in Titan.All)
        {
            if (titan == null || titan.IsDead) continue;

            Vector2 minimapOffset = GetMinimapOffset(playerPosition, titan.transform.position);
            if (minimapOffset.magnitude <= viewportRadius)
            {
                RectTransform titanMarker = GetFromPool(titanMarkerList, titanMarkerTemplate, titanMarkerCount++);
                titanMarker.anchoredPosition = minimapOffset;
            }
            else
            {
                Image titanWarning = GetFromPool(titanWarningList, titanWarningTemplate, titanWarningCount++);
                PlaceWarningOnEdge(titanWarning, minimapOffset.normalized, viewportRadius, warningAlpha);
            }
        }

        HideUnused(titanMarkerList, titanMarkerCount);
        HideUnused(titanWarningList, titanWarningCount);
        playerMarker.SetAsLastSibling(); // chấm người chơi luôn vẽ trên cùng
    }

    // Vệt đỏ đặt ngay trên viền, nửa ngoài bị mặt nạ tròn cắt đi nên chỉ còn vệt sáng mờ phía trong viền
    private void PlaceWarningOnEdge(Image titanWarning, Vector2 direction, float viewportRadius, float alpha)
    {
        RectTransform warningTransform = titanWarning.rectTransform;
        warningTransform.anchoredPosition = direction * viewportRadius;
        float angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
        warningTransform.localRotation = Quaternion.Euler(0f, 0f, angle - 90f);

        Color warningColor = titanWarning.color;
        warningColor.a = alpha;
        titanWarning.color = warningColor;
    }

    private float GetWarningAlpha()
    {
        // Dùng unscaledTime để nhịp nhấp nháy không bị chậm theo khi làm chậm thời gian
        float pulse = (Mathf.Sin(Time.unscaledTime * warningPulseSpeed) + 1f) / 2f;
        return Mathf.Lerp(warningMinAlpha, warningMaxAlpha, pulse);
    }

    private Vector2 GetMinimapOffset(Vector3 playerPosition, Vector3 worldPosition)
    {
        return new Vector2(worldPosition.x - playerPosition.x, worldPosition.z - playerPosition.z) * pixelsPerMeter;
    }

    private T GetFromPool<T>(List<T> pool, T template, int index) where T : Component
    {
        while (pool.Count <= index)
        {
            pool.Add(Instantiate(template, template.transform.parent));
        }
        pool[index].gameObject.SetActive(true);
        return pool[index];
    }

    private void HideUnused<T>(List<T> pool, int usedCount) where T : Component
    {
        for (int i = usedCount; i < pool.Count; i++)
        {
            pool[i].gameObject.SetActive(false);
        }
    }

    private bool IsMinimapAvailable()
    {
        if (gameManager == null || odmController == null) return false;

        return gameManager.Current == GameManager.State.Playing || gameManager.Current == GameManager.State.Paused;
    }

    private void Show()
    {
        minimapVisual.SetActive(true);
    }

    private void Hide()
    {
        minimapVisual.SetActive(false);
    }
}
