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
    [SerializeField] Texture2D surveyAtlas;
    Button aboutButton;
    readonly Button[] archiveButtons = new Button[4];
    readonly GameObject[] tabMarks = new GameObject[3];
    readonly CanvasGroup[] pages = new CanvasGroup[3];
    Text pageNumber;
    int activePage;
    Coroutine pageFade;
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
        overlay.color = new Color(0.33f, 0.30f, 0.27f);
        overlay.raycastTarget = true;
        aboutOverlay = overlay.gameObject;
        aboutOverlay.SetActive(false);

        Font body = nav.Find("ARCHIVES/Label").GetComponent<Text>().font;
        Color ivory = new Color32(245, 237, 218, 255);
        Color gold = new Color32(220, 177, 104, 255);
        Color muted = new Color32(190, 178, 156, 255);
        Color rule = new Color32(182, 142, 84, 100);
        RectTransform Area(Transform parent, string id, float x, float y, float w, float h)
        {
            var rect = new GameObject(id, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.up;
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(w, h);
            return rect;
        }

        Image Strip(Transform parent, float x, float y, float w, float h, Color color)
        {
            var image = Area(parent, "Rule", x, y, w, h).gameObject.AddComponent<Image>();
            image.raycastTarget = false;
            image.color = color;
            return image;
        }

        Text Label(Transform parent, string value, float x, float y, float w, float h, int size,
            Color color, bool bold = false, TextAnchor align = TextAnchor.MiddleLeft)
        {
            var label = Area(parent, value, x, y, w, h).gameObject.AddComponent<Text>();
            label.font = body;
            label.text = value;
            label.raycastTarget = false;
            label.alignment = align;
            label.fontSize = size;
            label.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            label.color = color;
            return label;
        }

        var panel = Area(overlay.transform, "Archives", 0, 0, 1472, 816);
        panel.anchorMin = panel.anchorMax = panel.pivot = Vector2.one * 0.5f;
        panel.gameObject.AddComponent<Image>().color = new Color32(25, 22, 19, 255);
        var frame = panel.gameObject.AddComponent<Outline>();
        frame.effectColor = MangaStyle.Red;
        frame.effectDistance = new Vector2(1.5f, -1.5f);
        Strip(panel, 0, 0, 1472, 162, new Color32(34, 29, 23, 255));
        Strip(panel, 0, 0, 1472, 4, MangaStyle.Red);
        Strip(panel, 0, 162, 1472, 2, rule);
        if (surveyAtlas)
        {
            var badge = Area(panel, "Scout Regiment", 47, 27, 84, 112).gameObject.AddComponent<ScoutBadge>();
            badge.texture = surveyAtlas;
            badge.raycastTarget = false;
        }
        Label(panel, "SCOUT REGIMENT   /   ARCHIVES", 166, 28, 900, 34, 21, gold, true);
        var title = Label(panel, "ATTACK ON TITAN: DIVERGENCE", 164, 59, 1080, 85, 62, ivory);
        title.font = MangaStyle.TitleFont;
        Strip(panel, 1210, 82, 71, 2, rule);
        pageNumber = Label(panel, "01", 1304, 52, 60, 60, 39, gold, true);
        Label(panel, "/  03", 1366, 57, 80, 56, 24, muted);

        var side = Strip(panel, 0, 164, 390, 652, new Color32(15, 13, 12, 202)).rectTransform;
        side.name = "Sidebar";
        Strip(panel, 390, 164, 1.5f, 652, rule);
        string[] sections = { "Giới thiệu", "Cốt truyện", "Thành viên", "BACK" };
        string[] captions = { "GAME OVERVIEW", "STORY", "DEVELOPMENT TEAM" };
        for (int i = 0; i < archiveButtons.Length; i++)
        {
            int index = i;
            bool back = i == 3;
            var row = Area(side, sections[i], 0, back ? 536 : 46 + i * 120, 390, back ? 88 : 112);
            var bg = row.gameObject.AddComponent<Image>();
            var button = archiveButtons[i] = row.gameObject.AddComponent<Button>();
            button.targetGraphic = bg;
            var colors = button.colors;
            colors.normalColor = Color.clear;
            colors.highlightedColor = colors.selectedColor = new Color(0.76f, 0.59f, 0.35f, 0.065f);
            colors.pressedColor = new Color(1, 0.8f, 0.5f, 0.2f);
            colors.fadeDuration = 0.1f;
            button.colors = colors;
            if (back)
            {
                Strip(side, 40, 523, 308, 1.5f, rule);
                Label(row, "‹", 42, 10, 45, 62, 44, gold);
                Label(row, "BACK", 100, 12, 224, 64, 25, ivory, true);
                button.onClick.AddListener(() => ShowAbout(false));
            }
            else
            {
                var active = Strip(row, 0, 0, 390, 112, new Color32(150, 99, 38, 41));
                Strip(active.transform, 0, 0, 6, 112, gold);
                tabMarks[i] = active.gameObject;
                Label(row, "0" + (i + 1), 40, 21, 52, 42, 22, gold);
                Label(row, sections[i], 100, 17, 285, 48, 31, ivory, true);
                Label(row, captions[i], 101, 62, 283, 32, 18, muted, true);
                button.onClick.AddListener(() => SelectArchive(index));
                var page = Area(panel, sections[i], 462, 164, 938, 652);
                pages[i] = page.gameObject.AddComponent<CanvasGroup>();
            }
            button.onClick.AddListener(PlayClickSound);
        }
        for (int i = 0; i < archiveButtons.Length; i++)
            archiveButtons[i].navigation = new Navigation {
                mode = Navigation.Mode.Explicit,
                selectOnUp = archiveButtons[(i + 3) % 4],
                selectOnDown = archiveButtons[(i + 1) % 4]
            };

        for (int i = 0; i < 2; i++)
        {
            Label(pages[i].transform, i == 0 ? "GIỚI THIỆU GAME" : "CỐT TRUYỆN", 0, 46, 938, 68, 42, ivory, true);
            Strip(pages[i].transform, 0, 127, 84, 4, gold);
        }
        var overview = pages[0].transform;
        Label(overview, "Attack on Titan: Divergence là trò chơi hành động góc nhìn thứ nhất, lấy cảm hứng từ thế giới Attack on Titan.",
            0, 168, 938, 96, 30, MangaStyle.Ink, false, TextAnchor.UpperLeft).lineSpacing = 1.22f;
        Label(overview, "Sử dụng bộ cơ động ODM, chiến đấu với Titan và bảo vệ nhân loại qua các nhiệm vụ.",
            0, 273, 938, 96, 30, MangaStyle.Ink, false, TextAnchor.UpperLeft).lineSpacing = 1.22f;
        Strip(overview, 0, 389, 938, 1.5f, rule);
        string[] fields = { "Thể loại", "Game Engine", "Chế độ", "Phiên bản" };
        string[] values = { "Action / FPS", "Unity", "Single-player", "Build 0.1" };
        for (int i = 0; i < fields.Length; i++)
        {
            int x = i % 2 * 490, y = 420 + i / 2 * 100;
            Label(overview, fields[i], x, y, 440, 33, 23, gold);
            Label(overview, values[i], x, y + 33, 440, 44, 31, ivory, true);
        }

        Area(pages[1].transform, "Story Body", 0, 168, 938, 430);
        var team = pages[2].transform;
        Label(team, teamName.ToUpperInvariant(), 0, 48, 938, 78, 48, ivory, true, TextAnchor.MiddleCenter);
        Strip(team, 0, 89, 300, 2, rule);
        Strip(team, 638, 89, 300, 2, rule);
        for (int i = 0; i < members.Length; i++)
        {
            int y = 156 + i * 110;
            if (i > 0) Strip(team, 0, y, 938, 1.5f, rule);
            Label(team, (i + 1).ToString("00"), 4, y, 70, 110, 23, gold);
            Label(team, members[i].fullName, 82, y, 580, 110, 36, ivory, true);
            Label(team, "MSSV", 710, y, 92, 110, 19, gold, true);
            Label(team, members[i].studentId, 761, y, 173, 110, 31, ivory, false, TextAnchor.MiddleRight);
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

    void SelectArchive(int index, bool animate = true)
    {
        EventSystem.current.SetSelectedGameObject(archiveButtons[index].gameObject);
        if (animate && activePage == index) return;
        if (pageFade != null) StopCoroutine(pageFade);
        activePage = index;
        pageNumber.text = (index + 1).ToString("00");
        for (int i = 0; i < pages.Length; i++)
        {
            pages[i].gameObject.SetActive(i == index);
            tabMarks[i].SetActive(i == index);
        }
        pageFade = StartCoroutine(RevealPage(pages[index], animate ? 0.18f : 0f));
    }

    IEnumerator RevealPage(CanvasGroup page, float duration)
    {
        var rect = (RectTransform)page.transform;
        for (float time = 0; time < duration; time += Time.unscaledDeltaTime)
        {
            float t = Mathf.SmoothStep(0, 1, time / duration);
            rect.anchoredPosition = new Vector2(462 + 18 * (1 - t), -164);
            page.alpha = t;
            yield return null;
        }
        rect.anchoredPosition = new Vector2(462, -164);
        page.alpha = 1;
    }

    void ShowAbout(bool show)
    {
        startNavigation.SetActive(!show);
        aboutOverlay.SetActive(show);
        if (show) SelectArchive(0, false);
        else EventSystem.current.SetSelectedGameObject(aboutButton.gameObject);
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
