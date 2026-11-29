using UnityEngine;
using UnityEngine.UI;

// Vệt tốc độ ở viền màn hình khi bay nhanh trên không. Càng nhanh vệt càng dày và rõ.
// Tắt được trong Cài đặt. Ẩn khi tạm dừng, đang diễn cảnh kết liễu hoặc bộ cơ động bị khoá (dạng titan).
[RequireComponent(typeof(ODMController))]
public class SpeedLines : MonoBehaviour
{
    public float startSpeed = 18f;     // m/s bắt đầu thấy vệt
    public float fullSpeed = 42f;      // m/s vệt rõ nhất
    [Range(0f, 1f)] public float maxAlpha = 0.8f;
    public float lineWidth = 2.4f;     // hệ số bề rộng vệt
    public int maxLines = 70;
    public float flickerPerSecond = 22f;

    ODMController odm;
    GameObject canvasObject;
    SpeedLinesGraphic graphic;
    float strength;
    float flickerLeft;

    void Awake()
    {
        odm = GetComponent<ODMController>();
    }

    void Build()
    {
        canvasObject = new GameObject("SpeedLinesCanvas");
        var canvas = canvasObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 5; // dưới HUD
        var go = new GameObject("Lines", typeof(RectTransform), typeof(CanvasRenderer));
        go.transform.SetParent(canvasObject.transform, false);
        graphic = go.AddComponent<SpeedLinesGraphic>();
        graphic.raycastTarget = false;
        graphic.texture = Resources.Load<Texture2D>("Vfx/Particles/trace_01");
        var rt = graphic.rectTransform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
    }

    void LateUpdate()
    {
        bool allowed = GameSettings.SpeedLines && !odm.suspended && !NapeFinisher.Playing
                       && Time.timeScale > 0f && !odm.IsGrounded;
        float target = allowed ? Mathf.InverseLerp(startSpeed, fullSpeed, odm.Speed) : 0f;
        strength = Mathf.MoveTowards(strength, target, 3f * Time.unscaledDeltaTime);
        if (!allowed && (Time.timeScale <= 0f || NapeFinisher.Playing || odm.suspended)) strength = 0f;

        if (strength <= 0.01f)
        {
            if (canvasObject != null && canvasObject.activeSelf) canvasObject.SetActive(false);
            return;
        }
        if (canvasObject == null) Build();
        if (!canvasObject.activeSelf) canvasObject.SetActive(true);

        flickerLeft -= Time.unscaledDeltaTime;
        if (flickerLeft <= 0f)
        {
            flickerLeft = 1f / Mathf.Max(1f, flickerPerSecond);
            graphic.seed++;
        }
        graphic.count = Mathf.RoundToInt(maxLines * Mathf.Lerp(0.35f, 1f, strength));
        graphic.color = new Color(1f, 1f, 1f, maxAlpha * strength);
        graphic.inner = Mathf.Lerp(0.74f, 0.5f, strength);
        graphic.widthScale = lineWidth;
        graphic.SetVerticesDirty();
    }

    void OnDisable()
    {
        strength = 0f;
        if (canvasObject != null) canvasObject.SetActive(false);
    }

    void OnDestroy()
    {
        if (canvasObject != null) Destroy(canvasObject);
    }
}
