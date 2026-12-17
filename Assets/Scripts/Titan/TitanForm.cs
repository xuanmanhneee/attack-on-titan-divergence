using UnityEngine;

// Hoá titan. G = biến hình / trở lại người.
// Khi là titan: tắt hẳn bộ cơ động (không móc, không gas, không kiếm), chỉ chạy bộ và đấm tay đôi.
//   Chuột trái / F = đấm nhanh (luân phiên hai tay)   Chuột phải = đấm mạnh hai tay
//   WASD = đi, Shift = chạy, Space = nhảy
// Đấm trúng gáy gây sát thương gấp 3. Hết giờ hoặc nhấn G lần nữa thì về dạng người và phải chờ hồi.
// Tự gắn vào người chơi bởi GameManager (không dùng ở Chapter 0).
[DisallowMultipleComponent]
[RequireComponent(typeof(ODMController))]
[RequireComponent(typeof(PlayerStamina))]
public class TitanForm : MonoBehaviour
{
    [Header("Biến hình")]
    public KeyCode transformKey = KeyCode.G;
    public float formHeight = 10f;
    public float formRadius = 1.3f;
    // Thời gian titan = (thể lực còn lại sau khi trả phí biến hình) / titanDrainPerSecond. Mọi số liệu ở PlayerStamina.stats.
    public float cooldown = 30f;
    [Tooltip("Thế giới đứng hình sau khi bấm G, diễn animation đưa tay lên miệng cắn (FirstPersonSwordViewmodel.PlayBite). Nhạc titan đã chạy từ đầu đoạn này.")]
    public float biteTime = 2f;
    [Tooltip("Sét vàng tăng dần tới chói sáng, sau đoạn cắn tay. Nếu có Resources/Audio/transform_sfx thì tự lấy (độ dài sfx - biteTime) để sét và sfx kết thúc cùng lúc.")]
    public float lightningTime = 2.2f;
    AudioClip transformSfx;
    AudioSource sfxSource;
    [Tooltip("Sét bắt đầu từ giây này (tay vừa đưa lên miệng), chồng lên đoạn cắn tay chứ không chờ cắn xong.")]
    public float lightningStart = 0.4f;
    const float BaseVideoDelay = 0.6f; // độ trễ video gốc; videoDelay lớn hơn thì kéo dài biến hình thêm phần chênh, video giữ nguyên độ dài
    float videoExtra; // giây kéo thêm khi có video (chốt ở BeginTransform)
    float TransformTotal => (transformSfx != null ? Mathf.Max(biteTime + 1f, transformSfx.length) : biteTime + lightningTime) + videoExtra;
    float LightningTime => Mathf.Max(1f, TransformTotal - lightningStart);
    [Range(0f, 1f)] public float damageTakenMultiplier = 0.5f;

    [Header("Di chuyển")]
    public float walkSpeed = 12f;
    public float runSpeed = 20f;
    public float acceleration = 40f;
    // Titan 10m nên trọng lực phải mạnh hơn người nhiều thì mới thấy "nặng" (độ cao nhảy ~ jumpSpeed^2 / 2g ≈ 4m).
    public float jumpSpeed = 26f;
    public float gravity = -80f;
    [Header("Rung màn hình")]
    public float stepShake = 0.4f;       // rung mỗi bước chân khi chạy (0..1)
    public float landShakeMin = 0.65f;    // rung tiếp đất nhẹ nhất
    public float landShakeScale = 1.8f;     // nhân thêm theo tốc độ rơi
    public float shakeDecay = 2.6f;       // giảm mỗi giây

    [Header("Đấm")]
    public float punchDamage = 45f;
    public float heavyMultiplier = 2f;
    public float napeMultiplier = 3f;
    public float punchReach = 7.5f;
    public float punchAngle = 60f;
    public float punchTime = 0.32f;
    public float heavyPunchTime = 0.55f;
    public float punchCooldown = 0.15f;

    public bool IsTitan => state == State.Transforming || state == State.Titan;
    public bool IsCarryingRock { get; private set; }
    public bool CarryForwardHeld { get; private set; }
    // Dev panel
    public bool DevCanTransform => state == State.Human;
    public float DevCooldownLeft => cooldownLeft;
    public float DevTitanTimeLeft => state == State.Titan ? stateTimer : 0f;
    public void DevResetCooldown() { cooldownLeft = 0f; }
    public void DevRefillTitanTime() { if (state == State.Titan) stateTimer = titanTotal; }
    public void DevForceTransform() { if (state == State.Human && !Cutscene.IsPlaying) { cooldownLeft = 0f; stamina.Set(stamina.Max); BeginTransform(); } }
    public void DevRevert() { if (state == State.Titan) EndTransform(); }
    public bool IsTransforming => state == State.Transforming; // đang đứng hình biến hình: HUD ẩn các dấu trên thế giới

    enum State { Human, Transforming, Titan }
    PlayerStamina stamina;
    float titanStamina;      // thể lực lúc bắt đầu titan (sau phí biến hình)
    float titanTotal = 1f;   // tổng thời gian titan của lần biến hình này
    float humanHealth;       // máu dạng người, cất lại lúc biến hình

    ODMController odm;
    PlayerCombat combat;
    Health health;
    CharacterController controller;
    internal Transform cam;
    ThirdPersonObservationCamera thirdPerson;
    GameManager manager;

    internal TitanFormVisual visual;
    TitanFormCombat punch;
    readonly CameraShake shake = new CameraShake();

    State state = State.Human;
    float stateTimer;     // Transforming: thời gian đã qua. Titan: thời gian còn lại.
    float cooldownLeft;
    internal float flash;

    // Giá trị gốc để khôi phục
    float oldHeight, oldRadius, oldStep;
    Vector3 oldCenter, oldCamLocal;
    float oldNear;
    internal float eyeLocalY;
    static readonly string[] ViewmodelNames = { "ODM_Viewmodel" }; // viewmodel kiếm tự quản: dùng lại làm tay cắn
    readonly System.Collections.Generic.List<GameObject> hiddenViewmodels = new System.Collections.Generic.List<GameObject>();
    FirstPersonSwordViewmodel swordViewmodel;

    // Chuyển động
    Vector3 velocity;
    internal float bobPhase;

    [Header("Model")]
    public string modelName = "AttackTitan";
    // Chỉ dùng khi model không có xương Head / eyeFromHead: camera đứng trước mặt trước nhất của thân.
    public float eyeForward = 0.25f;
    public float eyeUp = 0.1f;

    [Header("Animation đấm (clip Humanoid trong FBX của model)")]
    public string punchClipName = "Punching";
    public float punchAnimSpeed = 0.9f;   // tốc độ phát cú đấm đơn (chuột trái)
    public float comboAnimSpeed = 1f;     // tốc độ phát chuỗi đấm liên hoàn (chuột phải)

    [Header("Animation chạy (clip Humanoid lặp, trong Resources)")]
    [Tooltip("Hạ xác xuống đất thêm bao nhiêu (tỉ lệ chiều cao titan); tăng nếu xác còn lơ lửng.")]
    public float corpseSink = 0.06f;
    [Tooltip("Clip ngã/chết (Humanoid) dùng làm tư thế xác titan để lại khi hoá lại thành người; rỗng = xoay úp 90 độ.")]
    public string dyingClipPath ="Titans/AttackTitanRigged/AttackTitanDying";
    public string runClipPath ="Titans/AttackTitanRigged/AttackTitanTreadmillRunning";
    public string runClipName = "Running";
    public float runAnimSpeed = 1f;       // tốc độ phát clip khi chạy bằng runSpeed (Shift)
    public float minRunAnimSpeed = 0.6f;  // tốc độ phát tối thiểu khi đi chậm
    [Range(0f, 1f)] public float headFollow = 0.6f; // camera đi theo chuyển động đầu của animation bao nhiêu
    // Thu nhỏ xương đầu để camera (đặt trong đầu) không thấy mặt trong của đầu/miệng/tóc.
    // Đổi lại bóng đổ không có đầu; dạng titan chỉ dùng góc nhìn thứ nhất nên không thấy được.
    public bool collapseHead = true;
    // Tư thế thủ của clip giữ nắm đấm sát cằm -> che giữa màn hình. Lúc không đấm thì hạ tay xuống và
    // tách sang hai bên (độ), khi ra đòn giảm dần về 0 để cú đấm vẫn vươn thẳng ra giữa.
    public float guardLowerUpperArm = 12f;
    public float guardLowerForearm = 15f;
    public float guardSpread = 20f;
    public float legSwingAngle = 28f;
    public float kneeBendAngle = 35f;





    void Awake()
    {
        visual = new TitanFormVisual(this);
        punch = new TitanFormCombat(this);
        shake.Decay = shakeDecay;
        odm = GetComponent<ODMController>();
        stamina = GetComponent<PlayerStamina>();
        combat = GetComponent<PlayerCombat>();
        health = GetComponent<Health>();
        controller = GetComponent<CharacterController>();
        thirdPerson = GetComponent<ThirdPersonObservationCamera>();
    }

    void Start()
    {
        // Nạp + Prepare video biến hình theo cài đặt "Cutscene hoá titan" để lúc bấm G không bị khựng khung hình;
        // đổi cài đặt giữa trận thì nạp lại / huỷ ngay (SyncCutsceneVideo).
        watchedMode = GameSettings.TitanCutscene;
        GameSettings.Changed += OnSettingsChanged;
        SyncCutsceneVideo();
        // Giải mã sẵn nhạc biến hình (clip không preload) để Play/seek lúc bấm G không bị trễ.
        transformSfx = Resources.Load<AudioClip>("Audio/transform_sfx");
        if (transformSfx != null && transformSfx.loadState == AudioDataLoadState.Unloaded) transformSfx.LoadAudioData();
        cam = odm.cameraTransform;
        manager = FindAnyObjectByType<GameManager>();
        if (combat == null) combat = GetComponent<PlayerCombat>();
        if (health == null) health = GetComponent<Health>();
        if (thirdPerson == null) thirdPerson = GetComponent<ThirdPersonObservationCamera>();
    }

    void Update()
    {
        // Lúc biến hình thế giới đứng im (timeScale = 0), chỉ đồng hồ thật chạy.
        if (state == State.Transforming) { UpdateFrozenTransform(); return; }
        if (NapeFinisher.Playing) return; // đang diễn cảnh kết liễu: không cho biến hình
        if (cutsceneSyncPending) SyncCutsceneVideo();

        if (Time.timeScale <= 0.0001f) return;
        float dt = Time.deltaTime;

        flash = Mathf.Max(0f, flash - dt * 1.4f);
        if (cooldownLeft > 0f) cooldownLeft -= dt;

        switch (state)
        {
            case State.Human:
                if (GameInput.GetKeyDown(transformKey))
                {
                    if (stamina.Exhausted || stamina.Current < stamina.stats.transformMinStamina) Say("Không đủ thể lực để hoá titan (cần " + Mathf.CeilToInt(stamina.stats.transformMinStamina / stamina.Max * 100f) + "%, đang có " + stamina.Percent + "%)");
                    else if (cooldownLeft > 0f) Say("Chưa thể hoá titan (" + Mathf.CeilToInt(cooldownLeft) + "s)");
                    else if (!Cutscene.IsPlaying) BeginTransform();
                }
                break;

            case State.Titan:
                if (IsCarryingRock)
                {
                    CarryMove(dt);
                    break;
                }

                stateTimer -= dt;
                stamina.Set(titanStamina * Mathf.Clamp01(stateTimer / titanTotal)); // thể lực tụt dần theo thời gian titan còn lại
                TitanLook();
                TitanMove(dt);
                punch.Update(dt);
                if (revertTimer >= 0f)
                {
                    // Sét chạy revertLightning giây rồi mới trả về người (EndTransform bật loá sáng).
                    revertTimer -= dt;
                    if (revertTimer < 0f) EndTransform();
                }
                else if (GameInput.GetKeyDown(transformKey) || stateTimer <= 0f)
                {
                    if (revertLightning > 0.01f)
                    {
                        revertTimer = revertLightning;
                        TransformLightning.Play(transform.position, revertLightning); // có loá trắng: màn hình kín trắng trước khi đổi tay/thân
                        PlayTransformSfx();
                    }
                    else EndTransform();
                }
                break;
        }

        UpdateHud();
    }

    // ================= BIẾN HÌNH =================
    bool frozen; // đang giữ timeScale = 0 vì biến hình
    bool lightningStarted;
    bool videoPlayed;
    bool videoStarted;
    [Tooltip("Tốc độ biến hình khi KHÔNG có video cutscene (cắn tay, sét, sfx đều nhanh lên bấy nhiêu lần). 1 = như cũ.")]
    public float quickTransformSpeed = 3f;
    float transformSpeed = 1f; // 1 khi có video; quickTransformSpeed khi không
    [Tooltip("Lần biến hình đầu của trận: sét chạy bấy nhiêu giây rồi mới phát transform_vfx.")]
    public float videoDelay = 1.5f;
    [Tooltip("Thời gian crossfade (giây) khi nhạc nền chuyển sang đoạn titan lúc video bắt đầu.")]
    public float videoMusicFade = 0.3f;
    TransformVideo transformVideo;
    TransformVideo preparedVideo;
    int loadedMode = -1;      // chế độ cutscene mà preparedVideo đang được chuẩn bị theo
    bool cutsceneSyncPending; // đổi cài đặt lúc đang biến hình: đồng bộ sau khi xong
    bool biteEnded;
    bool bodyBuilt;
    const float BodyAppearAt = TransformLightning.FullWhiteAt; // màn hình trắng kín từ mốc này

    void BuildBody()
    {
        bodyBuilt = true;
        visual.Build();
        shake.Reset();
        punch.Reset();
    }

    void UpdateFrozenTransform()
    {
        // Đang mở menu tạm dừng / kết thúc ván: để GameManager tự quản timeScale, đồng hồ biến hình đứng yên.
        if (manager != null && manager.Current != GameManager.State.Playing) return;

        Time.timeScale = 0f; // chống việc thoát pause trả timeScale về 1 giữa chừng
        stateTimer += Time.unscaledDeltaTime * transformSpeed;

        // Đang bay thì vẫn trượt theo đà trong lúc đứng hình (chạy bằng đồng hồ thật), tắt dần để không khựng.
        if (slideVelocity.sqrMagnitude > 0.01f && controller != null && controller.enabled)
        {
            float sdt = Time.unscaledDeltaTime;
            controller.Move(slideVelocity * sdt);
            slideVelocity *= Mathf.Exp(-slideDrag * sdt);
        }

        // Đứng hình suốt đoạn này. Animation cắn tay chạy 0 -> biteTime. Sét vàng bắt đầu sớm (lightningStart, lúc tay
        // vừa lên miệng) và mạnh dần tới trắng xoá lúc hết transform_sfx; camera nâng lên tầm mắt titan ở cuối.
        if (!lightningStarted && stateTimer >= lightningStart)
        {
            lightningStarted = true;
            TransformLightning.Play(transform.position, LightningTime / transformSpeed);
        }
        // Lần biến hình đầu của trận: sét chạy videoDelay giây rồi mới phát video (video tự loá sáng tới hết).
        if (transformVideo != null && !videoStarted && stateTimer >= lightningStart + videoDelay)
        {
            videoStarted = true;
            // Nhạc nền sang đoạn titan (sau loopEnd) ngay lúc video bắt đầu; video loá sáng kín đúng mốc thân titan hiện ra (BodyAppearAt).
            if (odm.Music != null) odm.Music.SetTitan(true, videoMusicFade, true);
            float untilVideoEnd = LightningTime - videoDelay;
            transformVideo.Begin(untilVideoEnd, LightningTime * BodyAppearAt - videoDelay);
        }
        if (!biteEnded && stateTimer >= biteTime)
        {
            biteEnded = true;
            if (swordViewmodel != null) { swordViewmodel.StopBite(); swordViewmodel.enabled = false; }
        }
        // Màn hình trắng kín từ ~85% đoạn sét: đúng lúc đó mới hiện thân titan và nâng camera lên tầm mắt titan.
        float lp = (stateTimer - lightningStart) / Mathf.Max(0.01f, LightningTime);
        if (!bodyBuilt && lp >= BodyAppearAt) BuildBody();
        float k = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(BodyAppearAt, 1f, lp));
        CameraShake.SetLocalY(cam, Mathf.Lerp(oldCamLocal.y, eyeLocalY, k));
        if (stateTimer >= TransformTotal)
        {
            if (!bodyBuilt) BuildBody();
            Unfreeze();
            velocity = slideVelocity; // đà còn lại sau đoạn trượt
            slideVelocity = Vector3.zero;
            state = State.Titan;
            stamina.Locked = true;
            stamina.Set(stamina.Current - stamina.stats.Cost(stamina.stats.transformCost)); // phí biến hình
            titanStamina = stamina.Current;
            titanTotal = Mathf.Max(1f, titanStamina / Mathf.Max(0.01f, stamina.stats.Cost(stamina.stats.titanDrainPerSecond)));
            stateTimer = titanTotal;
            humanHealth = health.Current;      // cất máu dạng người
            health.SetCurrent(health.maxHealth); // titan luôn đầy máu mỗi lần biến hình
            health.DamageMultiplier = damageTakenMultiplier;
            // Gầm ngay khi transform_sfx vừa hết (cũng là lúc thời gian chạy lại). Chỉ phát khi có file thật
            // Assets/Resources/Audio/Roar.(wav|mp3|ogg); bản tổng hợp mặc định nghe khó chịu nên bỏ qua.
            if (Resources.Load<AudioClip>("Audio/Roar") != null) GameAudio.Play2D(Sfx.Roar, 1f, 1f);
            Say("TITAN! Chuột trái/phải: đấm");
        }
    }

    void Unfreeze()
    {
        if (!frozen) return;
        frozen = false;
        Time.timeScale = 1f;
        Time.fixedDeltaTime = 0.02f;
    }

    void PlayTransformSfx()
    {
        if (transformSfx == null) return;
        if (sfxSource == null)
        {
            sfxSource = gameObject.AddComponent<AudioSource>();
            sfxSource.playOnAwake = false;
            sfxSource.spatialBlend = 0f;
        }
        sfxSource.clip = transformSfx;
        sfxSource.volume = Mathf.Clamp01(GameSettings.Sfx);
        sfxSource.pitch = transformSpeed; // nhanh lên thì sfx cũng nhanh theo để kết thúc cùng lúc
        sfxSource.Play();
    }

    Vector3 slideVelocity;
    [Tooltip("Độ tắt dần của đà trượt trong lúc đứng hình (càng lớn càng dừng nhanh).")]
    public float slideDrag = 1.2f;
    [Tooltip("Giữ đà đang bay khi biến hình / trở lại người (m/s tối đa); 0 = như cũ (mất hết đà).")]
    public float maxCarriedSpeed = 25f;

    void BeginTransform()
    {
        if (cam == null) return;
        // Đà đang bay lúc biến hình: trượt tiếp trong lúc đứng hình, rồi giao cho titan, cuối cùng cho người, để không bị khựng.
        slideVelocity = Vector3.ClampMagnitude(odm.Velocity, maxCarriedSpeed);

        odm.ReleaseAllHooks();
        odm.ResetMotion();
        odm.suspended = true;
        if (combat != null) combat.enabled = false;
        if (thirdPerson != null) thirdPerson.enabled = false; // OnDisable tự thoát camera góc thứ ba

        // Ẩn mọi viewmodel dạng người: bộ cơ động và tay cầm kiếm. Component kiếm tự bật hiển thị mỗi khung
        // (khi cúi xuống / chém) nên phải tắt cả component chứ không chỉ ẩn đối tượng.
        hiddenViewmodels.Clear();
        foreach (string n in ViewmodelNames)
        {
            Transform vm = cam.Find(n);
            if (vm != null && vm.gameObject.activeSelf) { vm.gameObject.SetActive(false); hiddenViewmodels.Add(vm.gameObject); }
        }
        // Viewmodel kiếm vẫn chạy trong đoạn đứng hình để diễn animation đưa tay lên miệng cắn; tắt khi hết biteTime.
        swordViewmodel = GetComponent<FirstPersonSwordViewmodel>();
        // Tốc độ được chốt sau khi biết có phát video hay không (xem bên dưới), nên cắn tay chạy theo biteTime / tốc độ.
        bool willPlayVideo = WantsVideo(GameSettings.TitanCutscene);
        transformSpeed = willPlayVideo ? 1f : Mathf.Max(1f, quickTransformSpeed);
        videoExtra = willPlayVideo ? Mathf.Max(0f, videoDelay - BaseVideoDelay) : 0f;
        if (swordViewmodel != null && swordViewmodel.enabled) swordViewmodel.PlayBite(biteTime / transformSpeed);
        else swordViewmodel = null;

        // Phình capsule giữ nguyên vị trí bàn chân.
        oldHeight = controller.height;
        oldRadius = controller.radius;
        oldCenter = controller.center;
        oldStep = controller.stepOffset;
        float feetY = transform.position.y + oldCenter.y - oldHeight * 0.5f;

        controller.enabled = false;
        controller.height = formHeight;
        controller.radius = formRadius;
        controller.center = Vector3.zero;
        controller.stepOffset = 1.2f;
        transform.position = new Vector3(transform.position.x, feetY + formHeight * 0.5f + 0.05f, transform.position.z);
        controller.enabled = true;

        oldCamLocal = cam.localPosition;
        var titanCam = cam.GetComponent<Camera>();
        if (titanCam != null) { oldNear = titanCam.nearClipPlane; titanCam.nearClipPlane = Mathf.Max(oldNear, 0.3f); } // bán kính 1.3 nên không xuyên tường; near lớn tránh thấy mặt trong đầu
        eyeLocalY = formHeight * 0.5f - 0.9f; // dự phòng nếu model không tải được

        Titan.Lure(transform.position); // tiếng động lớn kéo titan quanh đó tới
        // Thân titan chưa dựng ở đây: chỉ hiện ra khi màn hình đã trắng xoá (BuildBody, xem UpdateFrozenTransform).
        bodyBuilt = false;
        shake.Reset();
        velocity = slideVelocity; // đang bay thì vẫn lao tiếp theo đà thay vì rơi thẳng từ đứng yên
        punch.Reset();

        health.DamageMultiplier = 0f; // bất tử trong lúc biến hình
        // transform_sfx chạy suốt đoạn biến hình (cắn tay + sét); tiếng gầm phát ngay khi nó hết (xem UpdateFrozenTransform).
        if (transformSfx == null) transformSfx = Resources.Load<AudioClip>("Audio/transform_sfx");
        lightningStarted = false;
        biteEnded = false;
        // Tuỳ Cài đặt, transform_vfx.mp4 phát thay cho sét thủ tục (lần đầu của trận / mọi lần / không).
        transformVideo = null;
        videoStarted = false;
        // Cài đặt "Cutscene hoá titan" (chính là video này): 0 = mọi lần, 1 = không, 2 = chỉ lần đầu của trận.
        int mode = GameSettings.TitanCutscene;
        if (WantsVideo(mode))
        {
            transformVideo = preparedVideo != null ? preparedVideo : TransformVideo.Create(mode == 0);
            if (mode != 0) preparedVideo = null; // "xem 1 lần": video tự huỷ sau khi phát; "luôn xem": giữ lại để dùng tiếp
            videoPlayed = transformVideo != null;
            loadedMode = mode == 0 ? 0 : -1;
        }
        PlayTransformSfx();
        // Nhạc titan chạy ngay từ lúc bấm G (crossfade ngắn); lần đầu có video thì dời tới lúc video bắt đầu (UpdateFrozenTransform).
        if (transformVideo == null && odm.Music != null) odm.Music.SetTitan(true, 1f);
        if (GameHud.Current != null) GameHud.Current.HideTitanBar();
        frozen = true;
        Time.timeScale = 0f; // dừng thời gian suốt lúc biến hình (xem UpdateFrozenTransform)
        state = State.Transforming;
        stateTimer = 0f;
        Say("Hoá titan!");
    }

    [Tooltip("Giây sét chạy trước khi trở về người (trước loá sáng); 0 = tắt.")]
    public float revertLightning = 0.9f;
    float revertTimer = -1f;

    void EndTransform(bool leaveCorpse = true)
    {
        revertTimer = -1f;
        if (sfxSource != null) sfxSource.Stop(); // cắt sfx khi biến hình / hoàn nguyên kết thúc
        Unfreeze(); // bị tắt giữa lúc đang đứng hình thì trả thời gian lại
        if (odm != null && odm.Music != null) { odm.Music.SetDuck(1f); odm.Music.SetTitan(false, 2f); }
        float feetY = transform.position.y - formHeight * 0.5f;
        Vector3 feetXZ = transform.position;

        // Để lại xác titan nằm úp, người đứng trên gáy; không có model thì đứng tại chỗ như cũ.
        if (leaveCorpse && state == State.Titan && visual.LeaveCorpse(out Vector3 napeTop))
        {
            feetY = napeTop.y;
            feetXZ = new Vector3(napeTop.x, 0f, napeTop.z);
        }

        controller.enabled = false;
        controller.height = oldHeight;
        controller.radius = oldRadius;
        controller.center = oldCenter;
        controller.stepOffset = oldStep;
        transform.position = new Vector3(feetXZ.x, feetY - oldCenter.y + oldHeight * 0.5f + 0.05f, feetXZ.z);
        controller.enabled = true;

        if (cam != null)
        {
            cam.localPosition = oldCamLocal;
            var humanCam = cam.GetComponent<Camera>();
            if (humanCam != null && oldNear > 0f) humanCam.nearClipPlane = oldNear;
        }
        shake.Reset();
        visual.Destroy();
        punch.Reset();

        foreach (var vm in hiddenViewmodels) if (vm != null) vm.SetActive(true);
        hiddenViewmodels.Clear();
        if (swordViewmodel != null) { swordViewmodel.StopBite(); swordViewmodel.enabled = true; } // LateUpdate của nó tự ẩn/hiện lại tay kiếm
        swordViewmodel = null;
        if (thirdPerson != null) thirdPerson.enabled = true;
        if (combat != null) combat.enabled = true;

        odm.Yaw = transform.eulerAngles.y;
        odm.ResetMotion();
        odm.Velocity = Vector3.ClampMagnitude(velocity, maxCarriedSpeed);
        odm.suspended = false;
        health.DamageMultiplier = 1f;

        // Trả máu dạng người; giữ lại thể lực còn lại (trừ thêm một ít, nhưng luôn còn đủ để chạy)
        if (state == State.Titan && !health.IsDead)
        {
            health.SetCurrent(humanHealth);
            var st = stamina.stats;
            stamina.Set(Mathf.Max(stamina.Current - st.Cost(st.revertCost), st.revertMinStamina));
        }

        if (stamina != null) stamina.Locked = false;
        state = State.Human;
        cooldownLeft = cooldown;
        flash = 1f;
        Say("Trở lại dạng người");
    }

    // ---------- Video cutscene theo cài đặt ----------
    // 0 = luôn xem (giữ trong RAM sau khi phát), 1 = không xem (không nạp), 2 = chỉ lần đầu mỗi trận (phát xong huỷ).
    bool WantsVideo(int mode) { return mode == 0 || (mode == 2 && !videoPlayed); }

    // Chỉ phản ứng khi chính cài đặt cutscene đổi, và chờ người chơi ngừng bấm một lúc mới nạp lại
    // (bấm qua nhiều mục liên tiếp sẽ không nạp / huỷ video dồn dập).
    int watchedMode = -1;
    Coroutine syncRoutine;

    void OnSettingsChanged()
    {
        if (GameSettings.TitanCutscene == watchedMode) return;
        watchedMode = GameSettings.TitanCutscene;
        if (syncRoutine != null) StopCoroutine(syncRoutine);
        syncRoutine = StartCoroutine(SyncCutsceneLater());
    }

    System.Collections.IEnumerator SyncCutsceneLater()
    {
        yield return new WaitForSecondsRealtime(0.5f); // chạy được cả khi đang Pause (timeScale = 0)
        syncRoutine = null;
        SyncCutsceneVideo();
    }

    // Đưa video đã nạp về đúng theo cài đặt hiện tại: không cần thì huỷ, cần mà chưa có thì nạp.
    // Đổi cài đặt thì nạp lại cho khớp chế độ mới. Đang biến hình thì hoãn, vì video đang phát.
    void SyncCutsceneVideo()
    {
        if (state == State.Transforming) { cutsceneSyncPending = true; return; }
        cutsceneSyncPending = false;

        int mode = GameSettings.TitanCutscene;
        if (!WantsVideo(mode))
        {
            if (preparedVideo != null) preparedVideo.Discard();
            preparedVideo = null;
            loadedMode = -1;
            return;
        }
        if (preparedVideo != null && loadedMode == mode) return; // đã nạp đúng chế độ
        if (preparedVideo != null) preparedVideo.Discard();
        preparedVideo = TransformVideo.Create(mode == 0);
        loadedMode = preparedVideo != null ? mode : -1;
    }

    void OnDestroy()
    {
        GameSettings.Changed -= OnSettingsChanged;
        if (preparedVideo != null) preparedVideo.Discard();
    }

    void OnDisable()
    {
        // Bị tắt giữa chừng (đổi scene, chết...): trả mọi thứ về như cũ.
        if (state != State.Human && odm != null && health != null && controller != null)
            EndTransform(false); // đang tắt Player/đổi scene: không được SetParent hay tạo object mới (không để lại xác)
    }

    // Sau khi Animator đã dựng tư thế: thêm bước chân và cho camera đi theo đầu.
    void LateUpdate()
    {
        if (state == State.Human) return;
        visual.LateUpdate();
    }

    // ================= ĐIỀU KHIỂN TITAN =================
    Vector3 carryTarget, pickupPoint;
    internal bool ApproachingRock { get; private set; }
    internal float carryBalance;
    bool carryPaused;
    public float carrySpeed = 1.8f;
    public float carryStepShake = 1f;
    public float carryStepVolume = 1f;

    public void PrepareCarryMission()
    {
        cooldownLeft = 0f;
        if (stamina != null) stamina.Set(stamina.Max);
        if (state == State.Titan) stateTimer = titanTotal;
    }

    public bool BeginCarry(Vector3 target, Vector3 pickup)
    {
        if (state != State.Titan) return false;
        if (!controller.isGrounded) return false;
        carryTarget = target;
        pickupPoint = pickup;
        ApproachingRock = true;
        carryBalance = 0f;
        carryPaused = false;
        CarryForwardHeld = false;
        IsCarryingRock = true;
        punch.Reset();
        velocity = Vector3.zero;
        return true;
    }

    public void SetCarryBalance(float value) { carryBalance = Mathf.Clamp(value, -1f, 1f); }
    public void PauseCarry(bool paused)
    {
        carryPaused = paused;
        if (paused) visual.ReleaseRock();
    }
    public void AddCarryImpact(float amount) { shake.Add(amount); }

    public void ResetCarryPosition(Vector3 groundPosition)
    {
        if (!IsCarryingRock || controller == null) return;
        controller.enabled = false;
        transform.position = groundPosition + Vector3.up * (formHeight * 0.5f + 0.05f);
        controller.enabled = true;
        velocity = Vector3.zero;
        carryBalance = 0f;
    }

    public void EndCarry()
    {
        visual.ReleaseRock();
        ApproachingRock = false;
        IsCarryingRock = false;
        CarryForwardHeld = false;
        carryPaused = false;
        velocity = Vector3.zero;
        if (GameHud.Current != null) GameHud.Current.HideTitanBar();
    }

    void CarryMove(float dt)
    {
        Vector3 toTarget = carryTarget - transform.position;
        toTarget.y = 0f;
        if (toTarget.sqrMagnitude > 0.01f)
        {
            Quaternion wanted = Quaternion.LookRotation(toTarget);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, wanted, 120f * dt);
            odm.Yaw = transform.eulerAngles.y;
        }

        Vector3 step = Vector3.ProjectOnPlane(pickupPoint - transform.position, Vector3.up);
        if (ApproachingRock && step.sqrMagnitude < 0.0025f && controller.isGrounded &&
            Vector3.Angle(transform.forward, toTarget) < 1f)
        {
            ApproachingRock = false;
            velocity = Vector3.zero;
        }
        CarryForwardHeld = !ApproachingRock && !visual.PickingUp && !carryPaused && (GameInput.GetKey(KeyCode.W) || GameInput.GetKey(KeyCode.UpArrow));
        Vector3 flat = new Vector3(velocity.x, 0f, velocity.z);
        if (ApproachingRock)
            flat = Vector3.ClampMagnitude(step / Mathf.Max(dt, 0.001f), carrySpeed);
        else
            flat = Vector3.MoveTowards(flat, CarryForwardHeld ? transform.forward * carrySpeed : Vector3.zero, 4f * dt);
        velocity.x = flat.x;
        velocity.z = flat.z;

        bool grounded = controller.isGrounded;
        if (grounded && velocity.y < 0f) velocity.y = -2f;
        velocity.y += gravity * dt;
        controller.Move(velocity * dt);

        float moveAmount = grounded ? flat.magnitude / carrySpeed : 0f;
        float prevStep = Mathf.Floor(bobPhase / Mathf.PI);
        bobPhase += flat.magnitude * dt * 0.87f;
        if (grounded && Mathf.Floor(bobPhase / Mathf.PI) != prevStep && moveAmount > 0.2f)
        {
            shake.Add(carryStepShake);
            Vector3 foot = transform.position + Vector3.down * (formHeight * 0.5f);
            GameAudio.Play(Sfx.Thud, foot, carryStepVolume, 0.6f);
            GameAudio.Play(Sfx.Footstep, foot, carryStepVolume, 0.5f);
        }
        shake.Update(dt);
        CameraShake.SetLocalY(cam, eyeLocalY + Mathf.Abs(Mathf.Sin(bobPhase)) * 0.35f * moveAmount + shake.Y);
        cam.localRotation = Quaternion.Euler(shake.Pitch, 0f, -carryBalance * 5f + shake.Roll);
        visual.walkAmount = Mathf.MoveTowards(visual.walkAmount, moveAmount, dt * 3f);
        if (visual.punchAnim != null)
        {
            // Giữ khung đứng của graph, dùng bước chân theo quãng đường khi bê đá.
            visual.punchAnim.Locomotion = visual.SupportingRock ? 0f : moveAmount;
            visual.punchAnim.RunSpeed = Mathf.Max(minRunAnimSpeed, moveAmount) * runAnimSpeed;
        }
        if (visual.proc != null)
        {
            visual.proc.walkPhase = bobPhase;
            visual.proc.moveAmount = moveAmount;
        }
    }

    void TitanLook()
    {
        odm.Yaw += GameInput.GetAxis("Mouse X") * odm.mouseSensitivity;
        odm.Pitch -= GameInput.GetAxis("Mouse Y") * odm.mouseSensitivity;
        odm.Pitch = Mathf.Clamp(odm.Pitch, -70f, 40f); // Pitch dương = nhìn xuống; giới hạn 40° để camera không lọt vào model
        transform.rotation = Quaternion.Euler(0f, odm.Yaw, 0f);
        cam.localRotation = Quaternion.Euler(odm.Pitch + shake.Pitch, 0f, shake.Roll);
    }

    void TitanMove(float dt)
    {
        float h = GameInput.GetAxis("Horizontal");
        float v = GameInput.GetAxis("Vertical");
        Vector3 wish = transform.right * h + transform.forward * v;
        if (wish.sqrMagnitude > 1f) wish.Normalize();

        float speed = GameInput.GetKey(KeyCode.LeftShift) ? runSpeed : walkSpeed;
        Vector3 flat = new Vector3(velocity.x, 0f, velocity.z);
        flat = Vector3.MoveTowards(flat, wish * speed, acceleration * dt);
        velocity.x = flat.x;
        velocity.z = flat.z;

        bool grounded = controller.isGrounded;
        if (grounded && velocity.y < 0f) velocity.y = -2f;
        if (grounded && GameInput.GetKeyDown(KeyCode.Space)) velocity.y = jumpSpeed;
        velocity.y += gravity * dt;

        float preMoveVy = velocity.y;
        controller.Move(velocity * dt);

        // Tiếp đất: rơi càng nhanh rung càng mạnh.
        bool nowGrounded = controller.isGrounded;
        if (nowGrounded && !shake.WasGrounded && preMoveVy < -6f)
            shake.Add(Mathf.Clamp01(landShakeMin + (-preMoveVy - 6f) / 30f * landShakeScale));
        shake.WasGrounded = nowGrounded;

        // Bước chân nặng nề: camera nhấp nhô theo nhịp chạy
        float moveAmount = grounded ? flat.magnitude / runSpeed : 0f;
        float prevStep = Mathf.Floor(bobPhase / Mathf.PI);
        bobPhase += flat.magnitude * dt * 0.45f;
        if (grounded && Mathf.Floor(bobPhase / Mathf.PI) != prevStep) shake.Add(stepShake * Mathf.Clamp01(moveAmount * 1.3f)); // mỗi bước chạm đất
        shake.Update(dt);
        float bob = Mathf.Abs(Mathf.Sin(bobPhase)) * 0.35f * moveAmount;
        // Clip chạy đã làm đầu nhấp nhô (camera bám đầu) -> bớt nhấp nhô giả.
        if (visual.punchAnim != null && visual.punchAnim.HasRun) bob *= 1f - visual.punchAnim.RunWeight;
        CameraShake.SetLocalY(cam, eyeLocalY + bob + shake.Y);
        visual.walkAmount = Mathf.MoveTowards(visual.walkAmount, grounded && flat.sqrMagnitude > 0.5f ? flat.magnitude / runSpeed : 0f, dt * 3f);
        if (visual.punchAnim != null)
        {
            bool moving = grounded && flat.sqrMagnitude > 0.5f;
            visual.punchAnim.Locomotion = moving ? Mathf.Clamp01(flat.magnitude / Mathf.Max(0.01f, walkSpeed * 0.5f)) : 0f;
            visual.punchAnim.RunSpeed = Mathf.Max(minRunAnimSpeed, flat.magnitude / Mathf.Max(0.01f, runSpeed)) * runAnimSpeed;
        }
        if (visual.proc != null)
        {
            visual.proc.walkPhase = bobPhase;
            visual.proc.moveAmount = grounded && flat.sqrMagnitude > 0.5f ? 1f : 0f;
        }
    }







    void Say(string m)
    {
        if (manager == null) manager = FindAnyObjectByType<GameManager>();
        if (manager != null) manager.Say(m);
    }

    // ================= HUD =================
    // Thanh titan (thời gian / hồi sức) và loé màn hình nằm trong prefab GameHud; ở đây chỉ đẩy dữ liệu lên.
    void UpdateHud()
    {
        var hud = GameHud.Current;
        if (hud == null) return;

        if (flash > 0f) hud.Flash(new Color(1f, 0.95f, 0.7f), flash);

        bool balanceReady = IsCarryingRock && !ApproachingRock && (visual == null || !visual.PickingUp);
        if (balanceReady)
            hud.SetBalanceBar(carryBalance, "W/↑: tiến    Nhấp A/D hoặc ←/→ liên tục để giữ thăng bằng");
        else if (IsCarryingRock)
            hud.HideTitanBar();
        else if (state == State.Titan)
            hud.SetTitanBar(Mathf.Clamp01(stateTimer / titanTotal),
                "TITAN  " + Mathf.CeilToInt(stateTimer) + "s   (G: trở lại người)", new Color(0.95f, 0.45f, 0.15f, 0.95f));
        else if (state == State.Human && cooldownLeft > 0f)
            hud.SetTitanBar(1f - Mathf.Clamp01(cooldownLeft / cooldown),
                "Hồi sức hoá titan  " + Mathf.CeilToInt(cooldownLeft) + "s", new Color(0.55f, 0.55f, 0.6f, 0.9f));
        else if (state == State.Human)
            hud.SetTitanBar(1f, "G: hoá titan (sẵn sàng)", new Color(1f, 0.82f, 0.15f, 0.95f));
        else hud.HideTitanBar();
    }
}
