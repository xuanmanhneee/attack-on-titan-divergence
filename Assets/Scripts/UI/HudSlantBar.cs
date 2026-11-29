using UnityEngine;
using UnityEngine.UI;

/// <summary>Phần đầy của thanh vát nghiêng trên HUD. Rút ngắn theo Amount mà vẫn giữ hai đầu vát.</summary>
[RequireComponent(typeof(CanvasRenderer))]
public class HudSlantBar : MaskableGraphic
{
    [SerializeField, Range(0f, 1f)] float amount = 1f;
    [SerializeField] float slant = 7f; // đầu trên lệch sang phải so với đầu dưới

    public float Amount
    {
        get { return amount; }
        set
        {
            value = Mathf.Clamp01(value);
            if (Mathf.Approximately(value, amount)) return;
            amount = value;
            SetVerticesDirty();
        }
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        if (amount <= 0f) return;
        Rect r = GetPixelAdjustedRect();
        float w = (r.width - slant) * amount;
        vh.AddVert(new Vector3(r.xMin, r.yMin), color, Vector2.zero);
        vh.AddVert(new Vector3(r.xMin + slant, r.yMax), color, Vector2.up);
        vh.AddVert(new Vector3(r.xMin + slant + w, r.yMax), color, Vector2.one);
        vh.AddVert(new Vector3(r.xMin + w, r.yMin), color, Vector2.right);
        vh.AddTriangle(0, 1, 2);
        vh.AddTriangle(2, 3, 0);
    }
}
