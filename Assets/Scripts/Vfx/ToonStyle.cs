using UnityEngine;

// Bật bộ lọc hoạt hình (shader Hidden/Trost/ToonOutline, chạy bằng Full Screen Pass trong PC_Renderer)
// cho scene có component này. Scene không có thì _ToonStrength = 0 nên hình giữ nguyên.
// Tắt được trong Cài đặt > Đồ họa.
[ExecuteAlways]
public class ToonStyle : MonoBehaviour
{
    [Range(0f, 1f)] public float strength = 1f;

    static readonly int StrengthId = Shader.PropertyToID("_ToonStrength");

    void OnEnable()
    {
        GameSettings.Changed += Apply;
        Apply();
    }

    void OnDisable()
    {
        GameSettings.Changed -= Apply;
        Shader.SetGlobalFloat(StrengthId, 0f);
    }

    void OnValidate()
    {
        if (isActiveAndEnabled) Apply();
    }

    void Apply()
    {
        // lúc đang sửa scene (không Play) thì luôn xem trước, không phụ thuộc cài đặt người chơi
        bool on = !Application.isPlaying || GameSettings.Toon;
        Shader.SetGlobalFloat(StrengthId, on ? strength : 0f);
    }
}
