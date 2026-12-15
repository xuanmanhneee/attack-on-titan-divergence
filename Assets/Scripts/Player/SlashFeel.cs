using UnityEngine;

// "Cảm giác" của cú chém: vệt kiếm, dừng hình, rung + giật camera, giật FOV, máu và hơi nước,
// âm thanh nhiều lớp, giữ đà xuyên qua mục tiêu. Chỉ là phản hồi, KHÔNG đổi luật chơi.
// Mọi thông số chỉnh được trong Inspector. Tốc độ lúc chém quyết định độ mạnh của hiệu ứng.
// PlayerCombat gọi Swing() mỗi lần vung kiếm, NapeHit() / BodyHit() khi trúng.
//
// Chạy trước mọi script khác (order -500) để gỡ độ lệch camera của khung trước,
// rồi LateUpdate cộng độ lệch mới sau khi ODMController đã đặt góc nhìn -> không bao giờ cộng dồn.
[DefaultExecutionOrder(-500)]
[RequireComponent(typeof(ODMController))]
public class SlashFeel : MonoBehaviour
{
    [Header("Độ mạnh theo tốc độ (m/s)")]
    public float softSpeed = 8f;     // chậm hơn mức này: hiệu ứng yếu nhất
    public float hardSpeed = 35f;    // từ mức này: hiệu ứng mạnh nhất

    [Header("Dừng hình (giây thời gian thật)")]
    public float napeStopMin = 0.07f;
    public float napeStopMax = 0.14f;
    public float bodyStop = 0.03f;
    [Range(0.01f, 0.3f)] public float stopTimeScale = 0.04f;

    [Header("Rung và giật camera")]
    [Range(0f, 1f)] public float napeShakeMin = 0.5f;
    [Range(0f, 1f)] public float napeShakeMax = 1f;
    [Range(0f, 1f)] public float bodyShake = 0.25f;
    public float kickRoll = 5f;          // độ nghiêng giật theo hướng chém
    public float kickPitch = 3f;         // độ chúi xuống
    public float kickReturn = 9f;        // tốc độ trả về
    public float fovKickMin = 6f;
    public float fovKickMax = 14f;       // ODMController tự kéo FOV về

    [Header("Giữ đà (chỉ khi đang trên không)")]
    public float boostForward = 9f;      // m/s cộng thêm theo hướng đang bay
    public float boostUp = 5f;           // m/s nảy lên để bay tiếp

    [Header("Vệt kiếm")]
    public float trailTime = 0.2f;
    public float trailWidth = 0.05f;
    public Color trailColor = new Color(0.92f, 0.96f, 1f, 0.9f);

    // TimeFocus đọc cờ này để không ghi đè timeScale trong lúc dừng hình
    public static bool HitStopActive { get; private set; }

    const int TrailPoints = 24;

    ODMController odm;
    Camera cam;
    readonly CameraShake shake = new CameraShake { Decay = 3.2f };

    float stopLeft;
    float timeScaleBeforeStop = 1f;

    float rollKick, pitchKick;
    bool offsetApplied;
    Quaternion baseRotation;

    LineRenderer trail;
    Material trailMaterial;
    float trailLeft;
    float trailSide = 1f;   // đổi chiều mỗi nhát: phải->trái rồi trái->phải
    float trailPower = 0.5f;

    void Awake()
    {
        odm = GetComponent<ODMController>();
    }

    // 0..1: cú chém này mạnh tới đâu
    float Power()
    {
        return Mathf.InverseLerp(softSpeed, hardSpeed, odm.Speed);
    }

    // ---------- API cho PlayerCombat ----------
    public void Swing()
    {
        trailSide = -trailSide;
        trailPower = 0.5f;
        trailLeft = trailTime;
    }

    public void NapeHit(Vector3 point)
    {
        float p = Power();
        trailPower = 1f;
        trailLeft = trailTime;

        shake.Add(Mathf.Lerp(napeShakeMin, napeShakeMax, p));
        Kick(1f + p * 0.5f);
        Camera c = Cam();
        if (c != null) c.fieldOfView += Mathf.Lerp(fovKickMin, fovKickMax, p);

        // máu phụt + hơi nước (hạt chạy theo thời gian game nên gần như đứng lại lúc dừng hình)
        // máu phụt về phía người chơi, theo hướng nhát chém và hơi lên trên
        Vector3 spray = (odm.cameraTransform.position - point).normalized * 0.5f + odm.cameraTransform.right * (trailSide * 0.7f) + Vector3.up * 0.6f;
        GameVfx.Blood(point, spray, Mathf.Lerp(0.55f, 1f, p));
        GameVfx.Steam(point, 0.9f, 2.5f);

        // lớp âm thanh: tiếng phập trầm + tiếng thép sáng
        GameAudio.Play2D(Sfx.Impact, Mathf.Lerp(0.6f, 1f, p), 0.65f);
        GameAudio.Play2D(Sfx.Slash, 0.5f, 1.45f);

        if (!odm.IsGrounded)
        {
            Vector3 dir = odm.Velocity.sqrMagnitude > 1f ? odm.Velocity.normalized : odm.cameraTransform.forward;
            odm.AddImpulse(dir * (boostForward * Mathf.Lerp(0.6f, 1f, p)) + Vector3.up * boostUp);
        }

        HitStop(Mathf.Lerp(napeStopMin, napeStopMax, p));
    }

    // Rung camera do đòn của titan giáng xuống gần người chơi.
    public void Rumble(float amount) => shake.Add(amount);

    public void BodyHit(Vector3 point)
    {
        trailPower = 0.75f;
        shake.Add(bodyShake);
        Kick(0.4f);
        GameVfx.Blood(point, (odm.cameraTransform.position - point).normalized + Vector3.up * 0.4f, 0.15f);
        GameAudio.Play2D(Sfx.Impact, 0.35f, 0.9f);
        HitStop(bodyStop);
    }

    // ---------- Dừng hình ----------
    void HitStop(float seconds)
    {
        if (seconds <= 0f || Time.timeScale <= 0f) return; // đang tạm dừng / biến hình thì không đụng vào
        if (!HitStopActive) timeScaleBeforeStop = Time.timeScale;
        HitStopActive = true;
        stopLeft = Mathf.Max(stopLeft, seconds);
        Time.timeScale = stopTimeScale;
    }

    void EndHitStop()
    {
        if (!HitStopActive) return;
        HitStopActive = false;
        stopLeft = 0f;
        // Chỉ trả lại nếu không ai khác đổi timeScale trong lúc dừng (pause, thắng/thua, biến hình)
        if (Mathf.Approximately(Time.timeScale, stopTimeScale)) Time.timeScale = timeScaleBeforeStop;
    }

    // ---------- Camera ----------
    Camera Cam()
    {
        if (cam == null && odm.cameraTransform != null) cam = odm.cameraTransform.GetComponent<Camera>();
        return cam;
    }

    void Kick(float strength)
    {
        if (!GameSettings.ScreenShake) return;
        rollKick = trailSide * kickRoll * strength;
        pitchKick = kickPitch * strength;
    }

    void RemoveCameraOffset()
    {
        if (!offsetApplied) return;
        offsetApplied = false;
        if (odm.cameraTransform != null) odm.cameraTransform.localRotation = baseRotation;
    }

    void Update()
    {
        RemoveCameraOffset();

        if (HitStopActive)
        {
            stopLeft -= Time.unscaledDeltaTime;
            if (stopLeft <= 0f || !Mathf.Approximately(Time.timeScale, stopTimeScale)) EndHitStop();
        }
    }

    void LateUpdate()
    {
        float dt = Time.unscaledDeltaTime;
        UpdateTrail(dt);

        shake.Update(dt);
        float decay = Mathf.Exp(-kickReturn * dt);
        rollKick *= decay;
        pitchKick *= decay;

        if (Time.timeScale <= 0f || odm.cameraTransform == null) return;
        float pitch = shake.Pitch + pitchKick;
        float roll = shake.Roll + rollKick;
        if (Mathf.Abs(pitch) < 0.02f && Mathf.Abs(roll) < 0.02f) return;

        baseRotation = odm.cameraTransform.localRotation;
        odm.cameraTransform.localRotation = baseRotation * Quaternion.Euler(pitch, 0f, roll);
        offsetApplied = true;
    }

    // ---------- Vệt kiếm: một cung sáng quét ngang trước mặt ----------
    void BuildTrail()
    {
        var go = new GameObject("SlashTrail");
        go.transform.SetParent(odm.cameraTransform, false);
        trail = go.AddComponent<LineRenderer>();
        trail.useWorldSpace = false;
        trail.positionCount = TrailPoints;
        trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        trail.receiveShadows = false;
        trail.numCapVertices = 2;
        trail.widthCurve = new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(0.7f, 1f), new Keyframe(1f, 0f));
        Shader sh = Shader.Find("Sprites/Default");
        if (sh == null) sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (sh != null)
        {
            trailMaterial = new Material(sh);
            trail.sharedMaterial = trailMaterial;
        }
        trail.enabled = false;
    }

    void UpdateTrail(float dt)
    {
        if (trailLeft <= 0f)
        {
            if (trail != null) trail.enabled = false;
            return;
        }
        if (odm.cameraTransform == null) return;
        if (trail == null) BuildTrail();

        trailLeft -= dt;
        float k = 1f - Mathf.Clamp01(trailLeft / Mathf.Max(0.01f, trailTime)); // 0 -> 1
        float head = Mathf.Clamp01(k * 2.2f);                                  // đầu vệt quét nhanh
        float tail = Mathf.Clamp01(k * 1.6f - 0.6f);                           // đuôi đuổi theo

        for (int i = 0; i < TrailPoints; i++)
        {
            float u = Mathf.Lerp(tail, head, i / (float)(TrailPoints - 1));
            float angle = Mathf.Lerp(70f, -70f, u) * trailSide * Mathf.Deg2Rad;
            float x = Mathf.Sin(angle) * 0.95f;
            float y = Mathf.Lerp(0.22f, -0.3f, u) - Mathf.Cos(angle) * 0.06f;
            float z = 0.75f + Mathf.Cos(angle) * 0.35f;
            trail.SetPosition(i, new Vector3(x, y, z));
        }

        float alpha = trailColor.a * Mathf.Clamp01(trailLeft / (trailTime * 0.5f)) * Mathf.Lerp(0.55f, 1f, trailPower);
        var c = new Color(trailColor.r, trailColor.g, trailColor.b, alpha);
        trail.startColor = new Color(c.r, c.g, c.b, 0f);
        trail.endColor = c;
        trail.widthMultiplier = trailWidth * Mathf.Lerp(0.7f, 1.5f, trailPower);
        trail.enabled = true;
    }

    void OnDisable()
    {
        RemoveCameraOffset();
        EndHitStop();
        shake.Reset();
        rollKick = pitchKick = trailLeft = 0f;
        if (trail != null) trail.enabled = false;
    }

    void OnDestroy()
    {
        if (trailMaterial != null) Destroy(trailMaterial);
    }
}
