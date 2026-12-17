using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// Cutscene mở đầu Trận Trost (~21.5 giây, nhạc phát ngay từ đầu):
//  1) Toàn cảnh Tường Rose yên bình.
//  2) Bão sét vàng khổng lồ giáng liên tiếp từ trời xuống đỉnh tường (kèm transform_sfx & gầm).
//  3) Titan Đại Hình (64 m) từ từ nhô lên phía sau đỉnh tường giữa màn hơi nước & tia sét dư âm.
//     (Tự động nạp bất kỳ model nào trong Assets/Resources/Titans/Colossal/; chưa có thì dùng HeavyTitanRig tô cơ thịt đỏ.)
//  4) Sét đánh bồi, cổng thành vỡ tung văng mảnh vỡ & bụi mù.
//  5) Đợt titan đầu tiên tràn qua lỗ hổng rồi tản ra nhiều hướng trong khu phố.
//  6) Titan Đại Hình bốc khói dày đặc rồi mờ dần biến mất, trả camera về người chơi.
// Space / Esc / Enter = bỏ qua bất cứ lúc nào.
public class TrostIntroCutscene : MonoBehaviour
{
    public static bool IsPlaying { get; private set; }

    public static TrostIntroCutscene Play(TrostMap map, TrostMission mission, Camera playerCam, Action onFinished)
    {
        var go = new GameObject("TrostIntroCutscene");
        var c = go.AddComponent<TrostIntroCutscene>();
        c.Begin(map, mission, playerCam, onFinished);
        return c;
    }

    TrostMap map;
    TrostMission mission;
    Camera playerCam;
    Camera cutCam;
    Action onFinished;

    Vector3 inward, right;
    float groundY;

    GameObject gateDoor;
    GameObject colossal;
    Vector3 colossalBasePos;
    Vector3 colossalBaseScale;
    readonly List<Material> colossalMats = new List<Material>();
    readonly List<Debris> debrisList = new List<Debris>();
    readonly List<SkyBolt> bolts = new List<SkyBolt>();

    Material boltCoreMat, boltGlowMat;
    AudioSource sfxSource;    AudioClip transformSfx;


    Canvas canvas;
    CanvasGroup uiGroup;
    RectTransform topBar, bottomBar;
    Image flashImage;
    Text subtitleText;

    float elapsed;
    float shakeAmp;
    float flashAlpha;
    Color flashColor = new Color(1f, 0.94f, 0.72f, 1f);
    bool skipped;
    bool finished;

    class Debris
    {
        public Transform tr;
        public Vector3 vel;
        public Vector3 spin;
    }

    class SkyBolt
    {
        public GameObject root;
        public LineRenderer[] lines;
        public float[] baseWidths;
        public Light light;
        public float baseIntensity;
        public float age, life;
    }

    void Begin(TrostMap trostMap, TrostMission trostMission, Camera cam, Action done)
    {
        IsPlaying = true;
        map = trostMap;
        mission = trostMission;
        playerCam = cam != null ? cam : Camera.main;
        onFinished = done;

        inward = map.sealPoint - map.gate;
        inward.y = 0f;
        inward = inward.sqrMagnitude > 0.01f ? inward.normalized : Vector3.back;
        right = Vector3.Cross(Vector3.up, inward).normalized;
        groundY = map.GroundAt(map.gate);

        sfxSource = gameObject.AddComponent<AudioSource>();
        sfxSource.spatialBlend = 0f;
        sfxSource.playOnAwake = false;        transformSfx = Resources.Load<AudioClip>("Audio/transform_sfx");
        if (transformSfx != null && transformSfx.loadState == AudioDataLoadState.Unloaded)
            transformSfx.LoadAudioData();


        SetupCamera();
        BuildUI();
        BuildBoltMaterials();
        BuildGateDoor();
        BuildColossalTitan();

        StartCoroutine(Sequence());
    }

    void SetupCamera()
    {
        var camGo = new GameObject("CutsceneCamera");
        camGo.transform.SetParent(transform, false);
        cutCam = camGo.AddComponent<Camera>();
        if (playerCam != null)
        {
            cutCam.fieldOfView = 52f;
            cutCam.nearClipPlane = 0.5f;
            cutCam.farClipPlane = Mathf.Max(1400f, playerCam.farClipPlane);
            cutCam.clearFlags = playerCam.clearFlags;
            cutCam.backgroundColor = playerCam.backgroundColor;
            cutCam.cullingMask = playerCam.cullingMask;
            cutCam.depth = playerCam.depth + 5f;
            playerCam.enabled = false;
        }
        else
        {
            cutCam.fieldOfView = 52f;
            cutCam.farClipPlane = 1400f;
        }
    }

    void BuildUI()
    {
        var canvasGo = new GameObject("CutsceneCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(CanvasGroup));
        canvasGo.transform.SetParent(transform, false);
        canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 4500;
        var scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;
        uiGroup = canvasGo.GetComponent<CanvasGroup>();
        uiGroup.blocksRaycasts = false;

        flashImage = CreatePanel(canvasGo.transform, "Flash", Color.clear);
        Stretch(flashImage.rectTransform, Vector2.zero, Vector2.one);

        topBar = CreatePanel(canvasGo.transform, "TopBar", Color.black).rectTransform;
        Stretch(topBar, new Vector2(0f, 0.89f), Vector2.one);

        bottomBar = CreatePanel(canvasGo.transform, "BottomBar", Color.black).rectTransform;
        Stretch(bottomBar, Vector2.zero, new Vector2(1f, 0.11f));

        Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        subtitleText = new GameObject("Subtitle", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
        subtitleText.transform.SetParent(canvasGo.transform, false);
        subtitleText.font = font;
        subtitleText.fontSize = 30;
        subtitleText.fontStyle = FontStyle.Bold;
        subtitleText.color = new Color(0.97f, 0.95f, 0.9f, 1f);
        subtitleText.alignment = TextAnchor.MiddleCenter;
        subtitleText.raycastTarget = false;
        Stretch(subtitleText.rectTransform, new Vector2(0.08f, 0.015f), new Vector2(0.92f, 0.095f));

        var hint = new GameObject("SkipHint", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
        hint.transform.SetParent(canvasGo.transform, false);
        hint.font = font;
        hint.fontSize = 20;
        hint.color = new Color(1f, 1f, 1f, 0.55f);
        hint.alignment = TextAnchor.LowerRight;
        hint.raycastTarget = false;
        hint.text = "SPACE / ESC: bỏ qua";
        Stretch(hint.rectTransform, new Vector2(0.7f, 0.015f), new Vector2(0.98f, 0.06f));
    }

    static Image CreatePanel(Transform parent, string name, Color color)
    {
        var img = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        img.transform.SetParent(parent, false);
        img.color = color;
        img.raycastTarget = false;
        return img;
    }

    static void Stretch(RectTransform rt, Vector2 min, Vector2 max)
    {
        rt.anchorMin = min;
        rt.anchorMax = max;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
    }

    // ---------- SÉT KHỔNG LỒ BỔ TỪ TRỜI XUỐNG ----------
    void BuildBoltMaterials()
    {
        Material template = Resources.Load<Material>("Vfx/VfxAdditive");
        boltCoreMat = MakeAdditiveMat(template, new Color(6f, 5.2f, 2.4f, 1f));
        boltGlowMat = MakeAdditiveMat(template, new Color(2.4f, 1.25f, 0.18f, 0.85f));
    }

    static Material MakeAdditiveMat(Material template, Color hdr)
    {
        Material m;
        if (template != null) m = new Material(template);
        else
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            m = new Material(sh);
        }
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", hdr);
        if (m.HasProperty("_Color")) m.SetColor("_Color", hdr);
        if (m.HasProperty("_TintColor")) m.SetColor("_TintColor", hdr);
        return m;
    }

    void SpawnSkyBolt(Vector3 strikePos, float widthScale = 1f, float duration = 0.55f, bool withTransformVfx = false)
    {
        var root = new GameObject("CutsceneSkyBolt");
        root.transform.SetParent(transform, false);

        Vector3 skyStart = strikePos + Vector3.up * 190f
                         + right * UnityEngine.Random.Range(-28f, 28f)
                         - inward * UnityEngine.Random.Range(-14f, 14f);

        const int segs = 14;
        var mainPts = new Vector3[segs + 1];
        for (int i = 0; i <= segs; i++)
        {
            float f = (float)i / segs;
            Vector3 p = Vector3.Lerp(skyStart, strikePos, f);
            if (i > 0 && i < segs)
            {
                float jitter = Mathf.Sin(f * Mathf.PI) * 11f * widthScale;
                p += right * UnityEngine.Random.Range(-jitter, jitter)
                   + inward * UnityEngine.Random.Range(-jitter * 0.6f, jitter * 0.6f);
            }
            mainPts[i] = p;
        }

        var lineList = new List<LineRenderer>();
        var widthList = new List<float>();

        AddBoltLine(root.transform, "Core", mainPts, 2.0f * widthScale, boltCoreMat, lineList, widthList);
        AddBoltLine(root.transform, "Glow", mainPts, 6.2f * widthScale, boltGlowMat, lineList, widthList);

        // 3 nhánh sét phụ toả ra từ thân sét chính
        for (int b = 0; b < 3; b++)
        {
            int idx = UnityEngine.Random.Range(3, segs - 2);
            Vector3 origin = mainPts[idx];
            Vector3 branchDir = (right * UnityEngine.Random.Range(-1f, 1f)
                              + inward * UnityEngine.Random.Range(-0.5f, 0.5f)
                              + Vector3.down * UnityEngine.Random.Range(0.7f, 1.3f)).normalized;
            float branchLen = UnityEngine.Random.Range(28f, 55f) * widthScale;
            var bPts = new Vector3[6];
            for (int k = 0; k < bPts.Length; k++)
            {
                float bf = (float)k / (bPts.Length - 1);
                Vector3 bp = origin + branchDir * (branchLen * bf);
                if (k > 0) bp += UnityEngine.Random.insideUnitSphere * (3.5f * widthScale);
                bPts[k] = bp;
            }
            AddBoltLine(root.transform, "BranchCore_" + b, bPts, 0.85f * widthScale, boltCoreMat, lineList, widthList);
            AddBoltLine(root.transform, "BranchGlow_" + b, bPts, 2.6f * widthScale, boltGlowMat, lineList, widthList);
        }

        var lgo = new GameObject("BoltLight");
        lgo.transform.SetParent(root.transform, false);
        lgo.transform.position = strikePos + Vector3.up * 22f;
        var light = lgo.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = new Color(1f, 0.82f, 0.25f);
        light.range = 190f;
        light.intensity = 180f * widthScale;
        light.shadows = LightShadows.None;

        bolts.Add(new SkyBolt
        {
            root = root,
            lines = lineList.ToArray(),
            baseWidths = widthList.ToArray(),
            light = light,
            baseIntensity = light.intensity,
            age = 0f,
            life = duration,
        });

        if (withTransformVfx)
            TransformLightning.Play(strikePos, Mathf.Clamp(duration * 1.4f, 0.5f, 1.4f), withWhite: false);

        GameVfx.Burst(strikePos, new Color(1f, 0.88f, 0.35f, 0.95f), 28, 34f, 4.5f * widthScale, 0.9f);
    }

    static void AddBoltLine(Transform parent, string name, Vector3[] pts, float width, Material mat,
                            List<LineRenderer> lines, List<float> widths)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.useWorldSpace = true;
        lr.positionCount = pts.Length;
        lr.SetPositions(pts);
        lr.startWidth = width;
        lr.endWidth = width * 0.45f;
        lr.numCapVertices = 2;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.sharedMaterial = mat;
        lines.Add(lr);
        widths.Add(width);
    }

    void PlayTransformSfx()
    {
        if (transformSfx == null || sfxSource == null) return;
        sfxSource.clip = transformSfx;
        sfxSource.volume = Mathf.Clamp01(GameSettings.Sfx);
        sfxSource.pitch = 1f;
        sfxSource.Play();
    }

    // ---------- CỔNG THÀNH & MẢNH VỠ ----------
    void BuildGateDoor()
    {
        gateDoor = new GameObject("CutsceneGateDoor");
        gateDoor.transform.SetParent(transform, false);
        gateDoor.transform.position = map.gate + Vector3.up * 7.5f;
        gateDoor.transform.rotation = Quaternion.LookRotation(inward, Vector3.up);

        Material doorMat = MakeLitMat(new Color(0.28f, 0.25f, 0.22f, 1f), false);
        Material ironMat = MakeLitMat(new Color(0.16f, 0.16f, 0.18f, 1f), false);

        MakeBox(gateDoor.transform, "Slab", Vector3.zero, new Vector3(16.2f, 15.5f, 2.8f), doorMat);
        for (int i = -1; i <= 1; i++)
            MakeBox(gateDoor.transform, "RibH_" + i, new Vector3(0f, i * 4.5f, 1.5f), new Vector3(16.4f, 0.8f, 0.4f), ironMat);
        for (int i = -2; i <= 2; i++)
            MakeBox(gateDoor.transform, "RibV_" + i, new Vector3(i * 3.4f, 0f, 1.5f), new Vector3(0.6f, 15.6f, 0.4f), ironMat);
    }

    void ShatterGateDoor()
    {
        if (gateDoor != null) gateDoor.SetActive(false);

        Material chunkMat = MakeLitMat(new Color(0.32f, 0.28f, 0.25f, 1f), false);
        var rng = new System.Random(42);
        for (int i = 0; i < 24; i++)
        {
            var chunk = GameObject.CreatePrimitive(PrimitiveType.Cube);
            chunk.name = "GateDebris_" + i;
            Destroy(chunk.GetComponent<Collider>());
            chunk.transform.SetParent(transform, false);
            float lx = ((float)rng.NextDouble() * 2f - 1f) * 7.8f;
            float ly = 1.5f + (float)rng.NextDouble() * 12.5f;
            chunk.transform.position = map.gate + right * lx + Vector3.up * ly;
            float sx = 1.1f + (float)rng.NextDouble() * 2.5f;
            float sy = 1.0f + (float)rng.NextDouble() * 2.3f;
            float sz = 0.9f + (float)rng.NextDouble() * 1.9f;
            chunk.transform.localScale = new Vector3(sx, sy, sz);
            chunk.GetComponent<Renderer>().sharedMaterial = chunkMat;

            Vector3 vel = inward * (28f + (float)rng.NextDouble() * 38f)
                        + right * (((float)rng.NextDouble() * 2f - 1f) * 20f)
                        + Vector3.up * (7f + (float)rng.NextDouble() * 18f);
            Vector3 spin = new Vector3(
                ((float)rng.NextDouble() * 2f - 1f) * 280f,
                ((float)rng.NextDouble() * 2f - 1f) * 280f,
                ((float)rng.NextDouble() * 2f - 1f) * 280f);
            debrisList.Add(new Debris { tr = chunk.transform, vel = vel, spin = spin });
        }

        SpawnSkyBolt(map.gate + Vector3.up * 6f, 1.3f, 0.65f, true);
        SpawnSkyBolt(map.gate + right * 9f + Vector3.up * 12f, 1.0f, 0.55f, false);
        GameVfx.HeavyDust(map.gate + inward * 6f, 16f, false);
        GameVfx.Dust(map.gate + inward * 14f, 20f);
        GameVfx.Burst(map.gate + Vector3.up * 5f + inward * 4f, new Color(0.75f, 0.68f, 0.60f, 0.9f), 90, 30f, 7f, 3.0f);
        GameVfx.Steam(map.gate + Vector3.up * 6f, 10f, 6.5f);
        GameAudio.Play2D(Sfx.TitanSmash, 1f, 0.52f);
        GameAudio.Play2D(Sfx.Impact, 0.95f, 0.65f);
        GameAudio.Play2D(Sfx.Thud, 0.95f, 0.55f);
        flashColor = new Color(1f, 0.92f, 0.7f, 1f);
        flashAlpha = 0.8f;
        shakeAmp = 2.8f;
    }

    // ---------- TITAN ĐẠI HÌNH (~64 m) ----------
    // Ưu tiên nạp model đặt trong Assets/Resources/Titans/Colossal/ (giữ nguyên texture gốc).
    // Nếu chưa có model riêng, dùng HeavyTitanRig tô chất liệu cơ thịt đỏ của Titan Đại Hình.
    void BuildColossalTitan()
    {
        colossal = new GameObject("ColossalTitan_Cutscene");
        colossal.transform.SetParent(transform, false);

        GameObject customColossal = null;
        var customPool = Resources.LoadAll<GameObject>("Titans/Colossal");
        if (customPool != null && customPool.Length > 0) customColossal = customPool[0];

        bool usingCustomModel = customColossal != null;
        GameObject prefab = customColossal;
        if (prefab == null) prefab = Resources.Load<GameObject>("Titans/Custom/Heavy/HeavyTitanRig");
        if (prefab == null) prefab = Resources.Load<GameObject>("Titans/Custom/Basic/BasicTitanRig");

        Material fallbackFlesh = usingCustomModel ? null : MakeColossalMaterial();
        if (fallbackFlesh != null) colossalMats.Add(fallbackFlesh);

        if (prefab != null)
        {
            var inst = Instantiate(prefab, colossal.transform);
            inst.transform.localPosition = Vector3.zero;
            inst.transform.localRotation = Quaternion.identity;
            foreach (var col in inst.GetComponentsInChildren<Collider>(true)) Destroy(col);
            foreach (var anim in inst.GetComponentsInChildren<Animator>(true)) anim.enabled = false;

            var rends = inst.GetComponentsInChildren<Renderer>(true);
            Bounds b = new Bounds(inst.transform.position, Vector3.zero);
            bool hasBounds = false;
            foreach (var r in rends)
            {
                if (!hasBounds) { b = r.bounds; hasBounds = true; }
                else b.Encapsulate(r.bounds);

                if (usingCustomModel)
                {
                    // Nhân bản material gốc của model Colossal để có thể fade alpha mà không sửa asset gốc.
                    var src = r.sharedMaterials;
                    var clones = new Material[src.Length];
                    for (int i = 0; i < src.Length; i++)
                    {
                        clones[i] = src[i] != null ? new Material(src[i]) : MakeColossalMaterial();
                        colossalMats.Add(clones[i]);
                    }
                    r.sharedMaterials = clones;
                }
                else
                {
                    var mats = new Material[r.sharedMaterials.Length];
                    for (int i = 0; i < mats.Length; i++) mats[i] = fallbackFlesh;
                    r.sharedMaterials = mats;
                }
            }

            float rawH = hasBounds ? Mathf.Max(0.5f, b.size.y) : 10f;
            float scale = 65f / rawH;
            inst.transform.localScale = Vector3.one * scale;
            float minYOffset = hasBounds ? (inst.transform.position.y - b.min.y) * scale : 0f;
            inst.transform.localPosition = new Vector3(0f, minYOffset, 0f);
        }
        else
        {
            MakeBox(colossal.transform, "Torso", new Vector3(0f, 38f, 0f), new Vector3(22f, 24f, 12f), fallbackFlesh);
            MakeBox(colossal.transform, "Head", new Vector3(0f, 56f, 1.5f), new Vector3(9.5f, 11f, 9.5f), fallbackFlesh);
            MakeBox(colossal.transform, "ArmL", new Vector3(-15f, 41f, 4f), new Vector3(6f, 22f, 6f), fallbackFlesh);
            MakeBox(colossal.transform, "ArmR", new Vector3(15f, 41f, 4f), new Vector3(6f, 22f, 6f), fallbackFlesh);
        }

        colossalBasePos = new Vector3(map.gate.x, groundY, map.gate.z) - inward * 18f;
        colossal.transform.position = colossalBasePos;
        colossal.transform.rotation = Quaternion.LookRotation(inward, Vector3.up);
        colossalBaseScale = colossal.transform.localScale;
        colossal.SetActive(false);
    }

    static Material MakeColossalMaterial()
    {
        Shader sh = Shader.Find("Universal Render Pipeline/Lit");
        if (sh == null) sh = Shader.Find("Standard");
        var m = new Material(sh);
        Color flesh = new Color(0.62f, 0.15f, 0.12f, 1f);
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", flesh);
        if (m.HasProperty("_Color")) m.SetColor("_Color", flesh);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.18f);
        if (m.HasProperty("_EmissionColor"))
        {
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", new Color(0.24f, 0.03f, 0.02f));
        }
        return m;
    }

    static void SetMaterialTransparent(Material m, float alpha)
    {
        if (m == null) return;
        if (m.HasProperty("_Surface"))
        {
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_Blend", 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetInt("_ZWrite", 0);            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");

            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        }
        Color c = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : m.color;
        c.a = alpha;
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        if (m.HasProperty("_Color")) m.SetColor("_Color", c);
    }

    static Material MakeLitMat(Color c, bool unlit)
    {
        Shader sh = Shader.Find(unlit ? "Universal Render Pipeline/Unlit" : "Universal Render Pipeline/Lit");
        if (sh == null) sh = Shader.Find("Standard");
        var m = new Material(sh);
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        if (m.HasProperty("_Color")) m.SetColor("_Color", c);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.08f);
        return m;
    }

    static GameObject MakeBox(Transform parent, string name, Vector3 localPos, Vector3 size, Material mat)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = size;
        go.GetComponent<Renderer>().sharedMaterial = mat;
        return go;
    }

    void SpawnColossalSteam(float duration, float sizeMul = 1f)
    {
        Vector3 headPos = colossalBasePos + Vector3.up * 56f;
        Vector3 chestPos = colossalBasePos + Vector3.up * 46f;
        GameVfx.Steam(headPos, 12f * sizeMul, duration);
        GameVfx.Steam(chestPos + right * 12f, 13f * sizeMul, duration);
        GameVfx.Steam(chestPos - right * 12f, 13f * sizeMul, duration);
        GameVfx.Steam(map.gate + Vector3.up * 48f, 15f * sizeMul, duration);
    }

    // ---------- KỊCH BẢN CUTSCENE (~21.5s) ----------
    IEnumerator Sequence()
    {
        Vector3 gateTop = map.gate + Vector3.up * 52f;
        Vector3 gateCenter = map.gate + Vector3.up * 8f;

        Vector3 camIntroA = map.gate + inward * 140f + right * 28f + Vector3.up * 26f;
        Vector3 camIntroB = map.gate + inward * 110f + right * 14f + Vector3.up * 20f;
        Vector3 camStorm = map.gate + inward * 102f - right * 16f + Vector3.up * 22f;
        Vector3 camRise = map.gate + inward * 96f - right * 10f + Vector3.up * 26f;
        Vector3 camBreach = map.gate + inward * 74f + right * 18f + Vector3.up * 16f;
        Vector3 camWide = map.gate + inward * 132f - right * 26f + Vector3.up * 34f;
        Vector3 camVanish = map.gate + inward * 116f + right * 12f + Vector3.up * 38f;

        // ----- CẢNH 0 (0.0s - 2.6s): Toàn cảnh tường Rose yên bình -----
        subtitleText.text = "Tường Rose — Quận Trost";
        yield return RunShot(2.6f, t =>
        {
            float s = Mathf.SmoothStep(0f, 1f, t);
            SetCam(Vector3.Lerp(camIntroA, camIntroB, s), Vector3.Lerp(gateCenter + Vector3.up * 12f, gateTop, s * 0.65f));
        });
        if (skipped) yield break;

        // ----- CẢNH 1 (2.6s - 6.0s): Bão sét vàng khổng lồ giáng liên hồi sau tường -----
        subtitleText.text = "Bầu trời đột nhiên nổ vang — tia sét vàng giáng xuống sau tường thành!";
        PlayTransformSfx();
        float stormDur = transformSfx != null ? Mathf.Clamp(transformSfx.length, 3.0f, 7.0f) : 3.4f;
        float nextBoltAt = 0f;
        int boltCount = 0;
        yield return RunShot(stormDur, t =>
        {
            float s = Mathf.SmoothStep(0f, 1f, t);
            SetCam(Vector3.Lerp(camIntroB, camStorm, s), gateTop + Vector3.up * 8f);

            if (t >= nextBoltAt)
            {
                boltCount++;
                nextBoltAt = t + UnityEngine.Random.Range(0.09f, 0.14f);
                float sideOffset = UnityEngine.Random.Range(-24f, 24f);
                Vector3 strike = colossalBasePos + right * sideOffset + Vector3.up * UnityEngine.Random.Range(42f, 56f);
                bool big = (boltCount % 2 == 1);
                SpawnSkyBolt(strike, big ? 1.45f : 0.95f, big ? 0.6f : 0.4f, boltCount % 3 == 1);

                if (boltCount % 3 == 1)
                {
                    flashColor = new Color(1f, 0.94f, 0.62f, 1f);
                    flashAlpha = Mathf.Max(flashAlpha, big ? 0.85f : 0.5f);
                    shakeAmp = Mathf.Max(shakeAmp, 2.2f);
                }
            }
        });
        if (skipped) yield break;

        // ----- CẢNH 2 (6.0s - 9.6s): Titan Đại Hình từ từ nhô lên vượt đỉnh tường -----
        colossal.SetActive(true);
        SpawnColossalSteam(7.5f, 1.05f);
        GameAudio.Play2D(Sfx.Roar, 1f, 0.54f);
        SpawnSkyBolt(colossalBasePos + Vector3.up * 55f, 1.7f, 0.75f, true);
        flashColor = new Color(1f, 0.95f, 0.7f, 1f);
        flashAlpha = 0.9f;
        shakeAmp = 2.5f;
        subtitleText.text = "Cảnh báo! Titan Đại Hình xuất hiện trên đỉnh tường!";

        float nextResidualBolt = 0.25f;
        yield return RunShot(3.6f, t =>
        {
            float s = Mathf.SmoothStep(0f, 1f, t);
            // Nhô dần lên từ sau tường (hạ 16m -> đúng cao độ 65m)
            colossal.transform.position = colossalBasePos + Vector3.down * Mathf.Lerp(16f, 0f, s);
            SetCam(Vector3.Lerp(camStorm, camRise, s), gateTop + Vector3.up * Mathf.Lerp(2f, 11f, s));

            if (t >= nextResidualBolt && t < 0.85f)
            {
                nextResidualBolt = t + 0.26f;
                Vector3 arcPos = colossalBasePos + right * UnityEngine.Random.Range(-18f, 18f) + Vector3.up * UnityEngine.Random.Range(48f, 62f);
                SpawnSkyBolt(arcPos, 0.85f, 0.42f, false);
                shakeAmp = Mathf.Max(shakeAmp, 1.1f);
            }
        });
        if (skipped) yield break;

        // ----- CẢNH 3 (9.6s - 12.6s): Đá vỡ cổng thành -----
        colossal.transform.position = colossalBasePos;
        bool shattered = false;
        yield return RunShot(3.0f, t =>
        {
            float s = Mathf.SmoothStep(0f, 1f, t);
            Vector3 look = Vector3.Lerp(gateTop + Vector3.up * 8f, gateCenter, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 0.55f, t)));
            SetCam(Vector3.Lerp(camRise, camBreach, s), look);

            if (!shattered && t >= 0.36f)
            {
                shattered = true;
                ShatterGateDoor();
                subtitleText.text = "Cổng thành đã bị phá vỡ! Titan đang tràn vào!";
            }
        });
        if (skipped) yield break;

        // ----- CẢNH 4 (12.6s - 17.2s): Titan tràn qua lỗ hổng & tản ra nhiều hướng -----
        if (mission != null) mission.StartClearWaveThroughBreach(1.05f);
        yield return RunShot(4.6f, t =>
        {
            float s = Mathf.SmoothStep(0f, 1f, t);
            SetCam(Vector3.Lerp(camBreach, camWide, s), Vector3.Lerp(map.gate + inward * 24f + Vector3.up * 8f, map.gate + Vector3.up * 28f, s));
        });
        if (skipped) yield break;

        // ----- CẢNH 5 (17.2s - 21.4s): Titan Đại Hình bốc khói ngùn ngụt rồi biến mất -----
        subtitleText.text = "Titan Đại Hình đang bốc khói biến mất...";
        SpawnColossalSteam(6.5f, 1.45f);
        GameAudio.Play2D(Sfx.GasBurst, 0.9f, 0.42f);
        bool steam2 = false, steam3 = false;
        yield return RunShot(4.2f, t =>
        {
            float s = Mathf.SmoothStep(0f, 1f, t);
            SetCam(Vector3.Lerp(camWide, camVanish, s), gateTop + Vector3.up * 6f);

            if (!steam2 && t >= 0.32f)
            {
                steam2 = true;
                SpawnColossalSteam(5.5f, 1.65f);
                GameAudio.Play2D(Sfx.GasBurst, 0.75f, 0.38f);
            }
            if (!steam3 && t >= 0.62f)
            {
                steam3 = true;
                SpawnColossalSteam(4.5f, 1.8f);
                GameAudio.Play2D(Sfx.Thud, 0.6f, 0.48f);
            }

            float fade = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.18f, 0.84f, t));
            foreach (var m in colossalMats) SetMaterialTransparent(m, fade);
            if (colossal != null)
            {
                colossal.transform.position = colossalBasePos + Vector3.down * ((1f - fade) * 9f);
                if (fade <= 0.01f && colossal.activeSelf) colossal.SetActive(false);
            }
        });
        if (skipped) yield break;

        flashColor = Color.black;
        yield return RunShot(0.35f, t =>
        {
            flashAlpha = Mathf.SmoothStep(0f, 0.85f, t);
            SetCam(camVanish, gateTop + Vector3.up * 6f);
        });

        Finish();
    }

    IEnumerator RunShot(float duration, Action<float> step)
    {
        float t = 0f;
        while (t < duration && !skipped)
        {
            float dt = Time.deltaTime;
            t += dt;
            step(Mathf.Clamp01(t / duration));
            yield return null;
        }
    }

    void SetCam(Vector3 pos, Vector3 lookAt)
    {
        if (cutCam == null) return;
        Vector3 shake = Vector3.zero;
        if (shakeAmp > 0.01f)
        {
            shake = new Vector3(
                (Mathf.PerlinNoise(elapsed * 28f, 1.3f) - 0.5f) * 2f,
                (Mathf.PerlinNoise(2.7f, elapsed * 28f) - 0.5f) * 2f,
                0f) * shakeAmp;
        }
        cutCam.transform.position = pos + shake;
        cutCam.transform.LookAt(lookAt);
    }

    void Update()
    {
        if (finished) return;
        float dt = Time.deltaTime;
        elapsed += dt;

        if (GameInput.GetKeyDownRaw(KeyCode.Space) || GameInput.GetKeyDownRaw(KeyCode.Escape) || GameInput.GetKeyDownRaw(KeyCode.Return))
        {
            skipped = true;
            Finish();
            return;
        }

        shakeAmp = Mathf.MoveTowards(shakeAmp, 0f, 2.2f * dt);
        flashAlpha = Mathf.MoveTowards(flashAlpha, 0f, 1.7f * dt);
        if (flashImage != null)
        {
            Color c = flashColor;
            c.a = flashAlpha;
            flashImage.color = c;
        }

        if (colossal != null && colossal.activeSelf)
        {
            float breath = Mathf.Sin(elapsed * 1.4f) * 0.012f;
            colossal.transform.localScale = colossalBaseScale * (1f + breath);
        }

        // Cập nhật các cột sét trời đang tồn tại (nhấp nháy rồi mảnh dần và tắt)
        for (int i = bolts.Count - 1; i >= 0; i--)
        {
            var b = bolts[i];
            b.age += dt;
            if (b.age >= b.life || b.root == null)
            {
                if (b.root != null) Destroy(b.root);
                bolts.RemoveAt(i);
                continue;
            }
            float remain = 1f - b.age / b.life;
            float flicker = 0.7f + 0.3f * Mathf.Sin(b.age * 90f);
            float factor = remain * flicker;
            for (int k = 0; k < b.lines.Length; k++)
            {
                if (b.lines[k] == null) continue;
                b.lines[k].startWidth = b.baseWidths[k] * factor;
                b.lines[k].endWidth = b.baseWidths[k] * 0.45f * factor;
            }
            if (b.light != null) b.light.intensity = b.baseIntensity * factor;
        }

        // Cập nhật mảnh vỡ cổng bay vào phố
        for (int i = debrisList.Count - 1; i >= 0; i--)
        {
            var d = debrisList[i];
            if (d.tr == null) { debrisList.RemoveAt(i); continue; }
            d.vel.y -= 28f * dt;
            d.tr.position += d.vel * dt;
            d.tr.Rotate(d.spin * dt, Space.Self);
            if (d.tr.position.y < groundY + 0.6f)
            {
                Vector3 p = d.tr.position;
                p.y = groundY + 0.6f;
                d.tr.position = p;
                d.vel.x *= 0.65f;
                d.vel.z *= 0.65f;
                d.vel.y = Mathf.Abs(d.vel.y) * 0.2f;
                d.spin *= 0.6f;
            }
        }
    }

    void Finish()
    {
        if (finished) return;
        finished = true;
        IsPlaying = false;

        if (mission != null) mission.EnsureClearWaveStarted();

        if (playerCam != null) playerCam.enabled = true;
        if (cutCam != null) cutCam.enabled = false;

        Action cb = onFinished;
        onFinished = null;
        Destroy(gameObject);
        cb?.Invoke();
    }

    void OnDestroy()
    {
        IsPlaying = false;
        if (playerCam != null) playerCam.enabled = true;
        foreach (var m in colossalMats) if (m != null) Destroy(m);
        if (boltCoreMat != null) Destroy(boltCoreMat);
        if (boltGlowMat != null) Destroy(boltGlowMat);
    }
}
