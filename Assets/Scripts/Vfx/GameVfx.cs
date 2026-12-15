using UnityEngine;

// Hiệu ứng hạt tự dựng bằng code (không cần prefab / asset):
//  - Steam: hơi nước bốc lên từ xác titan
//  - Burst: một tràng hạt ngắn (bụi khi móc trúng tường, tia máu hơi khi chém gáy)
// Dùng shader Sprites/Default (luôn có trong bản build, chạy được trên URP).
public static class GameVfx
{
    static Material mat;
    static Texture2D soft;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { mat = null; soft = null; }

    static Texture2D Soft()
    {
        if (soft != null) return soft;
        const int s = 64;
        var pix = new Color32[s * s];
        for (int y = 0; y < s; y++)
            for (int x = 0; x < s; x++)
            {
                float dx = (x + 0.5f) / s * 2f - 1f, dy = (y + 0.5f) / s * 2f - 1f;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01(1f - d);
                a = a * a * (3f - 2f * a);
                pix[y * s + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        soft = new Texture2D(s, s, TextureFormat.RGBA32, false);
        soft.wrapMode = TextureWrapMode.Clamp;
        soft.SetPixels32(pix);
        soft.Apply();
        return soft;
    }

    static Material Mat()
    {
        if (mat != null) return mat;
        Shader sh = Shader.Find("Sprites/Default");
        if (sh == null) sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (sh == null) sh = Shader.Find("Particles/Standard Unlit");
        if (sh == null) return null;
        mat = new Material(sh);
        mat.mainTexture = Soft();
        if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", Soft());
        return mat;
    }

    static ParticleSystem NewSystem(string name, Vector3 pos, out ParticleSystemRenderer rend)
    {
        var go = new GameObject(name);
        go.transform.position = pos;
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        rend = go.GetComponent<ParticleSystemRenderer>();
        Material m = Mat();
        if (m != null) rend.sharedMaterial = m;
        rend.renderMode = ParticleSystemRenderMode.Billboard;
        rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        rend.receiveShadows = false;
        return ps;
    }

    static Gradient FadeGradient(Color c)
    {
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(c, 0f), new GradientColorKey(c, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(c.a, 0.15f), new GradientAlphaKey(0f, 1f) });
        return g;
    }

    // ---------- Texture thật (Kenney Particle Pack, CC0) trong Resources/Vfx/Particles ----------
    static readonly System.Collections.Generic.Dictionary<string, Material> texMats = new System.Collections.Generic.Dictionary<string, Material>();
    static readonly string[] SmokeNames = { "smoke_05", "smoke_07", "smoke_09" };
    static readonly string[] SplatNames = { "dirt_01", "dirt_02", "dirt_03" };

    // Material dùng một texture; thiếu texture thì dùng đốm mềm tự tạo
    static Material TexMat(string name)
    {
        Material m;
        if (texMats.TryGetValue(name, out m) && m != null) return m;
        Material baseMat = Mat();
        if (baseMat == null) return null;
        m = new Material(baseMat);
        Texture2D tex = Resources.Load<Texture2D>("Vfx/Particles/" + name);
        if (tex != null)
        {
            m.mainTexture = tex;
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
        }
        texMats[name] = m;
        return m;
    }

    static string Pick(string[] names) { return names[Random.Range(0, names.Length)]; }

    // Một hệ hạt phun một lần. cone > 0: phun theo hình nón quanh `direction`, ngược lại toả tròn.
    static ParticleSystem Emit(string name, string texture, Vector3 pos, Color color, int count,
                               float speedMin, float speedMax, float sizeMin, float sizeMax,
                               float lifeMin, float lifeMax, float gravity, float radius,
                               Vector3 direction, float cone, float grow, bool spin)
    {
        ParticleSystemRenderer rend;
        var ps = NewSystem(name, pos, out rend);
        Material m = TexMat(texture);
        if (m != null) rend.sharedMaterial = m;

        var main = ps.main;
        main.loop = false;
        main.duration = 0.2f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(lifeMin, lifeMax);
        main.startSpeed = new ParticleSystem.MinMaxCurve(speedMin, speedMax);
        main.startSize = new ParticleSystem.MinMaxCurve(sizeMin, sizeMax);
        main.startColor = color;
        main.gravityModifier = gravity;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = Mathf.Max(8, count);
        if (spin) main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);

        var em = ps.emission;
        em.rateOverTime = 0f;
        em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)Mathf.Clamp(count, 1, 250)) });

        var shape = ps.shape;
        if (cone > 0f && direction.sqrMagnitude > 0.001f)
        {
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = cone;
            ps.transform.rotation = Quaternion.LookRotation(direction.normalized);
        }
        else shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = Mathf.Max(0.05f, radius);

        var col = ps.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                  new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.85f, 0.45f), new GradientAlphaKey(0f, 1f) });
        col.color = new ParticleSystem.MinMaxGradient(g); // nhân với startColor

        var sol = ps.sizeOverLifetime;
        sol.enabled = true;
        sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, grow));

        Object.Destroy(ps.gameObject, lifeMax + 1f);
        return ps;
    }

    // Máu: giọt bắn thành tia theo `direction`, mảng máu văng, một làn sương máu và vết máu in phía dưới.
    // power 0..1: chém nhẹ .. chí mạng.
    public static void Blood(Vector3 pos, Vector3 direction, float power)
    {
        power = Mathf.Clamp01(power);
        if (direction.sqrMagnitude < 0.001f) direction = Vector3.up;
        Color dark = new Color(0.42f, 0.01f, 0.01f, 1f);
        Color bright = new Color(0.62f, 0.03f, 0.02f, 1f);

        // giọt kéo dài theo hướng bay
        var drops = Emit("BloodDrops", "circle_05", pos, bright, Mathf.RoundToInt(Mathf.Lerp(30f, 110f, power)),
                         5f, Mathf.Lerp(12f, 24f, power), 0.1f, Mathf.Lerp(0.22f, 0.36f, power), 0.45f, 1.1f, 1.8f, 0.2f,
                         direction, 38f, 0.7f, false);
        var r = drops.GetComponent<ParticleSystemRenderer>();
        r.renderMode = ParticleSystemRenderMode.Stretch;
        r.velocityScale = 0.07f;
        r.lengthScale = 1.6f;
        drops.Play();

        Emit("BloodSpray", Pick(SplatNames), pos, dark, Mathf.RoundToInt(Mathf.Lerp(3f, 7f, power)),
             2f, 7f, 0.7f, Mathf.Lerp(1.4f, 2.6f, power), 0.35f, 0.7f, 0.6f, 0.25f, direction, 45f, 1.7f, true).Play();

        Emit("BloodMist", Pick(SmokeNames), pos, new Color(0.5f, 0.03f, 0.03f, 0.55f), Mathf.RoundToInt(Mathf.Lerp(4f, 10f, power)),
             0.8f, 3.5f, 0.8f, Mathf.Lerp(1.6f, 2.8f, power), 0.5f, 1f, 0.05f, 0.3f, direction, 55f, 2f, true).Play();

        if (power > 0.2f) Splats(pos, direction, Mathf.RoundToInt(Mathf.Lerp(2f, 6f, power)), Mathf.Lerp(1.4f, 3.2f, power));
    }

    // In vài vết máu phẳng lên mặt đất / mái nhà bên dưới, tự mờ rồi biến mất
    static void Splats(Vector3 origin, Vector3 direction, int count, float size)
    {
        Vector3 flat = Vector3.ProjectOnPlane(direction, Vector3.up);
        for (int i = 0; i < count; i++)
        {
            Vector2 jitter = Random.insideUnitCircle * 2.5f;
            Vector3 from = origin + flat.normalized * Random.Range(0.5f, 5f) + new Vector3(jitter.x, 0.5f, jitter.y);
            RaycastHit hit;
            if (!Physics.Raycast(from, Vector3.down, out hit, 40f, ~(1 << 2), QueryTriggerInteraction.Ignore)) continue;
            if (hit.collider.GetComponentInParent<Titan>() != null || hit.collider.GetComponentInParent<ODMController>() != null) continue;

            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = "BloodSplat";
            Object.Destroy(go.GetComponent<Collider>());
            go.transform.position = hit.point + hit.normal * (0.04f + i * 0.004f);
            go.transform.rotation = Quaternion.LookRotation(-hit.normal) * Quaternion.Euler(0f, 0f, Random.Range(0f, 360f));
            float s = size * Random.Range(0.55f, 1.15f);
            go.transform.localScale = new Vector3(s, s, 1f);
            var mr = go.GetComponent<MeshRenderer>();
            Material m = TexMat(Pick(SplatNames));
            if (m != null) mr.sharedMaterial = m;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            go.AddComponent<SplatFade>().Init(new Color(0.34f, 0.01f, 0.01f, 0.9f), 14f, 6f);
        }
    }

    // Vòng bụi toả sát đất (titan ngã, vật nặng rơi). radius tính bằng mét.
    // Một đợt hạt phân bố đều trên vành tròn, vận tốc hướng ra ngoài trên mặt XZ.
    // radius là tầm lan hình ảnh, không tham gia phép kiểm sát thương.
    public static void HeavyDust(Vector3 pos, float radius, bool step)
    {
        float life = step ? 0.58f : 1.05f;
        float speed = radius / life;
        float size = step ? 0.48f : 0.94f;
        var color = new Color(0.72f, 0.64f, 0.52f, step ? 0.55f : 0.82f);
        var ring = Emit("HeavyDust", Pick(SmokeNames), pos + Vector3.up * (size * 0.34f), color,
                        step ? 18 : 52, speed * 0.9f, speed * 1.08f, size * 0.8f, size * 1.25f,
                        life * 0.88f, life * 1.1f, -0.04f, size * 0.45f, Vector3.zero, 0f, 1.85f, true);
        var shape = ring.shape;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radiusThickness = 0f;
        shape.arcMode = ParticleSystemShapeMultiModeValue.BurstSpread;
        ring.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
        ring.Play();
    }

    public static void Dust(Vector3 pos, float radius)
    {
        radius = Mathf.Max(1f, radius);
        var color = new Color(0.72f, 0.64f, 0.52f, 0.75f);
        var ring = Emit("DustRing", Pick(SmokeNames), pos + Vector3.up * 0.4f, color, 34,
                        radius * 0.7f, radius * 1.7f, radius * 0.35f, radius * 0.75f, 1.1f, 2.2f, -0.01f, radius * 0.45f,
                        Vector3.zero, 0f, 2.1f, true);
        var shape = ring.shape;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = radius * 0.5f;
        ring.transform.rotation = Quaternion.Euler(90f, 0f, 0f); // vòng tròn nằm ngang
        var limit = ring.limitVelocityOverLifetime;
        limit.enabled = true;
        limit.limit = 1.2f;
        limit.dampen = 0.12f;
        ring.Play();

        Emit("DustDebris", Pick(SplatNames), pos + Vector3.up * 0.5f, new Color(0.35f, 0.29f, 0.22f, 1f), 10,
             3f, 9f, radius * 0.12f, radius * 0.3f, 0.6f, 1.1f, 1.2f, radius * 0.4f, Vector3.up, 55f, 1.2f, true).Play();
    }

    // Hơi nước bốc lên quanh `pos` trong `seconds` giây. size = bán kính vùng phát (m).
    public static void Steam(Vector3 pos, float size, float seconds)
    {
        ParticleSystemRenderer rend;
        var ps = NewSystem("Steam", pos, out rend);
        Material smoke = TexMat(Pick(SmokeNames));
        if (smoke != null) rend.sharedMaterial = smoke;

        var main = ps.main;
        main.loop = false;
        main.duration = Mathf.Max(0.1f, seconds);
        main.startLifetime = new ParticleSystem.MinMaxCurve(2.5f, 4.5f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.5f, 2.2f);
        main.startSize = new ParticleSystem.MinMaxCurve(size * 0.5f, size * 1.1f);
        main.startColor = new Color(1f, 0.99f, 0.97f, 0.5f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.gravityModifier = -0.04f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 400;

        var em = ps.emission;
        em.rateOverTime = 34f;

        var spin = ps.rotationOverLifetime;
        spin.enabled = true;
        spin.z = new ParticleSystem.MinMaxCurve(-0.5f, 0.5f);

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = Mathf.Max(0.2f, size);

        var col = ps.colorOverLifetime;
        col.enabled = true;
        col.color = new ParticleSystem.MinMaxGradient(FadeGradient(new Color(1f, 1f, 1f, 0.55f)));

        var sol = ps.sizeOverLifetime;
        sol.enabled = true;
        sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.6f, 1f, 2.2f));

        ps.Play();
        Object.Destroy(ps.gameObject, seconds + 6f);
    }

    // Một tràng hạt tỏa ra rồi tan: count hạt, tốc độ speed (m/s), kích thước size (m), sống life giây.
    public static void Burst(Vector3 pos, Color color, int count, float speed, float size, float life)
    {
        ParticleSystemRenderer rend;
        var ps = NewSystem("Burst", pos, out rend);

        var main = ps.main;
        main.loop = false;
        main.duration = 0.2f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(life * 0.6f, life);
        main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.4f, speed);
        main.startSize = new ParticleSystem.MinMaxCurve(size * 0.5f, size);
        main.startColor = color;
        main.gravityModifier = 0.15f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = Mathf.Max(8, count);

        var em = ps.emission;
        em.rateOverTime = 0f;
        em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)Mathf.Clamp(count, 1, 200)) });

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.15f;

        var col = ps.colorOverLifetime;
        col.enabled = true;
        col.color = new ParticleSystem.MinMaxGradient(FadeGradient(color));

        var sol = ps.sizeOverLifetime;
        sol.enabled = true;
        sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 1.8f));

        ps.Play();
        Object.Destroy(ps.gameObject, life + 1f);
    }
}
