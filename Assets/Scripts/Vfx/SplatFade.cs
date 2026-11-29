using UnityEngine;

// Vết máu in trên đất: giữ nguyên `hold` giây rồi mờ dần trong `fade` giây và tự huỷ.
public class SplatFade : MonoBehaviour
{
    static readonly int ColorId = Shader.PropertyToID("_Color");
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

    Renderer rend;
    MaterialPropertyBlock block;
    Color color;
    float hold, fade, age;

    public void Init(Color tint, float holdSeconds, float fadeSeconds)
    {
        color = tint;
        hold = holdSeconds;
        fade = Mathf.Max(0.1f, fadeSeconds);
        rend = GetComponent<Renderer>();
        block = new MaterialPropertyBlock();
        Apply(color.a);
    }

    void Apply(float alpha)
    {
        if (rend == null) return;
        var c = new Color(color.r, color.g, color.b, alpha);
        block.SetColor(ColorId, c);
        block.SetColor(BaseColorId, c);
        rend.SetPropertyBlock(block);
    }

    void Update()
    {
        age += Time.deltaTime;
        if (age <= hold) return;
        float k = (age - hold) / fade;
        if (k >= 1f) { Destroy(gameObject); return; }
        Apply(color.a * (1f - k));
    }
}
