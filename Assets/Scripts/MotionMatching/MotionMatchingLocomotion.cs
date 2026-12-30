using System;
using System.Collections.Generic;
using MotionMatching;
using UnityEngine;

// Animação da locomoção do player por Learned Motion Matching (Holden et al., SIGGRAPH 2020).
//
// Em vez de um blend tree com "parado / correr" e crossfades, a cada quadro o personagem procura,
// num banco de movimento (ciclos de parado/andar/correr em várias velocidades, desarmado e com a
// espada), o trecho que melhor continua a pose atual e cumpre a trajetória que o controle pede
// para o próximo segundo. No modo aprendido o banco é substituído por três redes neurais pequenas
// (Projector = busca, Stepper = avançar, Decompressor = gerar a pose), treinadas em
// Tools/MotionMatching. Toda troca de trecho é suavizada por inertialização, os pés travam no chão
// durante o contato e viram passos quando precisam mudar de lugar.
//
// Golpes, esquiva e pulo continuam no Animator: quando um deles começa, a pose passa para o
// Animator com a mesma inertialização, e volta para o Motion Matching quando ele termina.
// O padrão é o banco: mais barato e mais firme parado. F2 alterna o modo (LMM -> banco -> Animator
// antigo) para comparar.
[DefaultExecutionOrder(-70)] // depois da animação (LateUpdate), antes da detecção de acerto e dos ajustes de pose
[RequireComponent(typeof(ThirdPersonController))]
public class MotionMatchingLocomotion : MonoBehaviour
{
    private const int GuardStance = 3; // desarmado em guarda (a postura 0 é à vontade)

    public enum Mode { LearnedMotionMatching, MotionMatching, Animator }

    [Tooltip("Banco de movimento e redes treinadas (gerado por Tools/MotionMatching)")]
    public TextAsset database;
    public Mode mode = Mode.MotionMatching;
    [Tooltip("Alterna o modo em jogo (comparação). None desliga")]
    public KeyCode cycleModeKey = KeyCode.F2;

    [Header("Busca")]
    [Tooltip("Intervalo entre buscas (s); mudanças bruscas no input buscam na hora")]
    public float searchInterval = 0.1f;

    [Header("Transições")]
    [Tooltip("Meia-vida (s) da inertialização: quanto tempo a diferença entre a pose antiga e a nova leva para cair pela metade")]
    public float inertializationHalflife = 0.1f;

    [Header("Raiz")]
    [Tooltip("Distância máxima (m) entre o corpo animado e a cápsula de colisão")]
    public float rootClampDistance = 0.15f;
    [Tooltip("Meia-vida (s) do ajuste que puxa o corpo animado para a cápsula")]
    public float rootAdjustmentHalflife = 0.2f;
    [Tooltip("A reprodução acelera/desacelera um pouco para o passo acompanhar a velocidade real")]
    public bool playbackWarping = true;

    [Header("Pés")]
    [Tooltip("Trava os pés no chão durante o contato (IK) e transforma deslizes em passos")]
    public bool footLocking = true;
    [Tooltip("Distância (m) a partir da qual um pé travado dá um passo até onde a animação o quer")]
    public float footUnlockRadius = 0.25f;

    [Header("Tronco por cima da corrida")]
    [Tooltip("Camada do Animator com as animações só do tronco para cima (sacar a arma, guarda, tranco leve)")]
    public string upperBodyLayer = "UpperBody";
    [Tooltip("Quanto o tronco ignora o balanço do quadril enquanto essa camada toca (0 = acompanha, 1 = firme)")]
    [Range(0f, 1f)] public float upperBodySteady = 0.7f;

    [Header("Depuração")]
    public bool showDebugInfo;

    private ThirdPersonController movement;
    private PlayerCombat combat;
    private AnimationEventSink animationEvents;
    private bool leftContact, rightContact, leftStepping, rightStepping;
    private MotionDatabase db;
    private MotionMatcher matcher;
    private Transform[] bones;
    private Quaternion[] restRotations;
    private bool[] driven;
    private MotionPose external;
    private SimulationState sim;
    private float[] trajectoryTimes;
    private Animator animator;
    private bool[] upper;
    private bool[] leftArm, rightArm;
    private float holdSpeed, holdPhase, airHold;
    private static readonly int AirTag = Animator.StringToHash("Jump"); // estados de pulo e queda
    private WeaponCarry carry;
    private WeaponSheath sheath;
    private float carryWeight, carryFree, carrySprint;
    private MeleeWeapon carried;
    private Vector3 carriedBlade, carriedOffhand;
    private int upperSpine = -1;
    private int upperLayer = -1;
    private float upperWeight, upperTarget, upperSpeed;

    // Um clipe de corpo inteiro (RunMoves) toca no lugar da corrida: a pose vem do Animator
    public bool ExternalPose { get; set; }
    public MotionMatcher Matcher => matcher;
    public float UpperBodyWeight => upperWeight;
    public bool IsDriving => matcher != null && matcher.IsMatching && mode != Mode.Animator;

    private void Awake()
    {
        movement = GetComponent<ThirdPersonController>();
        combat   = GetComponent<PlayerCombat>();
        useGUILayout = false; // o OnGUI de depuração usa posições fixas: sem o passe de layout (e o lixo dele) todo frame
        animationEvents = GetComponent<AnimationEventSink>();
        animator = GetComponent<Animator>();
        if (animator != null)
            upperLayer = animator.GetLayerIndex(upperBodyLayer);
        if (database == null)
        {
            Debug.LogWarning("MotionMatchingLocomotion: sem banco de movimento, usando o Animator.", this);
            enabled = false;
            return;
        }

        try
        {
            db = MotionDatabase.Load(database.bytes);
        }
        catch (Exception e)
        {
            Debug.LogError($"MotionMatchingLocomotion: banco de movimento inválido ({e.Message}).", this);
            enabled = false;
            return;
        }

        if (!MapBones())
        {
            enabled = false;
            return;
        }

        matcher = new MotionMatcher(db);
        carry   = new WeaponCarry(db, upper, leftArm, rightArm);
        sheath  = GetComponent<WeaponSheath>();
        external = new MotionPose(db.BoneCount);
        sim = new SimulationState();
        trajectoryTimes = new float[db.TrajectoryFrames.Length];
        for (int i = 0; i < trajectoryTimes.Length; i++)
            trajectoryTimes[i] = db.TrajectoryFrames[i] / MotionDatabase.FrameRate;
        if (mode == Mode.LearnedMotionMatching && !db.HasNetworks)
            mode = Mode.MotionMatching;
    }

    // Liga cada osso do banco ao Transform de mesmo nome no personagem
    private bool MapBones()
    {
        var byName = new Dictionary<string, Transform>();
        foreach (Transform t in GetComponentsInChildren<Transform>(true))
            if (!byName.ContainsKey(t.name))
                byName.Add(t.name, t);

        bones = new Transform[db.BoneCount];
        restRotations = new Quaternion[db.BoneCount];
        driven = new bool[db.BoneCount];
        shown = new Quat[db.BoneCount];
        heldArm = new Quaternion[db.BoneCount];
        armBlend = new SidedBlend(db.BoneCount);
        overlayBlend = new SidedBlend(db.BoneCount);
        for (int i = 1; i < db.BoneCount; i++)
        {
            if (!byName.TryGetValue(db.BoneNames[i], out bones[i]))
            {
                Debug.LogError($"MotionMatchingLocomotion: osso '{db.BoneNames[i]}' não encontrado no personagem.", this);
                return false;
            }
            restRotations[i] = bones[i].localRotation;
        }

        // Ossos que o Animator (humanoide) anima; os demais ficam na pose padrão do modelo
        if (animator != null && animator.isHuman)
        {
            var human = new HashSet<Transform>();
            foreach (HumanBodyBones b in Enum.GetValues(typeof(HumanBodyBones)))
            {
                if (b == HumanBodyBones.LastBone)
                    continue;
                Transform t = animator.GetBoneTransform(b);
                if (t != null)
                    human.Add(t);
            }
            for (int i = 1; i < db.BoneCount; i++)
                driven[i] = human.Contains(bones[i]);
        }
        else
        {
            for (int i = 1; i < db.BoneCount; i++)
                driven[i] = true;
        }

        // Do primeiro osso da coluna para cima: o que a camada UpperBody pode cobrir
        upper = new bool[db.BoneCount];
        Transform spine = animator != null && animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.Spine) : null;
        for (int i = 1; spine != null && i < db.BoneCount; i++)
        {
            upper[i] = bones[i] == spine || bones[i].IsChildOf(spine);
            if (bones[i] == spine)
                upperSpine = i;
        }
        leftArm  = new bool[db.BoneCount];
        rightArm = new bool[db.BoneCount];
        if (animator != null && animator.isHuman)
        {
            Transform left  = animator.GetBoneTransform(HumanBodyBones.LeftShoulder);
            Transform right = animator.GetBoneTransform(HumanBodyBones.RightShoulder);
            for (int i = 1; i < db.BoneCount; i++)
            {
                leftArm[i]  = left != null && bones[i].IsChildOf(left);
                rightArm[i] = right != null && bones[i].IsChildOf(right);
            }
        }
        return true;
    }

    // ---- Tronco por cima da corrida ----

    // Toca um estado da camada UpperBody do tronco para cima; as pernas seguem na locomoção
    // (ou no golpe que estiver tocando). Fica ligado até StopUpperBody.
    // entry: ponto do clipe (0 a 1) em que entra
    public void PlayUpperBody(string state, float fade = 0.12f, float weight = 1f, float entry = 0f)
    {
        if (upperLayer < 0 || animator == null)
            return;
        if (entry > 0f)
            animator.CrossFade(state, upperWeight > 0.05f ? 0.15f : 0f, upperLayer, entry);
        else
            animator.CrossFadeInFixedTime(state, upperWeight > 0.05f ? fade : 0f, upperLayer, 0f);
        upperTarget = Mathf.Clamp01(weight);
        upperSpeed  = 1f / Mathf.Max(0.01f, fade);
    }

    public void StopUpperBody(float fade = 0.2f)
    {
        upperTarget = 0f;
        upperSpeed  = 1f / Mathf.Max(0.01f, fade);
    }

    // Rotação final de um osso do tronco: entre a da corrida e a da camada UpperBody. A coluna é
    // corrigida pelo quadril, senão o tronco inteiro balançaria com as pernas da corrida.
    private Quat UpperBodyRotation(MotionPose pose, int bone)
    {
        Quat wanted = external.Rotations[bone];
        if (bone == upperSpine)
        {
            Quaternion steady = Quaternion.Inverse(ToQuaternion(pose.Rotations[db.Hips])) * ToQuaternion(external.Rotations[db.Hips]) * ToQuaternion(wanted);
            wanted = ToQuat(Quaternion.Slerp(ToQuaternion(wanted), steady, upperBodySteady));
        }
        float blend = Mathf.SmoothStep(0f, 1f, upperWeight) * Mathf.SmoothStep(0f, 1f, overlayIn);
        return ToQuat(overlayBlend.Mix(bone, ToQuaternion(pose.Rotations[bone]), ToQuaternion(wanted), blend));
    }

    // ---- Arma na mão durante um clipe de mãos vazias ----

    // Enquanto ExternalPose estiver ligado, o braço da arma usa a corrida armada do banco nesta velocidade
    // (m/s); 0 devolve o braço ao clipe.
    public void HoldWeapon(float speed)
    {
        holdSpeed = speed;
    }

    // ---- Pose do Animator presa a um ponto do mundo (balanço na barra) ----

    private int anchorFrame = -1;
    private Vector3 anchorRoot, anchorPivot, anchorAxis;
    private float anchorTilt;

    // Neste quadro o clipe é desenhado como se a raiz estivesse em 'root' e girado 'tilt' graus em volta de 'pivot'
    // e de 'axis' (a direita do balanço; positivo = os pés vão para a frente). A raiz de verdade fica livre para acompanhar o corpo.
    public void AnchorPose(Vector3 root, Vector3 pivot, float tilt, Vector3 axis)
    {
        anchorFrame = Time.frameCount;
        anchorRoot  = root;
        anchorPivot = pivot;
        anchorTilt  = tilt;
        anchorAxis  = axis;
    }

    public void ReleaseAnchor() { anchorFrame = -1; }

    private bool anchored;
    private bool IsAnchored => anchorFrame == Time.frameCount;

    private void ApplyAnchor()
    {
        Quaternion inverse = Quaternion.Inverse(transform.rotation);
        Quaternion tilt    = Quaternion.AngleAxis(-anchorTilt, inverse * anchorAxis);
        Vector3 pivot = inverse * (anchorPivot - transform.position) / Scale;
        Vector3 hips  = ToVector(external.HipsPosition) + inverse * (anchorRoot - transform.position) / Scale;
        external.HipsPosition       = ToVec(pivot + tilt * (hips - pivot));
        external.Rotations[db.Hips] = ToQuat(tilt * ToQuaternion(external.Rotations[db.Hips]));
    }

    private const int HoldSeam   = 12;      // quadros
    private const float HoldTurn = 700f;    // graus por segundo
    private Quaternion[] heldArm;
    private SidedBlend armBlend, overlayBlend;

    private void ApplyWeaponArms(float dt, int stance)
    {
        // Pulando e caindo o corpo também vem de clipes de mãos vazias
        AnimatorStateInfo playing = animator.IsInTransition(0) ? animator.GetNextAnimatorStateInfo(0) : animator.GetCurrentAnimatorStateInfo(0);
        bool airborne = !movement.IsGrounded && playing.tagHash == AirTag;
        bool held = ExternalPose && holdSpeed > 0f;
        // Num corte a troca inteira já se dissolve; no meio de um clipe o braço entra e sai aos poucos
        airHold = held && (matcher.IsMatching || matcher.CutPending) ? 1f : Mathf.MoveTowards(airHold, airborne || held ? 1f : 0f, dt / 0.15f);
        if (airHold <= 0f || combat == null || !combat.IsArmed || stance == 0 || WeaponCarry.IsHeld(CarryStyleNow))
            return;
        float weight = Mathf.SmoothStep(0f, 1f, airHold);
        float speed  = held ? holdSpeed : movement.moveSpeed;
        int range = -1;
        float best = float.MaxValue;
        for (int r = 0; r < db.RangeCount; r++)
        {
            float off = Mathf.Abs(db.RangeSpeed[r] - speed);
            if (db.RangeStance[r] != stance || db.RangeKind[r] == MotionDatabase.StrafeKind || off >= best)
                continue;
            best  = off;
            range = r;
        }
        if (range < 0)
            return;
        // O fim do trecho mistura no começo: ele não fecha um ciclo exato e o braço saltaria a cada volta
        int length = db.RangeStop[range] - db.RangeStart[range];
        int seam   = Mathf.Min(HoldSeam, length / 3);
        // O braço balança no ritmo em que o personagem anda de verdade: parando, ele para junto. No ar, quase para.
        float rate = held ? Mathf.Clamp01(movement.PlanarVelocity.magnitude / speed) : 0.3f;
        holdPhase = Mathf.Repeat(holdPhase + dt * MotionDatabase.FrameRate * rate, length - seam);
        int frame  = Mathf.Min((int)holdPhase, length - seam - 1);
        int row    = (db.RangeStart[range] + frame) * db.BoneCount;
        int ending = row + (length - seam) * db.BoneCount;
        float back = seam > 0 ? 1f - Mathf.Clamp01(holdPhase / seam) : 0f;
        // Disparando com a espada de duas mãos só um braço a leva; o outro corre livre, com o clipe
        bool going = armBlend.Begin();
        bool both  = stance != 1 || speed < movement.sprintSpeed;
        for (int i = 1; i < db.BoneCount; i++)
            if (rightArm[i] || (both && leftArm[i]))
            {
                Quaternion arm = ToQuaternion(db.Rotations[row + i]);
                if (back > 0f && frame < seam)
                    arm = Quaternion.Slerp(arm, ToQuaternion(db.Rotations[ending + i]), back);
                // Mudou a velocidade, mudou o trecho do banco: o braço vai até a pose nova em vez de aparecer nela
                if (going)
                    arm = Quaternion.RotateTowards(heldArm[i], arm, HoldTurn * dt);
                heldArm[i] = arm;
                external.Rotations[i] = ToQuat(armBlend.Mix(i, ToQuaternion(external.Rotations[i]), arm, weight));
            }
            else
                heldArm[i] = ToQuaternion(external.Rotations[i]);
    }

    // ---- Corrida com a arma na mão (WeaponCarry) ----

    private CarryStyle CarryStyleNow => combat != null && combat.Weapon != null && carry != null && carry.IsValid ? combat.Weapon.carryStyle : CarryStyle.None;

    // Quanto a pose de carregar aparece agora (0 a 1)
    public float CarryWeight => carryWeight;

    private void ApplyCarry(float dt, bool matching)
    {
        CarryStyle style = CarryStyleNow;
        float speed = movement.PlanarVelocity.magnitude;
        float ready = style == CarryStyle.None ? 0f : Mathf.Clamp01(combat.WeaponBlend) * (sheath != null ? 1f - sheath.Weight : 1f);
        // Andando e parado valem as duas mãos no cabo; correndo, saltando e na arrancada a arma já está no lugar dela
        float running = matching && !movement.IsStrafing ? Mathf.InverseLerp(3.2f, 5.5f, speed) : 0f;
        bool loose    = WeaponCarry.IsHeld(style) && !matching && (airHold > 0.5f || (ExternalPose && holdSpeed > 0f));
        carryFree     = Mathf.MoveTowards(carryFree, running, dt / 0.16f);
        carryWeight   = Mathf.MoveTowards(carryWeight, loose ? 1f : running, dt / (matching || loose ? 0.16f : 0.1f));
        carrySprint   = Mathf.MoveTowards(carrySprint, Mathf.InverseLerp(movement.moveSpeed + 1f, movement.sprintSpeed, speed), dt / 0.25f);
        if (ready <= 0f || (carryWeight <= 0f && carryFree <= 0f))
            return;
        if (carried != combat.Weapon)
        {
            carried = combat.Weapon;
            var pickup   = carried.GetComponent<WeaponPickup>();
            carriedBlade = pickup != null ? Quaternion.Euler(pickup.handRotationOffset) * carried.gripAxis.normalized
                                          : Quaternion.Inverse(bones[db.FindBone("B_R_Hand")].rotation) * carried.GripAxisWorld;
            carriedOffhand = pickup != null && carried.offhand != null ? Quaternion.Euler(pickup.offhandRotationOffset) * carried.offhand.gripAxis.normalized : carriedBlade;
        }
        carry.Apply(matcher.Output, style, carriedBlade, carriedOffhand, Mathf.Max(speed, movement.moveSpeed), carrySprint,
                    Mathf.SmoothStep(0f, 1f, carryWeight) * ready, Mathf.SmoothStep(0f, 1f, carryFree) * ready, dt);
    }

    private void Update()
    {
        if (upperLayer >= 0)
        {
            upperWeight = Mathf.MoveTowards(upperWeight, upperTarget, upperSpeed * Time.deltaTime);
            animator.SetLayerWeight(upperLayer, Mathf.SmoothStep(0f, 1f, upperWeight));
        }
        if (cycleModeKey != KeyCode.None && Input.GetKeyDown(cycleModeKey))
        {
            mode = (Mode)(((int)mode + 1) % 3);
            if (mode == Mode.LearnedMotionMatching && !db.HasNetworks)
                mode = Mode.MotionMatching;
            CombatHUD.SetPrompt(this, null);
            modeMessageUntil = Time.unscaledTime + 2f;
        }
        if (Time.unscaledTime < modeMessageUntil)
            CombatHUD.SetPrompt(this, "Locomoção: " + ModeName);
        else if (modeMessageUntil > 0f)
        {
            CombatHUD.SetPrompt(this, null);
            modeMessageUntil = 0f;
        }
    }

    private float modeMessageUntil;

    public string ModeName
    {
        get
        {
            switch (mode)
            {
                case Mode.LearnedMotionMatching: return "Learned Motion Matching";
                case Mode.MotionMatching: return "Motion Matching (banco)";
                default: return "Animator (blend tree antigo)";
            }
        }
    }

    private void LateUpdate()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f)
        {
            // jogo pausado: o Animator reescreve a pose dele, então reaplica a última pose exibida
            if (releaseTimer <= inertializationHalflife * 6f)
                WritePose();
            return;
        }

        ReadAnimatorPose();
        if (IsAnchored)
            ApplyAnchor();
        else if (anchored)
            matcher.SmoothNextCut();    // soltou a barra ou o cipó: o corpo sai da inclinação do balanço aos poucos
        anchored = IsAnchored;
        ReadSimulation();
        matcher.UseLearned = mode == Mode.LearnedMotionMatching;
        ApplySettings();

        bool matching = mode != Mode.Animator && movement.InFreeLocomotion && !ExternalPose;
        int stance = combat != null ? Mathf.Clamp(combat.LocomotionStance, 0, db.StanceCount - 1) : 0;
        if (stance == 0 && combat != null && combat.InCombat && db.StanceCount > GuardStance)
            stance = GuardStance;
        ApplyWeaponArms(dt, stance);
        // Fora da corrida a camada do tronco já vem na pose do Animator. Na saída e na volta a transição parte do corpo como
        // ele apareceu, com a camada e a arma carregada; na volta, a camada entra aos poucos por cima dele
        if (matching ? !matcher.IsMatching : overlaid)
            matcher.StartFrom(shown, upper);
        overlayIn = matching ? Mathf.MoveTowards(overlayIn, 1f, dt / 0.15f) : 0f;
        matcher.Update(dt, sim, stance, matching, external);
        if (!PoseIsValid(matcher.Output))
        {
            // proteção: um valor inválido (NaN) contaminaria a pose para sempre; recomeça do zero
            Debug.LogWarning("MotionMatchingLocomotion: pose inválida, reiniciando o Motion Matching.", this);
            matcher = new MotionMatcher(db);
            return;
        }
        UpdateFootsteps(matching);
        ApplyCarry(dt, matching);

        // Modo Animator: depois que a diferença decai, a pose do Animator fica como está
        // (o núcleo continua rodando para a volta ao Motion Matching ser contínua)
        releaseTimer = mode == Mode.Animator ? releaseTimer + dt : 0f;
        if (releaseTimer > inertializationHalflife * 6f && !IsAnchored)
            return;
        WritePose();
    }

    private float releaseTimer;
    private float overlayIn;    // quanto a camada do tronco já entrou por cima da corrida (0 a 1)
    private bool overlaid;      // a última pose exibida tinha a camada por cima
    private Quat[] shown;

    private static bool PoseIsValid(MotionPose pose)
    {
        Vec3 h = pose.HipsPosition;
        if (float.IsNaN(h.x + h.y + h.z) || float.IsInfinity(h.x + h.y + h.z))
            return false;
        foreach (Quat q in pose.Rotations)
            if (float.IsNaN(q.x + q.y + q.z + q.w))
                return false;
        return true;
    }

    // Som de passo quando um pé toca o chão (início do contato, ou fim de um passo procedural)
    private void UpdateFootsteps(bool matching)
    {
        if (animationEvents == null)
            return;
        animationEvents.ExternalFootsteps = matching;
        bool moving = movement.PlanarVelocity.sqrMagnitude > 0.3f * 0.3f;
        if (matching && ((moving && matcher.LeftFootContact && !leftContact) || (leftStepping && !matcher.LeftFootStepping)
                         || (moving && matcher.RightFootContact && !rightContact) || (rightStepping && !matcher.RightFootStepping)))
            animationEvents.ExternalStep();
        leftContact = matcher.LeftFootContact;
        rightContact = matcher.RightFootContact;
        leftStepping = matcher.LeftFootStepping;
        rightStepping = matcher.RightFootStepping;
    }

    private void ApplySettings()
    {
        matcher.SearchInterval = searchInterval;
        matcher.InertializationHalflife = inertializationHalflife;
        matcher.RootClampDistance = rootClampDistance / Scale;
        matcher.RootAdjustmentHalflife = rootAdjustmentHalflife;
        matcher.PlaybackWarping = playbackWarping;
        matcher.FootLocking = footLocking;
        matcher.FootUnlockRadius = footUnlockRadius / Scale;
    }

    // Viradas instantâneas da raiz: o corpo gira em volta dela até alcançar
    private Quaternion VisualTurn => Quaternion.AngleAxis(movement.VisualYawOffset, Vector3.up);

    // Chame junto com um Animator.Play: em vez de cortar, a pose exibida escorrega até a nova.
    // Melhor que um CrossFade quando as duas poses estão viradas para lados quase opostos.
    public void SmoothNextCut()
    {
        if (matcher != null)
            matcher.SmoothNextCut();
    }

    // Troca de clipe do Animator: com o Motion Matching ligado corta e dissolve a diferença; sem ele, mistura em "fade" segundos.
    // "entry" é o ponto do clipe (0 a 1): em segundos, a Unity converteria pela velocidade do quadro seguinte
    public static void Cut(Animator animator, MotionMatchingLocomotion locomotion, int state, float fade, float entry = 0f)
    {
        if (locomotion != null && locomotion.isActiveAndEnabled && locomotion.mode != Mode.Animator)
        {
            animator.Play(state, 0, entry);
            locomotion.SmoothNextCut();
        }
        else
            animator.CrossFade(state, fade / Mathf.Max(0.05f, animator.GetCurrentAnimatorStateInfo(0).length), 0, entry);
    }

    private float Scale => Mathf.Max(1e-4f, transform.lossyScale.y);

    // Pose que o Animator produziu neste frame, no espaço do personagem (sem escala)
    private void ReadAnimatorPose()
    {
        Quaternion inverse = Quaternion.Inverse(transform.rotation);
        Transform hips = bones[db.Hips];
        external.HipsPosition = ToVec(transform.InverseTransformPoint(hips.position));
        external.Rotations[db.Hips] = ToQuat(inverse * hips.rotation);
        for (int i = 1; i < db.BoneCount; i++)
        {
            if (i == db.Hips)
                continue;
            external.Rotations[i] = ToQuat(driven[i] ? bones[i].localRotation : restRotations[i]);
        }
    }

    private void ReadSimulation()
    {
        float scale = Scale;
        sim.Position = ToVec(transform.position) / scale;
        sim.Rotation = ToQuat(transform.rotation * VisualTurn); // o corpo como aparece: é nele que os pés travam no chão
        sim.Velocity = ToVec(movement.PlanarVelocity) / scale;
        sim.DesiredVelocity = ToVec(movement.DesiredVelocity) / scale;
        sim.DesiredRotation = ToQuat(movement.DesiredRotation);
        sim.Strafing = movement.IsStrafing;
        movement.PredictTrajectory(trajectoryTimes, sim.TrajectoryPositions, sim.TrajectoryRotations, scale);
    }

    private void WritePose()
    {
        MotionPose pose = matcher.Output;
        Transform hips = bones[db.Hips];
        Quaternion turn = VisualTurn;
        hips.SetPositionAndRotation(transform.TransformPoint(turn * ToVector(pose.HipsPosition)),
                                    transform.rotation * turn * ToQuaternion(pose.Rotations[db.Hips]));
        // Fora da corrida a pose já vem do Animator, com a camada do tronco misturada
        bool overlay = upperWeight > 0.001f && upperSpine >= 0 && matcher.IsMatching;
        overlaid = overlay;
        if (overlay)
            overlayBlend.Begin();
        for (int i = 1; i < db.BoneCount; i++)
            if (i != db.Hips)
            {
                Quat rotation = overlay && upper[i] ? UpperBodyRotation(pose, i) : pose.Rotations[i];
                shown[i] = rotation;
                bones[i].localRotation = ToQuaternion(rotation);
            }
    }

    private void OnGUI()
    {
        if (!showDebugInfo || matcher == null)
            return;
        string range = matcher.IsMatching && matcher.CurrentSource == MotionMatcher.Source.Database
            ? $"trecho {matcher.CurrentRange} ({db.RangeSpeed[matcher.CurrentRange]:F1} m/s)" : "";
        GUI.Label(new Rect(20, 140, 700, 120),
                  $"{ModeName}  |  fonte: {matcher.CurrentSource} {range}\n" +
                  $"custo {matcher.LastSearchCost:F2}  transições {matcher.TransitionCount}  ritmo {matcher.PlaybackRate:F2}\n" +
                  $"raiz {matcher.RootOffset.Length * 100f:F1} cm  pés travados: {(matcher.LeftFootLocked ? "E" : "-")}{(matcher.RightFootLocked ? "D" : "-")}");
    }

    // Selecione o player na Scene: trajetória prevista pela simulação (amarelo, com a direção de
    // cada ponto) e o deslocamento entre o corpo animado e a cápsula (ciano).
    private void OnDrawGizmosSelected()
    {
        if (sim == null || matcher == null || !Application.isPlaying)
            return;
        float scale = Scale;
        Vector3 previous = transform.position;
        Gizmos.color = Color.yellow;
        for (int i = 0; i < sim.TrajectoryPositions.Length; i++)
        {
            Vector3 p = ToVector(sim.TrajectoryPositions[i]) * scale;
            Gizmos.DrawLine(previous, p);
            Gizmos.DrawWireSphere(p, 0.08f * scale);
            Gizmos.DrawLine(p, p + ToQuaternion(sim.TrajectoryRotations[i]) * Vector3.forward * 0.4f * scale);
            previous = p;
        }
        Gizmos.color = Color.cyan;
        Gizmos.DrawLine(transform.position, transform.position + ToVector(matcher.RootOffset) * scale);
    }

    private void OnDisable()
    {
        CombatHUD.SetPrompt(this, null);
        if (animationEvents != null)
            animationEvents.ExternalFootsteps = false;
    }

    private static Vec3 ToVec(Vector3 v) { return new Vec3(v.x, v.y, v.z); }
    private static Vector3 ToVector(Vec3 v) { return new Vector3(v.x, v.y, v.z); }
    private static Quat ToQuat(Quaternion q) { return new Quat(q.x, q.y, q.z, q.w); }
    private static Quaternion ToQuaternion(Quat q) { return new Quaternion(q.x, q.y, q.z, q.w); }
}
