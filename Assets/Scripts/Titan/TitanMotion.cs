using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

public enum TitanAttack { Sweep, Slam, Stomp, Lunge, DoubleGrab, HeavyBackhand, OverheadSmash, DoubleFistSlam }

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
        public float damage;          // Heavy dùng sát thương riêng, Basic vẫn dùng Titan.attackDamage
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
        // R3-D: frame đầu tiếp xúc, impact, cuối tiếp xúc (24 fps, frame 1 = 0 s).
        // Damage, cooldown cơ sở (nhân style.cooldown lúc đọc), độ rung.
        HeavyMove(25, 25, 27, 48f, 5f, 0.55f),
        HeavyMove(25, 27, 31, 38f, 3.5f, 0.68f),
        HeavyMove(25, 27, 30, 50f, 5f, 0.82f),
        HeavyMove(29, 29, 33, 60f, 4f, 1.0f),
    };

    // Cửa sổ Heavy tính bằng giây của clip gốc; Basic dùng tiến độ Windup/Recover.
    static Move HeavyMove(int from, int impact, int to, float damage, float cooldown, float shake) => new Move
    {
        hit = (impact - 1) / 24f, from = (from - 1) / 24f, to = (to - 1) / 24f,
        strike = 1f, radius = 0.4f, damage = damage, cooldown = cooldown, shake = shake
    };

    // Thông số đòn của loại Titan này.
    public Move MoveOf(TitanAttack a)
    {
        Move m = Moves[(int)a];
        m.windup *= style.windup;
        m.recover *= style.recover;
        m.cooldown *= style.cooldown;
        return m;
    }

    const float IdleInWalk = 0.3f;     // trộn dáng đứng vào bước đi: bước ngắn, lê chân
    const float AttackBlendOut = 0.35f;

    TitanStyle style;

    const int N = (int)Clip.Count;
    const int A = (int)TitanAttack.DoubleGrab; // chỉ bốn đòn Humanoid dùng blend

    PlayableGraph graph;
    AnimationMixerPlayable mixer;
    readonly AnimationClipPlayable[] playables = new AnimationClipPlayable[N];
    readonly float[] length = new float[N];
    readonly float[] attackWeight = new float[A];
    internal const int HeavyCount = (int)TitanAttack.DoubleFistSlam - A + 1;
    const int IdlePort = N + HeavyCount;
    const int GuardPort = IdlePort + 1;
    AnimationClipPlayable guard;
    public bool CanGuard => guard.IsValid();
    Animator heavyAnimator;
    Avatar humanAvatar, genericAvatar;
    AnimationClipPlayable[] heavyClips;
    bool playingGeneric;
    float transitionIdle;
    public float Duration(TitanAttack attack)
    {
        int i = (int)attack - A;
        return heavyClips != null && i >= 0 && i < heavyClips.Length && heavyClips[i].IsValid()
            ? heavyClips[i].GetAnimationClip().length : 0f;
    }

    public float ClipTime(TitanAttack attack, float progress)
    {
        float hit = Moves[(int)attack].hit;
        return progress < 1f ? progress * hit : Mathf.Lerp(hit, Duration(attack), progress - 1f);
    }

    static readonly HumanBodyBones[] Fingers =
    {
        HumanBodyBones.LeftThumbDistal, HumanBodyBones.LeftIndexDistal,
        HumanBodyBones.LeftMiddleDistal, HumanBodyBones.LeftLittleDistal,
        HumanBodyBones.RightThumbDistal, HumanBodyBones.RightIndexDistal,
        HumanBodyBones.RightMiddleDistal, HumanBodyBones.RightLittleDistal
    };
    Transform[] fingers;

    Transform root, head, spine, hips, chest;
    readonly Transform[] thigh = new Transform[2], shin = new Transform[2], foot = new Transform[2]; // 0 trái, 1 phải
    TitanFootGrounder grounder;
    readonly Transform[] elbow = new Transform[2], hand = new Transform[2]; // 0 trái, 1 phải
    Vector3 faceLocal;        // hướng mặt trong hệ của xương đầu
    Vector3 lastPos, lastForward;
    float speed, slowSpeed, runBlend, phase, idleTime, look;
    float heavyTravel; // trọng số chuyển động gốc của Heavy, về 0 khi đứng hoặc đánh
    float pitch, roll, attackPitch, attackTwist, dip, shift, side, hop, stompLift, stompPlant;
    Vector3? lookPoint;
    bool released;

    // Điểm dọc tay/chân ở khung này và khung trước, để vùng trúng không lọt giữa hai khung.
    const int Limbs = 8; // tay trái 3 (khuỷu, cổ tay, đầu ngón), tay phải 3, bàn chân (7), ngực (6)
    Vector3[] now = new Vector3[Limbs], prev = new Vector3[Limbs];
    bool sampled;

    // Vừa có một bàn chân chạm đất trong khung này (Titan phát tiếng bước chân).
    public bool Stepped { get; private set; }

    // Đọc sau IK trong Posed. Dùng chân thấp hơn vì pha tiếp đất của hai clip trộn có thể lệch.
    public Vector3 PlantedFoot => foot[0] != null && foot[1] != null
        ? (foot[0].position.y < foot[1].position.y ? foot[0].position : foot[1].position)
        : root.position;

    // Tư thế khung này đã đặt xong: lúc hỏi Touches().
    public event Action Posed;

    // Gọi lúc model còn ở tư thế chữ T và root chưa xoay. Thiếu clip hoặc rig thì trả null để dùng hoạt ảnh cũ.
    public static TitanMotion TryCreate(GameObject model, Transform root, Transform nape, string path, TitanStyle style)
    {
        if (string.IsNullOrEmpty(path)) return null;
        var animator = model.GetComponentInChildren<Animator>();
        if (animator == null || animator.avatar == null || !animator.avatar.isValid || !animator.avatar.isHuman) return null;

        var clips = new AnimationClip[N];
        for (int i = 0; i < N; i++)
        {
            if (style.heavy && i > (int)Clip.Jog) break;
            clips[i] = Resources.Load<AnimationClip>(path + "/" + (Clip)i);
            if (clips[i] != null) continue;
            Debug.LogWarning("[Titan] Thiếu clip " + path + "/" + (Clip)i + ", dùng hoạt ảnh cũ.");
            return null;
        }

        var m = model.AddComponent<TitanMotion>();
        m.style = style;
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
            if (style.heavy && i > (int)Clip.Jog) break;
            playables[i] = CreateClip(clips[i]);
            if (style.heavy && (i == (int)Clip.WalkUpright || i == (int)Clip.Jog))
                playables[i].SetApplyFootIK(false);
            length[i] = clips[i].length;
            graph.Connect(playables[i], 0, mixer, i);
        }

        if (style.heavy) BindHeavy(animator);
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

    void BindHeavy(Animator animator)
    {
        const string path = "Titans/Custom/Heavy/";
        // Các FBX có cùng 163 xương, dùng chung Avatar Generic và pose chuyển Idle.
        var avatar = Resources.Load<Avatar>(path + "DoubleGrab");
        var rest = Resources.Load<AnimationClip>(path + "GrabIdle");
        fingers = Array.ConvertAll(Fingers, animator.GetBoneTransform);
        if (!avatar || !avatar.isValid || avatar.isHuman || !rest || Array.Exists(fingers, bone => bone == null))
        {
            Debug.LogError("[Heavy] Thiếu Avatar Generic, GrabIdle hoặc xương ngón tay.");
            return;
        }
        Array.Resize(ref now, Limbs + fingers.Length);
        Array.Resize(ref prev, now.Length);
        guardBody = Array.Find(animator.GetComponentsInChildren<SkinnedMeshRenderer>(),
            renderer => renderer.name == "HeavyTitan_Body");
        heavyAnimator = animator;
        humanAvatar = animator.avatar;
        genericAvatar = avatar;
        heavyClips = new AnimationClipPlayable[HeavyCount];
        mixer.SetInputCount(GuardPort + 1);
        for (int i = 0; i < HeavyCount; i++)
        {
            var attack = (TitanAttack)(A + i);
            var clip = Resources.Load<AnimationClip>(path + attack);
            if (!clip || clip.isHumanMotion || clip.length <= Moves[A + i].to)
            {
                Debug.LogError("[Heavy] Không dùng được clip " + attack);
                continue;
            }
            heavyClips[i] = CreateClip(clip);
            heavyClips[i].SetApplyFootIK(false);
            graph.Connect(heavyClips[i], 0, mixer, N + i);
        }
        var idle = CreateClip(rest);
        idle.SetApplyFootIK(false);
        graph.Connect(idle, 0, mixer, IdlePort);
        var defense = Resources.Load<AnimationClip>(path + "NapeGuard");
        if (defense && !defense.isHumanMotion && defense.length >= 3.49f)
        {
            guard = CreateClip(defense);
            guard.SetApplyFootIK(false);
            graph.Connect(guard, 0, mixer, GuardPort);
        }
        else Debug.LogError("[Heavy] Không dùng được NapeGuard.");
    }

    // Hai phía cùng về Idle ở giây 0 trước khi đổi Avatar. GrabIdle là một pose
    // Generic ghi từ chính Idle trên Heavy, không pha trực tiếp hai kiểu binding.
    void SwitchAvatar(bool active)
    {
        playingGeneric = active;
        heavyAnimator.avatar = active ? genericAvatar : humanAvatar;
        for (int i = N; i < IdlePort; i++) mixer.SetInputWeight(i, 0f);
        mixer.SetInputWeight(GuardPort, 0f);
        mixer.SetInputWeight(IdlePort, active ? 1f : 0f);
        if (!active) return;
        for (int i = 0; i < N; i++) mixer.SetInputWeight(i, 0f);
        Array.Clear(attackWeight, 0, attackWeight.Length);
        if (grounder == null) grounder = GetComponent<TitanFootGrounder>();
        if (grounder != null) grounder.Weight = 0f;
    }

    // Titan gọi mỗi khung khi còn sống. progress: < 0 không đánh, 0..1 đang lấy đà (1 = trúng), 1..2 đang thu về.
    public void Drive(float dt, float progress, TitanAttack attack, Vector3? watch, float guardTime = -1f)
    {
        Stepped = false; // đặt trước khi thoát: pause ngay khung bước chân không được lặp tiếng
        if (dt <= 0f) return;
        float k = Mathf.Max(0.1f, root.lossyScale.y);
        lookPoint = watch;

        // --- Đi, chạy: theo quãng đường thật, nên bị tường chặn thì chân cũng dừng
        Vector3 d = root.position - lastPos; d.y = 0f;
        lastPos = root.position;
        bool defending = guardTime >= 0f;
        bool heavyAction = defending || (style.heavy && progress >= 0f);
        float time = defending ? guardTime : heavyAction ? ClipTime(attack, progress) : 0f;
        const float handoff = 0.16f;
        float actionLength = defending ? guard.GetAnimationClip().length : heavyAction ? Duration(attack) : 0f;
        float edge = Mathf.Min(time, actionLength - time);
        bool generic = heavyAction && edge >= handoff;
        if (generic != playingGeneric) SwitchAvatar(generic);
        transitionIdle = heavyAction ? Mathf.SmoothStep(0f, 1f, edge / handoff) : 0f;
        if (playingGeneric)
        {
            float action = Mathf.SmoothStep(0f, 1f, (edge - handoff) / 0.20f);
            int slot = (int)attack - A;
            mixer.SetInputWeight(defending ? GuardPort : N + slot, action);
            mixer.SetInputWeight(IdlePort, 1f - action);
            SetTime(defending ? guard : heavyClips[slot], time);
            speed = slowSpeed = runBlend = pitch = roll = 0f;
            lastForward = root.forward;
            return;
        }
        if (heavyAction) progress = -1f; // hai đầu clip dùng nhánh Humanoid, không tra bảng đòn cũ
        float actual = d.magnitude / dt / k;
        speed = Mathf.Lerp(speed, actual, 1f - Mathf.Exp(-8f * dt));
        slowSpeed = Mathf.Lerp(slowSpeed, speed, 1f - Mathf.Exp(-2f * dt));
        float move = Mathf.Clamp01(speed / 0.6f);
        float chase = style.heavy ? Mathf.InverseLerp(style.walkSpeed, style.runMin, speed * k)
                                  : Mathf.InverseLerp(2.5f, 8f, speed);
        runBlend = Mathf.MoveTowards(runBlend, style.runCap * Mathf.SmoothStep(0f, 1f, chase), 2.5f * dt);

        float stride = Mathf.Lerp(style.walkStride, style.runStride, runBlend / style.runCap);
        float before = phase;
        phase = Mathf.Repeat(phase + (style.heavy ? d.magnitude / (stride * k) : speed / stride * dt), 1f);
        Stepped = !heavyAction && progress < 0f && move > 0.5f && (phase < before || (before < 0.5f && phase >= 0.5f));
        idleTime = Mathf.Repeat(idleTime + dt * style.idleSpeed, length[0]);

        // --- Đòn đánh
        float total = 0f;
        for (int i = 0; i < A; i++)
        {
            bool on = progress >= 0f && i == (int)attack;
            attackWeight[i] = Mathf.MoveTowards(attackWeight[i], on ? 1f : 0f, dt / (on ? style.blendIn : AttackBlendOut));
            total += attackWeight[i];
        }
        float fit = total > 1f ? 1f / total : 1f;
        float rest = 1f - Mathf.Min(1f, total);

        float idle, walk, jog;
        if (style.heavy)
        {
            // C giữ 80% WalkUpright. Chỉ chuyển 20% còn lại từ Idle sang Jog, cùng pha.
            heavyTravel = rest * move * (1f - transitionIdle);
            walk = heavyTravel * (1f - style.runCap);
            jog = heavyTravel * runBlend;
            idle = (rest - heavyTravel) + heavyTravel * (style.runCap - runBlend);
            playables[(int)Clip.Idle].SetApplyFootIK(!heavyAction && (progress >= 0f || heavyTravel < 0.5f));
            if (progress < 0f && heavyTravel == 1f) idleTime = phase * length[0];
        }
        else
        {
            float idleMix = Mathf.Lerp(1f, IdleInWalk * (1f - runBlend), move);
            float moving = rest * (1f - idleMix);
            idle = rest * idleMix;
            walk = moving * (1f - runBlend);
            jog = moving * runBlend;
        }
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

        SetTime(playables[(int)Clip.Idle], idleTime * (1f - transitionIdle));
        for (int i = (int)Clip.WalkHunched; i <= (int)Clip.Jog; i++) SetTime(playables[i], phase * length[i]);
        mixer.SetInputWeight((int)Clip.Idle, idle);
        mixer.SetInputWeight((int)Clip.WalkHunched, walk * style.hunch);
        mixer.SetInputWeight((int)Clip.WalkUpright, walk * (1f - style.hunch));
        mixer.SetInputWeight((int)Clip.Jog, jog);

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
        if (grounder != null)
        {
            grounder.Airborne = Mathf.Max(rest * runBlend, hop > 0f ? 1f : 0f);
            if (style.heavy) grounder.Weight = (1f - heavyTravel) * (1f - transitionIdle);
        }
    }

    // Đường cong chung của một đòn: lấy đà tới back, bung tới hit ở tiến độ 1, ghì lại, rồi hồi về 0.
    static float Swing(float a, float strike, float back, float hit)
    {
        if (a < strike) return back * Mathf.SmoothStep(0f, 1f, a / strike);
        if (a < 1f) { float u = (a - strike) / (1f - strike); return Mathf.Lerp(back, hit, u * u); }
        if (a < 1.35f) return hit;
        return hit * (1f - Mathf.SmoothStep(0f, 1f, (a - 1.35f) / 0.65f));
    }

    public void Release()
    {
        released = true; // chết: giữ nguyên dáng, đầu gục dần
        if (style.heavy && grounder != null) grounder.Weight = 1f;
    }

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

        if (!playingGeneric && look > 0f) Weight();
        float aim = look * (1f - heavyTravel) * (1f - transitionIdle);
        if (spine != null && aim > 0f)
            spine.rotation = Quaternion.AngleAxis((pitch + attackPitch - style.upright) * aim, root.right) * Quaternion.AngleAxis(roll * aim, root.forward) *
                             Quaternion.AngleAxis(attackTwist * aim, root.up) * spine.rotation;

        if (head != null && aim > 0f)
        {
            Vector3 face = head.rotation * faceLocal;
            Vector3 want = lookPoint.HasValue ? (lookPoint.Value - head.position).normalized : root.forward;
            if (Vector3.Dot(want, root.forward) < 0f) want = root.forward; // ở sau lưng thì không vặn cổ
            Vector3 aimed = Vector3.RotateTowards(face, want, 50f * Mathf.Deg2Rad * aim, 0f);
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
        Array.Copy(now, prev, playingGeneric ? now.Length : Limbs);
        if (playingGeneric)
            for (int i = 0; i < fingers.Length; i++) now[Limbs + i] = fingers[i].position;
        for (int s = 0; s < 2; s++)
        {
            if (elbow[s] == null || hand[s] == null) continue;
            now[s * 3] = elbow[s].position;
            now[s * 3 + 1] = hand[s].position;
            now[s * 3 + 2] = hand[s].position + (hand[s].position - elbow[s].position) * 0.4f;
        }
        if (chest != null) now[6] = chest.position;
        if (foot[1] != null) now[7] = foot[1].position;
        if (!sampled) { sampled = true; Array.Copy(now, prev, now.Length); }
    }

    // Chỉ lấy mặt da từ cổ tay phải trở ra. Không thêm collider vào đường bắn ODM.
    SkinnedMeshRenderer guardBody;
    Mesh guardPose;
    List<Vector3> guardVertices;
    int guardFrame = -1;
    static Mesh guardSource;
    static int[] guardTriangles;

    void SelectGuardTriangles()
    {
        var bones = guardBody.bones;
        var isHand = Array.ConvertAll(bones, b => b && b.IsChildOf(hand[1]));
        var weights = guardBody.sharedMesh.boneWeights;
        if (weights.Length != guardPose.vertexCount)
        {
            Debug.LogError("[Heavy] Thiếu trọng số để kiểm tra bàn tay NapeGuard.");
            guardTriangles = Array.Empty<int>();
            guardSource = guardBody.sharedMesh;
            return;
        }
        bool OnHand(int index)
        {
            var w = weights[index];
            return (isHand[w.boneIndex0] ? w.weight0 : 0f) + (isHand[w.boneIndex1] ? w.weight1 : 0f)
                 + (isHand[w.boneIndex2] ? w.weight2 : 0f) + (isHand[w.boneIndex3] ? w.weight3 : 0f) >= 0.5f;
        }

        var triangles = guardPose.triangles;
        var selected = new List<int>();
        for (int i = 0; i < triangles.Length; i += 3)
        {
            if (!OnHand(triangles[i]) || !OnHand(triangles[i + 1]) || !OnHand(triangles[i + 2])) continue;
            selected.Add(triangles[i]);
            selected.Add(triangles[i + 1]);
            selected.Add(triangles[i + 2]);
        }
        guardTriangles = selected.ToArray();
        guardSource = guardBody.sharedMesh;
    }

    public bool GuardContact(Vector3 from, Vector3 end, out Vector3 contact)
    {
        contact = default;
        if (!playingGeneric || !guardBody) return false;
        if (!guardPose)
        {
            guardPose = new Mesh();
            guardVertices = new List<Vector3>(guardBody.sharedMesh.vertexCount);
        }
        if (guardFrame != Time.frameCount)
        {
            guardBody.BakeMesh(guardPose, false);
            guardPose.GetVertices(guardVertices);
            guardFrame = Time.frameCount;
        }
        if (guardSource != guardBody.sharedMesh) SelectGuardTriangles();

        // Cùng hệ toạ độ với TitanBuilder.ExactBounds. BakeMesh đã tính scale.
        Transform body = guardBody.transform;
        Quaternion inverse = Quaternion.Inverse(body.rotation);
        Vector3 origin = inverse * (from - body.position);
        Vector3 delta = inverse * (end - from);
        float nearest = float.PositiveInfinity;
        // Möller–Trumbore hai mặt, giới hạn ở đoạn từ camera tới điểm ngắm trên gáy.
        for (int i = 0; i < guardTriangles.Length; i += 3)
        {
            Vector3 a = guardVertices[guardTriangles[i]];
            Vector3 ab = guardVertices[guardTriangles[i + 1]] - a;
            Vector3 ac = guardVertices[guardTriangles[i + 2]] - a;
            Vector3 p = Vector3.Cross(delta, ac);
            float det = Vector3.Dot(ab, p);
            if (Mathf.Abs(det) < 1e-8f) continue;
            Vector3 offset = origin - a;
            float u = Vector3.Dot(offset, p) / det;
            if (u < 0f || u > 1f) continue;
            Vector3 q = Vector3.Cross(offset, ab);
            float v = Vector3.Dot(delta, q) / det;
            if (v < 0f || u + v > 1f) continue;
            float t = Vector3.Dot(ac, q) / det;
            if (t >= 0f && t <= 1f && t < nearest) nearest = t;
        }
        if (nearest > 1f) return false;
        contact = Vector3.Lerp(from, end, nearest);
        return true;
    }

    // Đầu tay đang đánh (hoặc bàn chân giẫm), để đặt bụi, tiếng và sóng chấn.
    public Vector3 ImpactPoint(TitanAttack attack)
    {
        // Giữa hai nắm đấm, ngang đốt cuối ngón út (thấp nhất khi chạm đất).
        if (attack == TitanAttack.DoubleFistSlam) return (now[Limbs + 3] + now[Limbs + 7]) * 0.5f;
        if (style.heavy) return now[Limbs + 6]; // ngón giữa phải
        return attack == TitanAttack.Stomp ? now[7] : now[5];
    }

    // Bốn lát thời gian trong phần frame thuộc cửa sổ va chạm. Đưa mục tiêu về đúng vị trí từng lát.
    public bool Touches(TitanAttack attack, Vector3 center, float half, Vector3 travel,
                        float begin, float end, float reach, out Vector3 contact)
    {
        int first = attack == TitanAttack.Stomp ? 7 : attack == TitanAttack.Lunge ? 0 : 3;
        int last = attack == TitanAttack.Stomp ? 7 : attack == TitanAttack.Lunge ? 6 : 4;
        if (style.heavy)
        {
            if (!playingGeneric) { contact = default; return false; }
            bool rightOnly = attack == TitanAttack.HeavyBackhand || attack == TitanAttack.OverheadSmash;
            first = Limbs + (rightOnly ? Fingers.Length / 2 : 0);
            last = now.Length - 1;
        }
        // Backhand quét cả cẳng tay phải (3→4), không lấy cánh tay trên hay tay trái.
        int start = attack == TitanAttack.HeavyBackhand ? 3 : first;
        for (int t = 0; t <= 4; t++)
        {
            float time = Mathf.Lerp(begin, end, t / 4f);
            Vector3 body = center - travel * (1f - time);
            for (int i = start; i <= last; i = i < first ? first : i + 1)
            {
                if (i == 2 || i == 5) continue; // đầu ngón đã là điểm cuối của đoạn trước
                Vector3 p = Vector3.Lerp(prev[i], now[i], time);
                Vector3 q = i >= 6 ? p : Vector3.Lerp(prev[i + 1], now[i + 1], time);
                if (i >= Limbs)
                {
                    int wrist = i - Limbs < Fingers.Length / 2 ? 1 : 4;
                    q = Vector3.Lerp(prev[wrist], now[wrist], time);
                }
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
        if (guardPose) Destroy(guardPose);
        if (graph.IsValid()) graph.Destroy();
    }
}
