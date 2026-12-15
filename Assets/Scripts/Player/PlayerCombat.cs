using System;
using UnityEngine;

// Chiến đấu bằng kiếm. F (hoặc chuột giữa) = chém. Kiếm không mòn, không phải thay.
// Chém đúng gáy không bị tay Heavy cản => hạ gục ngay, không phụ thuộc tốc độ bay.
// Chém thân chỉ gây sát thương nhỏ.
[RequireComponent(typeof(ODMController))]
[RequireComponent(typeof(PlayerStamina))]
public class PlayerCombat : MonoBehaviour
{
    [Header("Tầm và góc chém")]
    public float napeReach = 10f;
    public float bodyReach = 5f;
    public float slashAngle = 80f;
    [Tooltip("Chế độ tự động: lại gần gáy trong tầm này (không cần nhìn đúng hướng) là tự chém.")]
    public float autoReach = 7f;

    [Header("Sát thương")]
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
            Transform cam = odm.cameraTransform;
            foreach (Titan t in Titan.All)
            {
                if (t == null || t.IsDead || t.Nape == null) continue;
                Vector3 to = t.Nape.position - cam.position;
                if (to.magnitude <= napeReach && Vector3.Angle(cam.forward, to) <= slashAngle &&
                    !NapeBlocked(t, out _)) return true;
            }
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
        else if (GameSettings.CombatMode == 1 && cooldown <= 0f && AutoTargetInReach()) Slash(true);
    }

    // Chế độ tự động: có gáy titan nào đủ gần để tự chém không
    bool AutoTargetInReach()
    {
        if (odm == null || odm.cameraTransform == null) return false;
        foreach (Titan t in Titan.All)
            if (t != null && !t.IsDead && t.Nape != null
                && Vector3.Distance(odm.cameraTransform.position, t.Nape.position) <= autoReach) return true;
        return false;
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
        bool hitTitan = false;
        bool killedByNape = false;

        foreach (Titan t in Titan.All.ToArray())
        {
            if (t == null || t.IsDead) continue;

            // 1) Gáy
            Vector3 toNape = t.Nape.position - cam.position;
            if (toNape.magnitude <= (auto ? autoReach : napeReach) && (auto || Vector3.Angle(cam.forward, toNape) <= slashAngle))
            {
                // Một lần kiểm chung trước cả TryPlay và nhánh hạ trực tiếp.
                if (NapeBlocked(t, out Vector3 contact))
                {
                    GameVfx.Burst(contact, new Color(1f, 0.7f, 0.2f), 12, 5f, 0.28f, 0.32f);
                    GameAudio.Play2D(Sfx.SlashHit, 0.85f, 0.65f);
                    Feedback?.Invoke("Tay Titan đỡ đòn!");
                    continue;
                }
                // Con titan cuối: giao cho cảnh kết liễu (nó sẽ tự hạ titan đúng nhịp chém)
                hitTitan = true;
                killedByNape = true;
                if (finisher != null && finisher.TryPlay(t))
                {
                    GameAudio.Play2D(Sfx.SlashHit, 0.6f);
                    Feedback?.Invoke("KẾT LIỄU!");
                    break;
                }
                t.KillByNape(transform.position);
                GameAudio.Play2D(Sfx.SlashHit, 1f);
                if (feel != null) feel.NapeHit(t.Nape.position);
                else GameVfx.Burst(t.Nape.position, new Color(1f, 1f, 1f, 0.85f), 18, 6f, 0.7f, 0.8f);
                Feedback?.Invoke("CHÉM GÁY! Hạ gục titan");
                continue;
            }

            // 2) Thân
            foreach (Collider col in t.BodyColliders)
            {
                if (col == null) continue;
                Vector3 p = col.ClosestPoint(cam.position);
                Vector3 to = p - cam.position;
                if (to.magnitude <= bodyReach && Vector3.Angle(cam.forward, to) <= slashAngle)
                {
                    t.Damage(bodyDamage, transform.position);
                    hitTitan = true;
                    GameAudio.Play2D(Sfx.SlashHit, 0.5f, 0.85f);
                    if (feel != null) feel.BodyHit(p);
                    break;
                }
            }
        }

        OnAnySlash?.Invoke(this, new OnAnySlashEventArgs
        {
            hitTitan = hitTitan,
            killedByNape = killedByNape
        });
    }

}
