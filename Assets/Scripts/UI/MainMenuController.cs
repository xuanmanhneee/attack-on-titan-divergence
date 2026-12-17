using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public class MainMenuController : MonoBehaviour
{
    [Tooltip("Optional explicit playlist. If empty, every AudioClip in Resources/Audio/Music is loaded automatically.")]
    [SerializeField] AudioClip[] menuPlaylist = null;
    [SerializeField] bool shuffleMenuPlaylist = false;
    [Range(0f, 1f)] [SerializeField] float menuMusicBaseVolume = 0.65f;

    static readonly Color Ink = new Color(0.043f, 0.067f, 0.078f, 1f);

    [SerializeField] CanvasGroup rootGroup;
    [SerializeField] GameObject creditsOverlay;
    [SerializeField] GameObject startNavigation;
    [SerializeField] GameObject chapterNavigation;
    [SerializeField] Button startButton;
    [SerializeField] Button firstButton;
    [SerializeField] Button secondButton;
    [SerializeField] Button backButton;
    [System.Serializable]
    sealed class Member
    {
        public string fullName = "";
        public string studentId = "";
        public string role = "";
    }

    [Header("About")]
    [SerializeField] string teamName;
    [SerializeField] Member[] members = new Member[0];
    GameObject aboutOverlay;
    CanvasGroup aboutOverlayGroup;
    RectTransform aboutPanel;
    [SerializeField] Texture2D surveyAtlas;
    Button aboutButton;
    readonly Button[] archiveButtons = new Button[4];
    readonly GameObject[] tabMarks = new GameObject[3];
    readonly ArchiveTabVisual[] tabVisuals = new ArchiveTabVisual[4];
    readonly CanvasGroup[] pages = new CanvasGroup[3];
    Text pageNumber;
    Text pageTag;
    int activePage;
    Coroutine pageFade;
    Coroutine aboutFade;
    AudioSource menuAudio;
    AudioSource uiAudio;
    AudioClip hoverSound;
    AudioClip clickSound;
    int menuTrackIndex = -1;
    bool menuPlaybackStarted;

    void Awake()
    {
        Time.timeScale = 1f;
        GameVolumeSettings.ApplyMasterVolume();
        EnsureEventSystem();
        EnsureMenuCamera();
        CacheAuthoredUI();
        if (!enabled) return;
        WireAuthoredUI();
        // Mỗi lần mở game: cutscene mở đầu chạy trước. Gần cuối video nhạc menu vào trước (StartMenuAudio),
        // rồi video mờ dần và menu hiện ra (ShowMenu). Tắt cutscene thì cả hai chạy ngay.
        rootGroup.alpha = 0f;
        rootGroup.interactable = rootGroup.blocksRaycasts = false; // chưa bấm được khi cutscene còn che
        Cutscene.PlayPrologue(StartMenuAudio, ShowMenu);
    }

    void StartMenuAudio()
    {
        if (this == null) return;
        SetupMenuMusic();
        SetupUISounds();
        GameSettings.Changed += RefreshMenuMusicVolume;
    }

    void ShowMenu()
    {
        if (this == null) return;
        StartCoroutine(Intro());
        MangaSfx.Slam();
    }

    void OnDestroy()
    {
        GameSettings.Changed -= RefreshMenuMusicVolume;
    }

    // Hiệu ứng trượt vào kiểu MangaMenu: title từ trái, thanh trên từ trên, nút từ phải lần lượt.
    // MangaSlideIn tự chạy lại mỗi khi nhóm nút được bật (START <-> CHAPTER).
    void Update()
    {
        if (menuPlaybackStarted && menuAudio != null && !menuAudio.isPlaying)
            PlayNextMenuTrack();

        if (aboutOverlay && aboutOverlay.activeSelf && !EventSystem.current.currentSelectedGameObject)
            EventSystem.current.SetSelectedGameObject(archiveButtons[activePage].gameObject);

        if (GameInput.GetKeyDown(KeyCode.Escape))
        {
            if (aboutOverlay != null && aboutOverlay.activeSelf) ShowAbout(false);
            else if (creditsOverlay != null && creditsOverlay.activeSelf) ShowCredits(false);
        }
    }

    void CacheAuthoredUI()
    {
        var canvas = transform.Find("Main Menu Canvas");
        if (canvas == null)
        {
            Debug.LogError("[MainMenu] Thiếu \"Main Menu Canvas\" trong scene MainMenu.", this);
            enabled = false;
            return;
        }

        rootGroup = canvas.GetComponent<CanvasGroup>();
        creditsOverlay = canvas.Find("Credits Overlay")?.gameObject;
        chapterNavigation = canvas.Find("Primary Navigation")?.gameObject;
        startNavigation = canvas.Find("Start Navigation")?.gameObject;
        if (startNavigation != null)
            startButton = canvas.Find("Start Navigation/START")?.GetComponent<Button>();
        else
            startButton = canvas.Find("Primary Navigation/START")?.GetComponent<Button>();
        firstButton = canvas.Find("Primary Navigation/CHAPTER 0")?.GetComponent<Button>();
        secondButton = canvas.Find("Primary Navigation/CHAPTER 1")?.GetComponent<Button>();
        backButton = canvas.Find("Primary Navigation/BACK")?.GetComponent<Button>();
    }

    void WireAuthoredUI()
    {
        if (!enabled || rootGroup == null) return;
        var canvas = rootGroup.transform;
        BuildAbout();
        BindButton(canvas, startNavigation != null ? "Start Navigation/START" : "Primary Navigation/START", () => ShowChapterMenu(true));
        BindButton(canvas, "Start Navigation/ARCHIVES", () => ShowCredits(true));
        BindButton(canvas, "Start Navigation/SETTINGS", ShowSettings);
        BindButton(canvas, "Start Navigation/QUIT GAME", Quit);
        BindButton(canvas, "Primary Navigation/CHAPTER 0", () => Load("Chapter0_TrainingCamp"));
        BindButton(canvas, "Primary Navigation/CHAPTER 1", () => Load("Chapter1_BattleOfTrost"));
        BindButton(canvas, "Primary Navigation/BACK", () => ShowChapterMenu(false));
        BindButton(canvas, "Credits Overlay/Credits Card/CLOSE ARCHIVES", () => ShowCredits(false));

        if (creditsOverlay != null) creditsOverlay.SetActive(false);
        if (startNavigation != null) startNavigation.SetActive(true);
        if (chapterNavigation != null) chapterNavigation.SetActive(startNavigation != null ? false : true);
        if (startNavigation == null) ShowChapterMenu(false);
        if (startButton != null) EventSystem.current.SetSelectedGameObject(startButton.gameObject);
    }

    void BindButton(Transform root, string path, UnityEngine.Events.UnityAction action)
    {
        var button = root.Find(path)?.GetComponent<Button>();
        if (button != null)
        {
            button.onClick.AddListener(action);
            button.onClick.AddListener(PlayClickSound);
        }
    }

    void SetupUISounds()
    {
        uiAudio = gameObject.AddComponent<AudioSource>();
        uiAudio.playOnAwake = false;
        uiAudio.loop = false;
        uiAudio.spatialBlend = 0f;
        hoverSound = CreateUiTone("Menu Hover", 720f, 0.055f, 0.055f);
        clickSound = CreateUiTone("Menu Click", 260f, 0.11f, 0.08f);

        foreach (var visual in rootGroup.GetComponentsInChildren<MenuButtonVisual>(true))
            visual.SetSound(uiAudio, hoverSound);
    }

    void PlayClickSound()
    {
        if (uiAudio != null && clickSound != null)
            uiAudio.PlayOneShot(clickSound, 0.55f * GameVolumeSettings.SfxVolume);
    }

    void PlayHoverSound()
    {
        if (uiAudio != null && hoverSound != null)
            uiAudio.PlayOneShot(hoverSound, 0.35f * GameVolumeSettings.SfxVolume);
    }

    static AudioClip CreateUiTone(string name, float frequency, float duration, float volume)
    {
        const int sampleRate = 44100;
        int sampleCount = Mathf.CeilToInt(sampleRate * duration);
        var clip = AudioClip.Create(name, sampleCount, 1, sampleRate, false);
        var samples = new float[sampleCount];
        for (int i = 0; i < sampleCount; i++)
        {
            float t = i / (float)sampleRate;
            float envelope = Mathf.Exp(-t * 28f);
            samples[i] = Mathf.Sin(2f * Mathf.PI * frequency * t) * envelope * volume;
        }
        clip.SetData(samples, 0);
        return clip;
    }

    // Dùng lại nút Archives và font của menu, không thay đổi bảng credit gốc.
    void BuildAbout()
    {
        if (!startNavigation || !creditsOverlay) return;
        var nav = (RectTransform)startNavigation.transform;
        var quit = (RectTransform)nav.Find("QUIT GAME");
        var about = Instantiate((RectTransform)nav.Find("ARCHIVES"), nav);
        about.name = "ABOUT";
        about.SetSiblingIndex(quit.GetSiblingIndex());
        about.Find("Label").GetComponent<Text>().text = "ABOUT";
        about.Find("Detail").GetComponent<Text>().text = "GAME & TEAM";
        quit.GetComponent<MangaSlideIn>().ResetToTarget();
        about.anchoredPosition = quit.anchoredPosition;
        quit.anchoredPosition += Vector2.down * 86f;
        nav.anchoredPosition += Vector2.up * 86f;
        about.GetComponent<MangaSlideIn>().Init(Vector2.right * 260f, 0.36f);
        quit.GetComponent<MangaSlideIn>().Init(Vector2.right * 260f, 0.43f);
        aboutButton = about.GetComponent<Button>();

        BindButton(nav, "ABOUT", () => ShowAbout(true));

        // Giữ nguyên CanvasScaler của Main Menu (1920 x 1080). Toạ độ tính từ góc trên trái.
        var overlay = Instantiate(rootGroup.transform.Find("Background").GetComponent<RawImage>(), rootGroup.transform);
        overlay.name = "About Overlay";
        overlay.color = new Color(0.24f, 0.23f, 0.22f, 1f);
        overlay.raycastTarget = true;
        aboutOverlay = overlay.gameObject;
        aboutOverlayGroup = aboutOverlay.AddComponent<CanvasGroup>();
        aboutOverlay.SetActive(false);

        Font body = nav.Find("ARCHIVES/Label").GetComponent<Text>().font;
        Color panelBg = new Color32(18, 21, 23, 250);
        Color headerBg = new Color32(24, 28, 30, 255);
        Color sideBg = new Color32(12, 15, 17, 238);
        Color cardBg = new Color32(27, 31, 34, 224);
        Color cardBorder = new Color32(192, 138, 62, 62);
        Color ivory = new Color32(244, 237, 222, 255);
        Color bodyText = new Color32(222, 216, 202, 255);
        Color gold = new Color32(216, 170, 98, 255);
        Color goldSoft = new Color32(192, 138, 62, 135);
        Color muted = new Color32(160, 156, 144, 255);
        Color rule = new Color32(192, 138, 62, 76);

        RectTransform Area(Transform parent, string id, float x, float y, float w, float h)
        {
            var rect = new GameObject(id, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.up;
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(w, h);
            return rect;
        }

        Image Strip(Transform parent, float x, float y, float w, float h, Color color, string id = "Rule")
        {
            var image = Area(parent, id, x, y, w, h).gameObject.AddComponent<Image>();
            image.raycastTarget = false;
            image.color = color;
            return image;
        }

        HorizontalGradientGraphic GradientRect(Transform parent, string id, float x, float y, float w, float h,
            Color left, Color right, bool vertical = false)
        {
            var g = Area(parent, id, x, y, w, h).gameObject.AddComponent<HorizontalGradientGraphic>();
            g.raycastTarget = false;
            g.LeftColor = left;
            g.RightColor = right;
            g.Vertical = vertical;
            return g;
        }

        RectTransform Card(Transform parent, string id, float x, float y, float w, float h, Color fill, Color border, float accentW = 0f)
        {
            var rect = Area(parent, id, x, y, w, h);
            var bg = rect.gameObject.AddComponent<Image>();
            bg.color = fill;
            bg.raycastTarget = false;
            var ol = rect.gameObject.AddComponent<Outline>();
            ol.effectColor = border;
            ol.effectDistance = new Vector2(1f, -1f);
            if (accentW > 0f)
                Strip(rect, 0, 0, accentW, h, gold, "Accent");
            return rect;
        }

        Text Label(Transform parent, string value, float x, float y, float w, float h, int size,
            Color color, bool bold = false, TextAnchor align = TextAnchor.MiddleLeft, FontStyle? styleOverride = null)
        {
            var label = Area(parent, value, x, y, w, h).gameObject.AddComponent<Text>();
            label.font = body;
            label.text = value;
            label.raycastTarget = false;
            label.alignment = align;
            label.fontSize = size;
            label.fontStyle = styleOverride ?? (bold ? FontStyle.Bold : FontStyle.Normal);
            label.color = color;
            return label;
        }

        void CornerBracket(Transform parent, float x, float y, float dx, float dy)
        {
            const float arm = 22f, thick = 3f;
            float hx = dx > 0 ? x : x - arm;
            float hy = dy > 0 ? y : y - thick;
            float vx = dx > 0 ? x : x - thick;
            float vy = dy > 0 ? y : y - arm;
            Strip(parent, hx, hy, arm, thick, gold, "CornerH");
            Strip(parent, vx, vy, thick, arm, gold, "CornerV");
        }

        // Lớp tối chuyển sắc giúp hộp hồ sơ nổi bật trên nền menu.
        var scrim = new GameObject("Scrim", typeof(RectTransform)).AddComponent<HorizontalGradientGraphic>();
        scrim.transform.SetParent(overlay.transform, false);
        var scrimRt = scrim.rectTransform;
        scrimRt.anchorMin = Vector2.zero;
        scrimRt.anchorMax = Vector2.one;
        scrimRt.offsetMin = scrimRt.offsetMax = Vector2.zero;
        scrim.raycastTarget = false;
        scrim.Vertical = true;
        scrim.LeftColor = new Color(0.03f, 0.04f, 0.05f, 0.86f);
        scrim.RightColor = new Color(0.04f, 0.05f, 0.06f, 0.68f);

        const float PanelW = 1520f, PanelH = 860f, HeaderH = 154f, SideW = 396f;
        const float ContentX = 456f, ContentY = 156f, ContentW = 1004f, ContentH = 704f;

        // Đổ bóng mềm phía sau khung chính
        var shadow = Area(overlay.transform, "Panel Shadow", 0, 0, PanelW + 24f, PanelH + 24f);
        shadow.anchorMin = shadow.anchorMax = shadow.pivot = Vector2.one * 0.5f;
        shadow.anchoredPosition = new Vector2(0f, -10f);
        var shadowImg = shadow.gameObject.AddComponent<Image>();
        shadowImg.color = new Color(0f, 0f, 0f, 0.52f);
        shadowImg.raycastTarget = false;

        var panel = aboutPanel = Area(overlay.transform, "Archives", 0, 0, PanelW, PanelH);
        panel.anchorMin = panel.anchorMax = panel.pivot = Vector2.one * 0.5f;
        panel.gameObject.AddComponent<Image>().color = panelBg;
        var frame = panel.gameObject.AddComponent<Outline>();
        frame.effectColor = goldSoft;
        frame.effectDistance = new Vector2(1.5f, -1.5f);

        // Header
        Strip(panel, 0, 0, PanelW, HeaderH, headerBg, "HeaderBg");
        GradientRect(panel, "HeaderGlow", 0, 0, 960, HeaderH,
            new Color(0.753f, 0.541f, 0.243f, 0.14f), new Color(0.753f, 0.541f, 0.243f, 0f));
        Strip(panel, 0, 0, PanelW, 4, MangaStyle.Red, "TopBar");
        Strip(panel, 0, HeaderH, PanelW, 2, rule, "HeaderDivider");

        if (surveyAtlas)
        {
            Card(panel, "BadgeFrame", 40, 22, 92, 112, new Color32(15, 18, 20, 220), cardBorder);
            var badge = Area(panel, "Scout Regiment", 47, 26, 78, 104).gameObject.AddComponent<ScoutBadge>();
            badge.texture = surveyAtlas;
            badge.raycastTarget = false;
        }
        Label(panel, "SCOUT REGIMENT   ·   ARCHIVES", 156, 26, 860, 32, 19, gold, true);
        var title = Label(panel, "ATTACK ON TITAN: DIVERGENCE", 154, 56, 1040, 78, 56, ivory);
        title.font = MangaStyle.TitleFont;

        // Chỉ số trang bên phải Header
        Strip(panel, 1218, 72, 62, 2, rule);
        pageNumber = Label(panel, "01", 1296, 36, 74, 56, 44, gold, true, TextAnchor.MiddleRight);
        Label(panel, "/ 03", 1378, 46, 86, 44, 22, muted, true, TextAnchor.MiddleLeft);
        pageTag = Label(panel, "GAME OVERVIEW", 1218, 96, 246, 28, 15, muted, true, TextAnchor.MiddleRight);

        // 4 góc trang trí kiểu hồ sơ Trinh Sát
        CornerBracket(panel, 0, 0, 1, 1);
        CornerBracket(panel, PanelW, 0, -1, 1);
        CornerBracket(panel, 0, PanelH, 1, -1);
        CornerBracket(panel, PanelW, PanelH, -1, -1);

        // Sidebar
        var side = Strip(panel, 0, HeaderH + 2, SideW, PanelH - HeaderH - 2, sideBg, "Sidebar").rectTransform;
        Strip(panel, SideW, HeaderH + 2, 1.5f, PanelH - HeaderH - 2, rule, "SidebarDivider");
        Label(side, "MỤC LỤC HỒ SƠ", 38, 26, 320, 26, 15, muted, true);

        string[] sections = { "Giới thiệu", "Cốt truyện", "Thành viên", "BACK" };
        string[] captions = { "GAME OVERVIEW", "STORY ARCHIVE", "DEVELOPMENT TEAM" };
        for (int i = 0; i < archiveButtons.Length; i++)
        {
            int index = i;
            bool back = i == 3;
            RectTransform row;
            if (back)
            {
                Strip(side, 36, 536, 324, 1.5f, rule);
                row = Area(side, "BACK", 36, 560, 324, 68);
                var bg = row.gameObject.AddComponent<Image>();
                bg.color = new Color32(27, 31, 34, 210);
                var backBorder = row.gameObject.AddComponent<Outline>();
                backBorder.effectColor = cardBorder;
                backBorder.effectDistance = new Vector2(1f, -1f);
                var button = archiveButtons[i] = row.gameObject.AddComponent<Button>();
                button.targetGraphic = bg;
                button.transition = Selectable.Transition.None;

                var chevron = Label(row, "‹", 24, 6, 36, 54, 38, gold, true);
                var text = Label(row, "QUAY LẠI", 66, 8, 160, 52, 22, ivory, true);
                var escPill = Card(row, "EscBadge", 238, 17, 64, 34, new Color32(14, 17, 19, 230), cardBorder);
                Label(escPill, "ESC", 0, 0, 64, 34, 15, gold, true, TextAnchor.MiddleCenter);

                var visual = tabVisuals[i] = row.gameObject.AddComponent<ArchiveTabVisual>();
                visual.Configure(bg, backBorder, text, chevron, null,
                    new Color32(27, 31, 34, 210), new Color32(52, 40, 24, 235),
                    cardBorder, gold, ivory, Color.white, PlayHoverSound, true);

                button.onClick.AddListener(() => ShowAbout(false));
                Label(side, "↑ ↓  CHỌN MỤC   ·   ESC  ĐÓNG", 24, 648, 348, 28, 14, muted, true, TextAnchor.MiddleCenter);
            }
            else
            {
                row = Area(side, sections[i], 0, 68 + i * 116, SideW, 104);
                var bg = row.gameObject.AddComponent<Image>();
                bg.color = Color.clear;
                var button = archiveButtons[i] = row.gameObject.AddComponent<Button>();
                button.targetGraphic = bg;
                button.transition = Selectable.Transition.None;

                var active = GradientRect(row, "ActiveGlow", 0, 0, SideW, 104,
                    new Color(0.753f, 0.541f, 0.243f, 0.24f), new Color(0.753f, 0.541f, 0.243f, 0.02f));
                Strip(active.transform, 0, 0, 5, 104, gold, "ActiveBar");
                tabMarks[i] = active.gameObject;

                var num = Label(row, "0" + (i + 1), 38, 18, 48, 36, 20, gold, true);
                var text = Label(row, sections[i], 96, 14, 248, 44, 29, ivory, true);
                var sub = Label(row, captions[i], 98, 58, 246, 28, 15, muted, true);
                var chevron = Label(row, "›", 344, 22, 32, 56, 36, gold, true, TextAnchor.MiddleCenter);

                var visual = tabVisuals[i] = row.gameObject.AddComponent<ArchiveTabVisual>();
                visual.Configure(bg, null, text, chevron, new[] { num.rectTransform, text.rectTransform, sub.rectTransform },
                    Color.clear, new Color(0.753f, 0.541f, 0.243f, 0.11f),
                    Color.clear, gold, ivory, Color.white, PlayHoverSound, false);

                button.onClick.AddListener(() => SelectArchive(index));
                var page = Area(panel, sections[i], ContentX, ContentY, ContentW, ContentH);
                pages[i] = page.gameObject.AddComponent<CanvasGroup>();
            }
            archiveButtons[i].onClick.AddListener(PlayClickSound);
        }
        for (int i = 0; i < archiveButtons.Length; i++)
            archiveButtons[i].navigation = new Navigation
            {
                mode = Navigation.Mode.Explicit,
                selectOnUp = archiveButtons[(i + 3) % 4],
                selectOnDown = archiveButtons[(i + 1) % 4]
            };

        void PageHeader(Transform page, string eyebrow, string heading, string rightMeta = null)
        {
            Label(page, eyebrow, 0, 36, 700, 26, 16, gold, true);
            Label(page, heading, 0, 62, 740, 56, 40, ivory, true);
            if (!string.IsNullOrEmpty(rightMeta))
                Label(page, rightMeta, 580, 74, ContentW - 580, 34, 16, muted, true, TextAnchor.MiddleRight);
            Strip(page, 0, 124, 78, 3.5f, gold);
            Strip(page, 86, 125.5f, ContentW - 86, 1f, new Color32(192, 138, 62, 42));
        }

        // ==================== PAGE 1: GIỚI THIỆU ====================
        var overview = pages[0].transform;
        PageHeader(overview, "FILE 01   ·   GAME OVERVIEW", "GIỚI THIỆU GAME", "BUILD 0.1");

        var leadCard = Card(overview, "LeadCard", 0, 148, ContentW, 198, cardBg, cardBorder, 4f);
        Label(leadCard,
            "Attack on Titan: Divergence là trò chơi hành động góc nhìn thứ nhất, lấy cảm hứng từ thế giới Attack on Titan.\n\n" +
            "Sử dụng bộ cơ động ODM, chiến đấu với Titan và bảo vệ nhân loại qua các nhiệm vụ.",
            30, 22, ContentW - 56, 156, 26, bodyText, false, TextAnchor.UpperLeft).lineSpacing = 1.32f;

        // 3 thẻ nổi bật nhỏ gọn
        string[] highlights = { "◆   BỘ CƠ ĐỘNG ODM 3D", "◆   CHIẾN ĐẤU TITAN", "◆   NHIỆM VỤ CỐT TRUYỆN" };
        float pillW = (ContentW - 32f) / 3f;
        for (int i = 0; i < highlights.Length; i++)
        {
            var pill = Card(overview, "Highlight_" + i, i * (pillW + 16f), 366, pillW, 50,
                new Color32(22, 26, 28, 220), cardBorder);
            Label(pill, highlights[i], 14, 0, pillW - 28, 50, 16, gold, true, TextAnchor.MiddleCenter);
        }

        Label(overview, "THÔNG TIN DỰ ÁN", 0, 442, 400, 26, 15, muted, true);
        string[] fields = { "THỂ LOẠI", "GAME ENGINE", "CHẾ ĐỘ CHƠI", "PHIÊN BẢN" };
        string[] values = { "Action / FPS", "Unity", "Single-player", "Build 0.1" };
        const float specW = 490f, specH = 92f, specGapX = 24f, specGapY = 18f;
        for (int i = 0; i < fields.Length; i++)
        {
            float sx = (i % 2) * (specW + specGapX);
            float sy = 476f + (i / 2) * (specH + specGapY);
            var spec = Card(overview, "Spec_" + i, sx, sy, specW, specH, cardBg, cardBorder, 3f);
            Label(spec, fields[i], 24, 14, specW - 40, 26, 16, gold, true);
            Label(spec, values[i], 24, 42, specW - 40, 38, 28, ivory, true);
        }

        // ==================== PAGE 2: CỐT TRUYỆN ====================
        var storyPage = pages[1].transform;
        PageHeader(storyPage, "FILE 02   ·   STORY ARCHIVE", "CỐT TRUYỆN", "NĂM 850   ·   QUẬN TROST   ·   TƯỜNG ROSE");

        var storyCard = Card(storyPage, "StoryCard", 0, 148, ContentW, 356, cardBg, cardBorder);
        Label(storyCard,
            "Rung Chấn từng có thể đã dừng lại. Ít nhất, Eren đã từng thử — rồi thất bại, như bao vòng lặp trước đó.\n\n" +
            "Khi mọi thứ quay về ngày cổng thành quận Trost sụp đổ, những mảnh ký ức từ tương lai bỗng ùa về sớm hơn thường lệ. Giữa tiếng gầm của lũ Titan tràn vào phố, sức mạnh Titan trong cậu thức tỉnh trước khi định mệnh kịp an bài.",
            34, 30, ContentW - 68, 296, 27, bodyText, false, TextAnchor.UpperLeft).lineSpacing = 1.38f;

        // Trích dẫn điểm nhấn ở cuối trang cốt truyện
        var quoteCard = Area(storyPage, "QuoteCard", 0, 528, ContentW, 114);
        var quoteBg = quoteCard.gameObject.AddComponent<HorizontalGradientGraphic>();
        quoteBg.raycastTarget = false;
        quoteBg.LeftColor = new Color(0.753f, 0.541f, 0.243f, 0.16f);
        quoteBg.RightColor = new Color(0.11f, 0.13f, 0.14f, 0.72f);
        var quoteOutline = quoteCard.gameObject.AddComponent<Outline>();
        quoteOutline.effectColor = goldSoft;
        quoteOutline.effectDistance = new Vector2(1f, -1f);
        Strip(quoteCard, 0, 0, 5, 114, gold, "QuoteBar");
        Label(quoteCard, "“", 26, 8, 44, 60, 56, gold, true);
        Label(quoteCard, "Lần này, trận Trost sẽ rẽ sang một hướng khác.",
            74, 0, ContentW - 104, 114, 30, ivory, false, TextAnchor.MiddleLeft, FontStyle.BoldAndItalic);

        // ==================== PAGE 3: THÀNH VIÊN ====================
        var team = pages[2].transform;
        string displayTeam = string.IsNullOrWhiteSpace(teamName) ? "NHÓM PHÁT TRIỂN" : teamName.ToUpperInvariant();
        PageHeader(team, "FILE 03   ·   DEVELOPMENT TEAM", displayTeam);

        var countPill = Card(team, "MemberCount", ContentW - 210, 68, 210, 40,
            new Color32(28, 32, 35, 230), goldSoft);
        Label(countPill, members.Length.ToString("00") + "  THÀNH VIÊN", 0, 0, 210, 40, 16, gold, true, TextAnchor.MiddleCenter);

        int memberCount = members.Length;
        float rowH = memberCount > 4 ? Mathf.Clamp((510f - (memberCount - 1) * 14f) / memberCount, 76f, 102f) : 104f;
        float rowGap = memberCount > 4 ? 14f : 18f;
        for (int i = 0; i < memberCount; i++)
        {
            float y = 152f + i * (rowH + rowGap);
            var memberCard = Card(team, "Member_" + i, 0, y, ContentW, rowH, cardBg, cardBorder, 4f);

            var numBox = Card(memberCard, "IndexBox", 24, (rowH - 52f) * 0.5f, 52, 52,
                new Color32(18, 21, 23, 240), cardBorder);
            Label(numBox, (i + 1).ToString("00"), 0, 0, 52, 52, 22, gold, true, TextAnchor.MiddleCenter);

            bool hasRole = !string.IsNullOrWhiteSpace(members[i].role);
            if (hasRole)
            {
                Label(memberCard, members[i].fullName, 98, rowH * 0.5f - 36f, 560, 40, 31, ivory, true);
                Label(memberCard, members[i].role, 98, rowH * 0.5f + 4f, 560, 28, 18, muted, false);
            }
            else
            {
                Label(memberCard, members[i].fullName, 98, 0, 560, rowH, 32, ivory, true);
            }

            var idPill = Card(memberCard, "IdPill", ContentW - 274, (rowH - 52f) * 0.5f, 246, 52,
                new Color32(16, 19, 21, 235), cardBorder);
            Label(idPill, "MSSV", 18, 0, 74, 52, 16, gold, true);
            Strip(idPill, 88, 12, 1f, 28, rule);
            Label(idPill, members[i].studentId, 96, 0, 134, 52, 25, ivory, true, TextAnchor.MiddleRight);
        }
    }

    sealed class ArchiveTabVisual : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, ISelectHandler, IDeselectHandler
    {
        Image bg;
        Outline border;
        Text label;
        Text chevron;
        RectTransform[] slideTargets;
        Vector2[] origins;
        Color normalBg, hoverBg, normalBorder, hoverBorder, normalText, hoverText;
        System.Action onHover;
        bool isBack, hovered, selected, currentTab;
        float t;

        public void Configure(Image background, Outline outline, Text mainLabel, Text arrow, RectTransform[] targets,
            Color idleBg, Color activeBg, Color idleBorder, Color activeBorder, Color idleText, Color activeText,
            System.Action hoverCallback, bool backButton)
        {
            bg = background;
            border = outline;
            label = mainLabel;
            chevron = arrow;
            slideTargets = targets;
            normalBg = idleBg;
            hoverBg = activeBg;
            normalBorder = idleBorder;
            hoverBorder = activeBorder;
            normalText = idleText;
            hoverText = activeText;
            onHover = hoverCallback;
            isBack = backButton;
            if (slideTargets != null)
            {
                origins = new Vector2[slideTargets.Length];
                for (int i = 0; i < slideTargets.Length; i++) origins[i] = slideTargets[i].anchoredPosition;
            }
            Refresh();
        }

        public void SetCurrentTab(bool isCurrent)
        {
            currentTab = isCurrent;
            Refresh();
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            hovered = true;
            EventSystem.current?.SetSelectedGameObject(gameObject);
            onHover?.Invoke();
            Refresh();
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            hovered = false;
            Refresh();
        }

        public void OnSelect(BaseEventData eventData)
        {
            selected = true;
            Refresh();
        }

        public void OnDeselect(BaseEventData eventData)
        {
            selected = false;
            Refresh();
        }

        void Refresh()
        {
            bool lit = hovered || selected;
            if (bg != null)
                bg.color = isBack ? (lit ? hoverBg : normalBg) : (!currentTab && lit ? hoverBg : normalBg);
            if (border != null)
                border.effectColor = lit ? hoverBorder : normalBorder;
            if (label != null)
                label.color = (lit || currentTab) ? hoverText : normalText;
            if (chevron != null && !isBack)
                chevron.color = (currentTab || lit)
                    ? new Color32(216, 170, 98, (byte)(currentTab ? 255 : 155))
                    : new Color32(216, 170, 98, 0);
        }

        void Update()
        {
            if (slideTargets == null) return;
            float target = (hovered || selected || currentTab) ? 1f : 0f;
            t = Mathf.MoveTowards(t, target, Time.unscaledDeltaTime * 10f);
            float e = Mathf.SmoothStep(0f, 1f, t);
            for (int i = 0; i < slideTargets.Length; i++)
                slideTargets[i].anchoredPosition = origins[i] + new Vector2(6f * e, 0f);
        }
    }

    // UV theo viền huy hiệu trên áo (survey.png). Không cần sao chép hoặc bật Read/Write cho texture.
    sealed class ScoutBadge : RawImage
    {
        static readonly Vector2[] Edge = {
            new(169,112), new(199,112), new(196,92), new(222,112),
            new(408,112), new(431,92), new(423,112), new(453,112), new(453,408),
            new(380,444), new(410,480), new(352,461), new(311,481), new(261,456),
            new(212,481), new(238,443), new(169,408)
        };

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            var rect = GetPixelAdjustedRect();
            void Vertex(Vector2 pixel)
            {
                var uv = new Vector2(pixel.x / 512, 1 - pixel.y / 512);
                var pos = new Vector2(rect.x + (pixel.x - 168) * rect.width / 288,
                    rect.yMax - (pixel.y - 92) * rect.height / 390);
                mesh.AddVert(pos, color, uv);
            }
            Vertex(new Vector2(312, 290));
            foreach (var pixel in Edge) Vertex(pixel);
            for (int i = 0; i < Edge.Length; i++)
                mesh.AddTriangle(0, i + 1, (i + 1) % Edge.Length + 1);
        }
    }

    static readonly string[] ArchiveTags = { "GAME OVERVIEW", "STORY ARCHIVE", "DEVELOPMENT TEAM" };

    void SelectArchive(int index, bool animate = true)
    {
        EventSystem.current.SetSelectedGameObject(archiveButtons[index].gameObject);
        if (animate && activePage == index) return;
        if (pageFade != null) StopCoroutine(pageFade);
        activePage = index;
        pageNumber.text = (index + 1).ToString("00");
        if (pageTag != null) pageTag.text = ArchiveTags[index];
        for (int i = 0; i < pages.Length; i++)
        {
            pages[i].gameObject.SetActive(i == index);
            tabMarks[i].SetActive(i == index);
            if (tabVisuals[i] != null) tabVisuals[i].SetCurrentTab(i == index);
        }
        pageFade = StartCoroutine(RevealPage(pages[index], animate ? 0.2f : 0f));
    }

    IEnumerator RevealPage(CanvasGroup page, float duration)
    {
        var rect = (RectTransform)page.transform;
        for (float time = 0; time < duration; time += Time.unscaledDeltaTime)
        {
            float t = Mathf.SmoothStep(0, 1, time / duration);
            rect.anchoredPosition = new Vector2(456f + 22f * (1f - t), -156f);
            page.alpha = t;
            yield return null;
        }
        rect.anchoredPosition = new Vector2(456f, -156f);
        page.alpha = 1f;
    }

    IEnumerator RevealAbout()
    {
        const float duration = 0.22f;
        for (float time = 0; time < duration; time += Time.unscaledDeltaTime)
        {
            float t = Mathf.SmoothStep(0f, 1f, time / duration);
            if (aboutOverlayGroup != null) aboutOverlayGroup.alpha = t;
            if (aboutPanel != null) aboutPanel.localScale = Vector3.one * Mathf.Lerp(0.96f, 1f, t);
            yield return null;
        }
        if (aboutOverlayGroup != null) aboutOverlayGroup.alpha = 1f;
        if (aboutPanel != null) aboutPanel.localScale = Vector3.one;
    }

    void ShowAbout(bool show)
    {
        startNavigation.SetActive(!show);
        aboutOverlay.SetActive(show);
        if (aboutFade != null) { StopCoroutine(aboutFade); aboutFade = null; }
        if (show)
        {
            SelectArchive(0, false);
            aboutFade = StartCoroutine(RevealAbout());
        }
        else
        {
            MangaSfx.Back();
            EventSystem.current.SetSelectedGameObject(aboutButton.gameObject);
        }
    }

    void ShowCredits(bool show)
    {
        creditsOverlay.SetActive(show);
        EventSystem.current.SetSelectedGameObject(show ? creditsOverlay.transform.Find("Credits Card/CLOSE ARCHIVES")?.gameObject : firstButton.gameObject);
    }

    void ShowChapterMenu(bool show)
    {
        if (startNavigation != null)
        {
            startNavigation.SetActive(!show);
            if (chapterNavigation != null) chapterNavigation.SetActive(show);
        }
        else
        {
            startButton?.gameObject.SetActive(!show);
            firstButton?.gameObject.SetActive(show);
            secondButton?.gameObject.SetActive(show);
            backButton?.gameObject.SetActive(show);
        }
        EventSystem.current.SetSelectedGameObject(show ? firstButton?.gameObject : startButton?.gameObject);
    }

    void ShowSettings()
    {
        if (creditsOverlay != null) creditsOverlay.SetActive(false);
        var es = EventSystem.current;
        if (es != null) es.SetSelectedGameObject(null); // Enter/Space không được kích hoạt nút phía sau
        SettingsMenu.Open(() =>
        {
            if (es != null && startButton != null) es.SetSelectedGameObject(startButton.gameObject);
        });
    }

    void SetupMenuMusic()
    {
        // Resource clips are the portable source of truth. This lets a future
        // MP3/OGG playlist replace an unsupported container without editing the scene.
        var resourceTracks = Resources.LoadAll<AudioClip>("Audio/Music");
        if (resourceTracks != null && resourceTracks.Length > 0)
            menuPlaylist = resourceTracks;
        if (menuPlaylist == null || menuPlaylist.Length == 0) return;

        System.Array.Sort(menuPlaylist, (a, b) => string.CompareOrdinal(a.name, b.name));

        menuAudio = gameObject.AddComponent<AudioSource>();
        menuAudio.playOnAwake = false;
        menuAudio.loop = false;
        menuAudio.spatialBlend = 0f;
        menuAudio.ignoreListenerPause = true;
        RefreshMenuMusicVolume();
        menuPlaybackStarted = true;
        PlayNextMenuTrack();
    }

    void PlayNextMenuTrack()
    {
        if (menuPlaylist == null || menuPlaylist.Length == 0 || menuAudio == null) return;

        if (shuffleMenuPlaylist && menuPlaylist.Length > 1)
        {
            int next;
            do next = Random.Range(0, menuPlaylist.Length); while (next == menuTrackIndex);
            menuTrackIndex = next;
        }
        else
        {
            menuTrackIndex = (menuTrackIndex + 1) % menuPlaylist.Length;
        }

        menuAudio.clip = menuPlaylist[menuTrackIndex];
        menuAudio.Play();
    }

    void RefreshMenuMusicVolume()
    {
        if (menuAudio != null)
            menuAudio.volume = menuMusicBaseVolume * GameVolumeSettings.MusicVolume;
    }

    void Load(string sceneName) { SceneManager.LoadScene(sceneName); }

    void Quit()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    IEnumerator Intro()
    {
        rootGroup.alpha = 0f;
        float time = 0f;
        while (time < 0.55f)
        {
            time += Time.unscaledDeltaTime;
            rootGroup.alpha = Mathf.SmoothStep(0f, 1f, time / 0.55f);
            yield return null;
        }
        rootGroup.alpha = 1f;
        rootGroup.interactable = rootGroup.blocksRaycasts = true;
    }

    static void EnsureMenuCamera()
    {
        var camera = FindAnyObjectByType<Camera>();
        if (camera == null) camera = new GameObject("Menu Camera").AddComponent<Camera>();
        if (camera.GetComponent<AudioListener>() == null) camera.gameObject.AddComponent<AudioListener>();
        camera.enabled = true;
        camera.tag = "MainCamera";
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Ink;
        camera.cullingMask = ~0;
        camera.depth = -100f;
        camera.targetDisplay = 0;
    }

    static void EnsureEventSystem()
    {
        if (EventSystem.current != null) return;
        new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
    }
}
