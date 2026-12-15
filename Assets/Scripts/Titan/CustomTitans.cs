using UnityEngine;
using UnityEngine.SceneManagement;

// Add-on tuỳ chọn: Titan tự làm. Chế độ Original (mặc định) giữ y hệt game gốc;
// chế độ Titans thay pool quái thường bằng Roster dưới đây. Boss gọi qua TitanModels.Get nên không đổi.
public enum EnemyMode { Original, Titans }

public static class CustomTitans
{
    // Chế độ của nhiệm vụ đang chơi: chốt lúc tải scene, nên đổi trong Cài đặt giữa trận chỉ có tác dụng từ nhiệm vụ mới.
    public static EnemyMode Mode { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Boot()
    {
        SceneManager.sceneLoaded -= Latch;
        SceneManager.sceneLoaded += Latch;
    }

    static void Latch(Scene scene, LoadSceneMode load)
    {
        if (load == LoadSceneMode.Additive) return;
        GameSettings.Load();
        Mode = (EnemyMode)GameSettings.EnemyModeIndex;
    }

    public static readonly TitanModelDef[] Roster =
    {
        new TitanModelDef
        {
            name = "BasicTitan",
            // Prefab bọc FBX: Animator phải ở child có localPosition = 0, nếu không HumanPoseHandler
            // cộng offset căn giữa của TitanBuilder hai lần (thân lệch khỏi gáy/collider).
            modelPath = "Titans/Custom/Basic/BasicTitanRig",
            napeHeight = 0.846f,
            napeBack = 1f,
            healthMultiplier = 1f,
            heightMultiplier = 1f,
            spawnWeight = 3,
            motionPath = "Titans/Custom/Motion", // dùng chung được cho Heavy, Abnormal
        },
        new TitanModelDef
        {
            name = "HeavyTitan",
            modelPath = "Titans/Custom/Heavy/HeavyTitanRig",
            napeHeight = 0.885f,
            napeBack = 1.15f,
            healthMultiplier = 1.35f,
            spawnWeight = 1,
            motionPath = "Titans/Custom/Motion",
            style = new TitanStyle
            {
                heavy = true, height = 15f,
                runMin = 10.5f, runMax = 12f, // vẫn hơn chạy bộ của người (9 m/s)
                walkSpeed = 1.4f, turnSpeed = 70f, acceleration = 6f,
                // C: ở chiều cao 15 m, một chu kỳ hai bước đi 8,4 m hoặc đuổi 15,6 m.
                walkStride = 5.6f, runStride = 10.4f, runCap = 0.2f,
                hunch = 0f, idleSpeed = 0.35f, blendIn = 0.25f,
                lunge = false,
                upright = 14f,
                finisherDepth = 0.16f,
                windup = 1.3f, recover = 1.05f, cooldown = 1.1f,
                moveRadius = 1.3f,
                stepShake = 0.32f,
                pelvis = new TitanCapsule(new Vector3(0f, 0.05f, 0.85f), 2.1f, 0.95f),
                chest = new TitanCapsule(new Vector3(0f, 0.15f, 0.37f), 2.8f, 1.3f),
                shoulders = new TitanCapsule(new Vector3(0f, 0.25f, 0.52f), 2.6f, 1.2f),
                head = new TitanCapsule(new Vector3(0f, 0.42f, 0f), 1.6f, 0.68f),
                thighHeight = 2.2f, thighRadius = 0.5f, shinHeight = 2.45f, shinRadius = 0.33f,
            },
        },
    };

    // Pool để spawn quái thường. Không tải được model nào của add-on thì dùng lại pool gốc.
    public static TitanModelDef[] SpawnPool(TitanModelDef[] originals)
    {
        if (Mode != EnemyMode.Titans) return originals;
        foreach (var d in Roster)
            if (Resources.Load<GameObject>(d.modelPath) != null) return Roster;
        return originals;
    }
}
