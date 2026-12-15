using UnityEngine;
using UnityEngine.Playables;

// Thân model titan của người chơi khi hoá titan: dựng model, animation, camera đặt ở mắt, bước chân/tư thế thủ.
// Tách từ TitanForm. Không phải component: TitanForm tạo và gọi trực tiếp; cấu hình vẫn nằm ở các field public của TitanForm.
class TitanFormVisual
{
    readonly TitanForm f;
    public TitanFormVisual(TitanForm form) { f = form; }

    internal Transform bodyRoot;            // gốc model, đặt ở chân capsule
    internal Transform holder;
    internal TitanProceduralAnim proc;
    internal TitanPunchAnimator punchAnim;
    internal Transform headBone;
    Transform[] legBones;          // đùi trái, đùi phải, cẳng chân trái, cẳng chân phải
    Transform[] armBones;          // cánh tay trên trái, phải, cẳng tay trái, phải
    Vector3 eyeInHead;             // điểm mắt so với xương đầu (theo hướng xương, không theo scale)
    Vector3 restEyeHolder;         // điểm mắt lúc thủ thế, trong không gian holder
    internal float walkAmount;
    Transform stone;
    Vector3 pickup;
    Quaternion pickupRotation;
    float lift, diameter, reachTime;
    bool grasped;
    internal bool PickingUp => SupportingRock && lift < 1.5f;
    const int FingerBonesPerHand = HumanBodyBones.RightThumbProximal - HumanBodyBones.LeftThumbProximal;
    internal bool SupportingRock => stone != null;

    // ================= HÌNH ẢNH =================
    // Dùng model titan thật làm thân người chơi. Model Humanoid có clip đấm: camera đặt ở mắt và bám theo
    // xương đầu, tóc/mắt/răng chỉ đổ bóng để không che tầm nhìn. Model khác: camera đứng trước mặt.
    public void Build()
    {
        var def = TitanModels.Get(f.modelName);
        GameObject prefab = def != null ? Resources.Load<GameObject>(def.modelPath) : null;
        if (prefab == null) { Debug.LogWarning("[TitanForm] Không tải được model '" + f.modelName + "', chỉ có camera."); return; }

        // Đo kích thước ở gốc toạ độ, không xoay, để kết quả không phụ thuộc vị trí/hướng người chơi.
        var measure = new GameObject("TitanForm_Measure").transform;
        var model = Object.Instantiate(prefab, measure);
        model.name = def.name;
        Quaternion importRotation = model.transform.localRotation;
        model.transform.localPosition = Vector3.zero;
        model.transform.localRotation = Quaternion.Euler(0f, def.yawOffset, 0f) * importRotation;
        // Prefab FBX có scale gốc riêng; đo ở scale 1 để hệ số s bên dưới là tuyệt đối (giống Titan.BuildFromModel).
        model.transform.localScale = Vector3.one;
        foreach (var c in model.GetComponentsInChildren<Collider>()) Object.Destroy(c);

        var renderers = model.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0) { Object.Destroy(measure.gameObject); return; }

        Bounds b = TitanBuilder.ExactBounds(renderers);
        if (b.size.y < 0.0001f) b = TitanBuilder.CalcBounds(renderers);
        float s = f.formHeight / b.size.y;
        model.transform.localScale = Vector3.one * s;
        model.transform.localPosition = new Vector3(-b.center.x * s, -(b.center.y - b.extents.y) * s, -b.center.z * s);
        TitanBuilder.ApplyMaterials(renderers, def);
        if (def.hideInFirstPerson != null)
        {
            foreach (var r in renderers)
                foreach (string part in def.hideInFirstPerson)
                    if (r.name.Contains(part)) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
        }

        // feetRoot (chân capsule) > holder (TitanFootGrounder dịch lên/xuống) > model
        bodyRoot = new GameObject("TitanForm_Body").transform;
        bodyRoot.SetParent(f.transform, false);
        bodyRoot.localPosition = new Vector3(0f, -f.formHeight * 0.5f, 0f);
        holder = new GameObject("Holder").transform;
        holder.SetParent(bodyRoot, false);
        // Giữ toạ độ cục bộ (đã tính quanh gốc measure) -> model đứng đúng dưới chân người chơi.
        model.transform.SetParent(holder, false);
        Object.Destroy(measure.gameObject);

        var animator = model.GetComponentInChildren<Animator>();
        bool human = animator != null && animator.avatar != null && animator.avatar.isValid && animator.avatar.isHuman;
        if (human)
        {
            headBone = animator.GetBoneTransform(HumanBodyBones.Head);
            AnimationClip runClip = string.IsNullOrEmpty(f.runClipPath) ? null : FindClip(f.runClipPath, f.runClipName);
            if (!string.IsNullOrEmpty(f.runClipPath) && runClip == null)
                Debug.LogWarning("[TitanForm] Không tải được clip chạy '" + f.runClipPath + "', dùng bước chân giả.");
            punchAnim = TitanPunchAnimator.TryCreate(model, FindClip(def.modelPath, f.punchClipName), 0f, runClip); // dựng tư thế thủ ngay
            legBones = new[]
            {
                animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg),
                animator.GetBoneTransform(HumanBodyBones.RightUpperLeg),
                animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg),
                animator.GetBoneTransform(HumanBodyBones.RightLowerLeg),
            };
            armBones = new[]
            {
                animator.GetBoneTransform(HumanBodyBones.LeftUpperArm),
                animator.GetBoneTransform(HumanBodyBones.RightUpperArm),
                animator.GetBoneTransform(HumanBodyBones.LeftLowerArm),
                animator.GetBoneTransform(HumanBodyBones.RightLowerArm),
            };
        }

        if (headBone != null && def.eyeFromHead != Vector3.zero)
        {
            // Mắt = xương đầu + độ lệch (đơn vị model, nhân scale). Dời model để mắt nằm đúng trên trục camera.
            Vector3 eyeWorld = headBone.position + holder.rotation * (def.eyeFromHead * s);
            eyeInHead = Quaternion.Inverse(headBone.rotation) * (eyeWorld - headBone.position);
            Vector3 eyeLocal = bodyRoot.InverseTransformPoint(eyeWorld);
            model.transform.localPosition -= new Vector3(eyeLocal.x, 0f, eyeLocal.z);
            restEyeHolder = holder.InverseTransformPoint(EyeWorld());
            f.eyeLocalY = -f.formHeight * 0.5f + eyeLocal.y;
            if (f.collapseHead) headBone.localScale = Vector3.one * 0.001f; // animation Humanoid không ghi scale nên giữ nguyên
        }
        else
        {
            // Đầu: dùng xương Head nếu có, không thì ước lượng theo gáy. Camera đứng trước mặt trước nhất của
            // thân (mặt/bụng) một khoảng f.eyeForward -> không bị kẹt trong đầu.
            Vector3 head = headBone != null
                ? bodyRoot.InverseTransformPoint(headBone.position)
                : new Vector3(0f, f.formHeight * (def.napeHeight + 0.03f), 0f);
            float frontZ = b.extents.z * s;
            model.transform.localPosition += new Vector3(-head.x, 0f, -frontZ - f.eyeForward);
            f.eyeLocalY = -f.formHeight * 0.5f + head.y + f.eyeUp;
            headBone = null; // không bám theo đầu khi không có điểm mắt
        }

        if (punchAnim == null) proc = TitanProceduralAnim.TryCreate(model);
        TitanFootGrounder.TryCreate(model, bodyRoot, holder);
    }

    static AnimationClip FindClip(string resourcePath, string clipName)
    {
        AnimationClip fallback = null;
        foreach (var c in Resources.LoadAll<AnimationClip>(resourcePath))
        {
            if (c == null || c.name.StartsWith("__preview__")) continue;
            if (c.name == clipName) return c;
            if (fallback == null && c.humanMotion) fallback = c;
        }
        return fallback;
    }

    // Tách thân titan khỏi người chơi, để lại xác nằm tại chỗ (có collider để đứng lên được). Trả về điểm gáy trên lưng.
    // Tư thế nằm lấy từ khung cuối của clip "chết" (f.dyingClipPath); không có clip thì xoay úp 90 độ.
    public bool LeaveCorpse(out Vector3 napeTop)
    {
        napeTop = default;
        if (bodyRoot == null) return false;
        var body = bodyRoot;
        Vector3 pivot = body.position;
        float groundY = pivot.y;
        Quaternion yaw = body.rotation;
        Transform head = headBone;

        // Gốc xác không xoay (chỉ có hướng yaw ở bước cuối) để đo hộp AABB khít.
        var root = new GameObject("TitanCorpse").transform;
        root.position = pivot;
        body.rotation = Quaternion.identity;
        body.SetParent(root, true);

        foreach (var mb in body.GetComponentsInChildren<MonoBehaviour>()) mb.enabled = false;
        if (punchAnim != null) Object.DestroyImmediate(punchAnim); // huỷ graph đang điều khiển Animator
        punchAnim = null;
        if (head != null) head.localScale = Vector3.one;           // đầu đã thu nhỏ cho camera
        var rs = body.GetComponentsInChildren<Renderer>();
        foreach (var r in rs) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;

        var animator = body.GetComponentInChildren<Animator>();
        AnimationClip dying = animator != null && !string.IsNullOrEmpty(f.dyingClipPath) ? FindClip(f.dyingClipPath, "") : null;
        if (dying != null)
        {
            // Phát thẳng tới khung cuối rồi đóng băng (màn hình đang trắng nên không thấy cú ngã).
            var graph = UnityEngine.Playables.PlayableGraph.Create("TitanCorpsePose");
            var output = UnityEngine.Animations.AnimationPlayableOutput.Create(graph, "Anim", animator);
            var cp = UnityEngine.Animations.AnimationClipPlayable.Create(graph, dying);
            cp.SetApplyFootIK(false);
            cp.SetSpeed(0);
            cp.SetTime(dying.length);
            output.SetSourcePlayable(cp);
            animator.applyRootMotion = false;
            animator.enabled = true;
            graph.Evaluate(0f);
            graph.Destroy();
            animator.enabled = false;
        }
        else
        {
            if (animator != null) animator.enabled = false;
            body.rotation = Quaternion.AngleAxis(90f, Vector3.right); // ngã úp về phía trước quanh chân
        }

        // Nâng cho nằm đúng mặt đất, rồi gắn hộp va chạm theo thân.
        // Hộp bao của model hơi rộng hơn thân thật nên xác bị lơ lửng: hạ thêm corpseSink (tỉ lệ chiều cao).
        Bounds b = TitanBuilder.ExactBounds(rs);
        float lift = groundY - b.min.y - f.formHeight * f.corpseSink;
        root.position += Vector3.up * lift;
        b.center += Vector3.up * lift;
        var col = new GameObject("Collider").AddComponent<BoxCollider>();
        col.transform.SetParent(root, false);
        col.transform.localPosition = b.center - root.position;
        col.size = b.size * 0.8f;
        Vector3 headPos = head != null ? head.position + Vector3.up * lift : b.center;

        // Quay cả xác về hướng người chơi đang nhìn (quanh chân).
        Vector3 rootPos = root.position;
        root.rotation = yaw;
        headPos = rootPos + yaw * (headPos - rootPos);
        Physics.SyncTransforms();

        root.gameObject.AddComponent<TitanCorpse>().size = f.formHeight;

        // Gáy: điểm đầu/cổ, rọi xuống hộp để lấy mặt lưng.
        napeTop = headPos;
        var ray = new Ray(headPos + Vector3.up * f.formHeight, Vector3.down);
        if (col.Raycast(ray, out RaycastHit hit, f.formHeight * 2f)) napeTop = hit.point;

        ReleaseRock();
        bodyRoot = null;
        holder = null;
        proc = null;
        headBone = null;
        legBones = null;
        armBones = null;
        walkAmount = 0f;
        return true;
    }

    public void Destroy()
    {
        if (bodyRoot != null) Object.Destroy(bodyRoot.gameObject);
        ReleaseRock();
        bodyRoot = null;
        holder = null;
        proc = null;
        punchAnim = null;
        headBone = null;
        legBones = null;
        armBones = null;
        walkAmount = 0f;
    }


    // Sau khi Animator đã dựng tư thế: thêm bước chân và cho camera đi theo đầu.
    public void LateUpdate()
    {
        if (punchAnim == null || headBone == null || f.cam == null) return;
        if (Time.timeScale <= 0.0001f) return;

        // Có clip chạy thì chân/tay đã do clip điều khiển; bước chân giả và tư thế thủ chỉ bù phần còn lại.
        float noRun = 1f - punchAnim.RunWeight;
        float legAmount = walkAmount * noRun;
        if (SupportingRock) CarryPose();
        else if (legBones != null && legAmount > 0.001f)
        {
            float sw = Mathf.Sin(f.bobPhase);
            Vector3 axis = f.transform.right;
            RotateBone(legBones[0], -f.legSwingAngle * sw * legAmount, axis);
            RotateBone(legBones[1], f.legSwingAngle * sw * legAmount, axis);
            RotateBone(legBones[2], f.kneeBendAngle * Mathf.Max(0f, sw) * legAmount, axis);
            RotateBone(legBones[3], f.kneeBendAngle * Mathf.Max(0f, -sw) * legAmount, axis);
        }

        float guard = (1f - punchAnim.ActionWeight) * noRun;
        if (!SupportingRock && armBones != null && guard > 0.001f)
        {
            Vector3 right = f.transform.right, up = f.transform.up;
            // Xoay quanh trục ngang (dương = hạ xuống), rồi quanh trục đứng để tách hai tay ra hai bên.
            RotateBone(armBones[0], f.guardLowerUpperArm * guard, right);
            RotateBone(armBones[1], f.guardLowerUpperArm * guard, right);
            RotateBone(armBones[0], -f.guardSpread * guard, up);
            RotateBone(armBones[1], f.guardSpread * guard, up);
            RotateBone(armBones[2], f.guardLowerForearm * guard, right);
            RotateBone(armBones[3], f.guardLowerForearm * guard, right);
        }

        // Update đã đặt lại độ cao camera (f.eyeLocalY + nhấp nhô); ở đây cộng thêm độ lệch của đầu.
        Vector3 rest = holder.TransformPoint(restEyeHolder);
        Vector3 eye = EyeWorld();
        Vector3 delta = f.transform.InverseTransformVector(eye - rest) * f.headFollow;
        // Clip chạy làm đầu cúi/lùi về phía thân: camera đi lùi hoặc xuống sẽ chui vào trong cổ/ngực (thấy mặt trong
        // của model). Chỉ cho camera đi theo đầu khi tiến lên hoặc nhích lên, không bao giờ lùi/hạ vào thân.
        delta.z = Mathf.Max(0f, delta.z);
        delta.y = Mathf.Max(0f, delta.y);
        Vector3 p = f.cam.localPosition;
        // Khi khom người, mắt phải vượt qua ngực kể cả ở điểm thấp nhất của nhịp bước.
        if (SupportingRock)
        {
            float grip = reachTime;
            delta.y += Mathf.Max(0f, f.eyeLocalY + 0.52f - p.y) * grip;
            // Khi dồn đá ra sau, thân khom thêm nên mắt cần theo hết độ dịch của đầu.
            delta.z += 0.13f * grip + 0.55f * ShoulderLoad;
        }
        f.cam.localPosition = new Vector3(delta.x, p.y + delta.y, delta.z);
    }

    // Chỉ giữ tham chiếu khi đang bê. Tảng đá vẫn thuộc map để nhiệm vụ tự đặt / thả đá.
    internal bool SupportRock(Transform rock, float size)
    {
        if (headBone == null || punchAnim == null || f.cam == null) return false;
        if (stone == rock) return true;
        var rig = punchAnim.Animator;
        // Các đốt ngón là tùy chọn với Humanoid.
        for (int i = 0; i < 2; i++)
        {
            if (!rig.GetBoneTransform(HumanBodyBones.LeftMiddleProximal + i * FingerBonesPerHand) ||
                !rig.GetBoneTransform(HumanBodyBones.LeftIndexProximal + i * FingerBonesPerHand) ||
                !rig.GetBoneTransform(HumanBodyBones.LeftLittleProximal + i * FingerBonesPerHand)) return false;
        }
        stone = rock;
        diameter = size;
        pickup = rock.position;
        pickupRotation = rock.rotation;
        lift = reachTime = 0f;
        grasped = false;
        return true;
    }

    internal void ReleaseRock() => stone = null;

    float ShoulderLoad => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.86f, 1.44f, lift));

    void CarryPose()
    {
        Animator rig = punchAnim.Animator;
        Transform root = f.transform;
        if (grasped) lift = Mathf.Min(1.5f, lift + Time.deltaTime / 1.15f);
        else reachTime = Mathf.Min(1f, reachTime + Time.deltaTime / 0.68f);
        float raised = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.18f, 1f, lift));
        float grip = Mathf.SmoothStep(0f, 1f, reachTime);
        // Đưa đá qua đầu trước, sau đó mới hạ trọng tâm về phía lưng trên.
        float back = ShoulderLoad;
        float settle = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1.12f, 1.5f, lift));
        float stride = Mathf.Cos(f.bobPhase) * walkAmount;
        float roll = -f.carryBalance * 5f + 2f * stride;
        float release = Mathf.SmoothStep(0f, 1f, lift / 0.37f);
        float bend = (12f + 16f * (1f - raised) + 12f * back + 11f * (1f - release)) * grip;
        RotateBone(rig.GetBoneTransform(HumanBodyBones.Spine), bend, root.right);
        RotateBone(rig.GetBoneTransform(HumanBodyBones.Chest), roll * grip, root.forward);
        // Thoát thế thủ lệch vai của clip Punching, nâng xương đòn hai bên.
        RotateBone(rig.GetBoneTransform(HumanBodyBones.UpperChest), -15f * grip, root.up);
        RotateBone(rig.GetBoneTransform(HumanBodyBones.LeftShoulder), -15f * grip, root.forward);
        RotateBone(rig.GetBoneTransform(HumanBodyBones.RightShoulder), 15f * grip, root.forward);
        RotateBone(headBone, -bend * 0.8f, root.right);

        // Hai vai làm mốc chung cho cả tay và đá, kể cả khi lắc người theo thanh cân bằng.
        Vector3 shoulders = (armBones[0].position + armBones[1].position) * 0.5f;
        float tilt = 87f * (1f - raised) - 51f * back;
        Quaternion load = root.rotation * Quaternion.Euler(0, 0, roll) * Quaternion.Euler(tilt, 0, 0);
        // Đá Trost không phải hình cầu. Đáy tại hai điểm đỡ cách tâm khoảng 41% đường kính.
        Vector3 support = shoulders + load * new Vector3(0, 1.68f - 0.94f * settle, 2.01f - 0.81f * back);
        Vector3 offset = new Vector3(0, diameter * 0.41f + 0.15f, 0.03f);
        // Hai cổ tay tìm tới điểm đỡ cố định trên đá. Chỉ sau tiếp xúc mới đổi sang mốc vai.
        load = Quaternion.Slerp(pickupRotation, load, release);
        support = Vector3.Lerp(pickup - pickupRotation * offset, support, release);
        if (grasped) stone.SetPositionAndRotation(support + load * offset, load);
        bool bothHands = reachTime >= 1f;

        for (int i = 0; i < 2; i++)
        {
            int side = i == 0 ? -1 : 1;
            // Bước chậm, gối hơi chùng. Dùng cùng pha với tiếng bước và rung camera.
            float swing = Mathf.Max(0f, -side * Mathf.Sin(f.bobPhase)) * walkAmount;
            float knee = 14f + 12f * (1f - release) + 16f * (1f - raised) + 10f * swing + 3f * settle;
            float step = side * stride * 21f;
            Transform foot = rig.GetBoneTransform(HumanBodyBones.LeftFoot + i);
            Vector3 down = root.TransformDirection(new Vector3(0.055f * side, -1, 0));
            Aim(legBones[i], legBones[i + 2], Quaternion.AngleAxis(-knee - step, root.right) * down, grip);
            Aim(legBones[i + 2], foot, Quaternion.AngleAxis(knee - step, root.right) * down, grip);
            Aim(foot, rig.GetBoneTransform(HumanBodyBones.LeftToes + i), root.TransformDirection(new Vector3(0.12f * side, -0.65f, 1)), grip);

            bothHands &= SupportHand(rig, i, side, support, load, grip, back);
        }
        if (bothHands) grasped = true;
    }

    bool SupportHand(Animator rig, int i, int side, Vector3 support, Quaternion load, float grip, float back)
    {
        Transform upper = armBones[i], elbow = armBones[i + 2];
        Transform hand = rig.GetBoneTransform(HumanBodyBones.LeftHand + i);
        // Cổ tay nằm sát mặt dưới LOD0 của đá Trost. Xoay xương, không kéo giãn cánh tay.
        Vector3 wrist = support + load * Vector3.right * (side * 1.27f);
        Vector3 reach = wrist - upper.position;
        float a = (elbow.position - upper.position).magnitude;
        float b = (hand.position - elbow.position).magnitude;
        float d = Mathf.Clamp(reach.magnitude, 0.01f, a + b);
        // Định lý cos cho hai đoạn vai–khuỷu và khuỷu–cổ tay.
        float along = (a * a + d * d - b * b) / (2f*d);
        Vector3 outwards = Vector3.ProjectOnPlane(load * new Vector3(side * (0.08f + 0.85f * back), -0.55f, 1f), reach).normalized;
        Vector3 toElbow = reach.normalized * along + outwards * Mathf.Sqrt(Mathf.Max(0f, a * a - along * along));
        Aim(upper, elbow, toElbow, grip);
        Aim(elbow, hand, wrist - elbow.position, grip);

        int offset = i * FingerBonesPerHand;
        Vector3 fingers = rig.GetBoneTransform(HumanBodyBones.LeftMiddleProximal + offset).position - hand.position;
        Vector3 across = rig.GetBoneTransform(HumanBodyBones.LeftLittleProximal + offset).position - rig.GetBoneTransform(HumanBodyBones.LeftIndexProximal + offset).position;
        Quaternion palm = Quaternion.LookRotation(fingers, Vector3.Cross(across * side, fingers));
        Quaternion target = load * Quaternion.LookRotation(new Vector3(side * 0.55f, 0.25f, -1f), Vector3.up);
        hand.rotation = Quaternion.Slerp(Quaternion.identity, target * Quaternion.Inverse(palm), grip) * hand.rotation;

        // Mở các ngón đang cuộn theo clip đấm, ngón cái tì sang cạnh trong.
        for (int digit = 0; digit < 5; ++digit)
        {
            Transform joint = rig.GetBoneTransform(HumanBodyBones.LeftThumbProximal + offset + digit * 3);
            Vector3 dir = digit == 0 ? load * new Vector3(-side, 0.02f, -0.5f)
                : target * new Vector3((2.5f - digit) * side * 0.12f, 0.10f, 1);
            for (int j = 0; j < 3 && joint != null && joint.childCount > 0; ++j)
            {
                Transform next = joint.GetChild(0);
                Aim(joint, next, dir, grip);
                joint = next;
            }
        }
        return (hand.position - wrist).sqrMagnitude < 0.08f * 0.08f;
    }

    static void Aim(Transform bone, Transform child, Vector3 direction, float weight)
    {
        if (child == null) return;
        var turn = Quaternion.FromToRotation(child.position - bone.position, direction);
        bone.rotation = Quaternion.Slerp(Quaternion.identity, turn, weight) * bone.rotation;
    }

    Vector3 EyeWorld() => headBone.position + headBone.rotation * eyeInHead;

    static void RotateBone(Transform bone, float angle, Vector3 axis)
    {
        if (bone != null) bone.rotation = Quaternion.AngleAxis(angle, axis) * bone.rotation;
    }
}
