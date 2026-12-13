using System;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

public enum TitanAttack { Sweep, Slam, Stomp, Lunge }

// Hoạt ảnh bằng clip Humanoid cho Titan của add-on (TitanModelDef.motionPath), thay TitanProceduralAnim.
// Lo phần nhìn và hình học của đòn đánh (tay/chân đang ở đâu); AI, chọn đòn và sát thương do Titan quyết định.
// Clip bị kéo giãn cho khớp windup / recover nên mốc tay chạm đích luôn là tiến độ 1.
// Mọi clip đi/chạy dùng chung một pha (chân trái chạm đất ở pha 0, chân phải ở 0,5) nên trộn được với nhau,
// và pha chạy theo quãng đường thật để chân không trượt. Đơn vị dài tính theo titan cao 10.
public class TitanMotion : MonoBehaviour
{
    enum Clip { Idle, WalkHunched, WalkUpright, Jog, Slam, Claw, Swipe, Count }

    // Thông số một đòn, dùng chung cho hoạt ảnh và sát thương.
    public struct Move
    {
        public float windup, recover;  // nhân với Titan.windupTime / recoverTime
        public float cooldown;        // giây kể từ khi bắt đầu đòn
        public float from, to;         // khoảng tiến độ tay/chân gây sát thương
        public float radius;           // độ dày vùng trúng quanh tay/chân
        public float shock;            // > 0: sóng chấn sát đất quanh điểm chạm tại tiến độ 1
        public float shake;            // rung camera người chơi khi ra đòn
        internal int clip;             // -1: không có clip, tự dựng trên dáng đứng
        internal float peak, hit, hold; // giây trong clip: lấy đà xa nhất, tới đích, hết lực
        internal float back, forward;  // độ ngả thân ra sau khi lấy đà, đổ về trước khi ra đòn
        internal float twist;          // độ vặn thân (quét tay)
        internal float strike;         // tiến độ bắt đầu bung đòn (1 = chạm)
        internal float coil, drop;     // hạ hông khi lấy đà và khi chạm
        internal float rear, drive;    // dời hông ra sau khi lấy đà, ra trước khi chạm
    }

    // Thứ tự phải khớp enum TitanAttack.
    static readonly Move[] Moves =
    {
        new Move { windup = 1.0f, recover = 0.95f, cooldown = 4.2f, from = 0.90f, to = 1.08f, radius = 1.3f, shake = 0.25f,
                   clip = (int)Clip.Swipe, peak = 0.28f, hit = 0.46f, hold = 0.68f, back = -6f, forward = 14f, twist = 34f,
                   strike = 0.66f, coil = 0.35f, drop = 0.1f, rear = 0.5f, drive = 0.1f },
        new Move { windup = 1.2f, recover = 1.15f, cooldown = 5f, from = 1f, to = 1.1f, radius = 1.3f, shock = 2.2f, shake = 0.6f,
                   clip = (int)Clip.Slam, peak = 0.24f, hit = 0.45f, hold = 0.70f, back = -16f, forward = 14f,
                   strike = 0.76f, coil = 0.1f, drop = 0.35f, rear = 0.6f, drive = 0.5f },
        new Move { windup = 1.0f, recover = 0.85f, cooldown = 7f, from = 1f, to = 1.04f, radius = 1.2f, shock = 2.6f, shake = 0.7f,
                   clip = -1, back = -10f, forward = 18f,
                   strike = 0.82f, coil = 0.25f, drop = 1.1f, rear = 0.3f, drive = 1.1f },
        new Move { windup = 1.15f, recover = 1.15f, cooldown = 9f, from = 0.94f, to = 1.08f, radius = 1.2f, shake = 0.4f,
                   clip = (int)Clip.Claw, peak = 0.50f, hit = 0.645f, hold = 0.69f, back = -4f, forward = 18f,
                   strike = 0.7f, coil = 1.0f, drop = -0.3f, rear = 0.7f, drive = 0.5f },
    };

    public static Move Get(TitanAttack a) => Moves[(int)a];

    // Quãng đường một chu kỳ (2 bước) của từng clip đi/chạy, đo trên Basic Titan.
    const float WalkStride = 6.8f;
    const float RunStride = 28.3f;     // Jog_Fwd_Loop

    const float IdleInWalk = 0.3f;     // trộn dáng đứng vào bước đi: bước ngắn, lê chân
    const float HunchInWalk = 0.6f;
    const float IdleSpeed = 0.45f;     // thở chậm cho ra khổ người lớn
    const float AttackBlendIn = 0.18f;
    const float AttackBlendOut = 0.35f;

    const int N = (int)Clip.Count;
    const int A = 4;

    PlayableGraph graph;
    AnimationMixerPlayable mixer;
    readonly AnimationClipPlayable[] playables = new AnimationClipPlayable[N];
    readonly float[] length = new float[N];
    readonly float[] attackWeight = new float[A];

    Transform root, head, spine, hips, chest;
    readonly Transform[] thigh = new Transform[2], shin = new Transform[2], foot = new Transform[2]; // 0 trái, 1 phải
    TitanFootGrounder grounder;
    readonly Transform[] elbow = new Transform[2], hand = new Transform[2]; // 0 trái, 1 phải
    Vector3 faceLocal;        // hướng mặt trong hệ của xương đầu
    Vector3 lastPos, lastForward;
    float speed, slowSpeed, runBlend, phase, idleTime, look;
    float pitch, roll, attackPitch, attackTwist, dip, shift, side, hop, stompLift, stompPlant;
    Vector3? lookPoint;
    bool released;

    // Điểm dọc tay/chân ở khung này và khung trước, để vùng trúng không lọt giữa hai khung.
    const int Limbs = 8; // tay trái 3 (khuỷu, cổ tay, đầu ngón), tay phải 3, bàn chân (7), ngực (6)
    readonly Vector3[] now = new Vector3[Limbs], prev = new Vector3[Limbs];
    bool sampled;

    // Vừa có một bàn chân chạm đất trong khung này (Titan phát tiếng bước chân).
    public bool Stepped { get; private set; }

    // Tư thế khung này đã đặt xong: lúc hỏi Touches().
    public event Action Posed;

    // Gọi lúc model còn ở tư thế chữ T và root chưa xoay. Thiếu clip hoặc rig thì trả null để dùng hoạt ảnh cũ.
    public static TitanMotion TryCreate(GameObject model, Transform root, Transform nape, string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        var animator = model.GetComponentInChildren<Animator>();
        if (animator == null || animator.avatar == null || !animator.avatar.isValid || !animator.avatar.isHuman) return null;

        var clips = new AnimationClip[N];
        for (int i = 0; i < N; i++)
        {
            clips[i] = Resources.Load<AnimationClip>(path + "/" + (Clip)i);
            if (clips[i] != null) continue;
            Debug.LogWarning("[Titan] Thiếu clip " + path + "/" + (Clip)i + ", dùng hoạt ảnh cũ.");
            return null;
        }

        var m = model.AddComponent<TitanMotion>();
        m.Build(animator, root, nape, clips);
        return m;
    }

    void Build(Animator animator, Transform titanRoot, Transform nape, AnimationClip[] clips)
    {
        root = titanRoot;
        lastPos = root.position;
        lastForward = root.forward;
        head = animator.GetBoneTransform(HumanBodyBones.Head);
        if (head != null) faceLocal = Quaternion.Inverse(head.rotation) * root.forward;
        spine = animator.GetBoneTransform(HumanBodyBones.Spine);
        chest = animator.GetBoneTransform(HumanBodyBones.Chest);
        hips = animator.GetBoneTransform(HumanBodyBones.Hips);
        for (int s = 0; s < 2; s++)
        {
            thigh[s] = animator.GetBoneTransform(s == 0 ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg);
            shin[s] = animator.GetBoneTransform(s == 0 ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg);
            foot[s] = animator.GetBoneTransform(s == 0 ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot);
        }
        elbow[0] = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
        elbow[1] = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
        hand[0] = animator.GetBoneTransform(HumanBodyBones.LeftHand);
        hand[1] = animator.GetBoneTransform(HumanBodyBones.RightHand);

        // Thân khom và cúi khi đánh nên điểm gáy phải đi theo cổ, nếu không sẽ lơ lửng sau lưng.
        Transform neck = animator.GetBoneTransform(HumanBodyBones.Neck);
        if (neck != null && nape != null) nape.SetParent(neck, true);

        animator.applyRootMotion = false;
        animator.runtimeAnimatorController = null;
        animator.cullingMode = AnimatorCullingMode.AlwaysAnimate; // gáy bám xương: ngoài màn hình vẫn phải đúng chỗ

        graph = PlayableGraph.Create("TitanMotion_" + name);
        graph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
        mixer = AnimationMixerPlayable.Create(graph, N);
        for (int i = 0; i < N; i++)
        {
            playables[i] = CreateClip(clips[i]);
            length[i] = clips[i].length;
            graph.Connect(playables[i], 0, mixer, i);
        }

        AnimationPlayableOutput.Create(graph, "Anim", animator).SetSourcePlayable(mixer);

        idleTime = UnityEngine.Random.value * length[0]; // các con không thở cùng nhịp
        phase = UnityEngine.Random.value;
        mixer.SetInputWeight(0, 1f);
        graph.Play();
    }

    AnimationClipPlayable CreateClip(AnimationClip clip)
    {
        var p = AnimationClipPlayable.Create(graph, clip);
        p.SetApplyFootIK(true);
        p.SetSpeed(0); // thời gian do Drive đặt
        return p;
    }

    // Titan gọi mỗi khung khi còn sống. progress: < 0 không đánh, 0..1 đang lấy đà (1 = trúng), 1..2 đang thu về.
    public void Drive(float dt, float progress, TitanAttack attack, Vector3? watch)
    {
        Stepped = false; // đặt trước khi thoát: pause ngay khung bước chân không được lặp tiếng
        if (dt <= 0f) return;
        float k = Mathf.Max(0.1f, root.lossyScale.y);
        lookPoint = watch;

        // --- Đi, chạy: theo quãng đường thật, nên bị tường chặn thì chân cũng dừng
        Vector3 d = root.position - lastPos; d.y = 0f;
        lastPos = root.position;
        float actual = d.magnitude / dt / k;
        speed = Mathf.Lerp(speed, actual, 1f - Mathf.Exp(-8f * dt));
        slowSpeed = Mathf.Lerp(slowSpeed, speed, 1f - Mathf.Exp(-2f * dt));
        float move = Mathf.Clamp01(speed / 0.6f);
        runBlend = Mathf.MoveTowards(runBlend, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(2.5f, 8f, speed)), 2.5f * dt);

        float idleMix = Mathf.Lerp(1f, IdleInWalk * (1f - runBlend), move);
        float stride = Mathf.Lerp(WalkStride * (1f - IdleInWalk), RunStride, runBlend);
        float before = phase;
        phase = Mathf.Repeat(phase + speed / stride * dt, 1f);
        Stepped = progress < 0f && move > 0.5f && (phase < before || (before < 0.5f && phase >= 0.5f));
        idleTime = Mathf.Repeat(idleTime + dt * IdleSpeed, length[0]);

        // --- Đòn đánh
        float total = 0f;
        for (int i = 0; i < A; i++)
        {
            bool on = progress >= 0f && i == (int)attack;
            attackWeight[i] = Mathf.MoveTowards(attackWeight[i], on ? 1f : 0f, dt / (on ? AttackBlendIn : AttackBlendOut));
            total += attackWeight[i];
        }
        float fit = total > 1f ? 1f / total : 1f;
        float rest = 1f - Mathf.Min(1f, total);

        float idle = rest * idleMix, moving = rest * (1f - idleMix);
        for (int i = 0; i < A; i++)
        {
            int clip = Moves[i].clip;
            if (clip < 0) idle += attackWeight[i] * fit;
            else mixer.SetInputWeight(clip, attackWeight[i] * fit);
        }
        if (progress >= 0f)
        {
            int clip = Moves[(int)attack].clip;
            if (clip >= 0) SetTime(playables[clip], AttackTime(Moves[(int)attack], length[clip], progress));
        }

        SetTime(playables[(int)Clip.Idle], idleTime);
        for (int i = (int)Clip.WalkHunched; i <= (int)Clip.Jog; i++) SetTime(playables[i], phase * length[i]);
        mixer.SetInputWeight((int)Clip.Idle, idle);
        mixer.SetInputWeight((int)Clip.WalkHunched, moving * (1f - runBlend) * HunchInWalk);
        mixer.SetInputWeight((int)Clip.WalkUpright, moving * (1f - runBlend) * (1f - HunchInWalk));
        mixer.SetInputWeight((int)Clip.Jog, moving * runBlend);

        Body(dt, progress, attack, move, rest);
    }

    // Phần thân cộng thêm sau clip: nghiêng theo đà; khi đánh thì dồn trọng tâm (hạ, lùi, đổ tới) và nhấc chân giẫm.
    void Body(float dt, float progress, TitanAttack attack, float move, float rest)
    {
        float turn = Vector3.SignedAngle(lastForward, root.forward, Vector3.up) / dt;
        lastForward = root.forward;

        // clip chạy đã tự nghiêng; chỉ thêm đà khi tăng tốc (ít) và ngả ra khi hãm
        float wantPitch = rest * Mathf.Clamp((speed - slowSpeed) * 1.2f, -9f, 4f);
        float wantRoll = rest * move * (Mathf.Clamp(-turn * 0.1f, -8f, 8f) + 2f * Mathf.Sin(phase * 2f * Mathf.PI));
        float follow = 1f - Mathf.Exp(-12f * dt);
        pitch = Mathf.Lerp(pitch, wantPitch, follow);
        roll = Mathf.Lerp(roll, wantRoll, follow);

        if (progress < 0f) // hết đòn hoặc bị ngắt: trả dần về
        {
            attackPitch = Mathf.MoveTowards(attackPitch, 0f, 60f * dt);
            attackTwist = Mathf.MoveTowards(attackTwist, 0f, 80f * dt);
            dip = Mathf.MoveTowards(dip, 0f, 3f * dt);
            shift = Mathf.MoveTowards(shift, 0f, 3f * dt);
            side = Mathf.MoveTowards(side, 0f, 3f * dt);
            hop = Mathf.MoveTowards(hop, 0f, 6f * dt);
            stompLift = Mathf.MoveTowards(stompLift, 0f, 3f * dt);
            stompPlant = Mathf.MoveTowards(stompPlant, 0f, 3f * dt);
        }
        else
        {
            Move m = Moves[(int)attack];
            float a = progress;
            float forward = m.forward;
            if (lookPoint.HasValue && (attack == TitanAttack.Sweep || attack == TitanAttack.Lunge))
            {
                // người ở thấp thì đổ người sâu hơn cho tay quét tới mặt đất, người ở cao giữ thân thẳng
                float high = (lookPoint.Value.y - root.position.y) / Mathf.Max(0.1f, root.lossyScale.y);
                forward += (attack == TitanAttack.Sweep ? 30f : 16f) * (1f - Mathf.InverseLerp(1f, 3.5f, high));
                if (attack == TitanAttack.Sweep) forward -= 36f * Mathf.InverseLerp(3.5f, 6f, high); // với lên cao
            }
            attackPitch = Swing(a, m.strike, m.back, forward);
            attackTwist = Swing(a, m.strike, m.twist, -m.twist);
            // chạm đất thì khuỵu thêm một nhịp rồi nảy lại
            float jolt = a >= 1f ? 0.35f * m.drop * Mathf.Sin(Mathf.PI * Mathf.Clamp01((a - 1f) / 0.2f)) : 0f;
            dip = Swing(a, m.strike, m.coil, m.drop) + jolt;
            shift = Swing(a, m.strike, -m.rear, m.drive);
            side = 0f; hop = 0f; stompLift = 0f; stompPlant = 0f;
            if (attack == TitanAttack.Stomp)
            {
                side = Swing(a, m.strike, -0.7f, 0.25f); // dồn sang chân trụ (trái) rồi đổ lên chân giẫm
                float down = Mathf.Clamp01((a - m.strike) / (1f - m.strike));
                stompLift = a < m.strike ? Mathf.SmoothStep(0f, 1f, a / 0.7f) : 1f - down * down;
                stompPlant = down * (a < 1.35f ? 1f : 1f - Mathf.SmoothStep(0f, 1f, (a - 1.35f) / 0.65f));
            }
            if (attack == TitanAttack.Lunge) // bật khỏi đất đúng đoạn Titan lao tới, chân co lại
                hop = Mathf.Sin(Mathf.PI * Mathf.Clamp01((a - 0.72f) / 0.3f));
        }

        if (grounder == null) grounder = GetComponent<TitanFootGrounder>();
        if (grounder != null) grounder.Airborne = Mathf.Max(rest * runBlend, hop > 0f ? 1f : 0f);
    }

    // Đường cong chung của một đòn: lấy đà tới back, bung tới hit ở tiến độ 1, ghì lại, rồi hồi về 0.
    static float Swing(float a, float strike, float back, float hit)
    {
        if (a < strike) return back * Mathf.SmoothStep(0f, 1f, a / strike);
        if (a < 1f) { float u = (a - strike) / (1f - strike); return Mathf.Lerp(back, hit, u * u); }
        if (a < 1.35f) return hit;
        return hit * (1f - Mathf.SmoothStep(0f, 1f, (a - 1.35f) / 0.65f));
    }

    public void Release() { released = true; } // chết: giữ nguyên dáng, đầu gục dần

    // Xác đã ngã chỉ còn chìm theo gameplay root. Giữ tư thế cuối tới OnDestroy.
    public void FreezePose()
    {
        if (!released || !graph.IsValid()) return;
        graph.Stop();
        enabled = false;
    }

    static float AttackTime(Move m, float length, float a)
    {
        if (a < m.strike) { float u = 1f - a / m.strike; return m.peak * (1f - u * u); }              // nhấc tay rồi khựng lại
        if (a < 1f) { float u = (a - m.strike) / (1f - m.strike); return Mathf.Lerp(m.peak, m.hit, u * u); } // đổ người xuống, nhanh dần
        float r = a - 1f;
        if (r < 0.3f) { float u = 1f - r / 0.3f; return Mathf.Lerp(m.hit, m.hold, 1f - u * u); } // dồn sức nặng
        return Mathf.Lerp(m.hold, length, Mathf.SmoothStep(0f, 1f, (r - 0.3f) / 0.7f));
    }

    static void SetTime(AnimationClipPlayable p, float t)
    {
        p.SetTime(t);
        p.SetTime(t); // gọi hai lần để Unity không nội suy từ thời điểm cũ
    }

    // Sau khi clip đặt xong tư thế: nghiêng thân, giẫm, rồi ngẩng mặt khỏi dáng khom và nhìn chỗ người chơi.
    void LateUpdate()
    {
        if (!graph.IsValid() || Time.deltaTime <= 0f) return; // clip không ghi lại tư thế thì không được cộng dồn
        look = Mathf.MoveTowards(look, released ? 0f : 1f, 2f * Time.deltaTime);

        if (look > 0f) Weight();
        if (spine != null && look > 0f)
            spine.rotation = Quaternion.AngleAxis((pitch + attackPitch) * look, root.right) * Quaternion.AngleAxis(roll * look, root.forward) *
                             Quaternion.AngleAxis(attackTwist * look, root.up) * spine.rotation;

        if (head != null && look > 0f)
        {
            Vector3 face = head.rotation * faceLocal;
            Vector3 want = lookPoint.HasValue ? (lookPoint.Value - head.position).normalized : root.forward;
            if (Vector3.Dot(want, root.forward) < 0f) want = root.forward; // ở sau lưng thì không vặn cổ
            Vector3 aimed = Vector3.RotateTowards(face, want, 50f * Mathf.Deg2Rad * look, 0f);
            head.rotation = Quaternion.FromToRotation(face, aimed) * head.rotation;
        }

        if (released) return;
        Sample();
        Posed?.Invoke();
    }

    // Hạ và dời hông rồi gập gối cho bàn chân ở nguyên chỗ; chân giẫm và cú bật thì đưa bàn chân đi theo.
    void Weight()
    {
        if (hips == null || foot[0] == null || foot[1] == null) return;
        if (dip == 0f && shift == 0f && side == 0f && hop == 0f && stompLift == 0f && stompPlant == 0f) return;
        float k = root.lossyScale.y * look;
        Vector3 up = root.up * k, ahead = root.forward * k;
        Vector3 left = foot[0].position, right = foot[1].position;
        Quaternion leftTurn = foot[0].rotation, rightTurn = foot[1].rotation;

        hips.position += up * (hop * 1.2f - dip) + ahead * shift + root.right * (side * k);
        left += up * (hop * 2.1f);
        right += up * (hop * 1.6f + stompLift * 3.4f) + ahead * (stompLift * 1.1f + stompPlant * 2.2f);

        Reach(thigh[0], shin[0], foot[0], left);
        Reach(thigh[1], shin[1], foot[1], right);
        foot[0].rotation = leftTurn;
        foot[1].rotation = rightTurn;
    }

    // IK hai đốt: gập gối cho đủ tầm rồi xoay đùi để cổ chân về đúng chỗ.
    void Reach(Transform upper, Transform lower, Transform end, Vector3 target)
    {
        if (upper == null || lower == null) return;
        float a = Vector3.Distance(upper.position, lower.position), b = Vector3.Distance(lower.position, end.position);
        float d = Mathf.Clamp(Vector3.Distance(upper.position, target), Mathf.Abs(a - b) + 0.01f, (a + b) * 0.999f);
        float knee = Mathf.Acos(Mathf.Clamp((a * a + b * b - d * d) / (2f * a * b), -1f, 1f)) * Mathf.Rad2Deg;
        Vector3 toHip = upper.position - lower.position, toFoot = end.position - lower.position;
        Vector3 axis = Vector3.Cross(toHip, toFoot);
        if (axis.sqrMagnitude < 0.001f * a * a * b * b) axis = -root.right; // gối gần thẳng: gập như người
        lower.rotation = Quaternion.AngleAxis(knee - Vector3.Angle(toHip, toFoot), axis) * lower.rotation;
        upper.rotation = Quaternion.FromToRotation(end.position - upper.position, target - upper.position) * upper.rotation;
    }

    void Sample()
    {
        Array.Copy(now, prev, Limbs);
        for (int s = 0; s < 2; s++)
        {
            if (elbow[s] == null || hand[s] == null) continue;
            now[s * 3] = elbow[s].position;
            now[s * 3 + 1] = hand[s].position;
            now[s * 3 + 2] = hand[s].position + (hand[s].position - elbow[s].position) * 0.4f;
        }
        if (chest != null) now[6] = chest.position;
        if (foot[1] != null) now[7] = foot[1].position;
        if (!sampled) { sampled = true; Array.Copy(now, prev, Limbs); }
    }

    // Đầu tay đang đánh (hoặc bàn chân giẫm), để đặt bụi, tiếng và sóng chấn.
    public Vector3 ImpactPoint(TitanAttack attack) => attack == TitanAttack.Stomp ? now[7] : now[5];

    // Bốn lát thời gian trong phần frame thuộc cửa sổ va chạm. Đưa mục tiêu về đúng vị trí từng lát.
    public bool Touches(TitanAttack attack, Vector3 center, float half, Vector3 travel,
                        float begin, float end, float reach, out Vector3 contact)
    {
        int first = attack == TitanAttack.Stomp ? 7 : attack == TitanAttack.Lunge ? 0 : 3;
        int last = attack == TitanAttack.Stomp ? 7 : attack == TitanAttack.Lunge ? 6 : 4;
        for (int t = 0; t <= 4; t++)
        {
            float time = Mathf.Lerp(begin, end, t / 4f);
            Vector3 body = center - travel * (1f - time);
            for (int i = first; i <= last; i++)
            {
                if (i == 2 || i == 5) continue; // đầu ngón đã là điểm cuối của đoạn trước
                Vector3 p = Vector3.Lerp(prev[i], now[i], time);
                Vector3 q = i >= 6 ? p : Vector3.Lerp(prev[i + 1], now[i + 1], time);
                // Điểm gần nhất trên đoạn tay với trục đứng capsule, kể cả hai đầu tròn.
                Vector3 d = q - p;
                Vector3 flat = d; flat.y = 0f;
                float u = Mathf.Clamp01(Vector3.Dot(body - p, flat) / Mathf.Max(0.00001f, flat.sqrMagnitude));
                Vector3 closest = body;
                closest.y += Mathf.Clamp(p.y + u * d.y - body.y, -half, half);
                float along = Mathf.Clamp01(Vector3.Dot(closest - p, d) / Mathf.Max(0.00001f, d.sqrMagnitude));
                contact = p + d * along;
                closest.y = Mathf.Clamp(contact.y, body.y - half, body.y + half);
                if ((contact - closest).sqrMagnitude <= reach * reach) return true;
            }
        }
        contact = default;
        return false;
    }

    void OnDestroy()
    {
        if (graph.IsValid()) graph.Destroy();
    }
}
