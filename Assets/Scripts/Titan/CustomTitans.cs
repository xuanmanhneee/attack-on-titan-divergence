using UnityEngine;

// Add-on tuỳ chọn: Titan tự làm. Chế độ Original (mặc định) giữ y hệt game gốc;
// chế độ Titans thay pool quái thường bằng Roster dưới đây. Boss gọi qua TitanModels.Get nên không đổi.
public enum EnemyMode { Original, Titans }

public static class CustomTitans
{
    const string PrefKey = "aot.enemyMode";

    public static EnemyMode Mode
    {
        get => PlayerPrefs.GetInt(PrefKey, 0) == (int)EnemyMode.Titans ? EnemyMode.Titans : EnemyMode.Original;
        set
        {
            PlayerPrefs.SetInt(PrefKey, (int)value);
            PlayerPrefs.Save();
        }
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
