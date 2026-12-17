using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// HUD trong trận (uGUI). Giao diện là prefab Assets/Resources/UI/GameHud đặt sẵn trong scene,
/// gồm 3 canvas tách lớp: FX (viền đỏ khi trúng đòn) &lt; Markers (dấu gáy, máu titan, điểm nhiệm vụ) &lt; HUD (máu/gas/thể lực, tốc độ, mục tiêu).
/// Script này chỉ đọc trạng thái game rồi cập nhật các thành phần có sẵn trong prefab.
/// </summary>
public class GameHud : MonoBehaviour
{
    const float RefHeight = 1080f;

    static readonly Color Ivory = new Color(0.91f, 0.878f, 0.796f, 1f);
    static readonly Color Muted = new Color(0.659f, 0.667f, 0.624f, 1f);
    static readonly Color Danger = new Color(0.86f, 0.27f, 0.2f, 1f);
    static readonly Color Teal = new Color(0.341f, 0.765f, 0.612f, 1f);
    static readonly Color Empty = new Color(0.91f, 0.251f, 0.184f, 1f);
    const float LowGas = 0.2f;

    [Header("Layers (bật khi đang chơi)")]
    [SerializeField] GameObject[] layers = null;

    [Header("Vitals")]
    [SerializeField] Image hpArc = null;
    [Header("Avatar (thay ảnh: ghi đè file PNG trong Resources/UI/Hud/Avatar hoặc kéo sprite khác vào đây)")]
    [SerializeField] Image portrait = null;
    [SerializeField] Sprite humanAvatar = null;
    [SerializeField] Sprite titanAvatar = null;
    [Tooltip("Khung ảnh người: X, Y = góc dưới trái; W, H = kích thước (ảnh giữ đúng tỉ lệ bên trong)")]
    [SerializeField] Rect humanAvatarRect = new Rect(43f, 48f, 100f, 98f);
    [Tooltip("Khung ảnh titan, chỉnh riêng với ảnh người")]
    [SerializeField] Rect titanAvatarRect = new Rect(43f, 48f, 100f, 98f);
    [SerializeField] HudSlantBar gasBar = null;
    [SerializeField] HudSlantBar staminaBar = null;
    [SerializeField] Text statusText = null;
    [SerializeField] Text lowGasText = null;

    [Header("Speed / Objective / Messages")]
    [SerializeField] Text speedValue = null;
    [SerializeField] Text objectiveText = null;
    [SerializeField] Text subText = null;
    [SerializeField] Text timerText = null;
    [SerializeField] CanvasGroup toastGroup = null;
    [SerializeField] Text toastText = null;
    [SerializeField] Text hintText = null;

    [Header("Thanh Titan (hoá titan: thời gian / hồi sức)")]
    [SerializeField] GameObject titanBarRoot = null;
    [SerializeField] RectTransform titanBarFill = null;
    [SerializeField] Image titanBarFillImage = null;
    [SerializeField] Text titanBarText = null;

    [Header("Thanh máu titan")]
    [SerializeField] float titanBarRange = 40f; // chỉ hiện khi người chơi cách titan không quá bấy nhiêu mét (tính trên mặt đất)

    [Header("FX")]
    [SerializeField] CanvasGroup hurtGroup = null;
    [SerializeField] Image flashImage = null;

    [Header("Markers (template ẩn, nhân bản khi cần)")]
    [SerializeField] RectTransform napeTemplate = null;
    [SerializeField] RectTransform titanBarTemplate = null;
    [SerializeField] RectTransform missionTemplate = null;
    Sprite gasDepotIcon;

    // HUD đang có trong scene (null nếu chưa có). Dùng cho các hệ thống chỉ cần đẩy dữ liệu lên HUD.
    public static GameHud Current { get; private set; }

    GameManager gm;
    ODMController odm;
    PlayerCombat combat;
    Health health;
    Camera cam;
    TimeFocus focus;
    PlayerStamina stamina;
    TitanForm titanForm;

    string toast = "";
    float toastTimer;
    float shownGas = 1f, shownHp = 1f, shownStamina = 1f;
    float hurtFlash;
    int shownSecond = -1;
    float lastHp = -1f;
    bool visible;
    Sprite titanFillSprite;
    static Sprite balanceDotSprite;

    class Item
    {
        public RectTransform rt;
        public Image[] images;
        public Image markerIcon;
        public Sprite defaultMarkerIcon;
        public Vector2 defaultMarkerIconSize;
        public GameObject labelPlate;
        public RectTransform fill;
        public Text text;
        public GameObject icon;
    }

    class Pool
    {
        public RectTransform template;
        public readonly List<Item> items = new List<Item>();
        int used;

        public void Begin() { used = 0; }

        public Item Next()
        {
            if (used >= items.Count)
            {
                var rt = Object.Instantiate(template, template.parent);
                Transform iconTransform = rt.Find("Icon");
                Transform plateTransform = rt.Find("Plate");
                Image markerIcon = iconTransform != null ? iconTransform.GetComponent<Image>() : null;
                var it = new Item
                {
                    rt = rt,
                    images = rt.GetComponentsInChildren<Image>(true),
                    markerIcon = markerIcon,
                    defaultMarkerIcon = markerIcon != null ? markerIcon.sprite : null,
                    defaultMarkerIconSize = markerIcon != null ? markerIcon.rectTransform.sizeDelta : Vector2.zero,
                    labelPlate = plateTransform != null ? plateTransform.gameObject : null,
                    fill = rt.Find("Fill") as RectTransform,
                    text = rt.GetComponentInChildren<Text>(true),
                    icon = iconTransform != null ? iconTransform.gameObject : null
                };
                items.Add(it);
            }
            var item = items[used++];
            item.rt.gameObject.SetActive(true);
            return item;
        }

        public void End()
        {
            for (int i = used; i < items.Count; i++)
                if (items[i].rt.gameObject.activeSelf) items[i].rt.gameObject.SetActive(false);
        }
    }

    Pool napes, titanBars, missionMarks;

    // HUD là prefab GameHud đặt sẵn trong scene; GameManager chỉ nối dữ liệu vào, không tạo UI.
    public static GameHud Bind(GameManager manager, ODMController player, PlayerCombat pc, Health hp, Camera camera)
    {
        var h = FindAnyObjectByType<GameHud>(FindObjectsInactive.Include);
        if (h == null)
        {
            Debug.LogError("[GameHud] Scene chưa có prefab GameHud. Kéo Assets/Resources/UI/GameHud.prefab vào scene.");
            return null;
        }
        h.gm = manager; h.odm = player; h.combat = pc; h.health = hp; h.cam = camera;
        h.focus = player.GetComponent<TimeFocus>();
        return h;
    }

    public void Toast(string m)
    {
        toast = m;
        toastTimer = 3f;
    }

    void Awake()
    {
        Current = this;
        gasDepotIcon = Resources.Load<Sprite>("UI/Hud/HudIconGas");
        if (gasDepotIcon == null) Debug.LogError("[GameHud] Missing UI/Hud/HudIconGas sprite.");
        if (titanBarRoot != null) titanBarRoot.SetActive(false);
        if (titanBarFillImage != null) titanFillSprite = titanBarFillImage.sprite;
        napes = new Pool { template = napeTemplate };
        titanBars = new Pool { template = titanBarTemplate };
        missionMarks = new Pool { template = missionTemplate };
        SetLayers(false);
    }

    void OnDestroy()
    {
        if (Current == this) Current = null;
    }

    // ---------- API cho hệ thống khác ----------
    Color flashColor;
    float flashAlpha;

    /// <summary>Hiện thanh Titan (hoá titan). Gọi mỗi khung khi cần hiện; thôi gọi hoặc gọi HideTitanBar thì ẩn.</summary>
    public void SetTitanBar(float fill, string text, Color color)
    {
        if (titanBarRoot == null) return;
        if (!titanBarRoot.activeSelf) titanBarRoot.SetActive(true);
        titanBarFill.anchorMin = Vector2.zero;
        titanBarFill.anchoredPosition = Vector2.zero;
        titanBarFill.sizeDelta = Vector2.zero;
        titanBarFillImage.sprite = titanFillSprite;
        SetFill(titanBarFill, fill);
        titanBarFillImage.color = color;
        titanBarText.text = text;
    }

    public void SetBalanceBar(float balance, string text)
    {
        if (titanBarRoot == null) return;
        if (!titanBarRoot.activeSelf) titanBarRoot.SetActive(true);
        float x = Mathf.InverseLerp(-1f, 1f, Mathf.Clamp(balance, -1f, 1f));
        titanBarFill.anchorMin = titanBarFill.anchorMax = new Vector2(x, 0.5f);
        titanBarFill.anchoredPosition = Vector2.zero;
        titanBarFill.sizeDelta = new Vector2(18f, 18f);
        titanBarFillImage.sprite = BalanceDot();
        titanBarFillImage.color = Mathf.Abs(balance) < 0.75f ? Ivory : Danger;
        titanBarText.text = text;
    }

    static Sprite BalanceDot()
    {
        if (balanceDotSprite != null) return balanceDotSprite;
        const int size = 32;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "BalanceDot" };
        var pixels = new Color32[size * size];
        float radius = size * 0.46f;
        Vector2 center = Vector2.one * (size - 1) * 0.5f;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                pixels[y * size + x] = Vector2.Distance(new Vector2(x, y), center) <= radius
                    ? new Color32(255, 255, 255, 255) : new Color32(255, 255, 255, 0);
        texture.SetPixels32(pixels);
        texture.Apply();
        balanceDotSprite = Sprite.Create(texture, new Rect(0f, 0f, size, size), Vector2.one * 0.5f, 100f);
        return balanceDotSprite;
    }

    public void HideTitanBar()
    {
        if (titanBarRoot != null && titanBarRoot.activeSelf) titanBarRoot.SetActive(false);
    }

    /// <summary>Loé cả màn hình. Gọi mỗi khung khi cần; nhiều nguồn cùng khung thì lấy nguồn mạnh nhất.</summary>
    public void Flash(Color color, float alpha)
    {
        if (alpha <= flashAlpha) return;
        flashAlpha = alpha;
        flashColor = color;
    }

    void ApplyFlash()
    {
        if (flashImage == null) return;
        var c = flashColor;
        c.a = Mathf.Clamp01(flashAlpha);
        flashImage.color = c;
        flashAlpha = 0f;
    }

    void SetLayers(bool on)
    {
        visible = on;
        foreach (var l in layers) if (l != null && l.activeSelf != on) l.SetActive(on);
    }

    void LateUpdate()
    {
        bool playing = odm != null && gm != null && gm.Current == GameManager.State.Playing;
        if (playing != visible) SetLayers(playing);
        if (!playing) { flashAlpha = 0f; return; }
        ApplyFlash();

        float dt = Time.unscaledDeltaTime;
        toastTimer -= dt;
        if (odm != null) shownGas = Mathf.MoveTowards(shownGas, odm.GasNormalized, 2.5f * dt);
        if (health != null)
        {
            shownHp = Mathf.MoveTowards(shownHp, health.Normalized, 2f * dt);
            if (lastHp >= 0f && health.Current < lastHp - 0.01f) hurtFlash = 1f;
            lastHp = health.Current;
        }
        if (stamina == null) stamina = odm.GetComponent<PlayerStamina>();
        if (stamina != null) shownStamina = Mathf.MoveTowards(shownStamina, stamina.Normalized, 2f * dt);
        hurtFlash = Mathf.MoveTowards(hurtFlash, 0f, 2.2f * dt);

        UpdateVitals();
        UpdateSpeed();
        UpdateTimer();
        UpdateObjective();
        UpdateMessages();
        hurtGroup.alpha = hurtFlash;

        UpdateNapeMarks();
        UpdateTitanBars();
        UpdateMissionMarks();
    }

    // ---------- Thanh và chỉ số ----------
    static void SetFill(RectTransform fill, float v)
    {
        fill.anchorMax = new Vector2(Mathf.Clamp01(v), 1f);
    }

    void UpdateVitals()
    {
        hpArc.fillAmount = shownHp; // cung đỏ tụt từ trên xuống

        if (titanForm == null) titanForm = odm.GetComponent<TitanForm>();
        bool asTitan = titanForm != null && titanForm.IsTitan;
        Sprite avatar = asTitan ? titanAvatar : humanAvatar;
        Rect frame = asTitan ? titanAvatarRect : humanAvatarRect;
        // Ảnh bị lật (xoay Y 180 hoặc Scale X âm) thì vẽ sang trái điểm neo, nên bù thêm chiều rộng để vẫn nằm đúng khung.
        RectTransform pr = portrait.rectTransform;
        bool mirrored = (pr.localRotation * Vector3.right).x * pr.localScale.x < 0f;
        pr.anchoredPosition = new Vector2(mirrored ? frame.xMax : frame.x, frame.y);
        portrait.rectTransform.sizeDelta = frame.size;
        if (portrait.sprite != avatar) portrait.sprite = avatar;
        portrait.enabled = avatar != null;

        float g = odm.GasNormalized;
        gasBar.Amount = shownGas;
        gasBar.color = g < LowGas ? Empty : Teal;

        staminaBar.Amount = shownStamina;
        bool exhausted = stamina != null && stamina.Exhausted;
        staminaBar.color = exhausted ? Danger : Ivory;

        string msg = null; Color col = Muted;
        if (stamina != null)
        {
            if (exhausted) { msg = "KIỆT SỨC - tìm chỗ an toàn để nghỉ"; col = Danger; }
            else if (stamina.Resting) msg = "Đang nghỉ - hồi sức";
        }
        statusText.text = msg ?? "";
        statusText.color = col;

        lowGasText.enabled = g < LowGas && Mathf.Repeat(Time.unscaledTime, 0.8f) < 0.4f;
    }

    void UpdateSpeed()
    {
        speedValue.text = odm.Speed.ToString("F0");
    }

    void UpdateTimer()
    {
        int s = Mathf.FloorToInt(gm.PlayTime);
        if (s == shownSecond) return;
        shownSecond = s;
        timerText.text = (s / 60).ToString("00") + ":" + (s % 60).ToString("00");
    }

    void UpdateObjective()
    {
        objectiveText.text = gm.Mission != null ? gm.Mission.ObjectiveText
                                                : "Đợt " + gm.Wave + "/" + gm.TotalWaves + "  -  hạ gục hết titan";
        string sub = "TITAN CÒN  <color=#C08A3E>" + Titan.All.Count + "</color>";
        if (focus != null && focus.Active) sub += "      <color=#C08A3E>TẬP TRUNG · THỜI GIAN CHẬM</color>";
        subText.text = sub;
    }

    void UpdateMessages()
    {
        bool showToast = toastTimer > 0f && !string.IsNullOrEmpty(toast);
        toastGroup.alpha = showToast ? Mathf.Clamp01(toastTimer) : 0f;
        if (showToast) toastText.text = toast;

        string h = gm.Hint;
        hintText.text = string.IsNullOrEmpty(h) ? "" : h;
    }

    // ---------- Dấu trên thế giới (canvas Markers) ----------
    // Canvas dùng Scale With Screen Size, match chiều cao, nên 1 đơn vị canvas = Screen.height / 1080 pixel.
    bool ToCanvas(Vector3 world, out Vector2 pos, out float depth)
    {
        Vector3 sp = cam.WorldToScreenPoint(world);
        float k = RefHeight / Screen.height;
        pos = new Vector2((sp.x - Screen.width * 0.5f) * k, (sp.y - Screen.height * 0.5f) * k);
        depth = sp.z;
        return sp.z > 0f;
    }

    static void Tint(Item it, Color c)
    {
        foreach (var img in it.images) img.color = c;
    }

    void UpdateNapeMarks()
    {
        napes.Begin();
        if (cam != null && (gm == null || !gm.PlayerTransforming))
        {
            foreach (Titan t in Titan.All)
            {
                if (t == null || t.IsDead || t.Nape == null) continue;
                Vector2 p; float z;
                if (!ToCanvas(t.Nape.position, out p, out z) || z > 140f) continue;
                bool inRange = combat.TargetsNape(t, false) || (GameSettings.CombatMode == 1 && combat.TargetsNape(t, true));
                if (inRange && combat.NapeBlocked(t, out _)) continue;
                var it = napes.Next();
                float size = inRange ? 80f : 44f;
                it.rt.sizeDelta = new Vector2(size, size);
                it.rt.anchoredPosition = p;
                Tint(it, new Color(1f, 1f, 1f, inRange ? 1f : 0.7f)); // màu đỏ nằm sẵn trong sprite
            }
        }
        napes.End();
    }

    void UpdateTitanBars()
    {
        titanBars.Begin();
        if (cam != null && (gm == null || !gm.PlayerTransforming))
        {
            foreach (Titan t in Titan.All)
            {
                if (t == null || t.IsDead) continue;
                Vector3 away = t.transform.position - odm.transform.position;
                away.y = 0f; // đu cao trên đầu titan vẫn tính là gần
                if (away.sqrMagnitude > titanBarRange * titanBarRange) continue;
                Vector2 p; float z;
                if (!ToCanvas(t.transform.position + Vector3.up * (t.Height + 1.5f), out p, out z)) continue;
                var it = titanBars.Next();
                it.rt.anchoredPosition = p;
                it.rt.localScale = Vector3.one * Mathf.Clamp(60f / z, 0.6f, 1.4f);
                SetFill(it.fill, t.HealthNormalized);
            }
        }
        titanBars.End();
    }

    void UpdateMissionMarks()
    {
        missionMarks.Begin();
        // Đang biến hình thì không vẽ dấu nào đè lên màn hình.
        if (cam != null && gm.Mission != null && !gm.PlayerTransforming)
        {
            foreach (var mk in gm.Mission.Markers)
            {
                var it = missionMarks.Next();
                float dist = Vector3.Distance(cam.transform.position, mk.pos);
                string txt = mk.isSupplyDepot ? "" : mk.label + "  " + Mathf.RoundToInt(dist) + " m";
                if (mk.isSupplyDepot && it.markerIcon != null)
                {
                    it.markerIcon.sprite = gasDepotIcon;
                    it.markerIcon.preserveAspect = true;
                    it.markerIcon.rectTransform.sizeDelta = new Vector2(40f, 40f);
                    it.markerIcon.enabled = gasDepotIcon != null;
                }
                else if (it.markerIcon != null)
                {
                    it.markerIcon.sprite = it.defaultMarkerIcon;
                    it.markerIcon.rectTransform.sizeDelta = it.defaultMarkerIconSize;
                    it.markerIcon.enabled = it.defaultMarkerIcon != null;
                }
                Vector2 p; float z;
                float markerHeight = mk.isSupplyDepot ? 2f : 8f;
                bool front = ToCanvas(mk.pos + Vector3.up * markerHeight, out p, out z);
                if (front)
                {
                    p.x = Mathf.Clamp(p.x, -960f + 190f, 960f - 190f);
                    p.y = Mathf.Clamp(p.y, -260f, 360f); // chừa chỗ cho ô nhiệm vụ ở góc trên phải
                }
                else
                {
                    bool right = cam.transform.InverseTransformPoint(mk.pos).x >= 0f;
                    txt = right ? txt + "  ›››" : "‹‹‹  " + txt;
                    p = new Vector2(right ? 960f - 190f : -960f + 190f, 0f);
                }
                it.rt.anchoredPosition = p;
                it.icon.SetActive(front || mk.isSupplyDepot);
                if (it.labelPlate != null) it.labelPlate.SetActive(!mk.isSupplyDepot);
                it.text.text = txt;
                it.text.color = mk.color;
                it.images[it.images.Length - 1].color = mk.color; // Icon là Image cuối cùng
            }
        }
        missionMarks.End();
    }
}
