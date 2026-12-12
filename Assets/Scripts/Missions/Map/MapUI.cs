using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// Bản đồ lớn: hiện khi WorldMap mở bản đồ, vẽ vị trí người chơi, titan, điểm tiếp tế và cổng thành.
public class MapUI : MonoBehaviour
{
    [SerializeField] private RawImage mapImage;
    [SerializeField] private RectTransform markerContainer;
    [SerializeField] private RectTransform playerMarker;
    [SerializeField] private RectTransform gateMarker;
    [SerializeField] private RectTransform supplyMarkerTemplate;
    [SerializeField] private RectTransform titanMarkerTemplate;
    [SerializeField] private Text closeHintText;

    private ODMController odmController;
    private readonly List<RectTransform> titanMarkerList = new List<RectTransform>();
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
    }

    private void Start()
    {
        odmController = FindFirstObjectByType<ODMController>();
        mapImage.texture = WorldMap.Instance.GetMapTexture();

        WorldMap.Instance.OnMapOpened += WorldMap_OnMapOpened;
        WorldMap.Instance.OnMapClosed += WorldMap_OnMapClosed;

        CreateSupplyMarkers();
        Hide();
    }

    private void OnDestroy()
    {
        if (WorldMap.Instance != null)
        {
            WorldMap.Instance.OnMapOpened -= WorldMap_OnMapOpened;
            WorldMap.Instance.OnMapClosed -= WorldMap_OnMapClosed;
        }
    }

    private void Update()
    {
        UpdateStaticMarkers();
        UpdatePlayerMarker();
        UpdateTitanMarkers();
    }

    private void WorldMap_OnMapOpened(object sender, System.EventArgs e)
    {
        closeHintText.text = WorldMap.Instance.GetToggleKeysText() + ": đóng bản đồ";
        Show();
    }

    private void WorldMap_OnMapClosed(object sender, System.EventArgs e)
    {
        Hide();
    }

    private void CreateSupplyMarkers()
    {
        foreach (Transform supplyDepot in WorldMap.Instance.GetSupplyDepots())
        {
            if (supplyDepot == null) continue;

            RectTransform supplyMarker = Instantiate(supplyMarkerTemplate, markerContainer);
            supplyMarker.gameObject.SetActive(true);
            supplyMarkerList.Add(supplyMarker);
            supplyDepotList.Add(supplyDepot);
        }
    }

    private void UpdateStaticMarkers()
    {
        PlaceMarker(gateMarker, WorldMap.Instance.GetGatePosition());

        for (int i = 0; i < supplyMarkerList.Count; i++)
        {
            PlaceMarker(supplyMarkerList[i], supplyDepotList[i].position);
        }
    }

    private void UpdatePlayerMarker()
    {
        Transform cameraTransform = odmController.cameraTransform;
        PlaceMarker(playerMarker, cameraTransform.position);
        playerMarker.localRotation = Quaternion.Euler(0f, 0f, -cameraTransform.eulerAngles.y);
    }

    private void UpdateTitanMarkers()
    {
        int titanIndex = 0;
        foreach (Titan titan in Titan.All)
        {
            if (titan == null || titan.IsDead) continue;

            RectTransform titanMarker = GetTitanMarker(titanIndex);
            titanMarker.gameObject.SetActive(true);
            PlaceMarker(titanMarker, titan.transform.position);
            titanIndex++;
        }

        for (int i = titanIndex; i < titanMarkerList.Count; i++)
        {
            titanMarkerList[i].gameObject.SetActive(false);
        }
    }

    private RectTransform GetTitanMarker(int index)
    {
        while (titanMarkerList.Count <= index)
        {
            titanMarkerList.Add(Instantiate(titanMarkerTemplate, markerContainer));
            playerMarker.SetAsLastSibling(); // mũi tên người chơi luôn vẽ trên cùng
        }
        return titanMarkerList[index];
    }

    private void PlaceMarker(RectTransform marker, Vector3 worldPosition)
    {
        Vector2 mapNormalized = WorldMap.Instance.WorldToMapNormalized(worldPosition);
        Vector2 containerSize = markerContainer.rect.size;
        marker.anchoredPosition = new Vector2((mapNormalized.x - 0.5f) * containerSize.x, (mapNormalized.y - 0.5f) * containerSize.y);
    }

    private void Show()
    {
        gameObject.SetActive(true);
    }

    private void Hide()
    {
        gameObject.SetActive(false);
    }
}
