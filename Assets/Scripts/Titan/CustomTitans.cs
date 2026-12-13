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
            spawnWeight = 1,
            motionPath = "Titans/Custom/Motion", // dùng chung được cho Heavy, Abnormal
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
