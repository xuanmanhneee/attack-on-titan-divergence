using UnityEditor;

// Công tắc test cho add-on Titan tự làm. Chỉ đổi khi không ở Play mode (không đổi giữa trận).
public static class CustomTitansMenu
{
    const string Path = "Tools/Custom Titans/Titans mode (pilot test)";

    [MenuItem(Path)]
    static void Toggle()
    {
        CustomTitans.Mode = CustomTitans.Mode == EnemyMode.Titans ? EnemyMode.Original : EnemyMode.Titans;
        UnityEngine.Debug.Log("[CustomTitans] Chế độ quái: " + CustomTitans.Mode);
    }

    [MenuItem(Path, true)]
    static bool Validate()
    {
        Menu.SetChecked(Path, CustomTitans.Mode == EnemyMode.Titans);
        return !EditorApplication.isPlayingOrWillChangePlaymode;
    }
}
