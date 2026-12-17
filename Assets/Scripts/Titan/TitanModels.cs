using System.Collections.Generic;
using UnityEngine;

[System.Serializable]
public struct TitanCapsule
{
    public Vector3 offset;          // so với xương, đơn vị Titan cao 10
    public float height, radius;
    public TitanCapsule(Vector3 offset, float height, float radius) { this.offset = offset; this.height = height; this.radius = radius; }
}

// Khác biệt giữa các loại Titan add-on (dùng chung AI, clip và đòn đánh). Mặc định = Basic đã duyệt.
// Đơn vị dài trong hoạt ảnh và collider tính theo Titan cao 10.
[System.Serializable]
public class TitanStyle
{
    public bool heavy;                      // áp sát, bắt lại mục tiêu khi thu đòn và va chạm đất của Heavy
    public float height;                    // > 0: chiều cao thiết kế (m), bỏ qua chiều cao mission chọn
    public float runMin = 15f, runMax = 20f; // m/s
    public float walkSpeed = 1.6f, turnSpeed = 100f;
    public float acceleration;              // m/s², 0 = đạt tốc độ ngay
    public float walkStride = 4.76f;        // quãng đường một chu kỳ (2 bước) khi đi
    public float runStride = 28.3f;         // ... khi trộn Jog tới mức runCap
    public float runCap = 1f;               // tỷ lệ Jog tối đa
    public float hunch = 0.6f;              // tỷ lệ dáng khom trong bước đi
    public float idleSpeed = 0.45f, blendIn = 0.18f;
    public bool lunge = true;
    public float upright;                   // độ dựng thẳng lưng so với clip khom
    public float finisherDepth = 0.08f;     // da lưng cách điểm gáy bao xa (tỷ lệ chiều cao), cho cảnh kết liễu
    public float windup = 1f, recover = 1f, cooldown = 1f; // nhân vào thông số đòn chung
    public float moveRadius = 1.05f;        // bán kính né vật cản
    public float stepShake;                 // > 0: bước chân tung bụi và rung camera
    public TitanCapsule pelvis = new TitanCapsule(new Vector3(0f, 0.05f, 0.39f), 1.6f, 0.57f);
    public TitanCapsule chest = new TitanCapsule(new Vector3(0f, 0.25f, 0.25f), 1.9f, 0.61f);
    public TitanCapsule shoulders = new TitanCapsule(new Vector3(0f, 0.31f, 0.43f), 1.65f, 0.67f);
    public TitanCapsule head = new TitanCapsule(new Vector3(0f, 0.42f, 0f), 1.54f, 0.63f);
    public float thighHeight = 2.1f, thighRadius = 0.36f, shinHeight = 2.48f, shinRadius = 0.26f;
}

// Danh sách ngoại hình Titan. Titan vô tri có thể dùng proceduralStyle để dựng
// trực tiếp bằng mesh nhẹ; Titan đặc biệt dùng FBX trong Resources chỉ khi được
// gọi riêng cho boss/biến hình, không nằm trong pool quái thường.
// modelPath là đường dẫn trong Resources, KHÔNG có đuôi file.
// Nếu titan đi lùi hoặc gáy (chấm đỏ) nằm ở phía trước mặt thì đổi yawOffset thành 180.
[System.Serializable]
public class TitanModelDef
{
    public string name;
    public string modelPath;
    public string proceduralStyle;       // Titan vô tri dựng từ mesh nhẹ ngay trong Unity
    public string bodyTex, faceTex, hairTex, weaponTex; // đường dẫn texture trong Resources (có thể để trống)
    public float yawOffset = 0f;       // xoay model cho đúng hướng mặt (độ)
    public float napeHeight = 0.85f;   // độ cao gáy so với chiều cao titan (0..1)
    public float napeBack = 0.55f;     // gáy lùi ra sau lưng bao nhiêu (đơn vị, titan cao 10)
    public float fixedHeight = 0f;     // > 0: chiều cao thật của model (mét) khi đo bằng bake mesh bị sai (rig scale 100 / xoay -90)
    public float healthMultiplier = 1f;
    public float heightMultiplier = 1f;
    public int spawnWeight = 1;
    public string motionPath;          // thư mục clip Humanoid cho TitanMotion; trống = hoạt ảnh cũ
    public TitanStyle style = new TitanStyle(); // chỉ dùng cho Titan add-on

    // Dạng titan của người chơi (TitanForm): vị trí mắt so với xương Head, tính theo đơn vị model chưa scale
    // (+Y lên, +Z trước mặt). Các renderer có tên chứa chuỗi trong hideInFirstPerson chỉ đổ bóng,
    // không vẽ ra camera người chơi (tóc/mắt/răng che tầm nhìn).
    public Vector3 eyeFromHead;
    public string[] hideInFirstPerson;
}

public static class TitanModels
{
    public static readonly TitanModelDef[] All =
    {
        new TitanModelDef
        {
            name = "MeshyGluttonousTitan",
            modelPath = "Titans/MeshyGluttonousTitan",
            napeHeight = 0.69f,
            napeBack = 0.85f,
            healthMultiplier = 1.2f,
            heightMultiplier = 1f,
            spawnWeight = 1,
        },
        // Titan Tiến Công (rig Mixamo + clip Punching): chỉ dùng cho dạng titan của người chơi (TitanForm),
        // không sinh làm quái.
        new TitanModelDef
        {
            name = "AttackTitan",
            modelPath = "Titans/AttackTitanRigged/AttackTitan_Punching",
            bodyTex = "Titans/RealisticTitan/Body_color",
            napeHeight = 0.89f,
            napeBack = 0.6f,
            spawnWeight = 0,
            eyeFromHead = new Vector3(0f, 1f, 3f), // trong đầu, ngang gò má: nắm đấm vươn ra giữa khung hình
            hideInFirstPerson = new[] { "Hair", "Eyes", "Teeth" },
        },
    };

    static readonly TitanModelDef[] spawnPool = BuildSpawnPool();
    static readonly Dictionary<string, bool> available = new Dictionary<string, bool>();

    static TitanModelDef[] BuildSpawnPool()
    {
        var pool = new List<TitanModelDef>(All);
        pool.AddRange(CustomTitans.Roster);
        return pool.ToArray();
    }

    static bool IsAvailable(TitanModelDef d)
    {
        if (!string.IsNullOrEmpty(d.proceduralStyle)) return true;
        if (!available.TryGetValue(d.modelPath, out bool ok))
        {
            ok = Resources.Load<GameObject>(d.modelPath) != null;
            available[d.modelPath] = ok;
            if (!ok) Debug.LogWarning("[Titan] Không tải được model '" + d.modelPath + "' (kiểm tra Assets/Resources).");
        }
        return ok;
    }

    // Làm nóng cache Resources. Get vẫn xử lý model thiếu như cũ.
    public static void Preload(string name)
    {
        foreach (var d in All)
            if (d.name == name && !string.IsNullOrEmpty(d.modelPath))
            {
                Preload(d);
                return;
            }
    }

    public static class CustomTitans
    {
            public static readonly TitanModelDef[] Roster =
            {
                new TitanModelDef
                {
                    name = "BasicTitan",
                    modelPath = "Titans/Custom/Basic/BasicTitanRig",
                    napeHeight = 0.846f,
                    napeBack = 1f,
                    healthMultiplier = 1f,
                    heightMultiplier = 1f,
                    spawnWeight = 3,
                    motionPath = "Titans/Custom/Motion",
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
                        runMin = 10.5f, runMax = 12f,
                        walkSpeed = 1.4f, turnSpeed = 70f, acceleration = 6f,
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
    }

    public static void Preload(TitanModelDef d)
    {
        var request = Resources.LoadAsync<GameObject>(d.modelPath);
        request.completed += WarmTextures;
    }

    static void WarmTextures(AsyncOperation operation)
    {
        var prefab = ((ResourceRequest)operation).asset as GameObject;
        if (prefab == null) return;
        // Unity có thể trì hoãn đọc texture tới lần ApplyMaterials đầu tiên.
        foreach (var renderer in prefab.GetComponentsInChildren<Renderer>(true))
        foreach (var material in renderer.sharedMaterials)
        {
            if (material == null) continue;
            _ = material.mainTexture;
            if (material.HasProperty("_BumpMap")) _ = material.GetTexture("_BumpMap");
        }
    }

    public static TitanModelDef Get(string name)
    {
        foreach (var d in All) if (d.name == name && IsAvailable(d)) return d;
        return null;
    }

    // Chọn ngẫu nhiên theo trọng số trong các model tải được. Trả null nếu không có model nào (dùng placeholder).
    // spawnWeight <= 0: model đặc biệt, không bao giờ được chọn ngẫu nhiên.
    public static TitanModelDef PickRandom()
    {
        var pool = spawnPool;
        int total = 0;
        foreach (var d in pool) if (d.spawnWeight > 0 && IsAvailable(d)) total += d.spawnWeight;
        if (total == 0) return null;

        int r = Random.Range(0, total);
        foreach (var d in pool)
        {
            if (d.spawnWeight <= 0 || !IsAvailable(d)) continue;
            r -= d.spawnWeight;
            if (r < 0) return d;
        }
        return null;
    }
}
