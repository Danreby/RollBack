using System.Collections.Generic;
using UnityEngine;

// Modelo visível do jogador (Unity-chan) copiando a pose do esqueleto de animação.
//
// O esqueleto do RPG-Character continua sendo o "motor" do personagem: o Motion Matching foi
// treinado para ele, e os golpes, o IK da pegada e a detecção de acerto (as armas ficam presas nas
// mãos dele) também dependem dele. Ele fica invisível e, a cada frame, depois de todos os ajustes
// de pose, a pose humanoide (músculos do Mecanim) é copiada para este modelo. Como as proporções
// são diferentes (a Unity-chan tem braços e cabeça de anime), braços e pernas copiam a rotação dos
// ossos. As pernas são ajustadas por IK para o pé apoiado ficar no chão. Nos braços é o contrário: a
// dobra do cotovelo é a da animação, e a mão do esqueleto (com a arma presa nela) vem até a mão visível.
// Esticar o braço curto do modelo até a mão do esqueleto deixava os cotovelos travados e a arma solta.
//
// A escala deste objeto deve igualar a "humanScale" dos dois avatares (altura do quadril), assim
// as passadas têm o mesmo tamanho e os pés não deslizam.
[DefaultExecutionOrder(80)] // depois do WeaponGripIK (50) e da inclinação do tronco; antes das molas do cabelo (100)
public class HumanoidRetarget : MonoBehaviour
{
    [Tooltip("Animator do esqueleto de animação (o RPG-Character invisível)")]
    public Animator source;
    [Tooltip("Leva as mãos do esqueleto (e as armas presas nelas) até as mãos visíveis")]
    public bool matchHands = true;
    [Tooltip("Ajusta as pernas por IK para os pés coincidirem com os do esqueleto (pés no chão)")]
    public bool matchFeet = true;
    [Tooltip("Esconde as malhas do esqueleto de animação (as armas continuam visíveis)")]
    public bool hideSource = true;

    private struct Limb
    {
        public Transform upper, lower, end, sourceUpper, sourceLower, sourceEnd;
        public Quaternion upperOffset, lowerOffset, endOffset; // convenção de eixos de cada modelo
        public Vector3 hinge;                                  // eixo da dobra no espaço do osso de cima
        public Vector3 sourceEndPosition;                      // posição local original da ponta no esqueleto

        public bool IsComplete => upper != null && lower != null && end != null
                                  && sourceUpper != null && sourceLower != null && sourceEnd != null;
    }

    // Distância entre as mãos (m) em que elas seguram a mesma arma / em que são independentes
    private const float HandsTogether = 0.45f;
    private const float HandsApart    = 0.8f;

    private Animator target;
    private HumanPoseHandler sourceHandler;
    private HumanPoseHandler targetHandler;
    private HumanPose pose;
    private Limb[] limbs;
    private Transform targetHips, sourceHips, spine;
    private Quaternion hipsOffset = Quaternion.identity;
    private float extraLegLength; // quanto a perna deste modelo é maior que a do esqueleto
    private readonly List<Renderer> hiddenRenderers = new List<Renderer>();

    public Animator Target => target;

    private void Awake()
    {
        target = GetComponent<Animator>();
        if (source == null)
            source = transform.parent != null ? transform.parent.GetComponentInParent<Animator>() : null;
        if (source == null || target == null || !source.isHuman || !target.isHuman || source.avatar == null || target.avatar == null)
        {
            Debug.LogError("HumanoidRetarget: precisa de dois Animators humanoides (esqueleto de animação e modelo visível).", this);
            enabled = false;
            return;
        }

        limbs = new[]
        {
            MakeLimb(HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand),
            MakeLimb(HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand),
            MakeLimb(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot),
            MakeLimb(HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot),
        };

        targetHips = target.GetBoneTransform(HumanBodyBones.Hips);
        sourceHips = source.GetBoneTransform(HumanBodyBones.Hips);
        spine      = target.GetBoneTransform(HumanBodyBones.Spine);

        // Este Animator só fornece o avatar e o mapeamento dos ossos: quem anima é o esqueleto de origem.
        target.enabled = false;
        sourceHandler = new HumanPoseHandler(source.avatar, source.transform);
        targetHandler = new HumanPoseHandler(target.avatar, transform);
        pose = new HumanPose();
        Calibrate();
    }

    private Limb MakeLimb(HumanBodyBones upper, HumanBodyBones lower, HumanBodyBones end)
    {
        return new Limb
        {
            upper        = target.GetBoneTransform(upper),
            lower        = target.GetBoneTransform(lower),
            end          = target.GetBoneTransform(end),
            sourceUpper  = source.GetBoneTransform(upper),
            sourceLower  = source.GetBoneTransform(lower),
            sourceEnd    = source.GetBoneTransform(end),
            sourceEndPosition = source.GetBoneTransform(end) != null ? source.GetBoneTransform(end).localPosition : Vector3.zero,
        };
    }

    private void Start()
    {
        if (!hideSource)
            return;
        // Só as malhas do próprio esqueleto (as armas presas nele são MeshRenderers e continuam visíveis)
        foreach (SkinnedMeshRenderer smr in source.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (smr.transform.IsChildOf(transform))
                continue;
            smr.enabled = false;
            hiddenRenderers.Add(smr);
        }
    }

    private void OnDisable()
    {
        foreach (Renderer r in hiddenRenderers)
            if (r != null)
                r.enabled = true;
        hiddenRenderers.Clear();
    }

    private void OnDestroy()
    {
        sourceHandler?.Dispose();
        targetHandler?.Dispose();
    }

    // Copia a pose humanoide inteira do esqueleto para este modelo
    private void CopyPose()
    {
        sourceHandler.GetHumanPose(ref pose);

        // O corpo (centro de massa) vem no espaço do pai da raiz de origem e é aplicado no espaço do pai
        // deste modelo, que é o próprio esqueleto de origem: converte passando pelo mundo.
        Transform sourceParent = source.transform.parent;
        Transform targetParent = transform.parent;
        Vector3 bodyPosition    = sourceParent != null ? sourceParent.TransformPoint(pose.bodyPosition) : pose.bodyPosition;
        Quaternion bodyRotation = sourceParent != null ? sourceParent.rotation * pose.bodyRotation : pose.bodyRotation;
        pose.bodyPosition = targetParent != null ? targetParent.InverseTransformPoint(bodyPosition) : bodyPosition;
        pose.bodyRotation = targetParent != null ? Quaternion.Inverse(targetParent.rotation) * bodyRotation : bodyRotation;
        targetHandler.SetHumanPose(ref pose);
    }

    private void LateUpdate()
    {
        CopyPose();

        // Quadril copiado direto: nos músculos o giro dele contra os ombros, que dá o balanço da
        // caminhada, vira torção da coluna e quase some. A coluna fica como estava.
        if (targetHips != null && sourceHips != null && spine != null)
        {
            Quaternion spineRotation = spine.rotation;
            targetHips.rotation = sourceHips.rotation * hipsOffset;
            spine.rotation = spineRotation;
        }
        AlignHips();

        for (int i = 0; i < limbs.Length; i++)
        {
            bool isArm = i < 2;
            if ((isArm && !matchHands) || (!isArm && !matchFeet))
                continue;
            ref Limb limb = ref limbs[i];
            if (!limb.IsComplete)
                continue;
            // Rotação copiada osso a osso: nos músculos a torção vai de -180° a 180° e, ao passar do
            // limite (pulo, golpes aéreos), virava a perna ou o antebraço do avesso por um frame.
            limb.upper.rotation = limb.sourceUpper.rotation * limb.upperOffset;
            limb.lower.rotation = limb.sourceLower.rotation * limb.lowerOffset;
            if (!isArm)
                SolveTwoBone(limb, limb.sourceEnd.position);
            limb.end.rotation = limb.sourceEnd.rotation * limb.endOffset;
        }
        if (matchHands)
            PlaceHands();
    }

    // As duas mãos na mesma arma: quanto mais juntas no esqueleto, mais o par anda como uma peça só
    // (as duas recebem o mesmo deslocamento) e a pegada continua no cabo. Separadas, cada uma é livre.
    private void PlaceHands()
    {
        ref Limb left = ref limbs[0];
        ref Limb right = ref limbs[1];
        if (!left.IsComplete || !right.IsComplete)
            return;
        Vector3 leftSource = left.sourceEnd.position, rightSource = right.sourceEnd.position;
        float together = Mathf.InverseLerp(HandsApart, HandsTogether, Vector3.Distance(leftSource, rightSource));
        if (together > 0f)
        {
            Vector3 shift = (left.end.position - leftSource + right.end.position - rightSource) * 0.5f;
            Quaternion leftRotation = left.end.rotation, rightRotation = right.end.rotation;
            SolveTwoBone(left, Vector3.Lerp(left.end.position, leftSource + shift, together));
            SolveTwoBone(right, Vector3.Lerp(right.end.position, rightSource + shift, together));
            left.end.rotation  = leftRotation;
            right.end.rotation = rightRotation;
        }
        left.sourceEnd.position  = left.end.position;
        right.sourceEnd.position = right.end.position;
    }

    // Devolve as mãos do esqueleto ao lugar antes da animação do frame seguinte
    private void Update()
    {
        for (int i = 0; i < 2; i++)
            if (limbs[i].sourceEnd != null)
                limbs[i].sourceEnd.localPosition = limbs[i].sourceEndPosition;
    }

    // Alinha as articulações das coxas, e não o osso do quadril: no RPG-Character ele fica na altura das
    // coxas e na Unity-chan, 10 cm acima. Igualar os dois ossos deixava o modelo 10 cm abaixado, com os
    // joelhos sempre dobrados. A perna um pouco mais longa também entra na conta, para o joelho esticar.
    private void AlignHips()
    {
        if (targetHips == null || sourceHips == null)
            return;
        ref Limb left = ref limbs[2];
        ref Limb right = ref limbs[3];
        if (!left.IsComplete || !right.IsComplete)
        {
            targetHips.position = sourceHips.position;
            return;
        }
        Vector3 sourceThighs = (left.sourceUpper.position + right.sourceUpper.position) * 0.5f;
        Vector3 targetThighs = (left.upper.position + right.upper.position) * 0.5f;
        Vector3 sourceFeet   = (left.sourceEnd.position + right.sourceEnd.position) * 0.5f;
        targetHips.position += sourceThighs - targetThighs + (sourceThighs - sourceFeet).normalized * extraLegLength;
    }

    private static float Length(Transform upper, Transform lower, Transform end)
    {
        return Vector3.Distance(upper.position, lower.position) + Vector3.Distance(lower.position, end.position);
    }

    // Mede, com os dois esqueletos na mesma pose neutra:
    // - a diferença de rotação de cada osso dos membros, que é só a convenção de eixos dos modelos;
    // - o eixo da dobradiça de cada cotovelo e joelho. Tirar a direção da dobra da posição atual não
    //   serve: com o membro quase esticado ela é ambígua, e o joelho virava para trás por um frame.
    private void Calibrate()
    {
        const int StretchDof = 2; // "Lower Leg Stretch" / "Forearm Stretch"
        var saved = new List<(Transform bone, Vector3 position, Quaternion rotation)>();
        foreach (Transform root in new[] { source.transform, transform })
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                saved.Add((t, t.localPosition, t.localRotation));

        sourceHandler.GetHumanPose(ref pose);
        System.Array.Clear(pose.muscles, 0, pose.muscles.Length);
        sourceHandler.SetHumanPose(ref pose);
        CopyPose();
        for (int i = 0; i < limbs.Length; i++)
        {
            ref Limb limb = ref limbs[i];
            if (!limb.IsComplete)
                continue;
            limb.upperOffset = Quaternion.Inverse(limb.sourceUpper.rotation) * limb.upper.rotation;
            limb.lowerOffset = Quaternion.Inverse(limb.sourceLower.rotation) * limb.lower.rotation;
            limb.endOffset   = Quaternion.Inverse(limb.sourceEnd.rotation) * limb.end.rotation;
        }

        if (targetHips != null && sourceHips != null)
            hipsOffset = Quaternion.Inverse(sourceHips.rotation) * targetHips.rotation;
        if (limbs[2].IsComplete)
            extraLegLength = Mathf.Max(0f, Length(limbs[2].upper, limbs[2].lower, limbs[2].end)
                                           - Length(limbs[2].sourceUpper, limbs[2].sourceLower, limbs[2].sourceEnd));

        foreach (HumanBodyBones bone in new[] { HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm, HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg })
            pose.muscles[HumanTrait.MuscleFromBone((int)bone, StretchDof)] = -1f;
        targetHandler.SetHumanPose(ref pose);
        for (int i = 0; i < limbs.Length; i++)
        {
            ref Limb limb = ref limbs[i];
            if (!limb.IsComplete)
                continue;
            Vector3 axis = Vector3.Cross(limb.lower.position - limb.upper.position, limb.end.position - limb.lower.position);
            limb.hinge = Quaternion.Inverse(limb.upper.rotation) * axis.normalized;
        }

        foreach (var (bone, position, rotation) in saved)
        {
            bone.localPosition = position;
            bone.localRotation = rotation;
        }
    }

    // IK analítico de dois ossos: dobra o joelho/cotovelo na dobradiça dele até o membro ter o
    // comprimento certo e depois gira o membro inteiro para a ponta cair no alvo.
    private static void SolveTwoBone(in Limb limb, Vector3 targetPosition)
    {
        Transform a = limb.upper, b = limb.lower, c = limb.end;
        Vector3 upper = b.position - a.position, lower = c.position - b.position;
        float lab = upper.magnitude, lcb = lower.magnitude;
        if (lab < 1e-4f || lcb < 1e-4f || limb.hinge == Vector3.zero)
            return;
        float lat = Mathf.Clamp(Vector3.Distance(targetPosition, a.position), Mathf.Abs(lab - lcb) + 1e-3f, lab + lcb - 1e-3f);

        Vector3 axis = Vector3.ProjectOnPlane(a.rotation * limb.hinge, upper).normalized;
        float bend   = 180f - SafeAcos((lab * lab + lcb * lcb - lat * lat) / (2f * lab * lcb)) * Mathf.Rad2Deg;
        b.rotation = Quaternion.FromToRotation(lower, Quaternion.AngleAxis(bend, axis) * upper) * b.rotation;
        a.rotation = Quaternion.FromToRotation(c.position - a.position, targetPosition - a.position) * a.rotation;
    }

    private static float SafeAcos(float x)
    {
        return Mathf.Acos(Mathf.Clamp(x, -1f, 1f));
    }
}
