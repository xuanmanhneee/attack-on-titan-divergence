using System;
using System.Collections.Generic;
using UnityEngine;

// Toàn bộ cài đặt của người chơi (lưu bằng PlayerPrefs).
// Giao diện chỉnh các biến public rồi gọi Commit(); các hệ thống khác lắng nghe sự kiện Changed
// (hoặc đọc thẳng giá trị) để áp dụng.
public static class GameSettings
{
    public static event Action Changed;

    // ---------- Điều khiển ----------
    public static float MouseSens = 1f;     // hệ số nhân với độ nhạy gốc của ODMController
    public static bool InvertY = false;
    public static float Fov = 75f;
    public static bool SlowMo = true;       // làm chậm thời gian khi ở trên không
    public static bool Finisher = true;     // cảnh kết liễu cinematic khi hạ titan cuối
    public static int CombatMode = 0;       // 0 = thủ công (tự đu, tự ngắm, bấm F chém), 1 = tự động (đủ gần gáy titan thì tự chém)
    public static readonly string[] CombatModeOptions = { "Thủ công (khó)", "Tự động (dễ)" };
    public static bool SpeedLines = true;   // vệt tốc độ ở viền màn hình khi bay nhanh
    // Mặc định TẮT cả bốn: ODM của codex được chỉnh theo kiểu thủ công (móc đúng chỗ ngắm, tự nhả/thu dây do người chơi)
    public static bool SmartAim = false;    // ngắm hỗ trợ
    public static bool AutoReel = false;    // tự thu dây nhẹ khi nhìn về phía móc
    public static bool AutoRelease = false; // tự nhả dây khi vượt điểm neo
    public static bool AnchorLift = false;  // nâng điểm neo lên mái nhà
    public static bool WatchPrologue = true;      // cutscene vào game: có / không
    public static int TitanCutscene = 2;          // cutscene hoá titan: 0 = luôn xem, 1 = không xem, 2 = chỉ lần biến hình đầu mỗi trận
    public static readonly string[] TitanCutsceneOptions = { "Luôn xem", "Không xem", "Chỉ lần đầu mỗi trận" };

    // ---------- Âm thanh ----------
    // Dùng chung với menu codex (GameVolumeSettings) để một thanh âm lượng duy nhất cho cả game
    public static float Master { get { return GameVolumeSettings.MasterVolume; } set { GameVolumeSettings.MasterVolume = value; } }
    public static float Music { get { return GameVolumeSettings.MusicVolume; } set { GameVolumeSettings.MusicVolume = value; } }
    public static float Sfx { get { return GameVolumeSettings.SfxVolume; } set { GameVolumeSettings.SfxVolume = value; } }

    // ---------- Đồ họa ----------
    public static int Quality = -1;         // -1 = giữ nguyên mức hiện tại của dự án
    public static bool Fullscreen = true;
    public static int ResW, ResH;           // 0 = giữ nguyên độ phân giải hiện tại
    public static bool VSync = true;
    public static bool Toon = true;         // đồ họa kiểu hoạt hình (viền nét, mảng sáng tối)
    public static bool ScreenShake = true;  // rung màn hình khi là titan (chạy, tiếp đất)
    public static int EnemyModeIndex = 0;   // khớp enum EnemyMode: 0 = Original, 1 = Titans (áp dụng khi bắt đầu nhiệm vụ)
    public static readonly string[] EnemyModeOptions = { "Original", "Titans" };
    public static int FpsLimit = 0;         // 0 = không giới hạn
    public static readonly int[] FpsOptions = { 0, 30, 60, 90, 120, 144, 240 };

    // ---------- Phím tắt ----------
    // Code game luôn hỏi theo phím MẶC ĐỊNH (DefaultKeys); GameInput đổi sang phím người chơi đã gán.
    public static readonly string[] ActionLabels =
    {
        "Bắn móc trái", "Bắn móc phải", "Thu dây mạnh", "Gas / lướt", "Chém", "Làm chậm thời gian", "Mở bản đồ"
    };
    public static readonly KeyCode[] DefaultKeys =
    {
        KeyCode.Q, KeyCode.E, KeyCode.Space, KeyCode.LeftShift, KeyCode.F, KeyCode.T, KeyCode.M
    };
    static readonly KeyCode[] keys = (KeyCode[])DefaultKeys.Clone();

    public static KeyCode KeyOf(int action) { return keys[action]; }

    public static KeyCode Remap(KeyCode defaultKey)
    {
        for (int i = 0; i < DefaultKeys.Length; i++)
            if (DefaultKeys[i] == defaultKey) return keys[i];
        return defaultKey;
    }

    // Gán phím mới cho một hành động. Phím đã có hành động khác dùng thì hai hành động đổi chỗ cho nhau.
    public static void Rebind(int action, KeyCode newKey)
    {
        for (int j = 0; j < keys.Length; j++)
            if (j != action && keys[j] == newKey) keys[j] = keys[action];
        keys[action] = newKey;
        Commit();
    }

    // ---------- Lưu / tải ----------
    const string P = "aot.";
    static bool loaded;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Boot()
    {
        Load();
        ApplySystem();
        if (ResW > 0) ApplyScreen();
    }

    public static void Load()
    {
        if (loaded) return;
        loaded = true;

        MouseSens = PlayerPrefs.GetFloat(P + "sens", MouseSens);
        InvertY = PlayerPrefs.GetInt(P + "invertY", InvertY ? 1 : 0) == 1;
        Fov = PlayerPrefs.GetFloat(P + "fov", Fov);
        SlowMo = PlayerPrefs.GetInt(P + "slowmo", SlowMo ? 1 : 0) == 1;
        Finisher = PlayerPrefs.GetInt(P + "finisher", Finisher ? 1 : 0) == 1;
        CombatMode = Mathf.Clamp(PlayerPrefs.GetInt(P + "combatMode", CombatMode), 0, 1);
        SpeedLines = PlayerPrefs.GetInt(P + "speedLines", SpeedLines ? 1 : 0) == 1;
        SmartAim = PlayerPrefs.GetInt(P + "smartAim", SmartAim ? 1 : 0) == 1;
        AutoReel = PlayerPrefs.GetInt(P + "autoReel", AutoReel ? 1 : 0) == 1;
        AutoRelease = PlayerPrefs.GetInt(P + "autoRelease", AutoRelease ? 1 : 0) == 1;
        AnchorLift = PlayerPrefs.GetInt(P + "anchorLift", AnchorLift ? 1 : 0) == 1;
        WatchPrologue = PlayerPrefs.GetInt(P + "watchPrologue", WatchPrologue ? 1 : 0) == 1;
        TitanCutscene = Mathf.Clamp(PlayerPrefs.GetInt(P + "titanCutscene", TitanCutscene), 0, 2);

        // Bản cũ lưu mặc định BẬT cho 4 trợ giúp ODM; ODM của codex chạy thủ công nên đưa về TẮT một lần.
        if (PlayerPrefs.GetInt(P + "ver", 1) < 2)
        {
            SmartAim = AutoReel = AutoRelease = AnchorLift = false;
            PlayerPrefs.SetInt(P + "ver", 2);
        }

        Quality = PlayerPrefs.GetInt(P + "quality", QualitySettings.GetQualityLevel());
        Fullscreen = PlayerPrefs.GetInt(P + "fullscreen", Fullscreen ? 1 : 0) == 1;
        ResW = PlayerPrefs.GetInt(P + "resW", 0);
        ResH = PlayerPrefs.GetInt(P + "resH", 0);
        VSync = PlayerPrefs.GetInt(P + "vsync", VSync ? 1 : 0) == 1;
        Toon = PlayerPrefs.GetInt(P + "toon", Toon ? 1 : 0) == 1;
        FpsLimit = PlayerPrefs.GetInt(P + "fps", 0);
        EnemyModeIndex = Mathf.Clamp(PlayerPrefs.GetInt(P + "enemyMode", 0), 0, EnemyModeOptions.Length - 1);
        ScreenShake = PlayerPrefs.GetInt(P + "screenShake", ScreenShake ? 1 : 0) == 1;

        for (int i = 0; i < keys.Length; i++)
            keys[i] = (KeyCode)PlayerPrefs.GetInt(P + "k2_" + i, (int)DefaultKeys[i]);
    }

    public static void Save()
    {
        PlayerPrefs.SetFloat(P + "sens", MouseSens);
        PlayerPrefs.SetInt(P + "invertY", InvertY ? 1 : 0);
        PlayerPrefs.SetFloat(P + "fov", Fov);
        PlayerPrefs.SetInt(P + "slowmo", SlowMo ? 1 : 0);
        PlayerPrefs.SetInt(P + "finisher", Finisher ? 1 : 0);
        PlayerPrefs.SetInt(P + "combatMode", CombatMode);
        PlayerPrefs.SetInt(P + "speedLines", SpeedLines ? 1 : 0);
        PlayerPrefs.SetInt(P + "smartAim", SmartAim ? 1 : 0);
        PlayerPrefs.SetInt(P + "autoReel", AutoReel ? 1 : 0);
        PlayerPrefs.SetInt(P + "autoRelease", AutoRelease ? 1 : 0);
        PlayerPrefs.SetInt(P + "anchorLift", AnchorLift ? 1 : 0);
        PlayerPrefs.SetInt(P + "watchPrologue", WatchPrologue ? 1 : 0);
        PlayerPrefs.SetInt(P + "titanCutscene", TitanCutscene);

        PlayerPrefs.SetInt(P + "quality", Quality);
        PlayerPrefs.SetInt(P + "fullscreen", Fullscreen ? 1 : 0);
        PlayerPrefs.SetInt(P + "resW", ResW);
        PlayerPrefs.SetInt(P + "resH", ResH);
        PlayerPrefs.SetInt(P + "vsync", VSync ? 1 : 0);
        PlayerPrefs.SetInt(P + "toon", Toon ? 1 : 0);
        PlayerPrefs.SetInt(P + "fps", FpsLimit);
        PlayerPrefs.SetInt(P + "enemyMode", EnemyModeIndex);
        PlayerPrefs.SetInt(P + "screenShake", ScreenShake ? 1 : 0);

        for (int i = 0; i < keys.Length; i++) PlayerPrefs.SetInt(P + "k2_" + i, (int)keys[i]);
        PlayerPrefs.Save();
    }

    // Áp dụng giá trị hiện tại và báo cho các hệ thống khác. screen = true khi đổi toàn màn hình / độ phân giải.
    public static void Commit(bool screen = false)
    {
        ApplySystem();
        if (screen) ApplyScreen();
        if (Changed != null) Changed();
    }

    public static void ApplySystem()
    {
        AudioListener.volume = Mathf.Clamp01(Master);
        if (Quality >= 0 && Quality < QualitySettings.names.Length && Quality != QualitySettings.GetQualityLevel())
            QualitySettings.SetQualityLevel(Quality, true);
        QualitySettings.vSyncCount = VSync ? 1 : 0;
        Application.targetFrameRate = FpsLimit > 0 ? FpsLimit : -1;
    }

    public static void ApplyScreen()
    {
        FullScreenMode mode = Fullscreen ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed;
        int w = ResW > 0 ? ResW : Screen.width;
        int h = ResH > 0 ? ResH : Screen.height;
        Screen.SetResolution(w, h, mode);
    }

    // ---------- Độ phân giải ----------
    static List<Vector2Int> resList;

    public static List<Vector2Int> Resolutions()
    {
        if (resList != null) return resList;
        resList = new List<Vector2Int>();
        foreach (var r in Screen.resolutions)
        {
            if (r.width < 800) continue;
            var v = new Vector2Int(r.width, r.height);
            if (!resList.Contains(v)) resList.Add(v);
        }
        if (resList.Count == 0) resList.Add(new Vector2Int(Screen.width, Screen.height));
        return resList;
    }

    public static int ResolutionIndex()
    {
        var list = Resolutions();
        int w = ResW > 0 ? ResW : Screen.width;
        int h = ResH > 0 ? ResH : Screen.height;
        for (int i = 0; i < list.Count; i++)
            if (list[i].x == w && list[i].y == h) return i;
        return list.Count - 1;
    }

    // ---------- Mặc định ----------
    // 0 = Điều khiển, 1 = Âm thanh, 2 = Đồ họa, 3 = Phím tắt
    public static void ResetSection(int section)
    {
        switch (section)
        {
            case 0:
                MouseSens = 1f; InvertY = false; Fov = 75f; SlowMo = true; Finisher = true; SpeedLines = true;
                SmartAim = false; AutoReel = false; AutoRelease = false; AnchorLift = false;
                WatchPrologue = true; TitanCutscene = 2; CombatMode = 0;
                Commit();
                break;
            case 1:
                Master = 1f; Music = 0.75f; Sfx = 1f;
                Commit();
                break;
            case 2:
                Fullscreen = true; VSync = true; Toon = true; ScreenShake = true; FpsLimit = 0; ResW = 0; ResH = 0; EnemyModeIndex = 0;
                Commit(true);
                break;
            case 3:
                for (int i = 0; i < keys.Length; i++) keys[i] = DefaultKeys[i];
                Commit();
                break;
        }
    }

    // ---------- Tên phím hiển thị ----------
    public static string KeyName(KeyCode k)
    {
        switch (k)
        {
            case KeyCode.Space: return "Space";
            case KeyCode.LeftShift: return "Shift trái";
            case KeyCode.RightShift: return "Shift phải";
            case KeyCode.LeftControl: return "Ctrl trái";
            case KeyCode.RightControl: return "Ctrl phải";
            case KeyCode.LeftAlt: return "Alt trái";
            case KeyCode.Tab: return "Tab";
            case KeyCode.UpArrow: return "Mũi tên lên";
            case KeyCode.DownArrow: return "Mũi tên xuống";
            case KeyCode.LeftArrow: return "Mũi tên trái";
            case KeyCode.RightArrow: return "Mũi tên phải";
            default: return k.ToString();
        }
    }
}
