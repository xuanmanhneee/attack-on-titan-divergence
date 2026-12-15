using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

// Cảnh kết liễu cinematic: chuyển sang góc nhìn thứ ba, Eren lao vòng ra sau gáy, xoay người chém (kiểu Levi),
// dừng hình lúc lưỡi kiếm cắt qua, titan đổ, rồi trả quyền điều khiển và cho bay tiếp.
//
// Mặc định chỉ chạy khi hạ con titan CUỐI CÙNG đang còn trên sân (tick "Always Play" để thử với mọi cú chém gáy).
// Người chơi thật được ẩn và đứng yên; một BẢN SAO của model Eren diễn cảnh này, nên không đụng tới
// trạng thái di chuyển / animation đang chơi. Mọi thứ được trả lại trong Cleanup() (kể cả khi bị ngắt giữa chừng).
// Chạy hoàn toàn bằng thời gian thật; thế giới bị kéo chậm bằng timeScale.
[RequireComponent(typeof(ODMController))]
public class NapeFinisher : MonoBehaviour
{
    [Header("Khi nào kích hoạt")]
    public bool alwaysPlay = false;          // true: mọi cú chém trúng gáy (để thử)

    [Header("Thời lượng từng nhịp (giây thật)")]
    public float lockTime = 0.35f;
    public float dashTime = 0.9f;
    public float slashTime = 0.8f;
    public float freezeTime = 0.2f;
    public float aftermathTime = 1.1f;

    [Header("Tốc độ thế giới")]
    [Range(0.01f, 0.5f)] public float slowScale = 0.05f;      // lúc lao tới và chém
    [Range(0.01f, 0.5f)] public float freezeScale = 0.015f;   // dừng hình lúc trúng
    [Range(0.05f, 1f)] public float aftermathScale = 0.4f;    // titan đổ

    [Header("Đòn chém")]
    public float spins = 2.5f;               // số vòng xoay người
    public float bodyLean = 75f;             // độ ngả người theo hướng bay
    public float exitSpeed = 22f;            // vận tốc trả lại cho người chơi
    public float exitLift = 8f;
    public KeyCode skipKey = KeyCode.Space;

    public static bool Playing { get; private set; }

    enum Phase { Lock, Dash, Slash, Freeze, Aftermath }

    ODMController odm;
    CharacterController body;
    Health health;
    GameManager gm;

    // trạng thái của lần diễn hiện tại
    Titan target;
    Phase phase;
    float phaseTime, totalTime;
    bool killed;
    float side = 1f;                 // camera và đường bay lệch về bên nào
    Vector3 startPoint, entryPoint, napePoint, exitPoint, flightDir, titanBack;
    Vector3 cutPoint;                // chỗ thân Eren lướt qua: ngay bên ngoài lớp da sau gáy
    public float bodyClearance = 0.55f;  // khoảng cách từ da gáy tới tâm người lúc chém (m)
    float titanHeight;

    // thứ tạm dựng ra, huỷ trong Cleanup
    Camera cine, firstPerson;
    Transform pivot;                 // tâm xoay của bản sao (giữa thân)
    Transform doubleRoot;
    Animator doubleAnimator;
    LineRenderer cable;
    readonly List<TrailRenderer> bladeTrails = new List<TrailRenderer>();
    Transform swordLeft, swordRight;
    Material lineMaterial;
    GameObject overlay;
    RectTransform barTop, barBottom;
    Image flash;

    // thứ đã đổi, cần trả lại
    readonly List<Canvas> hiddenCanvases = new List<Canvas>();
    readonly List<Renderer> hiddenRenderers = new List<Renderer>();
    GameObject viewmodel;
    bool viewmodelWasActive, thirdPersonWasEnabled, suspendedBefore;
    float damageBefore = 1f;
    ThirdPersonObservationCamera observer;
    Renderer napeMarker;

    void Awake()
    {
        odm = GetComponent<ODMController>();
        body = GetComponent<CharacterController>();
        health = GetComponent<Health>();
        observer = GetComponent<ThirdPersonObservationCamera>();
    }

    // PlayerCombat gọi khi vừa chém trúng gáy. Trả true nếu cảnh kết liễu nhận việc hạ titan này.
    public bool TryPlay(Titan t)
    {
        if (Playing || !isActiveAndEnabled || !GameSettings.Finisher) return false;
        if (t == null || t.IsDead || t.Nape == null) return false;
        if (!alwaysPlay && Titan.All.Count > 1) return false;
        if (gm == null) gm = FindAnyObjectByType<GameManager>();
        if (gm != null && gm.Current != GameManager.State.Playing) return false;
        if (Time.timeScale <= 0f || odm.cameraTransform == null) return false;
        firstPerson = odm.cameraTransform.GetComponent<Camera>();
        if (firstPerson == null) return false;

        FirstPersonCharacterVisual visual = FindWorldVisual();
        if (visual == null) return false; // không có model người để diễn -> hạ titan như thường

        target = t;
        Playing = true;
        killed = false;
        totalTime = 0f;
        try
        {
            PlanPath();
            TakeOverPlayer(visual);
            BuildDouble(visual);
            BuildCamera();
            BuildOverlay();
            Enter(Phase.Lock);
            Animate(0f);
        }
        catch (System.Exception e)
        {
            Debug.LogError("[Finisher] Không dựng được cảnh, hạ titan như thường: " + e);
            Cleanup(false);
            return false;
        }
        return true;
    }

    FirstPersonCharacterVisual FindWorldVisual()
    {
        foreach (var v in GetComponentsInChildren<FirstPersonCharacterVisual>(true))
            if (v.enabled && (odm.cameraTransform == null || !v.transform.IsChildOf(odm.cameraTransform)))
                return v;
        return null;
    }

    // ---------- Chuẩn bị ----------
    void PlanPath()
    {
        napePoint = target.Nape.position;
        titanHeight = Mathf.Max(6f, target.Height);
        titanBack = -Vector3.ProjectOnPlane(target.transform.forward, Vector3.up).normalized;
        if (titanBack.sqrMagnitude < 0.01f) titanBack = Vector3.back;
        startPoint = odm.cameraTransform.position - Vector3.up * 0.6f;

        // Bay cắt ngang sau gáy: vào từ một bên, ra bên kia. Chọn bên người chơi đang đứng.
        Vector3 across = Vector3.Cross(Vector3.up, titanBack).normalized;
        float playerSide = Vector3.Dot(startPoint - napePoint, across) >= 0f ? 1f : -1f;
        Vector3 fromSide = across * playerSide;
        // Điểm gáy nằm sâu trong lưới (nhất là titan đầu to) -> đo mặt da thật để người không chui vào trong
        cutPoint = napePoint + titanBack * (SkinDepthBehindNape() + bodyClearance);
        entryPoint = cutPoint + fromSide * 5.5f + titanBack * 1.2f + Vector3.up * 1.6f;
        flightDir = (-fromSide - Vector3.up * 0.18f).normalized;
        exitPoint = cutPoint - fromSide * 6.5f + titanBack * 1.6f + Vector3.up * 0.8f;

        // Camera đứng phía thoáng hơn
        float right = Clearance(cutPoint, (titanBack + fromSide * 0.6f).normalized, 9f);
        float left = Clearance(cutPoint, (titanBack - fromSide * 0.6f).normalized, 9f);
        side = right >= left ? playerSide : -playerSide;
    }

    // Khoảng cách từ điểm gáy ra tới mặt ngoài phía sau của model. Dùng khung bao (không đọc đỉnh lưới vì
    // nhiều model tắt Read/Write): lưới tĩnh lấy khung bao theo hướng của chính nó nên không bị phình khi titan xoay.
    float SkinDepthBehindNape()
    {
        // Titan add-on: gáy bám xương cổ và nằm sẵn trên mặt da; thân khom làm khung bao lố ra sau lưng
        if (target.motion != null) return titanHeight * target.def.style.finisherDepth;
        float depth = 0f;
        foreach (var r in target.GetComponentsInChildren<Renderer>())
        {
            if (r.transform == target.Nape || !r.enabled) continue;
            var filter = r.GetComponent<MeshFilter>();
            bool oriented = filter != null && filter.sharedMesh != null;
            Bounds box = oriented ? filter.sharedMesh.bounds : r.bounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = box.center + Vector3.Scale(box.extents,
                    new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                if (oriented) corner = r.transform.TransformPoint(corner);
                depth = Mathf.Max(depth, Vector3.Dot(corner - napePoint, titanBack));
            }
        }
        // tay dang rộng / khung bao của rig có thể lố -> kẹp theo chiều cao titan
        return Mathf.Clamp(depth, titanHeight * 0.08f, titanHeight * 0.32f);
    }

    float Clearance(Vector3 from, Vector3 dir, float max)
    {
        return Blocked(from, dir, max, out float d) ? d : max;
    }

    // Có vật cản (bỏ qua người chơi, titan và trigger) trên đoạn from -> from + dir * max không
    bool Blocked(Vector3 from, Vector3 dir, float max, out float distance)
    {
        distance = max;
        bool any = false;
        foreach (var hit in Physics.SphereCastAll(from, 0.35f, dir, max, ~0, QueryTriggerInteraction.Ignore))
        {
            if (hit.distance <= 0.01f) continue;
            Transform h = hit.collider.transform;
            if (h.IsChildOf(transform) || (target != null && h.IsChildOf(target.transform))) continue;
            if (hit.distance < distance) { distance = hit.distance; any = true; }
        }
        return any;
    }

    void TakeOverPlayer(FirstPersonCharacterVisual visual)
    {
        odm.ReleaseAllHooks();
        odm.ResetMotion();
        suspendedBefore = odm.suspended;
        odm.suspended = true;

        if (health != null) { damageBefore = health.DamageMultiplier; health.DamageMultiplier = 0f; }

        thirdPersonWasEnabled = observer != null && observer.enabled;
        if (observer != null) observer.enabled = false; // OnDisable tự thoát camera góc thứ ba

        target.enabled = false; // titan đứng yên chờ nhát chém
        napeMarker = target.Nape.GetComponent<Renderer>();
        if (napeMarker != null) napeMarker.enabled = false;

        // ẩn tay kiếm góc nhìn thứ nhất và bóng của thân người thật
        Transform vm = odm.cameraTransform.Find("ODM_Viewmodel");
        if (vm == null) vm = transform.Find("ODM_Viewmodel");
        viewmodel = vm != null ? vm.gameObject : null;
        if (viewmodel != null) { viewmodelWasActive = viewmodel.activeSelf; viewmodel.SetActive(false); }

        hiddenRenderers.Clear();
        foreach (var r in visual.GetComponentsInChildren<Renderer>(true))
            if (!r.forceRenderingOff) { r.forceRenderingOff = true; hiddenRenderers.Add(r); }

        // ẩn HUD và tâm ngắm
        hiddenCanvases.Clear();
        foreach (var hud in FindObjectsByType<GameHud>()) HideCanvases(hud.GetComponentsInChildren<Canvas>());
        foreach (var cross in FindObjectsByType<Crosshair>()) HideCanvases(cross.GetComponentsInParent<Canvas>());
    }

    void HideCanvases(Canvas[] canvases)
    {
        foreach (var c in canvases)
            if (c.enabled) { c.enabled = false; hiddenCanvases.Add(c); }
    }

    void BuildDouble(FirstPersonCharacterVisual visual)
    {
        // Instantiate vào một cha đang tắt để các script trên bản sao không kịp chạy Awake, rồi gỡ chúng đi
        var holder = new GameObject("FinisherDouble_Holder");
        holder.SetActive(false);
        GameObject copy = Instantiate(visual.gameObject, holder.transform);
        foreach (var script in copy.GetComponentsInChildren<MonoBehaviour>(true)) DestroyImmediate(script);
        foreach (var col in copy.GetComponentsInChildren<Collider>(true)) DestroyImmediate(col);

        foreach (var r in copy.GetComponentsInChildren<Renderer>(true))
        {
            r.gameObject.SetActive(true);
            r.enabled = true;
            r.forceRenderingOff = false;
            r.shadowCastingMode = ShadowCastingMode.On;
            if (r is SkinnedMeshRenderer smr) smr.updateWhenOffscreen = true;
        }

        // tâm xoay đặt ở giữa thân; model (gốc ở chân) lệch xuống
        pivot = new GameObject("FinisherDouble").transform;
        pivot.position = startPoint;
        doubleRoot = copy.transform;
        Vector3 worldScale = visual.transform.lossyScale;
        doubleRoot.SetParent(pivot, false);
        doubleRoot.localRotation = Quaternion.identity;
        doubleRoot.localScale = worldScale;
        doubleRoot.localPosition = new Vector3(0f, -0.9f, 0f);
        Destroy(holder);

        doubleAnimator = copy.GetComponentInChildren<Animator>(true);
        if (doubleAnimator != null)
        {
            doubleAnimator.updateMode = AnimatorUpdateMode.UnscaledTime; // vẫn cử động khi thế giới bị làm chậm
            doubleAnimator.applyRootMotion = false;
            if (doubleAnimator.runtimeAnimatorController != null) doubleAnimator.SetBool("isFalling", true);

            // Model có độ lệch riêng bên trong: đưa xương hông về đúng tâm xoay, nếu không cú xoay sẽ văng vòng tròn
            if (doubleAnimator.isHuman)
            {
                doubleAnimator.Update(0f);
                Transform hips = doubleAnimator.GetBoneTransform(HumanBodyBones.Hips);
                if (hips != null) doubleRoot.position -= hips.position + Vector3.up * 0.15f - pivot.position;
            }
        }

        swordLeft = FindDeep(doubleRoot, "ThirdPersonSword_Left");
        swordRight = FindDeep(doubleRoot, "ThirdPersonSword_Right");

        Shader sh = Shader.Find("Sprites/Default");
        if (sh == null) sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        lineMaterial = sh != null ? new Material(sh) : null;

        bladeTrails.Clear();
        AddBladeTrail(swordLeft);
        AddBladeTrail(swordRight);

        var cableGo = new GameObject("FinisherCable");
        cableGo.transform.SetParent(pivot, false);
        cable = cableGo.AddComponent<LineRenderer>();
        cable.positionCount = 2;
        cable.widthMultiplier = 0.035f;
        cable.shadowCastingMode = ShadowCastingMode.Off;
        if (lineMaterial != null) cable.sharedMaterial = lineMaterial;
        cable.startColor = cable.endColor = new Color(0.12f, 0.12f, 0.13f, 1f);
        cable.enabled = false;
    }

    static Transform FindDeep(Transform root, string name)
    {
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == name) return t;
        return null;
    }

    void AddBladeTrail(Transform sword)
    {
        if (sword == null) return;
        var tip = new GameObject("BladeTrail").transform;
        tip.SetParent(sword, false);
        tip.localPosition = new Vector3(0f, 0f, 0.9f);
        var trail = tip.gameObject.AddComponent<TrailRenderer>();
        trail.widthMultiplier = 0.55f;
        trail.widthCurve = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0f));
        trail.minVertexDistance = 0.04f;
        trail.shadowCastingMode = ShadowCastingMode.Off;
        if (lineMaterial != null) trail.sharedMaterial = lineMaterial;
        trail.startColor = new Color(0.95f, 0.98f, 1f, 0.9f);
        trail.endColor = new Color(0.75f, 0.85f, 1f, 0f);
        trail.emitting = false;
        bladeTrails.Add(trail);
    }

    void BuildCamera()
    {
        var go = new GameObject("FinisherCamera");
        cine = go.AddComponent<Camera>();
        cine.CopyFrom(firstPerson);
        cine.nearClipPlane = 0.1f;
        cine.depth = firstPerson.depth + 5f;
        var source = firstPerson.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
        if (source != null)
        {
            var data = go.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            data.renderPostProcessing = source.renderPostProcessing;
            data.antialiasing = source.antialiasing;
        }
        cine.transform.SetPositionAndRotation(firstPerson.transform.position, firstPerson.transform.rotation);
        firstPerson.enabled = false;
    }

    // Hai dải đen điện ảnh + lớp loé sáng
    void BuildOverlay()
    {
        overlay = new GameObject("FinisherOverlay");
        var canvas = overlay.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 400;

        flash = NewImage("Flash", new Color(1f, 1f, 1f, 0f));
        Stretch(flash.rectTransform, 0f, 0f, 1f, 1f);
        barTop = NewImage("BarTop", Color.black).rectTransform;
        barBottom = NewImage("BarBottom", Color.black).rectTransform;
        SetBars(0f);
    }

    Image NewImage(string name, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(overlay.transform, false);
        var img = go.AddComponent<Image>();
        img.color = color;
        img.raycastTarget = false;
        return img;
    }

    static void Stretch(RectTransform rt, float x0, float y0, float x1, float y1)
    {
        rt.anchorMin = new Vector2(x0, y0);
        rt.anchorMax = new Vector2(x1, y1);
        rt.offsetMin = rt.offsetMax = Vector2.zero;
    }

    void SetBars(float k)
    {
        float h = 0.11f * k;
        Stretch(barTop, 0f, 1f - h, 1f, 1f);
        Stretch(barBottom, 0f, 0f, 1f, h);
    }

    // ---------- Diễn ----------
    void Enter(Phase next)
    {
        phase = next;
        phaseTime = 0f;
        switch (next)
        {
            case Phase.Lock:
                GameAudio.Play2D(Sfx.HookFire, 1f, 0.8f);
                break;
            case Phase.Dash:
                GameAudio.Play2D(Sfx.GasBurst, 1f, 0.9f);
                break;
            case Phase.Slash:
                GameAudio.Play2D(Sfx.Slash, 1f, 0.8f);
                break;
            case Phase.Freeze:
                Impact();
                break;
            case Phase.Aftermath:
                GameAudio.Play2D(Sfx.Slash, 0.6f, 1.5f);
                break;
        }
    }

    float Duration(Phase p)
    {
        switch (p)
        {
            case Phase.Lock: return lockTime;
            case Phase.Dash: return dashTime;
            case Phase.Slash: return slashTime;
            case Phase.Freeze: return freezeTime;
            default: return aftermathTime;
        }
    }

    float ScaleFor(Phase p)
    {
        if (p == Phase.Freeze) return freezeScale;
        return p == Phase.Aftermath ? aftermathScale : slowScale;
    }

    // Nhát chém cắt qua gáy: hạ titan thật
    void Impact()
    {
        KillTarget();
        Vector3 wound = Vector3.Lerp(napePoint, cutPoint, 0.75f); // máu phun ở mặt da, không bị đầu che
        GameVfx.Blood(wound, titanBack + flightDir * 0.6f + Vector3.up * 0.7f, 1f);
        GameVfx.Blood(wound, titanBack * 0.5f - flightDir * 0.5f + Vector3.up, 0.8f);
        GameVfx.Steam(wound, 1.3f, 3f);
        GameAudio.Play2D(Sfx.SlashHit, 1f);
        GameAudio.Play2D(Sfx.Impact, 1f, 0.6f);
    }

    void KillTarget()
    {
        if (killed) return;
        killed = true;
        if (target == null || target.IsDead) return;
        target.enabled = true;
        target.KillByNape();
    }

    void Update()
    {
        if (!Playing) return;
        // bị ngắt (thắng / thua / chết) hoặc titan biến mất -> dọn ngay
        if ((gm != null && gm.Current != GameManager.State.Playing) || (!killed && (target == null || target.IsDead)))
        {
            Cleanup(false);
            return;
        }

        // giới hạn dt để khung hình bị khựng không làm nhảy cóc cả cảnh
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
        totalTime += dt;
        phaseTime += dt;

        Time.timeScale = ScaleFor(phase);
        Time.fixedDeltaTime = 0.02f * Time.timeScale;

        if (totalTime > 0.3f && GameInput.GetKeyDown(skipKey))
        {
            KillTarget();
            Cleanup(true);
            return;
        }

        if (phaseTime >= Duration(phase))
        {
            if (phase == Phase.Aftermath) { Cleanup(true); return; }
            Enter(phase + 1);
        }
    }

    void LateUpdate()
    {
        if (!Playing || pivot == null || cine == null) return;
        Animate(Mathf.Min(Time.unscaledDeltaTime, 0.05f));
    }

    static float Ease(float t) { t = Mathf.Clamp01(t); return t * t * (3f - 2f * t); }

    void Animate(float dt)
    {
        float u = Mathf.Clamp01(phaseTime / Mathf.Max(0.01f, Duration(phase)));
        Vector3 toEntry = (entryPoint - startPoint).normalized;
        Vector3 pos;
        Quaternion rot;
        bool spinning = false;
        float armSpread = 0f;

        switch (phase)
        {
            case Phase.Lock:
                pos = startPoint + toEntry * (0.6f * u);
                rot = Facing(toEntry, bodyLean * 0.3f * u);
                break;

            case Phase.Dash:
            {
                // đường cong Bezier: từ chỗ đứng, vòng lên cao rồi lao vào điểm vào chém
                Vector3 a = startPoint + toEntry * 0.6f;
                Vector3 c = entryPoint - flightDir * 4f + Vector3.up * 3.5f;
                float e = u * u * (2f - u); // tăng tốc dần
                pos = Bezier(a, c, entryPoint, e);
                Vector3 vel = (Bezier(a, c, entryPoint, Mathf.Min(1f, e + 0.02f)) - Bezier(a, c, entryPoint, Mathf.Max(0f, e - 0.02f))).normalized;
                rot = Facing(vel, bodyLean * Mathf.Lerp(0.3f, 1f, u));
                armSpread = u;
                break;
            }

            case Phase.Slash:
            case Phase.Freeze:
            {
                // cắt qua gáy: chậm lại đúng lúc lưỡi kiếm chạm
                float k = phase == Phase.Freeze ? 1f : u;
                float e = k < 0.5f ? Mathf.Lerp(0f, 0.5f, Ease(k * 2f)) : Mathf.Lerp(0.5f, 0.56f, (k - 0.5f) * 2f);
                if (phase == Phase.Slash && u > 0.85f) e = Mathf.Lerp(e, 0.58f, (u - 0.85f) / 0.15f);
                Vector3 mid = cutPoint + Vector3.up * 0.15f;
                pos = Bezier(entryPoint, mid * 2f - (entryPoint + exitPoint) * 0.5f, exitPoint, phase == Phase.Freeze ? 0.58f : e);
                rot = Facing(flightDir, bodyLean) * Quaternion.identity;
                spinning = true;
                armSpread = 1f;
                break;
            }

            default: // Aftermath: lướt ra khỏi titan
            {
                Vector3 mid = cutPoint + Vector3.up * 0.15f;
                Vector3 control = mid * 2f - (entryPoint + exitPoint) * 0.5f;
                float e = Mathf.Lerp(0.58f, 1f, Ease(u));
                pos = Bezier(entryPoint, control, exitPoint, e) + flightDir * (3f * u);
                rot = Facing(flightDir, bodyLean * (1f - 0.6f * u));
                armSpread = 1f - u * 0.5f;
                break;
            }
        }

        // xoay người quanh trục hướng bay
        if (spinning)
        {
            float k = phase == Phase.Freeze ? 1f : u;
            float angle = 360f * spins * Ease(k);
            rot = Quaternion.AngleAxis(angle * -side, flightDir) * rot;
        }

        pivot.SetPositionAndRotation(pos, rot);
        PoseArms(armSpread);
        PoseSwords();

        bool trailOn = phase == Phase.Slash || phase == Phase.Aftermath;
        foreach (var tr in bladeTrails)
        {
            if (tr == null) continue;
            // TrailRenderer tính theo thời gian game: quy đổi để vệt luôn dài ~0.16 giây thật
            tr.time = 0.16f * Mathf.Max(0.001f, Time.timeScale);
            tr.emitting = trailOn;
        }

        if (cable != null)
        {
            bool on = phase == Phase.Lock || phase == Phase.Dash;
            cable.enabled = on;
            if (on)
            {
                cable.SetPosition(0, pos);
                float reach = phase == Phase.Lock ? Mathf.Clamp01(u * 2.5f) : 1f;
                cable.SetPosition(1, Vector3.Lerp(pos, napePoint, reach));
            }
        }

        AnimateCamera(u, pos, dt);
        AnimateOverlay(u);
    }

    // Người ngả theo hướng bay: thẳng đứng nhìn về hướng bay, rồi chúi thân xuống `lean` độ
    static Quaternion Facing(Vector3 dir, float lean)
    {
        Vector3 flat = Vector3.ProjectOnPlane(dir, Vector3.up);
        if (flat.sqrMagnitude < 0.001f) flat = Vector3.forward;
        return Quaternion.LookRotation(flat.normalized, Vector3.up) * Quaternion.Euler(lean, 0f, 0f);
    }

    static Vector3 Bezier(Vector3 a, Vector3 b, Vector3 c, float t)
    {
        float m = 1f - t;
        return a * (m * m) + b * (2f * m * t) + c * (t * t);
    }

    // Dang hai tay cầm kiếm ra hai bên (chồng lên animation đang chạy)
    void PoseArms(float weight)
    {
        if (doubleAnimator == null || !doubleAnimator.isHuman || weight <= 0.01f) return;
        PoseArm(HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, -1f, weight);
        PoseArm(HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand, 1f, weight);
    }

    void PoseArm(HumanBodyBones upperBone, HumanBodyBones lowerBone, HumanBodyBones handBone, float s, float weight)
    {
        Transform upper = doubleAnimator.GetBoneTransform(upperBone);
        Transform lower = doubleAnimator.GetBoneTransform(lowerBone);
        Transform hand = doubleAnimator.GetBoneTransform(handBone);
        if (upper == null || lower == null || hand == null) return;
        Aim(upper, lower, pivot.TransformDirection(new Vector3(0.95f * s, -0.15f, 0.2f).normalized), weight);
        Aim(lower, hand, pivot.TransformDirection(new Vector3(0.9f * s, 0.05f, 0.42f).normalized), weight);
    }

    static void Aim(Transform bone, Transform child, Vector3 desired, float weight)
    {
        Vector3 current = child.position - bone.position;
        if (current.sqrMagnitude < 0.000001f) return;
        Quaternion full = Quaternion.FromToRotation(current.normalized, desired) * bone.rotation;
        bone.rotation = Quaternion.Slerp(bone.rotation, full, weight);
    }

    void PoseSwords()
    {
        if (doubleAnimator == null || !doubleAnimator.isHuman) return;
        PoseSword(swordLeft, HumanBodyBones.LeftHand, HumanBodyBones.LeftLowerArm, -1f);
        PoseSword(swordRight, HumanBodyBones.RightHand, HumanBodyBones.RightLowerArm, 1f);
    }

    void PoseSword(Transform sword, HumanBodyBones handBone, HumanBodyBones forearmBone, float s)
    {
        if (sword == null) return;
        Transform hand = doubleAnimator.GetBoneTransform(handBone);
        Transform forearm = doubleAnimator.GetBoneTransform(forearmBone);
        if (hand == null || forearm == null) return;
        Vector3 dir = (hand.position - forearm.position).normalized;
        Vector3 up = Vector3.Cross(dir, pivot.right * s);
        if (up.sqrMagnitude < 0.001f) up = pivot.up;
        sword.SetPositionAndRotation(hand.position + dir * 0.055f, Quaternion.LookRotation(dir, up.normalized));
    }

    // Ba góc máy: bám sau vai khi lao tới, cận cảnh xoay quanh gáy khi chém, lùi ra toàn cảnh khi titan đổ
    void AnimateCamera(float u, Vector3 actor, float dt)
    {
        Vector3 across = Vector3.Cross(Vector3.up, titanBack).normalized * side;
        Vector3 desired, look;
        float fov;
        bool cut = false;

        if (phase == Phase.Lock || phase == Phase.Dash)
        {
            Vector3 travel = Vector3.ProjectOnPlane(entryPoint - startPoint, Vector3.up).normalized;
            Vector3 camSide = Vector3.Cross(Vector3.up, travel).normalized * side;
            float k = phase == Phase.Lock ? u * 0.3f : 0.3f + u * 0.7f;
            desired = actor - travel * Mathf.Lerp(3.2f, 4.6f, k) + camSide * Mathf.Lerp(1.6f, 3f, k) + Vector3.up * Mathf.Lerp(1.1f, 0.7f, k);
            look = Vector3.Lerp(actor, napePoint, 0.3f);
            fov = Mathf.Lerp(52f, 70f, k);
        }
        else if (phase == Phase.Slash || phase == Phase.Freeze)
        {
            float k = phase == Phase.Freeze ? 1f : u;
            float angle = Mathf.Lerp(-28f, 28f, Ease(k)) * side;
            Vector3 dir = Quaternion.AngleAxis(angle, Vector3.up) * (titanBack * 0.9f + across * 0.3f).normalized;
            float radius = Mathf.Lerp(5.6f, 4f, k);
            desired = cutPoint + dir * radius + Vector3.up * Mathf.Lerp(1.7f, 0.6f, k);
            look = Vector3.Lerp(cutPoint, actor, 0.55f);
            fov = phase == Phase.Freeze ? 42f : Mathf.Lerp(56f, 46f, k);
            cut = phase == Phase.Slash && phaseTime <= dt + 0.0001f; // chuyển cảnh dứt khoát
        }
        else
        {
            Vector3 dir = (titanBack * 0.75f + across * 0.85f).normalized;
            float distance = Mathf.Lerp(titanHeight * 0.85f, titanHeight * 1.35f, Ease(u));
            Vector3 center = napePoint - Vector3.up * (titanHeight * 0.3f);
            desired = center + dir * distance + Vector3.up * (titanHeight * 0.22f);
            look = Vector3.Lerp(Vector3.Lerp(center, actor, 0.45f), center, u);
            fov = 55f;
            cut = phaseTime <= dt + 0.0001f;
        }

        // không để máy chui vào tường: kéo lại gần điểm nhìn
        Vector3 fromLook = desired - look;
        float len = fromLook.magnitude;
        if (len > 0.1f && Blocked(look, fromLook / len, len, out float hitDistance))
            desired = look + fromLook / len * Mathf.Max(1.4f, hitDistance - 0.25f);

        if (cut || dt <= 0f)
        {
            cine.transform.position = desired;
            cine.transform.rotation = Quaternion.LookRotation(look - desired, Vector3.up);
            cine.fieldOfView = fov;
            return;
        }
        float blend = 1f - Mathf.Exp(-11f * dt);
        cine.transform.position = Vector3.Lerp(cine.transform.position, desired, blend);
        cine.transform.rotation = Quaternion.Slerp(cine.transform.rotation,
            Quaternion.LookRotation(look - cine.transform.position, Vector3.up), 1f - Mathf.Exp(-16f * dt));
        cine.fieldOfView = Mathf.Lerp(cine.fieldOfView, fov, blend);

        // rung mạnh đúng lúc chém trúng rồi tắt dần
        if (GameSettings.ScreenShake && (phase == Phase.Freeze || (phase == Phase.Aftermath && phaseTime < 0.35f)))
        {
            float amp = phase == Phase.Freeze ? 0.13f : 0.13f * (1f - phaseTime / 0.35f);
            cine.transform.position += Random.insideUnitSphere * amp;
        }
    }

    void AnimateOverlay(float u)
    {
        if (overlay == null) return;
        SetBars(phase == Phase.Lock ? Ease(u) : 1f);
        float a = 0f;
        if (phase == Phase.Freeze) a = Mathf.Lerp(0.75f, 0f, u * 1.6f);
        flash.color = new Color(1f, 1f, 1f, a);
    }

    // ---------- Kết thúc ----------
    // completed = true: đưa người chơi tới điểm bay ra và cho đà bay tiếp
    void Cleanup(bool completed)
    {
        if (!Playing) return;
        Playing = false;

        if (target != null)
        {
            if (!target.IsDead)
            {
                target.enabled = true;
                if (napeMarker != null) napeMarker.enabled = true;
            }
        }

        if (cine != null) Destroy(cine.gameObject);
        if (pivot != null) Destroy(pivot.gameObject);
        if (overlay != null) Destroy(overlay);
        if (lineMaterial != null) Destroy(lineMaterial);
        cine = null; pivot = null; overlay = null; cable = null; lineMaterial = null;
        bladeTrails.Clear();

        if (firstPerson != null) firstPerson.enabled = true;
        if (viewmodel != null) viewmodel.SetActive(viewmodelWasActive);
        foreach (var r in hiddenRenderers) if (r != null) r.forceRenderingOff = false;
        hiddenRenderers.Clear();
        foreach (var c in hiddenCanvases) if (c != null) c.enabled = true;
        hiddenCanvases.Clear();
        if (observer != null) observer.enabled = thirdPersonWasEnabled;
        if (health != null) health.DamageMultiplier = damageBefore;

        odm.suspended = suspendedBefore;
        odm.ResetMotion();
        if (completed) LaunchPlayer();

        // chỉ trả thời gian khi game vẫn đang chơi (thắng / thua / tạm dừng tự quản lý timeScale)
        if (gm == null || gm.Current == GameManager.State.Playing)
        {
            Time.timeScale = 1f;
            Time.fixedDeltaTime = 0.02f;
        }
        target = null;
    }

    void LaunchPlayer()
    {
        // tìm chỗ trống để đặt người chơi: điểm bay ra, rồi cao dần phía trên gáy
        Vector3 dir = Vector3.ProjectOnPlane(flightDir, Vector3.up).normalized;
        Vector3[] candidates =
        {
            exitPoint + flightDir * 2f,
            exitPoint + Vector3.up * 3f,
            napePoint + titanBack * 3f + Vector3.up * 4f,
            startPoint + Vector3.up * 1f
        };
        Vector3 spot = candidates[candidates.Length - 1];
        foreach (var c in candidates)
            if (!Occupied(c)) { spot = c; break; }

        bool wasEnabled = body != null && body.enabled;
        if (body != null) body.enabled = false;
        transform.position = spot;
        if (body != null) body.enabled = wasEnabled;
        Physics.SyncTransforms();

        odm.FaceDirection(dir); // nhìn theo hướng đang bay ra để chơi tiếp liền mạch
        odm.AddImpulse(dir * exitSpeed + Vector3.up * exitLift);
    }

    bool Occupied(Vector3 point)
    {
        foreach (var col in Physics.OverlapCapsule(point - Vector3.up * 0.5f, point + Vector3.up * 0.5f, 0.55f, ~0, QueryTriggerInteraction.Ignore))
            if (!col.transform.IsChildOf(transform)) return true;
        return false;
    }

    void OnDisable()
    {
        if (Playing) Cleanup(false);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { Playing = false; }
}
