using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// Nhiệm vụ "Trận Trost" (3 giai đoạn):
//  1) Dọn titan đã lọt vào khu phố.
//  2) Titan tràn qua lỗ hổng trên tường (có một Pure Titan khổng lồ).
//  3) Hoá titan, nhấc đá và giữ thăng bằng trên đường tới lỗ hổng.
// Gas không tự hồi: phải chạy tới điểm tiếp tế (cột sáng xanh) để nạp gas và kiếm.
public class TrostMission : MonoBehaviour
{
    public enum Phase { Clear, Reinforce, Approach, Carry, Done }

    public struct Marker { public Vector3 pos; public string label; public Color color; public bool isSupplyDepot; }

    public Phase Current { get; private set; } = Phase.Clear;
    public string ObjectiveText { get; private set; } = "";
    public readonly List<Marker> Markers = new List<Marker>();

    [Header("Số lượng và thời gian")]
    public int clearTitans = 6;
    public int reinforceTitans = 6;
    const string ReinforcementBoss = "MeshyGluttonousTitan";
    public float phaseDelay = 4f;
    public float minSpawnDistance = 90f;    public float breachSpawnInterval = 2.2f;
    public float breachOutsideOffset = 22f;


    [Header("Bê đá")]
    public float pickupRadius = 12f;
    public float gateRadius = 15f;
    public float rockDiameter = 16f;
    public float balanceForce = 1.25f;    public float balanceTapImpulse = 0.42f;

    public float driftAcceleration = 0.7f;
    public float movingDrift = 0.8f;
    public float stoppedDrift = 0.35f;
    public float stoppedRecovery = 0.38f;
    public float failGrace = 0.5f;
    public float Balance { get; private set; }

    [Header("Tiếp tế")]
    public float depotStock = 600f;
    public float depotFillRate = 250f;
    public float depotRegen = 30f;
    public float depotRadius = 9f;

    ODMController odm;
    PlayerCombat combat;
    GameManager gm;
    TrostMap map;
    TitanForm form;

    Health playerHealth;
    float refillSfxTimer;
    public float depotHealRate = 15f;
    float delayTimer;
    bool waiting;
    bool announcedDepot;
    GameObject rock;
    SphereCollider rockCollider;
    float balanceVelocity;
    float driftTarget;
    float driftTimer;
    float outOfBalanceTime;
    Vector3 carryStart;
    bool resetting;
    bool finishing;
    bool rockDropped;    int pendingReinforcements;
    Coroutine reinforceRoutine;    int pendingClearTitans;
    Coroutine clearWaveRoutine;
    bool clearWaveStarted;



    class Depot
    {
        public Vector3 pos;
        public float stock;
        public GameObject visualRoot;
        public Material discMat;
        public Material auraMat;
        public Material beamMat;
        public LineRenderer ring;
        public Light glowLight;
    }
    readonly List<Depot> depots = new List<Depot>();

    public void Init(GameManager manager, ODMController player, PlayerCombat pc, TrostMap trostMap, bool deferClearWave = false)
    {
        gm = manager; odm = player; combat = pc; map = trostMap;
        form = odm.GetComponent<TitanForm>();
        BuildDepots();

        SubscribeTitanEvents();
        CreateRock();
        if (!deferClearWave) SpawnClearWave();
        foreach (var def in TitanModels.CustomTitans.Roster) TitanModels.Preload(def);
        if (reinforceTitans > 0) TitanModels.Preload(ReinforcementBoss);
        if (!deferClearWave)
            gm.Say("Trost: titan đã lọt vào khu phố! Gas cạn thì chạy tới cột sáng xanh để tiếp tế.");
    }

    void OnEnable() { SubscribeTitanEvents(); }
    void OnDisable()
    {
        Titan.Killed -= OnKilled;
        if (clearWaveRoutine != null) { StopCoroutine(clearWaveRoutine); clearWaveRoutine = null; }
        if (reinforceRoutine != null) { StopCoroutine(reinforceRoutine); reinforceRoutine = null; }
        pendingClearTitans = 0;
        pendingReinforcements = 0;
    }

    void SubscribeTitanEvents()
    {
        Titan.Killed -= OnKilled;
        Titan.Killed += OnKilled;
    }

    bool RestoreRuntimeReferences()
    {
        if (gm == null) gm = FindAnyObjectByType<GameManager>();
        if (odm == null) odm = FindAnyObjectByType<ODMController>();
        if (odm != null && combat == null) combat = odm.GetComponent<PlayerCombat>();
        if (odm != null && form == null) form = odm.GetComponent<TitanForm>();

        if (map == null && odm != null)
        {
            TrostMapAuthoring authored = FindAnyObjectByType<TrostMapAuthoring>();
            if (authored != null)
            {
                map = authored.CreateRuntimeMap(odm.transform.position);
                BuildDepots();
                SubscribeTitanEvents();
                Debug.Log("[TrostMission] Restored runtime map references after script reload.", this);
            }
        }

        return gm != null && odm != null && combat != null && form != null && map != null;
    }

    // ================= SINH TITAN =================
    Titan Spawn(Vector3 pos, TitanModelDef def, float height)
    {
        var t = Titan.Create(pos, height, odm.transform, def);
        t.detectRange = 70f; // trong thành phố, tầm nhìn xa hơn mặc định nhưng vẫn bị nhà chắn và có góc nhìn
        t.loseRange = 200f;
        return t;
    }

    void SpawnClearWave()
    {
        clearWaveStarted = true;
        var pts = new List<Vector3>(map.intersections);
        for (int i = pts.Count - 1; i > 0; i--) { int r = Random.Range(0, i + 1); (pts[i], pts[r]) = (pts[r], pts[i]); }

        int spawned = 0;
        foreach (var p in pts)
        {
            if (spawned >= clearTitans) break;
            Vector3 d = p - odm.transform.position; d.y = 0f;
            if (d.magnitude < minSpawnDistance) continue;
            Spawn(p, TitanModels.PickRandom(), Random.Range(10f, 15f));
            spawned++;
        }
    }

    // Sinh đợt 1 tràn qua lỗ hổng trong cutscene mở đầu rồi tản ra nhiều hướng trong phố.
    public void StartClearWaveThroughBreach(float interval = 1.1f)
    {
        if (clearWaveStarted) return;
        clearWaveStarted = true;
        if (clearWaveRoutine != null) StopCoroutine(clearWaveRoutine);
        clearWaveRoutine = StartCoroutine(SpawnClearBreachRoutine(Mathf.Max(0.4f, interval)));
    }

    public void EnsureClearWaveStarted()
    {
        if (!clearWaveStarted) StartClearWaveThroughBreach(1.1f);
    }

    IEnumerator SpawnClearBreachRoutine(float interval)
    {
        Vector3 inward = map.sealPoint - map.gate;
        inward.y = 0f;
        inward = inward.sqrMagnitude > 0.01f ? inward.normalized : Vector3.back;
        Vector3 right = Vector3.Cross(Vector3.up, inward).normalized;

        var dispersePoints = PickDispersePoints(clearTitans, inward, right);
        pendingClearTitans = clearTitans;

        for (int i = 0; i < clearTitans; i++)
        {
            if (i > 0)
            {
                float wait = interval;
                while (wait > 0f)
                {
                    if (gm != null && (gm.Current == GameManager.State.Playing || gm.Current == GameManager.State.Cutscene))
                        wait -= Time.deltaTime;
                    yield return null;
                }
            }

            float lateral = ((i % 3) - 1) * 2.5f;
            Vector3 spawnPos = map.gate - inward * breachOutsideOffset + right * lateral;
            spawnPos.y = map.GroundAt(spawnPos);

            Vector3 entryPos = map.sealPoint + right * (lateral * 1.4f);
            entryPos.y = map.GroundAt(entryPos);

            Vector3 dispersePos = i < dispersePoints.Count ? dispersePoints[i] : GatePoint();

            Titan t = Spawn(spawnPos, TitanModels.PickRandom(), Random.Range(10f, 15f));
            t.SetBreachRoute(new[] { entryPos, dispersePos }, home: dispersePos);
            pendingClearTitans = Mathf.Max(0, pendingClearTitans - 1);
        }

        clearWaveRoutine = null;
    }


    // Điểm sinh titan gần cổng: chọn ngã tư (luôn là đường trống) cách cổng 25–130 m, tuyệt đối không sinh trong nhà.
    Vector3 GatePoint()
    {
        var cand = new List<Vector3>();
        foreach (var ip in map.intersections)
        {
            float dz = map.sealPoint.z - ip.z;
            if (dz < 25f || dz > 130f) continue;
            Vector3 d = ip - odm.transform.position; d.y = 0f;
            if (d.magnitude < 40f) continue;   // đừng sinh ngay sát người chơi
            cand.Add(ip);
        }
        if (cand.Count == 0) cand.AddRange(map.intersections);

        Vector3 p = cand[Random.Range(0, cand.Count)];
        p.y = map.GroundAt(p);
        return p;
    }

    void SpawnReinforcements()
    {
        if (reinforceRoutine != null) StopCoroutine(reinforceRoutine);
        reinforceRoutine = StartCoroutine(SpawnReinforcementsRoutine());
    }

    List<Vector3> PickDispersePoints(int count, Vector3 inward, Vector3 right)
    {
        var result = new List<Vector3>(count);
        if (count <= 0) return result;

        var candidates = new List<Vector3>();
        foreach (var ip in map.intersections)
        {
            Vector3 rel = ip - map.sealPoint;
            rel.y = 0f;
            float forward = Vector3.Dot(rel, inward);
            if (forward < 35f || forward > 260f) continue;
            candidates.Add(ip);
        }
        if (candidates.Count == 0) candidates.AddRange(map.intersections);

        var used = new HashSet<int>();
        for (int i = 0; i < count; i++)
        {
            float t = count == 1 ? 0.5f : (float)i / (count - 1);
            float targetAngle = Mathf.Lerp(-70f, 70f, t);
            float idealDepth = Mathf.Lerp(95f, 170f, (i % 2 == 0) ? 0.25f : 0.85f);

            int bestIdx = -1;
            float bestScore = float.MaxValue;
            for (int c = 0; c < candidates.Count; c++)
            {
                if (used.Contains(c)) continue;
                Vector3 rel = candidates[c] - map.sealPoint;
                rel.y = 0f;
                float forward = Vector3.Dot(rel, inward);
                float side = Vector3.Dot(rel, right);
                float angle = Mathf.Atan2(side, Mathf.Max(1f, forward)) * Mathf.Rad2Deg;
                float score = Mathf.Abs(angle - targetAngle) * 2.2f + Mathf.Abs(rel.magnitude - idealDepth) * 0.35f;
                if (score < bestScore) { bestScore = score; bestIdx = c; }
            }

            Vector3 chosen;
            if (bestIdx >= 0)
            {
                used.Add(bestIdx);
                chosen = candidates[bestIdx];
            }
            else
            {
                Vector3 dir = Quaternion.Euler(0f, targetAngle, 0f) * inward;
                chosen = map.sealPoint + dir * idealDepth;
            }
            chosen.y = map.GroundAt(chosen);
            result.Add(chosen);
        }

        // Xáo trộn thứ tự các hướng để titan rẽ trái/phải/giữa tự nhiên thay vì lần lượt từ trái sang phải.
        for (int i = result.Count - 1; i > 0; i--)
        {
            int r = Random.Range(0, i + 1);
            (result[i], result[r]) = (result[r], result[i]);
        }
        return result;
    }

    IEnumerator SpawnReinforcementsRoutine()
    {
        Vector3 inward = map.sealPoint - map.gate;
        inward.y = 0f;
        inward = inward.sqrMagnitude > 0.01f ? inward.normalized : Vector3.back;
        Vector3 right = Vector3.Cross(Vector3.up, inward).normalized;

        var dispersePoints = PickDispersePoints(reinforceTitans, inward, right);
        var abnormal = TitanModels.Get(ReinforcementBoss);
        pendingReinforcements = reinforceTitans;

        for (int i = 0; i < reinforceTitans; i++)
        {
            if (i > 0)
            {
                float wait = breachSpawnInterval;
                while (wait > 0f)
                {
                    if (gm != null && gm.Current == GameManager.State.Playing) wait -= Time.deltaTime;
                    yield return null;
                }
            }

            float lateral = ((i % 3) - 1) * 2.5f;
            Vector3 spawnPos = map.gate - inward * breachOutsideOffset + right * lateral;
            spawnPos.y = map.GroundAt(spawnPos);

            Vector3 entryPos = map.sealPoint + right * (lateral * 1.4f);
            entryPos.y = map.GroundAt(entryPos);

            Vector3 dispersePos = i < dispersePoints.Count ? dispersePoints[i] : GatePoint();

            bool boss = (i == 0 && abnormal != null);
            Titan t = Spawn(spawnPos, boss ? abnormal : TitanModels.PickRandom(), boss ? 15f : Random.Range(9f, 15f));
            t.SetBreachRoute(new[] { entryPos, dispersePos }, home: dispersePos);
            pendingReinforcements = Mathf.Max(0, pendingReinforcements - 1);
        }

        reinforceRoutine = null;
    }


    // ================= TIẾN TRÌNH =================
    void OnKilled(Titan t)
    {
        if (Current == Phase.Done) return;
        int left = Titan.All.Count + pendingClearTitans + pendingReinforcements;
        if (left > 0) gm.Say("Còn " + left + " titan");
    }

    void Update()
    {
        // Compiling scripts during Play Mode clears non-serialized runtime
        // references while this component survives. Rebind from the baked
        // scene metadata instead of throwing once per frame.
        if (!RestoreRuntimeReferences()) return;
        if (gm.Current != GameManager.State.Playing) return;
        float dt = Time.deltaTime;

        UpdateDepots(dt);

        switch (Current)
        {
            case Phase.Clear:
                int clearLeft = Titan.All.Count + pendingClearTitans;
                ObjectiveText = "1/3  Dọn sạch titan trong khu phố (còn " + clearLeft + ")";
                if (clearWaveStarted && clearLeft == 0) Advance(Phase.Reinforce, "Titan đang tràn qua lỗ hổng trên tường!");
                break;

            case Phase.Reinforce:
                int reinforceLeft = waiting ? reinforceTitans : Titan.All.Count + pendingReinforcements;
                ObjectiveText = "2/3  Hạ gục đợt titan tràn qua cổng (còn " + reinforceLeft + ")";
                if (waiting) { delayTimer -= dt; if (delayTimer <= 0f) { waiting = false; SpawnReinforcements(); } }
                else if (reinforceLeft == 0) Advance(Phase.Approach, "Hoá Titan và tới tảng đá!");
                break;

            case Phase.Approach:
                UpdateApproach();
                break;

            case Phase.Carry:
                UpdateCarry(dt);
                break;
        }

        BuildMarkers();
    }

    void Advance(Phase next, string message)
    {
        Current = next;
        waiting = true;
        delayTimer = phaseDelay;
        gm.Say(message);
        if (next == Phase.Approach)
        {
            waiting = false;
            form.PrepareCarryMission();
        }
    }

    // Đứng bên đường dẫn tới cổng. Mặt đá đã đo cho hai bàn tay hướng về điểm này.
    Vector3 CarryDirection => Vector3.ProjectOnPlane(map.gate - map.rockStart, Vector3.up).normalized;
    Vector3 PickupPoint => map.rockStart - CarryDirection * (rockDiameter * 0.585f);

    void PlaceRock()
    {
        rock.transform.SetPositionAndRotation(map.rockStart + Vector3.up * (rockDiameter * 0.45f),
            Quaternion.LookRotation(CarryDirection) * Quaternion.Euler(87f, 0f, 0f));
    }

    void UpdateApproach()
    {
        form.PrepareCarryMission();
        Vector3 d = Vector3.ProjectOnPlane(odm.transform.position - PickupPoint, Vector3.up);
        ObjectiveText = "3/3  Hoá Titan và tới điểm nhấc đá (" + Mathf.RoundToInt(d.magnitude) + " m)";
        if (!form.IsTitan || d.magnitude > Mathf.Min(pickupRadius, 4f)) return;
        if (!form.BeginCarry(map.gate, PickupPoint)) return;
        Current = Phase.Carry;
        carryStart = PickupPoint;
        carryStart.y = map.GroundAt(carryStart);
        Balance = balanceVelocity = outOfBalanceTime = 0f;
        PickNewDrift();
        rockCollider.enabled = false;
        gm.Say("Giữ W để tiến, nhấp A/D liên tục để giữ thăng bằng!");
    }

    void UpdateCarry(float dt)
    {
        if (resetting || finishing || form.ApproachingRock) return;
        if (!form.visual.SupportingRock) UpdateCarriedRock();
        if (form.visual.PickingUp) return;

        bool moving = form.CarryForwardHeld;
        driftTimer -= dt;
        if (driftTimer <= 0f) PickNewDrift();
        float target = driftTarget * (moving ? movingDrift : stoppedDrift);
        balanceVelocity = Mathf.MoveTowards(balanceVelocity, target, driftAcceleration * dt);
        int tap = (GameInput.GetKeyDown(KeyCode.D) || GameInput.GetKeyDown(KeyCode.RightArrow) ? 1 : 0)
                - (GameInput.GetKeyDown(KeyCode.A) || GameInput.GetKeyDown(KeyCode.LeftArrow) ? 1 : 0);
        if (tap != 0)
        {
            if (balanceVelocity * tap < 0f) balanceVelocity *= 0.45f;
            balanceVelocity = Mathf.Clamp(balanceVelocity + tap * balanceTapImpulse, -1.6f, 1.6f);
        }
        if (!moving)
        {
            balanceVelocity = Mathf.MoveTowards(balanceVelocity, 0f, driftAcceleration * dt);
            Balance = Mathf.MoveTowards(Balance, 0f, stoppedRecovery * dt);
        }
        Balance = Mathf.Clamp(Balance + balanceVelocity * dt, -1f, 1f);
        Debug.Assert(Balance >= -1f && Balance <= 1f, "Balance must stay in [-1, 1]");
        form.SetCarryBalance(Balance);

        outOfBalanceTime = Mathf.Abs(Balance) >= 0.999f ? outOfBalanceTime + dt : 0f;
        if (outOfBalanceTime > failGrace) { StartCoroutine(ResetCarry()); return; }

        Vector3 d = odm.transform.position - map.gate;
        d.y = 0f;
        ObjectiveText = "3/3  Bê đá tới cổng (" + Mathf.RoundToInt(d.magnitude) + " m)";
        if (d.magnitude <= gateRadius) StartCoroutine(FinishCarry());
    }

    void PickNewDrift()
    {
        float sign = Random.value < 0.5f ? -1f : 1f;
        driftTarget = sign * Random.Range(0.45f, 1f);
        driftTimer = Random.Range(0.6f, 1.25f);
    }

    IEnumerator ResetCarry()
    {
        resetting = true;
        rockDropped = true;
        form.PauseCarry(true);
        form.AddCarryImpact(1f);
        GameAudio.Play(Sfx.Thud, rock.transform.position, 1f, 0.8f);
        // Khi tay nhả, cho đá rơi phía trước thay vì rơi xuyên thân đang ở ngay dưới đá.
        Vector3 drop = odm.transform.position + odm.transform.forward * (rockDiameter * 0.6f);
        drop.y = map.GroundAt(drop) + rockDiameter * 0.5f;
        rock.transform.position = drop;

        const float fadeTime = 0.65f;
        for (float t = 0f; t < fadeTime; t += Time.deltaTime)
        {
            if (GameHud.Current != null) GameHud.Current.Flash(Color.black, Mathf.Sin(t / fadeTime * Mathf.PI));
            yield return null;
        }

        form.ResetCarryPosition(carryStart);
        Balance = balanceVelocity = outOfBalanceTime = 0f;
        form.SetCarryBalance(0f);
        PickNewDrift();
        rockDropped = false;
        PlaceRock();
        UpdateCarriedRock();
        form.PauseCarry(false);
        resetting = false;
    }

    IEnumerator FinishCarry()
    {
        finishing = true;
        form.PauseCarry(true);
        rock.transform.position = map.gate + Vector3.up * (rockDiameter * 0.5f);
        rock.transform.rotation = Quaternion.identity;
        rockCollider.enabled = true;
        GameAudio.Play(Sfx.Thud, map.gate, 1f, 0.7f);
        GameVfx.Burst(map.gate + Vector3.up, new Color(0.55f, 0.5f, 0.43f, 0.85f), 80, 12f, 1.2f, 1.5f);
        form.AddCarryImpact(1f);
        ObjectiveText = "Đã lấp lỗ hổng Trost!";
        yield return new WaitForSeconds(0.65f);
        form.EndCarry();
        Current = Phase.Done;
        gm.EndGame(true);
    }

    void UpdateCarriedRock()
    {
        if (rockDropped || form.visual.SupportRock(rock.transform, rockDiameter)) return;
        // Dự phòng khi model thiếu rig Humanoid.
        Transform t = odm.transform;
        rock.transform.position = t.position + t.forward * (rockDiameter * 0.4f) + Vector3.up * (rockDiameter * 0.85f);
        rock.transform.rotation = t.rotation * Quaternion.Euler(0f, 0f, -Balance * 5f);
    }

    void CreateRock()
    {
        rock = new GameObject("MissionBoulder");
        rock.transform.SetParent(map.root != null ? map.root.transform : null, true);
        rock.transform.position = map.rockStart;
        GameObject visual;
        if (map.rockPrefab != null)
        {
            visual = Instantiate(map.rockPrefab, rock.transform);
            visual.name = "RockVisual";
        }
        else
        {
            visual = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            visual.name = "RockVisual_Fallback";
            visual.transform.SetParent(rock.transform, false);
            Destroy(visual.GetComponent<Collider>());
            visual.transform.localScale = new Vector3(1f, 0.9f, 1.08f);
            Renderer fallbackRenderer = visual.GetComponent<Renderer>();
            fallbackRenderer.material.color = new Color(0.38f, 0.35f, 0.33f);
        }

        foreach (Transform child in visual.GetComponentsInChildren<Transform>(true)) child.gameObject.isStatic = false;
        foreach (Collider childCollider in visual.GetComponentsInChildren<Collider>(true)) Destroy(childCollider);

        Renderer[] renderers = visual.GetComponentsInChildren<Renderer>();
        if (renderers.Length > 0)
        {
            Bounds bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
            visual.transform.localScale *= rockDiameter / Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
            bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
            visual.transform.position += rock.transform.position - bounds.center;
        }
        PlaceRock();
        rockCollider = rock.AddComponent<SphereCollider>();
        rockCollider.radius = rockDiameter * 0.5f;
    }

    // ================= TIẾP TẾ =================
    void BuildDepots()
    {
        foreach (var old in depots)
            if (old.visualRoot != null) Destroy(old.visualRoot);
        depots.Clear();
        foreach (var p in map.depots)
        {
            var dep = new Depot { pos = p, stock = depotStock };
            CreateDepotVisual(dep);
            depots.Add(dep);
        }
    }

    void OnDestroy()
    {
        foreach (var dep in depots)
            if (dep.visualRoot != null) Destroy(dep.visualRoot);
    }

    static Material CreateGlowMaterial(Color color, bool doubleSided = true)
    {
        Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (sh == null) sh = Shader.Find("Sprites/Default");
        if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
        var mat = new Material(sh);
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
        if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
        if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
        if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 2f); // Additive
        if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
        if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
        if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", doubleSided ? 0f : 2f);
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.EnableKeyword("_BLENDMODE_ADD");
        mat.renderQueue = 3000;
        return mat;
    }

    static Mesh CreateOpenCylinderMesh(float bottomRadius, float topRadius, float height, int segments)
    {
        var mesh = new Mesh { name = "SupplyAuraCylinder" };
        int vertsPerRing = segments + 1;
        var verts = new Vector3[vertsPerRing * 2];
        var colors = new Color[vertsPerRing * 2];
        var tris = new int[segments * 6];

        for (int i = 0; i <= segments; i++)
        {
            float ang = (float)i / segments * Mathf.PI * 2f;
            float cos = Mathf.Cos(ang), sin = Mathf.Sin(ang);
            verts[i] = new Vector3(cos * bottomRadius, 0f, sin * bottomRadius);
            verts[vertsPerRing + i] = new Vector3(cos * topRadius, height, sin * topRadius);
            colors[i] = new Color(1f, 1f, 1f, 1f);
            colors[vertsPerRing + i] = new Color(1f, 1f, 1f, 0f);
        }
        int ti = 0;
        for (int i = 0; i < segments; i++)
        {
            int b0 = i, b1 = i + 1;
            int t0 = vertsPerRing + i, t1 = vertsPerRing + i + 1;
            tris[ti++] = b0; tris[ti++] = t0; tris[ti++] = b1;
            tris[ti++] = b1; tris[ti++] = t0; tris[ti++] = t1;
        }
        mesh.vertices = verts;
        mesh.colors = colors;
        mesh.triangles = tris;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    void CreateDepotVisual(Depot dep)
    {
        var root = new GameObject("SupplyZoneVisual");
        root.transform.SetParent(map.root != null ? map.root.transform : null, true);
        root.transform.position = dep.pos;
        dep.visualRoot = root;

        Color baseCol = new Color(0.2f, 1f, 0.62f, 1f);

        // 1) Đĩa sáng mờ trên mặt sàn phủ đúng bán kính tiếp tế
        var disc = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        disc.name = "SupplyDisc";
        disc.transform.SetParent(root.transform, false);
        disc.transform.localPosition = new Vector3(0f, 0.08f, 0f);
        disc.transform.localScale = new Vector3(depotRadius * 2f, 0.04f, depotRadius * 2f);
        Destroy(disc.GetComponent<Collider>());
        dep.discMat = CreateGlowMaterial(new Color(baseCol.r, baseCol.g, baseCol.b, 0.22f));
        var discMr = disc.GetComponent<MeshRenderer>();
        discMr.sharedMaterial = dep.discMat;
        discMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        discMr.receiveShadows = false;

        // 2) Viền vòng sáng rõ ranh giới vùng tiếp tế
        var ringGo = new GameObject("SupplyRing");
        ringGo.transform.SetParent(root.transform, false);
        var lr = ringGo.AddComponent<LineRenderer>();
        lr.useWorldSpace = false;
        lr.loop = true;
        lr.widthMultiplier = 0.42f;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.material = CreateGlowMaterial(new Color(0.4f, 1f, 0.72f, 0.95f));
        const int ringSegs = 48;
        lr.positionCount = ringSegs;
        for (int i = 0; i < ringSegs; i++)
        {
            float a = (float)i / ringSegs * Mathf.PI * 2f;
            lr.SetPosition(i, new Vector3(Mathf.Cos(a) * depotRadius, 0.2f, Mathf.Sin(a) * depotRadius));
        }
        dep.ring = lr;

        // 3) Màn hào quang dựng quanh viền vùng (mờ dần lên trên)
        var aura = new GameObject("SupplyAura");
        aura.transform.SetParent(root.transform, false);
        aura.transform.localPosition = new Vector3(0f, 0.1f, 0f);
        aura.AddComponent<MeshFilter>().sharedMesh = CreateOpenCylinderMesh(depotRadius, depotRadius * 1.03f, 6f, 40);
        dep.auraMat = CreateGlowMaterial(new Color(baseCol.r, baseCol.g, baseCol.b, 0.34f));
        var auraMr = aura.AddComponent<MeshRenderer>();
        auraMr.sharedMaterial = dep.auraMat;
        auraMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        auraMr.receiveShadows = false;

        // 4) Cột sáng cao để định vị khu tiếp tế từ xa trên toàn map
        var beam = new GameObject("SupplyBeacon");
        beam.transform.SetParent(root.transform, false);
        beam.transform.localPosition = new Vector3(0f, 0.1f, 0f);
        beam.AddComponent<MeshFilter>().sharedMesh = CreateOpenCylinderMesh(1.1f, 2.2f, 80f, 20);
        dep.beamMat = CreateGlowMaterial(new Color(0.35f, 1f, 0.72f, 0.28f));
        var beamMr = beam.AddComponent<MeshRenderer>();
        beamMr.sharedMaterial = dep.beamMat;
        beamMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        beamMr.receiveShadows = false;

        // 5) Đèn điểm chiếu sáng nhẹ quanh khu tiếp tế
        var lightGo = new GameObject("SupplyLight");
        lightGo.transform.SetParent(root.transform, false);
        lightGo.transform.localPosition = new Vector3(0f, 3.5f, 0f);
        var lt = lightGo.AddComponent<Light>();
        lt.type = LightType.Point;
        lt.color = new Color(0.28f, 1f, 0.65f);
        lt.range = depotRadius * 2.4f;
        lt.intensity = 4.5f;
        dep.glowLight = lt;
    }

    static void SetGlowColor(Material mat, Color col)
    {
        if (mat == null) return;
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", col);
        if (mat.HasProperty("_Color")) mat.SetColor("_Color", col);
    }

    void UpdateDepotVisual(Depot dep, bool near)
    {
        if (dep.visualRoot == null) return;
        bool visible = Current != Phase.Carry;
        if (dep.visualRoot.activeSelf != visible) dep.visualRoot.SetActive(visible);
        if (!visible) return;

        float stockRatio = Mathf.Clamp01(dep.stock / Mathf.Max(1f, depotStock));
        float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * (near ? 6f : 2.2f));
        Color tint = Color.Lerp(new Color(1f, 0.75f, 0.2f), new Color(0.22f, 1f, 0.62f), stockRatio);
        float boost = near ? 1.55f : 1f;

        SetGlowColor(dep.discMat, new Color(tint.r, tint.g, tint.b, Mathf.Clamp01((0.18f + 0.08f * pulse) * boost)));
        SetGlowColor(dep.auraMat, new Color(tint.r, tint.g, tint.b, Mathf.Clamp01((0.28f + 0.14f * pulse) * boost)));
        SetGlowColor(dep.beamMat, new Color(tint.r, tint.g, tint.b, Mathf.Clamp01((0.22f + 0.10f * pulse) * (near ? 1.3f : 1f))));
        if (dep.ring != null)
        {
            Color ringCol = new Color(tint.r, tint.g, tint.b, Mathf.Clamp01((0.75f + 0.25f * pulse) * boost));
            dep.ring.startColor = dep.ring.endColor = ringCol;
            dep.ring.widthMultiplier = near ? 0.55f : 0.4f;
        }
        if (dep.glowLight != null)
        {
            dep.glowLight.color = tint;
            dep.glowLight.intensity = (3.8f + 1.4f * pulse) * (near ? 1.8f : 1f);
        }
    }

    void UpdateDepots(float dt)
    {
        foreach (var dep in depots)
        {
            dep.stock = Mathf.Min(depotStock, dep.stock + depotRegen * dt);

            Vector3 d = odm.transform.position - dep.pos; d.y = 0f;
            bool near = d.magnitude <= depotRadius && Mathf.Abs(odm.transform.position.y - dep.pos.y) < 30f;
            UpdateDepotVisual(dep, near);
            if (!near) continue;

            float need = (1f - odm.GasNormalized) * odm.maxGas;
            float give = Mathf.Min(dep.stock, need, depotFillRate * dt);
            if (give > 0f)
            {
                odm.RefillGas(give);
                dep.stock -= give;
                if (!announcedDepot) { announcedDepot = true; gm.Say("Đang tiếp tế gas..."); }
                refillSfxTimer -= dt;
                if (refillSfxTimer <= 0f) { refillSfxTimer = 0.6f; GameAudio.Play2D(Sfx.Refill, 0.6f); }
            }

            // Điểm tiếp tế cũng băng bó: hồi dần máu khi đứng trong vùng
            if (playerHealth == null) playerHealth = odm.GetComponent<Health>();
            if (playerHealth != null && playerHealth.Current < playerHealth.maxHealth) playerHealth.Heal(depotHealRate * dt);
        }
    }

    void BuildMarkers()
    {
        Markers.Clear();
        foreach (var dep in depots)
        {
            if (Current == Phase.Carry) break;
            Markers.Add(new Marker { pos = dep.pos, label = "", color = new Color(0.3f, 1f, 0.6f), isSupplyDepot = true });
        }
        if (Current == Phase.Approach)
            Markers.Add(new Marker { pos = PickupPoint, label = "NHẤC ĐÁ", color = new Color(1f, 0.72f, 0.2f) });
        else if (Current == Phase.Carry)
            Markers.Add(new Marker { pos = map.gate, label = "CỔNG", color = new Color(1f, 0.6f, 0.15f) });
    }
}
