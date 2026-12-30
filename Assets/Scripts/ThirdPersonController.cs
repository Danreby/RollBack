using System;
using MotionMatching;
using UnityEngine;

// Locomoção em terceira pessoa: anda/corre relativo à câmera, pula (com pulo duplo) e aplica gravidade.
//
// A velocidade e a rotação seguem o input por molas criticamente amortecidas (a "simulação" do
// Motion Matching): aceleram e freiam de forma suave e previsível, e a mesma mola prevê a
// trajetória do próximo segundo, usada pelo MotionMatchingLocomotion para escolher a animação.
// Durante ações do PlayerCombat (golpes e esquiva) o input de movimento é ignorado e o
// deslocamento vem da própria animação (root motion), aplicado em OnAnimatorMove.
// O corpo inclina nas curvas, nas arrancadas e nas freadas (BodyBalance).
// Com a mira travada (TargetLock) o personagem fica de frente para o alvo e anda de lado/para trás
// (strafe); disparar (Shift) solta a orientação e corre livre.
// Golpes aéreos deixam a gravidade fraca (o personagem "flutua" no combo) e o lançador sobe junto
// com a animação (deslocamento vertical do root motion).
[RequireComponent(typeof(CharacterController))]
public class ThirdPersonController : MonoBehaviour
{
    [Header("Movimento")]
    [Tooltip("Andando (Alt segurado, Caps Lock alterna, ou direcional analógico pouco inclinado)")]
    public float walkSpeed = 2f;
    [Tooltip("Correndo (padrão)")]
    public float moveSpeed = 7f;
    [Tooltip("Disparada (Shift): a corrida a toda velocidade")]
    public float sprintSpeed = 12.5f;
    [Tooltip("Segurando a disparada, a velocidade continua subindo até este valor (m/s)")]
    public float sprintTopSpeed = 13.8f;
    [Tooltip("Tempo (s) de disparada contínua para chegar à velocidade máxima")]
    public float sprintRampTime = 1.5f;
    [Tooltip("Meia-vida da aceleração no arranque da disparada (menor = arrancada mais explosiva)")]
    public float sprintBurstHalflife = 0.07f;
    [Tooltip("Duração (s) da arrancada explosiva")]
    public float sprintBurstDuration = 0.35f;
    [Tooltip("Com a mira travada: velocidade andando de lado/para trás de frente para o alvo")]
    public float strafeSpeed = 4.8f;
    [Tooltip("Direcional analógico abaixo disto anda em vez de correr")]
    [Range(0.1f, 1f)] public float analogWalkThreshold = 0.6f;
    [Tooltip("Tempo (s) para a velocidade cobrir metade do caminho até a desejada. Menor = arranca e freia mais seco")]
    public float velocityHalflife = 0.15f;
    [Tooltip("Acima da velocidade pedida, quanto o atrito tira por segundo (m/s²): segurando Shift, sem Shift e no ar sem direcional")]
    public Vector3 friction = new Vector3(2.5f, 9f, 5f);
    [Tooltip("Mesma ideia, no ar (maior = menos controle durante o pulo)")]
    public float airVelocityHalflife = 0.35f;
    [Tooltip("Tempo (s) para o giro cobrir metade do ângulo até a direção desejada")]
    public float rotationHalflife = 0.12f;

    [Header("Pulo e gravidade")]
    public float gravity = -22f;
    public float jumpHeight = 1.6f;
    [Tooltip("Tempo depois de sair de uma borda em que ainda dá para pular")]
    public float coyoteTime = 0.12f;
    [Tooltip("Pulo duplo (Espaço no ar)")]
    public bool doubleJump = true;
    public float doubleJumpHeight = 1.5f;
    [Tooltip("Estado do Animator do pulo duplo")]
    public string doubleJumpState = "DoubleJump";
    [Tooltip("Pulo duplo com o direcional apertado: cambalhota para a frente")]
    public string doubleJumpMovingState = "JumpFlip";
    [Tooltip("A mesma cambalhota segurando arma de duas mãos")]
    public string doubleJumpMovingStateArmed = "JumpFlipArmed";
    [Tooltip("Apertar pulo um pouco antes de tocar o chão ainda conta")]
    public float jumpBufferTime = 0.15f;
    [Tooltip("Segurando Espaço, a gravidade diminui no alto do pulo: sobra tempo para mirar o pouso")]
    [Range(0.2f, 1f)] public float apexGravityScale = 0.6f;
    [Tooltip("Velocidade vertical (m/s) abaixo da qual o personagem está no alto do pulo")]
    public float apexSpeed = 2.5f;
    public float groundCheckDistance = 0.2f;
    public LayerMask groundMask = ~0;
    [Tooltip("Pousos acima desta velocidade (m/s) tremem a câmera; um pulo normal pousa a ~8 m/s")]
    public float hardLandingSpeed = 10f;
    [Tooltip("Caindo mais que isto (m) abaixo do último chão, volta para ele (0 = desligado)")]
    public float fallRecoveryDistance = 25f;
    [Tooltip("Meia-vida (s) do giro do corpo visível ao virar de repente (esquiva, levar golpe)")]
    public float snapTurnHalflife = 0.03f;
    [Tooltip("Tremor de câmera de um pouso bem forte")]
    public float landingShake = 0.25f;

    [Header("Peso do corpo")]
    public BodyBalance balance = new BodyBalance();

    [Header("Referências")]
    public Transform cameraTransform;
    public PlayerInputReader input;

    private CharacterController controller;
    private RunMoves runMoves;
    private Momentum momentum;
    private Animator animator;
    private Vector3 planarVelocity;
    private Vector3 planarAcceleration;
    private Vector3 desiredVelocity;
    private Quaternion desiredRotation = Quaternion.identity;
    private Vector3 angularVelocity;
    private float verticalVelocity;
    private bool isGrounded;
    private bool jumping;
    private bool walkToggled;
    private bool usedDoubleJump;
    private float hangUntil;
    private float hangGravityScale = 1f;
    private float lastGroundedTime    = -999f;
    private float lastJumpPressedTime = -999f;
    private float ignoreGroundUntil;
    private Vector3 wallNormal;
    private float wallContactTime = -999f;
    private float sprintTime;
    private bool hasSafePosition;
    private Vector3 safePosition;
    private Quaternion safeRotation = Quaternion.identity;
    private float nextSafeTime;

    // Estado controlado pelo PlayerCombat
    private bool actionLocked;
    private float rootMotionScale;
    private bool verticalRootMotion;
    private bool hasFacingOverride;
    private Vector3 facingOverride;
    private float facingOverrideSpeed;

    // Parkour: outro script move o personagem (BeginExternalMotion)
    private float steerLockedUntil;

    // Inclinação do tronco
    private float lastYaw;

    private static readonly int SpeedHash    = Animator.StringToHash("Speed");
    private static readonly int JumpBeginHash = Animator.StringToHash("JumpBegin");
    private static readonly int GroundedHash = Animator.StringToHash("Grounded");
    private static readonly int AirPhaseHash = Animator.StringToHash("AirPhase"); // 0 = saindo do chão, 0,5 = ponto mais alto, 1 = caindo
    private static readonly int AirRunHash   = Animator.StringToHash("AirRun");   // 0 = pulo parado, 1 = correndo
    private static readonly int FallHash     = Animator.StringToHash("FallSpeed");

    public Animator Animator => animator;
    public CharacterController Controller => controller;
    public bool IsGrounded => isGrounded;
    public bool IsActionLocked => actionLocked;
    public float VerticalVelocity => verticalVelocity;
    // Alvo da mira travada: o personagem fica de frente para ele (definido pelo TargetLock)
    public Transform LockTarget { get; set; }
    public bool IsStrafing => IsGuarding || (LockTarget != null && !IsSprinting);
    // Guarda levantada (PlayerDefense): anda devagar, sem disparar, de frente para esta direção. Zero = sem guarda
    public Vector3 GuardDirection { get; set; }
    public float GuardSpeed { get; set; } = 2.2f;
    public bool IsGuarding => GuardDirection.sqrMagnitude > 1e-4f;
    // Quanto o corpo visível ainda está girado (graus) em relação à raiz depois de um SnapFacing: a raiz
    // vira na hora (a esquiva sai na direção certa) e o corpo acompanha em alguns centésimos, sem pular
    // de um frame para o outro. Aplicado pelo MotionMatchingLocomotion.
    public float VisualYawOffset { get; private set; }
    // Multiplicador da gravidade (golpes aéreos deixam o personagem quase parado no ar)
    public float GravityScale { get; set; } = 1f;
    // GravityScale só vale até esta velocidade de subida (m/s)
    public float FloatRiseSpeed { get; set; } = float.MaxValue;
    // Direção desejada relativa à câmera (magnitude 0..1)
    public Vector3 MoveDirection { get; private set; }
    public bool HasMoveInput => MoveDirection.sqrMagnitude > 0.01f;
    public bool IsSprinting { get; private set; }
    public bool IsWalking { get; private set; }
    // Velocidade da disparada agora (sobe de sprintSpeed até sprintTopSpeed enquanto o Shift fica apertado)
    // e passa daí com o embalo (Momentum)
    public float CurrentSprintSpeed => Mathf.Lerp(sprintSpeed, Mathf.Max(sprintSpeed, sprintTopSpeed),
                                                  sprintRampTime > 0f ? Mathf.Clamp01(sprintTime / sprintRampTime) : 1f) + SpeedBonus;
    // Velocidade no chão como se vê na tela. Quando o parkour move o corpo, o CharacterController não sabe dela
    public Vector3 SeenVelocity
    {
        get
        {
            Vector3 v = ExternallyDriven ? planarVelocity : controller.velocity;
            v.y = 0f;
            return v;
        }
    }
    // O máximo que o personagem alcança agora
    public float TopSpeed => sprintTopSpeed + SpeedBonus;
    private float SpeedBonus => momentum != null ? momentum.SpeedBonus : 0f;
    // Quanto o chão desce no rumo da corrida (1 = 45 graus)
    public float Slope { get; private set; }
    // Velocidade/rotação que o input pede agora (alvo das molas)
    public Vector3 DesiredVelocity => desiredVelocity;
    public Quaternion DesiredRotation => desiredRotation;
    public Vector3 PlanarVelocity => planarVelocity;
    // No chão, sem golpe/esquiva/pulo: a locomoção (andar, correr, parado) é livre
    public bool CanDoubleJump => doubleJump && !usedDoubleJump;
    public void SpendDoubleJump() { usedDoubleJump = true; }
    // Segurando arma de duas mãos (definido pelo PlayerCombat)
    public bool TwoHandedPose { get; set; }
    public bool JumpBuffered => Time.time - lastJumpPressedTime <= jumpBufferTime;
    public bool InFreeLocomotion => isGrounded && !jumping && !actionLocked && !ExternallyDriven;
    // O ParkourController está movendo o personagem: aqui só a leitura do input continua
    public bool ExternallyDriven { get; private set; }

    // Ajuste do deslocamento das ações antes de aplicá-lo (o PlayerCombat encurta o passo perto do
    // alvo, soma o embalo dos ataques em corrida e empurra o alvo quando encosta).
    public Func<Vector3, Vector3> ActionMotionFilter { get; set; }
    // Disparado ao tocar o chão depois de um pulo/queda, com a velocidade vertical do impacto (m/s).
    public event Action<float> Landed;
    public event Action DoubleJumped;
    // Levado para outro lugar de uma vez
    public event Action Teleported;

    private void Awake()
    {
        controller = GetComponent<CharacterController>();
        runMoves   = GetComponent<RunMoves>();
        momentum   = GetComponent<Momentum>();
        animator   = GetComponent<Animator>();
        if (input == null)
            input = GetComponent<PlayerInputReader>();
        if (animator != null)
        {
            // Com OnAnimatorMove implementado a Unity não move o personagem sozinha:
            // o script decide quando o root motion vale (só durante golpes e esquiva).
            animator.applyRootMotion = true;
            // A detecção de acerto lê os ossos (mão/espada): eles não podem congelar por culling.
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            if (animator.isHuman)
                balance.Initialize(animator);
        }
        if (cameraTransform == null && Camera.main != null)
            cameraTransform = Camera.main.transform;
        lastYaw         = transform.eulerAngles.y;
        desiredRotation = transform.rotation;
    }

    private void Update()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f)
            return;

        if (ExternallyDriven)
        {
            ReadMoveInput();
            if (animator != null)
            {
                animator.SetFloat(SpeedHash, planarVelocity.magnitude, 0.08f, dt);
                animator.SetBool(GroundedHash, false); // quem escolhe a saída do parkour é o ParkourController
            }
            return;
        }

        UpdateGrounded();
        ReadMoveInput();
        UpdateJump();
        UpdateDesired();
        Vector3 planarDelta = UpdatePlanarVelocity(dt);
        UpdateRotation(dt);
        UpdateGravity(dt);

        float drop = SlopeDrop(planarDelta), step = planarDelta.magnitude;
        Slope = Mathf.Lerp(Slope, step > 0.02f ? drop / step : 0f, 1f - Mathf.Exp(-12f * dt));
        CollisionFlags contact = controller.Move(planarDelta + Vector3.up * (verticalVelocity * dt) + Vector3.down * drop);
        if ((contact & CollisionFlags.Above) != 0 && verticalVelocity > 0f)
            verticalVelocity = 0f; // bateu a cabeça: cai na hora, sem ficar grudado no teto
        UpdateFallRecovery();
        UpdateAnimator(dt);
    }

    // Quanto a ladeira desce debaixo deste passo. Disparando, os 2 m/s que colam no chão não bastam: o
    // personagem decolava a cada passo. Fica fora da velocidade vertical para não virar queda numa beirada
    private float SlopeDrop(Vector3 step)
    {
        if (!isGrounded || verticalVelocity > 0f || verticalRootMotion)
            return 0f;
        Vector3 origin = transform.position + Vector3.up * 0.3f;
        if (!Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 0.75f, groundMask, QueryTriggerInteraction.Ignore)
            || hit.normal.y < Mathf.Cos(controller.slopeLimit * Mathf.Deg2Rad))
            return 0f;
        return Mathf.Max(0f, (step.x * hit.normal.x + step.z * hit.normal.z) / hit.normal.y);
    }

    private void UpdateGrounded()
    {
        bool wasGrounded = isGrounded;
        isGrounded = Time.time >= ignoreGroundUntil
                     && verticalVelocity <= 0.01f
                     && (controller.isGrounded || CheckGround());

        if (!isGrounded)
            return;

        lastGroundedTime = Time.time;
        usedDoubleJump   = false;
        hangUntil        = 0f;
        if (!wasGrounded)
        {
            // Velocidade vertical ainda é a da queda: a gravidade só "cola" no chão depois deste passo.
            float impact = -verticalVelocity;
            if (impact > 1f)
                Landed?.Invoke(impact);
            if (impact > hardLandingSpeed)
                ThirdPersonCamera.Shake(landingShake * Mathf.Clamp01((impact - hardLandingSpeed) / hardLandingSpeed));
        }
        if (!wasGrounded)
            jumping = false;
    }

    // Guarda o último lugar seguro no chão; caindo muito abaixo dele (saiu do mapa), volta para lá.
    private void UpdateFallRecovery()
    {
        if (isGrounded)
        {
            if (!hasSafePosition || (!actionLocked && Time.time >= nextSafeTime))
            {
                hasSafePosition = true;
                safePosition    = transform.position;
                safeRotation    = transform.rotation;
                nextSafeTime    = Time.time + 0.5f;
            }
            return;
        }
        if (hasSafePosition && fallRecoveryDistance > 0f && transform.position.y < safePosition.y - fallRecoveryDistance)
            Teleport(safePosition + Vector3.up * 0.1f, safeRotation);
    }

    private bool CheckGround()
    {
        // Esfera um pouco menor que a cápsula, lançada para baixo a partir da base dela.
        // Triggers (ex.: área de pegar a espada) não contam como chão.
        float radius        = controller.radius * 0.9f;
        Vector3 center      = transform.TransformPoint(controller.center);
        float halfHeight    = Mathf.Max(controller.height * 0.5f, controller.radius);
        Vector3 origin      = center + Vector3.down * (halfHeight - controller.radius);
        float castDistance  = (controller.radius - radius) + controller.skinWidth + groundCheckDistance;
        return Physics.SphereCast(origin, radius, Vector3.down, out _, castDistance, groundMask, QueryTriggerInteraction.Ignore);
    }

    private void ReadMoveInput()
    {
        Vector2 move  = input != null ? input.Move : Vector2.zero;
        MoveDirection = InputDirection;

        if (input != null && input.WalkTogglePressed)
            walkToggled = !walkToggled;
        bool walkRequested = walkToggled || (input != null && input.WalkHeld) || move.magnitude < analogWalkThreshold;
        IsSprinting = input != null && input.SprintHeld && HasMoveInput && !actionLocked && !IsGuarding;
        IsWalking   = HasMoveInput && !IsSprinting && walkRequested;
        // A disparada "engata" no chão; no ar o tempo para de contar, mas não zera (pular não perde o embalo)
        if (!IsSprinting)
            sprintTime = 0f;
        else if (isGrounded)
            sprintTime += Time.deltaTime;
    }

    // O direcional deste quadro, relativo à câmera. MoveDirection é a leitura do último Update daqui: quem roda
    // antes (parkour) veria o Espaço de agora com o direcional do quadro anterior
    public Vector3 InputDirection
    {
        get
        {
            Vector2 move    = input != null ? input.Move : Vector2.zero;
            Vector3 forward = Vector3.forward;
            Vector3 right   = Vector3.right;

            if (cameraTransform != null)
            {
                forward = Vector3.ProjectOnPlane(cameraTransform.forward, Vector3.up);
                if (forward.sqrMagnitude < 0.0001f)
                    forward = Vector3.ProjectOnPlane(cameraTransform.up, Vector3.up);
                forward.Normalize();
                right = Vector3.Cross(Vector3.up, forward);
            }

            return Vector3.ClampMagnitude(forward * move.y + right * move.x, 1f);
        }
    }

    private void UpdateJump()
    {
        if (input != null && input.JumpPressed)
            lastJumpPressedTime = Time.time;

        bool buffered = Time.time - lastJumpPressedTime <= jumpBufferTime;
        bool canJump  = !actionLocked && !jumping && Time.time - lastGroundedTime <= coyoteTime;
        if (buffered && canJump)
            Jump();
        else if (buffered && doubleJump && !actionLocked && !isGrounded && !usedDoubleJump
                 && Time.time - lastGroundedTime > coyoteTime)
            DoubleJump();
    }

    // Segundo pulo, no ar: zera a queda, sobe de novo e permite mudar de direção na hora.
    public void DoubleJump()
    {
        usedDoubleJump      = true;
        jumping             = true;
        lastJumpPressedTime = -999f;
        hangUntil           = 0f;
        verticalVelocity    = Mathf.Sqrt(2f * doubleJumpHeight * -gravity);
        if (HasMoveInput)
        {
            float speed = Mathf.Max(planarVelocity.magnitude, IsWalking ? walkSpeed : moveSpeed);
            planarVelocity  = MoveDirection.normalized * speed;
            desiredRotation = Quaternion.LookRotation(MoveDirection);
        }
        string flip = HasMoveInput ? (TwoHandedPose ? doubleJumpMovingStateArmed : doubleJumpMovingState) : doubleJumpState;
        if (animator != null && !string.IsNullOrEmpty(flip))
            PlayFlip(flip);
        DoubleJumped?.Invoke();
    }

    // O salto começa encolhido e virado, longe da pose de quem estava no ar. Uma mistura curta giraria os braços
    // de uma vez: com o Motion Matching ligado, a diferença escorrega a partir da pose e do embalo de agora
    private void PlayFlip(string state)
    {
        MotionMatchingLocomotion.Cut(animator, GetComponent<MotionMatchingLocomotion>(), Animator.StringToHash(state), 0.08f);
    }

    public void Jump()
    {
        float height        = jumpHeight * (1f + (momentum != null ? momentum.jumpBonus * momentum.Amount : 0f));
        verticalVelocity    = Mathf.Sqrt(2f * height * -gravity);
        jumping             = true;
        isGrounded          = false;
        lastGroundedTime    = -999f;
        lastJumpPressedTime = -999f;
        ignoreGroundUntil   = Time.time + 0.1f;

        // Direto do script (como os golpes): um trigger esperaria acabar a transição em andamento
        // (ex.: saindo de um golpe) e a animação começaria com o personagem já no alto.
        airPhase = 0f;
        if (animator != null)
            MotionMatchingLocomotion.Cut(animator, GetComponent<MotionMatchingLocomotion>(), JumpBeginHash, 0.08f);
    }

    // Velocidade e rotação que o input pede neste frame (os alvos das molas)
    private void UpdateDesired()
    {
        // Logo depois de um chute na parede o direcional ainda aponta para ela: não pode anular o impulso
        if (Time.time < steerLockedUntil && !isGrounded && !actionLocked)
        {
            desiredVelocity = planarVelocity;
            return;
        }
        desiredVelocity = Vector3.zero;
        coasting        = false;
        bool strafing = !actionLocked && IsStrafing;
        if (strafing)
        {
            // Mira travada: de frente para o alvo, com ou sem input
            Vector3 toTarget = IsGuarding ? GuardDirection : LockTarget.position - transform.position;
            toTarget.y = 0f;
            if (toTarget.sqrMagnitude > 0.04f)
                desiredRotation = Quaternion.LookRotation(toTarget);
        }
        if (!actionLocked && HasMoveInput)
        {
            float speed = IsSprinting ? CurrentSprintSpeed : (IsWalking ? walkSpeed : (strafing ? strafeSpeed : moveSpeed));
            if (IsGuarding)
                speed = Mathf.Min(speed, GuardSpeed);
            // Mais rápido do que o pedido (saída de um parkour, ladeira, Shift solto): o embalo se gasta no atrito em vez de
            // sumir. No ar, seguindo em frente, nada o gasta
            float now = planarVelocity.magnitude;
            coasting  = !strafing && !IsWalking && now > speed + 0.05f && Vector3.Dot(planarVelocity, MoveDirection.normalized) > now * 0.25f;
            if (coasting)
                speed = Mathf.Max(speed, now - (isGrounded ? (IsSprinting ? friction.x : friction.y) : 0f) * Time.deltaTime);
            desiredVelocity = MoveDirection.normalized * speed;
            if (!strafing)
                desiredRotation = Quaternion.LookRotation(MoveDirection);

            // Encostado numa parede: desliza ao longo dela em vez de "correr no lugar"
            if (Time.time - wallContactTime < 0.15f)
            {
                float into = Vector3.Dot(desiredVelocity, wallNormal);
                if (into < 0f)
                    desiredVelocity -= wallNormal * into;
            }
        }
        else if (!actionLocked && !strafing && !isGrounded)
            desiredVelocity = Vector3.MoveTowards(planarVelocity, Vector3.zero, friction.z * Time.deltaTime);
    }

    private bool coasting;   // acima da velocidade pedida, perdendo só para o atrito

    // Meia-vida da mola de velocidade no chão (a arrancada da disparada responde mais rápido).
    // A previsão da trajetória usa a mesma, senão a animação escolhida não casa com o movimento.
    private float GroundVelocityHalflife => halflifeFrame == Time.frameCount ? halflifeOverride :
        IsSprinting && sprintTime < sprintBurstDuration ? sprintBurstHalflife : velocityHalflife;

    private Vector3 UpdatePlanarVelocity(float dt)
    {
        if (motionFrame == Time.frameCount)
        {
            planarVelocity     = motionVelocity;
            planarAcceleration = Vector3.zero;
            return motionVelocity * dt;
        }
        float halflife = actionLocked ? 0.05f : (isGrounded ? GroundVelocityHalflife : airVelocityHalflife);
        if (coasting)
        {
            // A mola freia e acelera; aqui só o rumo muda, com a velocidade inteira
            Vector3 way = Vector3.Slerp(planarVelocity.normalized, desiredVelocity.normalized, 1f - Mathf.Exp(-1.2f * dt / halflife));
            planarVelocity     = way.normalized * desiredVelocity.magnitude;
            planarAcceleration = Vector3.zero;
            return planarVelocity * dt;
        }
        Vec3 position = Vec3.Zero;
        Vec3 velocity = ToVec(planarVelocity);
        Vec3 acceleration = ToVec(planarAcceleration);
        Springs.SimulationPositionsUpdate(ref position, ref velocity, ref acceleration, ToVec(desiredVelocity), halflife, dt);
        planarVelocity     = ToVector(velocity);
        planarAcceleration = ToVector(acceleration);
        Vector3 delta = ToVector(position);
        delta.y = 0f;
        return delta;
    }

    private void UpdateRotation(float dt)
    {
        if (motionFrame == Time.frameCount)
        {
            transform.rotation = motionRotation;
            angularVelocity    = Vector3.zero;
        }
        else if (hasFacingOverride)
        {
            Quaternion target  = Quaternion.LookRotation(facingOverride);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, target, facingOverrideSpeed * dt);
            angularVelocity    = Vector3.zero;
            desiredRotation    = transform.rotation;
        }
        else if (!actionLocked)
        {
            Quat rotation = ToQuat(transform.rotation);
            Vec3 angular  = ToVec(angularVelocity);
            Springs.SimpleSpringDamperExact(ref rotation, ref angular, ToQuat(desiredRotation), rotationHalflife, dt);
            // só gira em torno do eixo vertical
            angular.x = 0f;
            angular.z = 0f;
            angularVelocity = ToVector(angular);
            Vector3 forward = ToVector(rotation * Vec3.Forward);
            forward.y = 0f;
            if (forward.sqrMagnitude > 1e-6f)
                transform.rotation = Quaternion.LookRotation(forward);
        }
        else
        {
            angularVelocity = Vector3.zero;
        }
    }

    private void UpdateGravity(float dt)
    {
        if (verticalRootMotion)
        {
            // A altura vem da animação (OnAnimatorMove)
            verticalVelocity = 0f;
            return;
        }
        if (isGrounded && verticalVelocity < 0f)
            verticalVelocity = -2f; // mantém o personagem colado no chão (rampas/degraus)
        else
        {
            // Subindo mais rápido que o impulso do golpe (pulo), a gravidade segue normal: fraca, ela faria voar
            float scale = verticalVelocity > FloatRiseSpeed ? 1f : GravityScale;
            if (Time.time < hangUntil)
                scale = Mathf.Min(scale, hangGravityScale);
            if (jumping && !actionLocked && input != null && input.JumpHeld && Mathf.Abs(verticalVelocity) < apexSpeed)
                scale *= apexGravityScale;
            // Flutuando no combo aéreo a queda também é contida (não acumula velocidade de queda)
            float terminal = scale < 0.99f ? Mathf.Lerp(-6f, -50f, scale) : -50f;
            verticalVelocity = Mathf.Max(verticalVelocity + gravity * scale * dt, Mathf.Min(terminal, verticalVelocity));
        }
    }

    private void UpdateAnimator(float dt)
    {
        if (animator == null)
            return;

        // Velocidade real (respeita paredes): sem "correr no lugar" ao bater num obstáculo.
        Vector3 velocity = controller.velocity;
        velocity.y = 0f;
        animator.SetFloat(SpeedHash, actionLocked ? 0f : velocity.magnitude, 0.08f, dt);

        // Pequena tolerância para degraus não dispararem a animação de queda.
        bool groundedForAnimation = isGrounded || (!jumping && Time.time - lastGroundedTime < 0.15f);
        animator.SetBool(GroundedHash, groundedForAnimation);
        UpdateAirPose(dt, velocity.magnitude);
    }

    // No ar o quadro vem da velocidade vertical, não do relógio: o corpo recolhe no alto e abre para pousar em
    // qualquer altura de pulo. Quem só saiu de uma beirada já entra abrindo as pernas, sem recolher.
    private const float AirPhaseRate = 5f;
    private float airPhase;

    private void UpdateAirPose(float dt, float speed)
    {
        float vertical = isGrounded ? 0f : verticalVelocity;
        float takeoff  = Mathf.Sqrt(2f * jumpHeight * -gravity);
        float phase    = Mathf.Clamp01(0.5f - vertical / (2f * takeoff));
        // Bater a cabeça ou cortar o pulo muda a velocidade de uma vez; as pernas levam alguns quadros para acompanhar
        airPhase = Mathf.MoveTowards(airPhase, jumping ? phase : Mathf.Max(phase, 0.7f), AirPhaseRate * dt);
        animator.SetFloat(AirPhaseHash, airPhase);
        animator.SetFloat(AirRunHash, Mathf.InverseLerp(1.5f, moveSpeed * 0.8f, speed), isGrounded ? 0f : 0.12f, dt);
        animator.SetFloat(FallHash, -vertical);
    }

    private void OnControllerColliderHit(ControllerColliderHit hit)
    {
        // Paredes (não o chão): lembradas por um instante para o input deslizar ao longo delas
        if (hit.normal.y < 0.3f)
        {
            Vector3 n = hit.normal;
            n.y = 0f;
            if (n.sqrMagnitude > 1e-4f)
            {
                wallNormal      = n.normalized;
                wallContactTime = Time.time;
            }
        }
    }

    // Durante a ação, o giro da animação também vira o personagem (arremesso). Vale até a próxima trava
    public bool ActionTurns { get; set; }

    private void OnAnimatorMove()
    {
        if (animator == null || !actionLocked)
            return;

        if (ActionTurns)
        {
            transform.rotation *= Quaternion.Euler(0f, animator.deltaRotation.eulerAngles.y, 0f);
            desiredRotation     = transform.rotation;
        }
        Vector3 delta = animator.deltaPosition * rootMotionScale;
        float rise = verticalRootMotion ? animator.deltaPosition.y : 0f;
        delta.y = 0f;
        if (ActionMotionFilter != null)
            delta = ActionMotionFilter(delta);
        delta.y = rise;
        if (delta.sqrMagnitude > 1e-8f && controller.enabled)
            controller.Move(delta);
    }

    private void LateUpdate()
    {
        UpdateBalance(Time.deltaTime);
        VisualYawOffset *= Mathf.Exp(-0.693f * Time.deltaTime / Mathf.Max(0.001f, snapTurnHalflife));
    }

    // Inclinação nas curvas e nas arrancadas, por cima da animação deste frame
    private void UpdateBalance(float dt)
    {
        float yaw     = transform.eulerAngles.y;
        float yawRate = dt > 0f ? Mathf.DeltaAngle(lastYaw, yaw) / dt : 0f; // graus/s, positivo = virando para a direita
        lastYaw       = yaw;

        Vector3 velocity = controller.velocity;
        velocity.y = 0f;
        float turn = HasMoveInput || IsStrafing ? Mathf.DeltaAngle(yaw, desiredRotation.eulerAngles.y) : 0f;
        bool oneShot = runMoves != null && runMoves.IsPlaying; // a captura já traz a inclinação dela
        balance.Apply(dt, InFreeLocomotion && !oneShot, yawRate, velocity.magnitude, Vector3.Dot(planarAcceleration, transform.forward),
                      Mathf.InverseLerp(moveSpeed, sprintSpeed, velocity.magnitude), turn);
    }

    // Trajetória prevista pelas mesmas molas (posições/rotações daqui a times[i] segundos),
    // dividida por 'scale' (unidades do esqueleto).
    public void PredictTrajectory(float[] times, Vec3[] positions, Quat[] rotations, float scale = 1f)
    {
        Vec3 start   = ToVec(transform.position) / scale;
        Vec3 desired = ToVec(desiredVelocity) / scale;
        Quat goal    = ToQuat(desiredRotation);
        float halflife = GroundVelocityHalflife;
        for (int i = 0; i < times.Length; i++)
        {
            Vec3 p = start, v = ToVec(planarVelocity) / scale, a = ToVec(planarAcceleration) / scale;
            Springs.SimulationPositionsUpdate(ref p, ref v, ref a, desired, halflife, times[i]);
            Quat r = ToQuat(transform.rotation);
            Vec3 w = ToVec(angularVelocity);
            Springs.SimpleSpringDamperExact(ref r, ref w, goal, rotationHalflife, times[i]);
            positions[i] = p;
            rotations[i] = r;
        }
    }

    // ---- API usada pelo RunMoves (vale só para o quadro em que é chamada, antes do Update daqui) ----

    private int halflifeFrame = -1, motionFrame = -1;
    private float halflifeOverride;
    private Vector3 motionVelocity;
    private Quaternion motionRotation = Quaternion.identity;

    public void OverrideHalflife(float halflife)
    {
        halflifeOverride = halflife;
        halflifeFrame    = Time.frameCount;
    }

    public void OverrideMotion(Vector3 velocity, Quaternion rotation)
    {
        velocity.y     = 0f;
        motionVelocity = velocity;
        motionRotation = rotation;
        motionFrame    = Time.frameCount;
    }

    // ---- API usada pelo PlayerCombat ----

    public void SetActionLock(bool locked, float rootMotion = 0f, bool vertical = false)
    {
        actionLocked       = locked;
        rootMotionScale    = locked ? rootMotion : 0f;
        ActionTurns        = false;
        verticalRootMotion = locked && vertical;
        if (verticalRootMotion)
            LeaveGround();
        if (!locked)
        {
            GravityScale = 1f;
            FloatRiseSpeed = float.MaxValue;
            hasFacingOverride = false;
            // volta a seguir o input a partir da direção atual (sem "voltar" para a de antes do golpe)
            desiredRotation = transform.rotation;
            angularVelocity = Vector3.zero;
        }
    }

    public void SetFacing(Vector3 direction, float degreesPerSecond)
    {
        direction.y = 0f;
        if (direction.sqrMagnitude < 0.0001f)
            return;
        facingOverride      = direction.normalized;
        facingOverrideSpeed = degreesPerSecond;
        hasFacingOverride   = true;
    }

    public void ClearFacing()
    {
        hasFacingOverride = false;
    }

    // clipYaw: quanto a animação que vai tocar já começa girada em relação à raiz (chute da parede: 180)
    public void SnapFacing(Vector3 direction, float clipYaw = 0f)
    {
        direction.y = 0f;
        if (direction.sqrMagnitude > 0.0001f)
        {
            float previousYaw  = transform.eulerAngles.y;
            transform.rotation = Quaternion.LookRotation(direction.normalized);
            VisualYawOffset    = Mathf.DeltaAngle(transform.eulerAngles.y + clipYaw, previousYaw + VisualYawOffset);
            desiredRotation    = transform.rotation;
            angularVelocity    = Vector3.zero;
        }
    }

    // Tira o personagem do chão (lançador, golpes que sobem): o chão só volta a contar daqui a pouco.
    public void LeaveGround(float seconds = 0.15f)
    {
        isGrounded        = false;
        jumping           = true;
        lastGroundedTime  = -999f;
        ignoreGroundUntil = Time.time + seconds;
    }

    public void SetVerticalVelocity(float velocity)
    {
        verticalVelocity = velocity;
        if (velocity > 0f)
            LeaveGround(0.1f);
    }

    // Gravidade reduzida por um tempo (ex.: logo depois do lançador, para dar tempo de emendar o combo aéreo).
    public void Hang(float seconds, float gravityScale)
    {
        hangUntil        = Time.time + seconds;
        hangGravityScale = gravityScale;
        if (verticalVelocity < 0f)
            verticalVelocity = 0f;
    }

    // Deslocamento extra respeitando colisões (ex.: avanço automático até o alvo do golpe).
    public void Nudge(Vector3 delta)
    {
        if (controller.enabled)
            controller.Move(delta);
    }

    // Ao sair de uma ação que vinha se deslocando (ex.: ataque em corrida), segue com essa
    // velocidade: com o direcional apertado continua correndo, solto desacelera normalmente.
    public void SetMomentum(Vector3 velocity)
    {
        velocity.y         = 0f;
        planarVelocity     = velocity;
        planarAcceleration = Vector3.zero;
        if (animator != null)
            animator.SetFloat(SpeedHash, velocity.magnitude);
    }

    // ---- API usada pelo ParkourController ----

    public void BeginExternalMotion(bool grounded = false)
    {
        ExternallyDriven   = true;
        isGrounded         = grounded;
        jumping            = false;
        verticalVelocity   = 0f;
        planarAcceleration = Vector3.zero;
        angularVelocity    = Vector3.zero;
        lastGroundedTime   = -999f;
        lastJumpPressedTime = -999f;
        hangUntil          = 0f;
    }

    // Velocidade no chão enquanto o parkour move o personagem (câmera, vento e efeitos leem daqui)
    // grounded: o movimento é no chão (escorregada, pouso, carga), e o resto do jogo precisa saber disso
    public void SetExternalVelocity(Vector3 velocity, bool grounded = false)
    {
        isGrounded     = grounded;
        velocity.y     = 0f;
        planarVelocity = velocity;
    }

    // Devolve o controle no chão (corre com esse embalo) ou no ar (Launch)
    public void EndExternalMotion(Vector3 velocity, bool grounded)
    {
        if (!grounded)
        {
            Launch(velocity, 0f, true);
            return;
        }
        ExternallyDriven   = false;
        velocity.y         = 0f;
        planarVelocity     = velocity;
        planarAcceleration = Vector3.zero;
        verticalVelocity   = -2f;
        isGrounded         = true;
        jumping            = false;
        usedDoubleJump     = false;
        lastGroundedTime   = Time.time;
        ignoreGroundUntil  = 0f;
        desiredRotation    = transform.rotation;
    }

    // Sai no ar com uma velocidade completa. steerLock: tempo (s) em que o direcional não muda o rumo.
    public void Launch(Vector3 velocity, float steerLock = 0f, bool restoreDoubleJump = true)
    {
        ExternallyDriven    = false;
        verticalVelocity    = velocity.y;
        velocity.y          = 0f;
        planarVelocity      = velocity;
        planarAcceleration  = Vector3.zero;
        angularVelocity     = Vector3.zero;
        desiredRotation     = velocity.sqrMagnitude > 1f ? Quaternion.LookRotation(velocity) : transform.rotation;
        jumping             = true;
        isGrounded          = false;
        lastGroundedTime    = -999f;
        lastJumpPressedTime = -999f;
        ignoreGroundUntil   = Time.time + (verticalVelocity > 0f ? 0.1f : 0f);
        steerLockedUntil    = Time.time + steerLock;
        hangUntil           = 0f;
        if (restoreDoubleJump)
            usedDoubleJump = false;
    }

    public void Teleport(Vector3 position, Quaternion rotation)
    {
        ExternallyDriven   = false;
        steerLockedUntil   = 0f;
        controller.enabled = false;
        transform.SetPositionAndRotation(position, rotation);
        controller.enabled = true;
        planarVelocity     = Vector3.zero;
        planarAcceleration = Vector3.zero;
        angularVelocity    = Vector3.zero;
        verticalVelocity   = 0f;
        hangUntil          = 0f;
        jumping            = false;
        usedDoubleJump     = false;
        hasSafePosition    = false;
        desiredRotation    = rotation;
        lastYaw            = rotation.eulerAngles.y;
        balance.Reset();
        VisualYawOffset    = 0f;
        Teleported?.Invoke();
    }

    private static Vec3 ToVec(Vector3 v) { return new Vec3(v.x, v.y, v.z); }
    private static Vector3 ToVector(Vec3 v) { return new Vector3(v.x, v.y, v.z); }
    private static Quat ToQuat(Quaternion q) { return new Quat(q.x, q.y, q.z, q.w); }
}
