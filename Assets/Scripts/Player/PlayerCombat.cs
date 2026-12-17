using System;
using UnityEngine;

// Chiến đấu bằng kiếm. F (hoặc chuột giữa) = chém. Kiếm không mòn, không phải thay.
// Chém đúng gáy không bị tay Heavy cản => hạ gục ngay, không phụ thuộc tốc độ bay.
// Chém thân chỉ gây sát thương nhỏ.
[RequireComponent(typeof(ODMController))]
[RequireComponent(typeof(PlayerStamina))]
public class PlayerCombat : MonoBehaviour
{
    const float NapeAimAssistMultiplier = 2f;

    [Header("Tầm và góc chém")]
    public float napeReach = 10f;
    public float bodyReach = 5f;
    public float slashAngle = 80f;
    [Tooltip("Chế độ tự động: lại gần gáy trong tầm này (không cần nhìn đúng hướng) là tự chém.")]
    public float autoReach = 7f;

    [Header("Sát thương")]
    [Tooltip("Sát thương thân của Meshy Boss. Titan thường mất 5% máu tối đa mỗi nhát chém.")]
    public float bodyDamage = 8f;

    [Header("Kiếm")]
    public float slashCooldown = 0.45f;

    public static event Action<string> Feedback;
    public static event EventHandler<OnAnySlashEventArgs> OnAnySlash;
    public class OnAnySlashEventArgs : EventArgs
    {
        public bool hitTitan;
        public bool killedByNape;
    }

    // Có gáy titan nào trong tầm và góc chém không (HUD dùng để báo "chém được")
    public bool CanKillNow
    {
        get
        {
            if (odm == null || odm.cameraTransform == null) return false;
            foreach (Titan t in Titan.All)
                if (TargetsNape(t, false) && !NapeBlocked(t, out _)) return true;
            return false;
        }
    }

    ODMController odm;
    PlayerStamina stamina;
    SlashFeel feel;
    NapeFinisher finisher;
    float cooldown;
    int guardCheckFrame = -1;
    bool pendingAutoSlash;
    Vector3 slashStart;

    internal bool NapeBlocked(Titan titan, out Vector3 contact)
    {
        Transform cam = odm.cameraTransform;
        Vector3 from = guardCheckFrame == Time.frameCount ? slashStart : cam.position;
        return titan.BlocksNape(cam, out contact, from);
    }

    void Awake()
    {
        odm = GetComponent<ODMController>();
        stamina = GetComponent<PlayerStamina>();
        feel = GetComponent<SlashFeel>();
        finisher = GetComponent<NapeFinisher>();
    }

    void Update()
    {
        if (Time.timeScale == 0f || NapeFinisher.Playing) return;
        float dt = Time.deltaTime;
        cooldown -= dt;

        if (GameInput.GetKeyDown(KeyCode.F) || GameInput.GetMouseButtonDown(2)) Slash();
        else if (GameSettings.CombatMode == 1 && cooldown <= 0f && NapeTarget(true) != null) Slash(true);
    }

    // Cả hai kiểu chém phải tiếp cận mặt sau hoặc sườn hở ở độ cao gáy.
    // Tự động nhắm vào tâm gáy. Thủ công cần ngắm trúng vùng cầu của điểm yếu.
    internal bool TargetsNape(Titan t, bool auto)
    {
        if (!t || t.IsDead || !t.Nape || !odm || !odm.cameraTransform) return false;
        Transform cam = odm.cameraTransform;
        Vector3 to = t.Nape.position - cam.position;
        float reach = (auto ? autoReach : napeReach) * Mathf.Max(1f, t.Height / 10f);
        if (to.sqrMagnitude > reach * reach) return false;
        if (t.IsMeshyBoss) return auto || Vector3.Angle(cam.forward, to) <= slashAngle;

        float radius = 0.5f * t.Nape.lossyScale.x * NapeAimAssistMultiplier;
        if (Vector3.Dot(t.transform.forward, to) < -radius) return false;
        if (Mathf.Abs(to.y) > radius + t.Height * 0.10f) return false;
        if (auto) return true;
        float depth = Vector3.Dot(cam.forward, to);
        return depth >= 0f && (to - cam.forward * depth).sqrMagnitude <= radius * radius;
    }

    Titan NapeTarget(bool auto)
    {
        Titan best = null;
        float nearest = float.PositiveInfinity;
        foreach (var t in Titan.All)
        {
            if (!TargetsNape(t, auto)) continue;
            float distance = (t.Nape.position - odm.cameraTransform.position).sqrMagnitude;
            if (distance < nearest) { best = t; nearest = distance; }
        }
        return best;
    }

    void Slash(bool auto = false)
    {
        if (cooldown > 0f) return;
        if (stamina != null && !stamina.TrySpend(stamina.stats.slashCost)) { Feedback?.Invoke(stamina.Exhausted ? "Kiệt sức! Hãy nghỉ" : "Không đủ thể lực để chém"); return; }
        cooldown = slashCooldown;
        GameAudio.Play2D(Sfx.Slash, 0.8f, UnityEngine.Random.Range(0.95f, 1.1f));
        GetComponent<FirstPersonSwordViewmodel>()?.PlaySlash();
        if (feel != null) feel.Swing();

        // Update còn thấy xương của frame trước. Chờ Playables đặt tay và gáy
        // trước khi xác nhận nhát chém có thể trúng Heavy đang phòng thủ.
        foreach (Titan t in Titan.All)
        {
            if (t && t.IsGuardingNape && Vector3.Distance(odm.cameraTransform.position, t.Nape.position) <= (auto ? autoReach : napeReach))
            {
                guardCheckFrame = Time.frameCount;
                pendingAutoSlash = auto;
                slashStart = odm.cameraTransform.position;
                return;
            }
        }
        ResolveSlash(auto);
    }

    void LateUpdate()
    {
        if (guardCheckFrame == Time.frameCount && !NapeFinisher.Playing) ResolveSlash(pendingAutoSlash);
    }

    void ResolveSlash(bool auto)
    {
        Transform cam = odm.cameraTransform;
        Titan target = NapeTarget(auto);
        bool killedByNape = false;
        bool hitTitan = false;
        if (target != null)
        {
            // Chỉ xác nhận một lần, sau khi Playables đã đặt tay. Không đánh tiếp mục tiêu phía sau.
            if (NapeBlocked(target, out Vector3 contact))
            {
                GameVfx.Burst(contact, new Color(1f, 0.7f, 0.2f), 12, 5f, 0.28f, 0.32f);
                GameAudio.Play2D(Sfx.SlashHit, 0.85f, 0.65f);
                Feedback?.Invoke("Tay Titan đỡ đòn!");
            }
            else
            {
                hitTitan = killedByNape = true;
                bool cinematic = finisher != null && finisher.TryPlay(target);
                GameAudio.Play2D(Sfx.SlashHit, cinematic ? 0.6f : 1f);
                if (!cinematic)
                {
                    target.KillByNape(transform.position);
                    if (feel != null) feel.NapeHit(target.Nape.position);
                    else GameVfx.Burst(target.Nape.position, new Color(1f, 1f, 1f, 0.85f), 18, 6f, 0.7f, 0.8f);
                }
                Feedback?.Invoke(cinematic ? "KẾT LIỄU!" : "CHÉM GÁY! Hạ gục titan");
            }
        }
        else
        {
            // Một nhát chỉ tính một va chạm, kể cả khi các collider chồng lên nhau.
            Vector3 point = default;
            float nearest = bodyReach * bodyReach;
            foreach (var t in Titan.All)
            {
                if (!t || t.IsDead) continue;
                foreach (var col in t.BodyColliders)
                {
                    if (!col || !col.enabled) continue;
                    Vector3 p = col.ClosestPoint(cam.position);
                    Vector3 delta = p - cam.position;
                    if (delta.sqrMagnitude > nearest || Vector3.Angle(cam.forward, delta) > slashAngle) continue;
                    nearest = delta.sqrMagnitude;
                    point = p;
                    target = t;
                }
            }
            if (target != null)
            {
                target.SwordBodyHit(bodyDamage, transform.position);
                hitTitan = true;
                GameAudio.Play2D(Sfx.SlashHit, 0.5f, 0.85f);
                if (feel != null) feel.BodyHit(point);
            }
        }

        OnAnySlash?.Invoke(this, new OnAnySlashEventArgs
        {
            hitTitan = hitTitan,
            killedByNape = killedByNape
        });
    }

}
