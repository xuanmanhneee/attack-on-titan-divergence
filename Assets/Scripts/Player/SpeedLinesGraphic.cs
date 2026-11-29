using UnityEngine;
using UnityEngine.UI;

// Vẽ các vệt hướng tâm quanh viền màn hình, chừa trống phần giữa để vẫn ngắm được.
[RequireComponent(typeof(CanvasRenderer))]
public class SpeedLinesGraphic : MaskableGraphic
{
    public Texture texture;
    public int count = 50;
    public float inner = 0.65f;   // vùng trống ở giữa (tỉ lệ nửa đường chéo màn hình)
    public int seed;
    public float widthScale = 1f;

    public override Texture mainTexture { get { return texture != null ? texture : s_WhiteTexture; } }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        Rect r = GetPixelAdjustedRect();
        Vector2 center = r.center;
        float radius = 0.5f * Mathf.Sqrt(r.width * r.width + r.height * r.height);
        var rng = new System.Random(seed * 7919);
        Color32 solid = color;
        Color32 clear = new Color(color.r, color.g, color.b, 0f);

        for (int i = 0; i < count; i++)
        {
            float angle = (i + (float)rng.NextDouble()) / count * Mathf.PI * 2f;
            var dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            var normal = new Vector2(-dir.y, dir.x);
            float from = radius * (inner + (float)rng.NextDouble() * 0.22f);
            float to = radius * 1.12f;
            float width = radius * (0.008f + (float)rng.NextDouble() * 0.02f) * widthScale;

            int v = vh.currentVertCount;
            vh.AddVert(center + dir * from - normal * width * 0.15f, clear, new Vector2(0f, 0f));
            vh.AddVert(center + dir * from + normal * width * 0.15f, clear, new Vector2(1f, 0f));
            vh.AddVert(center + dir * to + normal * width, solid, new Vector2(1f, 1f));
            vh.AddVert(center + dir * to - normal * width, solid, new Vector2(0f, 1f));
            vh.AddTriangle(v, v + 1, v + 2);
            vh.AddTriangle(v + 2, v + 3, v);
        }
    }
}
