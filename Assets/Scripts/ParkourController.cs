using System;
using UnityEngine;

// Parkour: correr na parede (de lado e para cima), escalar de apoio em apoio (ParkourController.Climb.cs), deslizar por ela, saltar dela, pendurar-se em
// beiradas, virar quinas, saltar de uma beirada para outra e subir, balançar em barras (SwingBar) e cipós (SwingVine), passar por cima de obstáculos, escorregar, pulo carregado e pouso com rolamento.
//
// Em cada estado este script move o personagem (ThirdPersonController.BeginExternalMotion) e escolhe a
// animação; ao sair, devolve a velocidade para a locomoção normal, que continua no mesmo embalo.
// As regras são generosas de propósito: dá para saltar um instante depois de perder a parede, o Espaço
// apertado cedo demais fica guardado, e no ar basta ter uma parede por perto para saltar dela.
//
// As animações (Tools/AnimationImport/parkour.py) são feitas no lugar, para as medidas abaixo
// (Wall, WallSide, Hang e os trajetos de subida): mudou uma aqui, mude a de lá.
[DefaultExecutionOrder(-40)] // depois do combate (-50), antes do ThirdPersonController (0): o Espaço usado aqui não vira pulo lá
[RequireComponent(typeof(ThirdPersonController))]
public partial class ParkourController : MonoBehaviour
{
    public enum State { None, WallRun, WallRunUp, WallSlide, LedgeHang, LedgeClimb, Mantle, Vault, GroundSlide, Charging, LandRoll, HeroLand, LedgeHop, BarSwing, SoftLand, BarLeap, Crawl }

    [Header("Corrida na parede")]
    [Tooltip("Velocidade mínima (m/s) para grudar na parede")]
    public float wallRunMinSpeed = 5.5f;
    [Tooltip("A corrida na parede nunca é mais lenta que isto (m/s)")]
    public float wallRunSpeed = 9.5f;
    [Tooltip("Duração máxima (s)")]
    public float wallRunTime = 1.7f;
    [Tooltip("Gravidade própria: sobe um pouco no começo e vai cedendo")]
    public float wallRunGravity = -5.5f;
    [Tooltip("Graus que a câmera tomba para fora da parede")]
    public float wallRunCameraRoll = 7f;

    [Header("Subir correndo e deslizar")]
    public float wallUpSpeed = 8.5f;
    public float wallUpGravity = -14f;
    [Tooltip("Velocidade (m/s) a mais na subida para quem chega na velocidade máxima")]
    public float wallUpCarry = 2.6f;
    [Tooltip("Velocidade (m/s) em que o personagem escorrega pela parede")]
    public float wallSlideSpeed = 2.8f;
    [Tooltip("Velocidade (m/s) do deslize segurando Shift")]
    public float wallSlideFastSpeed = 7f;
    [Tooltip("Velocidade (m/s) para os lados enquanto desliza")]
    public float wallSlideSteer = 2f;

    [Header("Salto da parede")]
    [Tooltip("Impulso para longe da parede (m/s)")]
    public float wallJumpAway = 7.5f;
    [Tooltip("Altura (m) do salto")]
    public float wallJumpHeight = 2.1f;
    [Tooltip("Tempo (s) em que ainda dá para saltar depois de perder a parede")]
    public float wallCoyoteTime = 0.18f;
    [Tooltip("Tempo (s) em que o direcional não desvia o salto")]
    public float wallJumpSteerLock = 0.22f;

    [Header("Beiradas e obstáculos")]
    [Tooltip("Velocidade (m/s) andando pendurado")]
    public float shimmySpeed = 1.2f;
    [Tooltip("Distância máxima (m) do salto para outra beirada ao lado")]
    public float ledgeHopReach = 3.2f;
    [Tooltip("Altura máxima (m) do salto para a beirada de cima")]
    public float ledgeHopUp = 2.2f;
    [Tooltip("Altura máxima (m) do obstáculo que se passa por cima sem parar")]
    public float vaultMaxHeight = 1.5f;
    [Tooltip("Altura máxima (m) que se sobe direto do chão")]
    public float mantleMaxHeight = 2.05f;
    [Tooltip("Disparando, passa por cima dos obstáculos sozinho")]
    public bool autoVaultWhileSprinting = true;

    [Header("Barras")]
    [Tooltip("Distância horizontal (m) em que as mãos alcançam a barra")]
    public float barReach = 0.95f;
    [Tooltip("Gravidade do balanço: maior = mais rápido")]
    public float barGravity = 44f;
    [Tooltip("Força de cada impulso, W indo para a frente e S voltando (parte da gravidade)")]
    public float barPump = 0.19f;
    [Tooltip("Quanto o balanço perde por segundo sem impulso")]
    public float barDrag = 0.62f;
    [Tooltip("Amplitude máxima (graus)")]
    public float barMaxAmplitude = 78f;
    [Tooltip("Ângulo (graus à frente da vertical) em que soltar rende o máximo: começo e fim")]
    public Vector2 barWindow = new Vector2(24f, 64f);
    [Tooltip("Parte da velocidade de chegada que volta ao soltar: na hora errada e na hora certa")]
    public Vector2 barKeepSpeed = new Vector2(0.65f, 1.08f);
    [Tooltip("Altura (m) ganha ao soltar: na hora errada e na hora certa")]
    public Vector2 barReleaseHeight = new Vector2(1f, 2.4f);
    [Tooltip("Distância máxima (m) até a barra seguinte para o salto ser medido para ela")]
    public float barLeapReach = 7.5f;

    [Header("Cipós (o resto é igual às barras)")]
    [Tooltip("Amplitude máxima (graus)")]
    public float vineMaxAmplitude = 64f;
    [Tooltip("Velocidade máxima (graus/s) com que o balanço vira para onde a câmera olha")]
    public float vineTurn = 240f;
    [Tooltip("Tempo (s) de cada puxada subindo ou descendo com Shift")]
    public float vineClimbTime = 0.85f;

    [Header("Escorregar")]
    public float slideMinSpeed = 8.5f;
    [Tooltip("Velocidade mínima (m/s) para cair já escorregando, com C segurado no ar")]
    public float slideLandingSpeed = 4f;
    public float slideFriction = 7f;
    public float slideMaxTime = 1.1f;
    [Tooltip("Andar agachado (m/s), quando a escorregada acaba debaixo de um teto baixo")]
    public float crawlSpeed = 1.9f;

    [Header("Pulo carregado")]
    [Tooltip("Tempo (s) segurando C até a carga máxima")]
    public float chargeTime = 0.8f;
    [Tooltip("Altura do salto (m), da menor à maior carga")]
    public Vector2 leapHeight = new Vector2(2.2f, 5.5f);
    [Tooltip("Velocidade para a frente (m/s), da menor à maior carga, com o direcional apertado")]
    public Vector2 leapSpeed = new Vector2(5f, 11f);

    [Header("Pouso")]
    [Tooltip("Impacto (m/s) a partir do qual o pouso vira rolamento (andando) ou agachada (parado). Um pulo duplo chega a uns 11")]
    public float heavyLanding = 13f;
    [Tooltip("Impacto (m/s) a partir do qual, parado e com arma de duas mãos, o pouso amortece nos joelhos")]
    public float softLanding = 9.5f;

    // Medidas das animações (parkour.py)
    private const float Wall = 0.48f, WallSide = 0.80f, Hang = 2.80f;
    private const float ClimbForward = 1.45f, ClimbTime = 0.767f, MantleTime = 0.667f;
    private const float VaultTime = 0.733f, KongTime = 0.833f, SitTime = 0.767f; // um tempo por clipe de salto sobre obstáculo
    private const float SlideExitTime = 0.42f;
    private const float WallRunClipSpeed = 7.9f;    // m/s da passada do clipe em velocidade normal
    private const float ShimmyClipSpeed  = 1.2f;
    private const float HopTime = 0.70f, CornerTime = 0.55f, SoftLandTime = 0.40f;

    private const float BarBody = 1.57f, BarClipSwing = 52f;    // da barra ao quadril (m) e amplitude do clipe (graus)
    private const float BarCatch = -38f;                        // ângulo em que as mãos chegam à barra seguinte
    private const float VineClipSwing = 40f, VineCatch = -26f;
    private const float VineRise = 0.90f, VinePullFrom = 0.30f, VinePullTo = 0.75f; // por ciclo do clipe de subir: quanto sobe e em que parte
    private const float VineSideSpeed = 13f;                    // m/s que virar o balanço pode levar o corpo para o lado, com ele parado no alto

    private static readonly int SpeedHash = Animator.StringToHash("ParkourSpeed");
    private static readonly int PhaseHash = Animator.StringToHash("ParkourPhase"); // quadro do voo e do balanço na barra
    private static readonly int SideHash  = Animator.StringToHash("ParkourSide");  // deslize: -1 esquerda, 1 direita
    private static readonly int FastHash  = Animator.StringToHash("ParkourFast");  // deslize: 1 com o Shift
    private static readonly int SwingHash = Animator.StringToHash("ParkourSwing"); // barra: 0 pendurado parado, 1 balanço inteiro
    private static readonly int KickHash  = Animator.StringToHash("ParkourKick");  // barra: 1 impulsionando com as pernas

    private ThirdPersonController movement;
    private CharacterController capsule;
    private PlayerInputReader input;
    private PlayerCombat combat;
    private Animator animator;
    private AnimationEventSink steps;
    private MotionMatchingLocomotion locomotion;
    private ParkourSensor sensor;
    private Momentum momentum;

    private State state;
    private float stateTime;
    private float standHeight;
    private Vector3 standCenter;

    private Vector3 wallNormal, wallPoint;
    private Vector3 along;
    private float runSpeed, vertical, side;       // side: -1 parede à esquerda, 1 à direita
    private bool wallKicked;                      // já deu a passada extra (pulo duplo) nesta subida
    private float lostTime, releasedTime, stepTimer;
    private Vector3 lastWallNormal, lastWallPoint;
    private bool hasLastWall, usedWallUp;
    private float carried;                       // velocidade (m/s) com que chegou: volta na saída da parede, da beirada ou da barra
    private Vector3 jumpWallNormal, jumpWallPoint;  // parede do último salto
    private bool hasJumpWall;
    private float coyoteUntil = -1f, jumpBufferedUntil = -1f, crouchBufferedUntil = -1f, grabReadyTime, airborneSince;
    private Vector3 coyoteNormal, coyoteAlong;

    private ParkourSensor.Ledge ledge;
    private float moveHeld, edgeHeld, shimmy;
    private string hangClip;
    private bool grabbing;
    private ParkourSensor.Ledge cornerFrom, cornerTo;   // virando uma quina, pendurado
    private float cornerTime = -1f;
    private ParkourSensor.Ledge hopTarget;
    private SwingPoint bar;
    private SwingVine vine;                      // o mesmo que 'bar', quando é um cipó
    private Vector3 barPoint, barForward;        // pivô: a barra, ou onde o cipó está preso
    private float barGrip;                       // do pivô até as mãos: zero na barra
    private float barLag, barLagSpin;            // cipó: atraso do corpo em relação a ele ao agarrar ou bater (graus)
    private float vineClimb, vineTurning;                     // ciclos da subida
    private bool vineClimbing, vineShiftFree;
    private SwingPoint leftVine;
    private float leftVineUntil = -1f;
    private float barAngle, barSpin;             // pêndulo: graus à frente da vertical e graus por segundo
    private Vector3 barOffset;                   // do corpo até o balanço no instante da pegada, some em um décimo
    private bool barQueued, barExact;
    private int barStroke;                       // para onde o direcional empurra: 1 frente (W), -1 trás (S), 0 solto
    private bool barWorked, barSpent;            // o impulso já pegou o corpo indo para o lado dele / já acabou
    private float barEffort, barView = 1f, barWay = 1f;
    private SwingPoint leapBar;
    private Vector3 leapPoint, leapVelocity;
    private float leapTime;
    private float droppedUntil = -1f, droppedHeight;    // beirada que acabou de soltar: só vale agarrar mais embaixo
    private bool vaultMirrored;
    private bool vaultKong;                  // mergulho com as duas mãos: a arma vai para as costas
    private float slideLean, slideFast;

    private Vector3 pathStart, pathEnd, pathDirection;
    private float pathRise, pathApproach, pathRate, pathExitSpeed, pathTime;
    private bool pathEndsOnGround;
    private float slideSpeed;
    private bool slideExiting, announcedCharge;
    private string crawlClip;
    private const float CrawlClipSpeed = 1.3f;  // m/s da passada do clipe
    private bool wasGrounded;

    public State Current => state;
    public bool IsActive => state != State.None;
    // Preso a um trajeto (subindo, passando por cima) ou pendurado: não dá para largar no meio nem apanhar
    public bool IsCommitted => state == State.LedgeHang || state == State.LedgeHop || state == State.LedgeClimb || state == State.Mantle || state == State.Vault || state == State.BarSwing || state == State.BarLeap;
    // As mãos vão para a parede ou para a beirada: a arma fica nas costas
    public bool NeedsHands => state == State.LedgeHang || state == State.LedgeHop || state == State.BarSwing || state == State.BarLeap || state == State.LedgeClimb || state == State.Mantle || state == State.WallRunUp || state == State.WallSlide || (state == State.Vault && vaultKong);
    // Mãos apoiadas agora: o balanço do corpo (BodyFollowThrough) não pode tirá-las do lugar
    public bool HandsPlanted => state == State.LedgeHang || state == State.BarSwing || state == State.WallSlide || state == State.LedgeClimb || state == State.Mantle || state == State.Vault;
    // Raspando na parede ou no chão (som e poeira)
    public bool IsSliding => state == State.WallSlide || (state == State.GroundSlide && !slideExiting);
    // 0 a 1 enquanto o pulo é carregado
    public float Charge => state == State.Charging ? Mathf.Clamp01(stateTime / chargeTime) : 0f;
    public float CameraRoll => state == State.WallRun ? side * wallRunCameraRoll : 0f;
    // Onde o corpo encosta na parede ou no chão, e para onde a poeira sai
    public Vector3 ContactPoint => state == State.WallSlide ? transform.position - wallNormal * (Wall - 0.05f) + Vector3.up * 0.5f : transform.position + Vector3.up * 0.1f;
    public Vector3 ContactNormal => state == State.WallSlide ? wallNormal : Vector3.up;

    // Parede em que mãos e pés estão apoiados agora (SurfaceContact)
    public bool HasSurface => state == State.WallRun || state == State.WallRunUp || state == State.WallSlide || state == State.LedgeHang && cornerTime < 0f;
    public Vector3 SurfacePoint  => state == State.LedgeHang ? ledge.edge : wallPoint;
    public Vector3 SurfaceNormal => state == State.LedgeHang ? ledge.normal : wallNormal;

    public Vector3 LastWallNormal => lastWallNormal;
    public Vector3 LastWallContact => lastWallPoint;

    public event Action WallJumped;
    // Passada extra subindo a parede (Espaço contra ela)
    public event Action WallStepped;
    public event Action LedgeGrabbed;
    public event Action Vaulted;
    public event Action Rolled;
    public event Action<float> Leaped;
    public event Action FullyCharged;
    // Soltou a barra; verdadeiro = na hora exata
    public event Action<bool> BarReleased;

    private void Awake()
    {
        movement   = GetComponent<ThirdPersonController>();
        capsule    = GetComponent<CharacterController>();
        input      = GetComponent<PlayerInputReader>();
        combat     = GetComponent<PlayerCombat>();
        animator   = GetComponent<Animator>();
        steps      = GetComponent<AnimationEventSink>();
        locomotion = GetComponent<MotionMatchingLocomotion>();
        momentum   = GetComponent<Momentum>();
        sensor     = new ParkourSensor(transform, movement.groundMask);
        standHeight = capsule.height;
        standCenter = capsule.center;
    }

    private void OnEnable()
    {
        movement.Landed     += OnLanded;
        movement.Teleported += OnTeleported;
    }

    private void OnDisable()
    {
        movement.Landed     -= OnLanded;
        movement.Teleported -= OnTeleported;
        if (IsActive)
            Cancel();
    }

    private void Update()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f || input == null)
            return;
        if (combat != null && combat.IsBusy)    // golpe, esquiva ou dano: o combate assume
        {
            if (IsActive)
                Cancel();
            return;
        }
        if (movement.IsActionLocked)
            return;

        stateTime += dt;
        switch (state)
        {
            case State.None:
                if (movement.IsGrounded)
                    UpdateGrounded();
                else
                    UpdateAirborne();
                wasGrounded = movement.IsGrounded;
                break;
            case State.WallRun:     UpdateWallRun(dt); break;
            case State.WallRunUp:   UpdateWallRunUp(dt); break;
            case State.WallSlide:   UpdateWallSlide(dt); break;
            case State.LedgeHang:   UpdateLedgeHang(dt); break;
            case State.LedgeClimb:
            case State.Mantle:
            case State.Vault:       UpdatePath(); break;
            case State.GroundSlide: UpdateGroundSlide(dt); break;
            case State.Crawl:       UpdateCrawl(dt); break;
            case State.Charging:    UpdateCharging(dt); break;
            case State.LedgeHop:    UpdateLedgeHop(dt); break;
            case State.BarSwing:    UpdateBarSwing(dt); break;
            case State.BarLeap:     UpdateBarLeap(dt); break;
            case State.LandRoll:
            case State.HeroLand:
            case State.SoftLand:    UpdateLanding(dt); break;
        }
    }

    // ---- Entrar e sair dos estados ----

    private void Enter(State next, string clip, float blend, float speed = 1f)
    {
        state     = next;
        stateTime = 0f;
        lostTime  = releasedTime = stepTimer = 0f;
        if (!movement.ExternallyDriven)
            movement.BeginExternalMotion(OnGround(next));
        input.JumpPressed = false;
        jumpBufferedUntil = -1f;
        coyoteUntil       = -1f;
        SetClipSpeed(speed);
        Play(clip, blend);
    }

    private static bool OnGround(State s) => s == State.GroundSlide || s == State.Charging || s == State.LandRoll || s == State.HeroLand || s == State.SoftLand || s == State.Crawl;

    private void Play(string clip, float blend)
    {
        if (animator == null)
            return;
        if (locomotion != null)
            locomotion.ReleaseAnchor();     // o clipe novo não está preso à barra
        // Com o Motion Matching ligado a pose não se mistura: troca de uma vez e a diferença escorrega até sumir,
        // mantendo a velocidade de cada osso. Um CrossFade amoleceria o começo do clipe, que é onde está a força
        if (locomotion != null && locomotion.isActiveAndEnabled && locomotion.mode != MotionMatchingLocomotion.Mode.Animator && clip != "Locomotion")
        {
            animator.Play(clip, 0, 0f);
            locomotion.SmoothNextCut();
        }
        else
            animator.CrossFadeInFixedTime(clip, blend, 0, 0f);
    }

    private void SetClipSpeed(float speed)
    {
        if (animator != null)
            animator.SetFloat(SpeedHash, speed);
    }

    private void Leave()
    {
        state = State.None;
        stateTime = 0f;
        SetCrouched(false);
        capsule.enabled = true;
        airborneSince = Time.time;
        cornerTime    = -1f;
        lookingOut    = false;
        bar           = null;
        vine          = null;
        vineClimbing  = false;
        barQueued     = false;
    }

    private void LeaveToGround(Vector3 velocity, float blend = 0.15f)
    {
        Leave();
        movement.EndExternalMotion(velocity, true);
        ResetWallMemory();
        wasGrounded = true;
        Play("Locomotion", blend);
    }

    private void LeaveToAir(Vector3 velocity, string clip = "JumpFall", float blend = 0.18f, float steerLock = 0f, bool restoreDoubleJump = true)
    {
        Leave();
        movement.Launch(velocity, steerLock, restoreDoubleJump);
        SetClipSpeed(1f);
        SetFlightPhase(velocity.y);
        wasGrounded = false;
        if (clip != null)
            Play(clip, blend);
    }

    // O voo do pulo carregado não é um loop: o quadro vem da velocidade vertical (estica subindo, encolhe no
    // alto, procura o chão descendo), então serve para qualquer altura
    private void SetFlightPhase(float verticalSpeed)
    {
        if (animator != null)
            animator.SetFloat(PhaseHash, Mathf.InverseLerp(12f, -13f, verticalSpeed));
    }

    // Interrompido (dano, golpe, retrocesso): quem interrompeu escolhe a animação
    private void Cancel()
    {
        bool grounded = OnGround(state);
        Vector3 velocity = movement.PlanarVelocity;
        Leave();
        if (movement.ExternallyDriven)
            movement.EndExternalMotion(grounded ? velocity : velocity * 0.3f, grounded);
    }

    private void OnTeleported()
    {
        if (IsActive)
            Leave();
        ResetWallMemory();
        jumpBufferedUntil = coyoteUntil = crouchBufferedUntil = droppedUntil = -1f;
    }

    // Atacar ou esquivar no meio do parkour. Devolve se o combate pode começar agora.
    // attack: foi um golpe (pendurado na beirada ou na barra, só um golpe solta; esquivar ali não faz nada)
    public bool YieldToCombat(bool attack = false)
    {
        if (!IsActive)
            return true;
        bool hanging = attack && (state == State.LedgeHang || state == State.BarSwing || state == State.BarLeap);
        if ((IsCommitted && !hanging) || (state == State.LandRoll && stateTime < 0.45f) || (state == State.HeroLand && stateTime < 0.25f))
            return false;
        YieldedFrom = state;
        YieldedAt   = Time.time;
        Cancel();
        return true;
    }

    // Movimento que o combate acabou de interromper: o golpe pode sair diferente de um deslize ou da parede
    public State YieldedFrom { get; private set; }
    public float YieldedAt { get; private set; } = -1f;

    private void ResetWallMemory()
    {
        hasLastWall = false;
        hasJumpWall = false;
        usedWallUp  = false;
    }

    private void SetCrouched(bool crouched)
    {
        float height = crouched ? standHeight * 0.5f : standHeight;
        if (Mathf.Approximately(capsule.height, height))
            return;
        capsule.height = height;
        capsule.center = new Vector3(standCenter.x, standCenter.y - (standHeight - height) * 0.5f, standCenter.z);
    }

    private Vector3 InputDirection
    {
        get
        {
            Vector3 wish = movement.InputDirection;
            return wish.sqrMagnitude > 0.01f ? wish.normalized : Vector3.zero;
        }
    }

    // Direcional contra a parede: quem faz isso quer subir ou ficar nela
    private bool PushingInto(Vector3 normal) => Vector3.Dot(InputDirection, -normal) > 0.4f;

    private float Momentum01 => momentum != null ? momentum.Amount : 0f;

    private void Earn(string move, float amount, bool exact = false)
    {
        if (momentum != null)
            momentum.Gain(move, amount, exact);
    }

    private void Face(Vector3 direction, float dt, float sharpness = 14f)
    {
        direction.y = 0f;
        if (direction.sqrMagnitude > 1e-4f)
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(direction), 1f - Mathf.Exp(-sharpness * dt));
    }

    // ---- No chão ----

    private void UpdateGrounded()
    {
        ResetWallMemory();
        jumpBufferedUntil = coyoteUntil = droppedUntil = -1f;
        float speed = movement.PlanarVelocity.magnitude;
        carried     = speed;

        // Com C, uma passagem baixa logo à frente se atravessa a qualquer velocidade: sem isso, quem parou nela ficava preso
        Vector3 ahead = movement.HasMoveInput ? InputDirection : transform.forward;
        bool dive     = speed < slideMinSpeed && (input.CrouchPressed || (input.CrouchHeld && movement.HasMoveInput)) && LowPassage(ahead, 2.5f);
        if (input.CrouchPressed || dive || (Time.time <= crouchBufferedUntil && speed >= slideMinSpeed))
        {
            crouchBufferedUntil = -1f;
            if (dive)
                StartGroundSlide(Mathf.Max(speed, 6f), ahead);
            else if (speed >= slideMinSpeed)
                StartGroundSlide(speed, movement.PlanarVelocity.normalized);
            else
                StartCharging();
            return;
        }

        // Parado contra o obstáculo com Shift também conta: quem bateu nele sobe, em vez de ficar empurrando
        bool sprinting = autoVaultWhileSprinting && movement.IsSprinting && (speed > movement.moveSpeed || speed < 1.5f);
        if (!input.JumpPressed && !sprinting)
            return;
        Vector3 direction = movement.HasMoveInput ? InputDirection : transform.forward;
        float reach = input.JumpPressed ? 2f : Mathf.Clamp(speed * 0.17f, 1f, 2.4f); // embalado, começa mais longe e cruza sem frear
        if (!sensor.FindObstacle(transform.position, direction, reach, capsule.stepOffset + 0.12f, mantleMaxHeight, out ParkourSensor.Obstacle obstacle))
            return;
        if (obstacle.height <= vaultMaxHeight && obstacle.depth <= 1.3f && obstacle.open && speed > 3f && StartVault(obstacle, speed))
            return;
        if (obstacle.canStand && obstacle.depth > 0.35f && obstacle.distance < 2f)
            StartMantle(obstacle, speed);
    }

    private bool StartVault(ParkourSensor.Obstacle obstacle, float speed)
    {
        // O alto do arco fica no meio do obstáculo: sobra atrás a mesma distância que havia na frente
        float approach = Mathf.Max(obstacle.distance, 0.9f);
        float length   = approach * 2f + obstacle.depth;
        Vector3 end    = transform.position - obstacle.normal * (length - approach + obstacle.distance);
        float drop     = float.IsNaN(obstacle.farGround) ? float.PositiveInfinity : transform.position.y - obstacle.farGround;
        pathEndsOnGround = Mathf.Abs(drop) < 0.5f;
        end.y = pathEndsOnGround ? obstacle.farGround : transform.position.y;
        if (!sensor.HasRoom(end, standHeight, 0.35f))
            return false;
        pathStart     = transform.position;
        pathEnd       = end;
        pathDirection = -obstacle.normal;
        // Obstáculo baixo: passa sentado. Disparando ou com um tampo comprido: mergulho com as duas mãos. No resto, uma mão
        bool low  = obstacle.height < 0.95f;
        bool kong = vaultKong = !low && (speed > movement.moveSpeed + 1.5f || obstacle.depth > 0.9f);
        pathTime  = low ? SitTime : kong ? KongTime : VaultTime;
        // Cada clipe apoia a mão numa altura: o arco sobe o bastante para ela cair no tampo
        pathRise  = Mathf.Max(0.15f, obstacle.height - (low ? 0.39f : kong ? 0.47f : 0.53f));
        pathRate  = Mathf.Clamp(speed * pathTime / length, 0.9f, 2.4f);
        // Sai um pouco mais rápido do que entrou: passar por cima compensa mais do que desviar
        Earn("Obstáculo", 0.13f);
        pathExitSpeed = Mathf.Max(Mathf.Min(speed + 1f, movement.TopSpeed), 5f);
        if (!low && !kong)
            vaultMirrored = !vaultMirrored;         // muretas seguidas: uma mão, depois a outra
        BeginPath(State.Vault, low ? "P-VaultSlide" : kong ? "P-VaultKong" : vaultMirrored ? "P-VaultMirror" : "P-Vault", 0.08f);
        return true;
    }

    private void StartMantle(ParkourSensor.Obstacle obstacle, float speed)
    {
        float inside  = Mathf.Min(1.25f, obstacle.depth * 0.6f);
        pathStart     = transform.position;
        pathEnd       = obstacle.face - obstacle.normal * inside;
        pathApproach  = Mathf.Max(0f, obstacle.distance - 0.4f);
        pathDirection = -obstacle.normal;
        pathRate      = Mathf.Lerp(1f, 1.6f, Mathf.InverseLerp(2f, 11f, speed));
        pathExitSpeed = Mathf.Clamp(speed, 4f, input.SprintHeld ? movement.TopSpeed : movement.moveSpeed); // disparando, sobe sem perder o embalo
        Earn("Subida", 0.08f);
        pathEndsOnGround = true;
        BeginPath(State.Mantle, "P-Mantle", 0.1f);
    }

    private void BeginPath(State next, string clip, float blend)
    {
        Enter(next, clip, blend, pathRate);
        capsule.enabled = false;
        movement.SetExternalVelocity(pathDirection * pathExitSpeed);
        Vaulted?.Invoke();
    }

    private void UpdatePath()
    {
        float duration = (state == State.Vault ? pathTime : state == State.Mantle ? MantleTime : ClimbTime) / pathRate;
        float t        = Mathf.Clamp01(stateTime / duration);
        Vector3 total  = pathEnd - pathStart;
        Vector3 flat   = new Vector3(total.x, 0f, total.z);
        Vector3 position;
        if (state == State.Vault)
            position = Vector3.Lerp(pathStart, pathEnd, t) + Vector3.up * (pathRise * Mathf.Pow(Mathf.Max(0f, Mathf.Sin(Mathf.PI * t)), 1.5f));
        else if (state == State.Mantle)
        {
            Vector3 near = pathDirection * Mathf.Min(pathApproach, flat.magnitude);
            position = pathStart + near * Smooth(0f, 0.35f, t) + (flat - near) * Smooth(0.35f, 1f, t) + Vector3.up * (total.y * Smooth(0f, 0.55f, t));
        }
        else
            position = pathStart + flat * Smooth(0.45f, 1f, t) + Vector3.up * (total.y * Smooth(0f, 0.74f, t));
        transform.position = position;
        Face(pathDirection, Time.deltaTime, 20f);

        // Espaço no meio do movimento fica guardado e sai assim que o corpo está livre
        // (na beirada só perto do fim: quem aperta várias vezes para subir não quer ser lançado de lá de cima)
        if (input.JumpPressed)
        {
            input.JumpPressed = false;
            if (state != State.LedgeClimb || t > 0.8f)
                jumpBufferedUntil = Time.time + 0.3f;
        }
        if (Time.time <= jumpBufferedUntil && t > (state == State.Vault ? 0.55f : 0.86f))
        {
            Vector3 leap = pathDirection * Mathf.Max(pathExitSpeed, 5f);
            leap.y = Mathf.Sqrt(2f * movement.jumpHeight * -movement.gravity);
            LeaveToAir(leap, "JumpFlip");
            return;
        }
        if (t < 1f)
            return;
        Vector3 exit = movement.HasMoveInput && Vector3.Dot(InputDirection, pathDirection) > -0.2f ? pathDirection * pathExitSpeed : pathDirection * 1.5f;
        if (pathEndsOnGround)
            LeaveToGround(exit, 0.12f);
        else
            LeaveToAir(exit);
    }

    private static float Smooth(float a, float b, float t)
    {
        float x = Mathf.Clamp01((t - a) / (b - a));
        return x * x * (3f - 2f * x);
    }

    // ---- No ar ----

    private void UpdateAirborne()
    {
        if (wasGrounded)
            airborneSince = Time.time;
        Vector3 position = transform.position;
        Vector3 velocity = movement.PlanarVelocity;
        float vy         = movement.VerticalVelocity;
        Vector3 wish     = InputDirection;
        carried          = velocity.magnitude;
        SetFlightPhase(vy);
        if (input.CrouchPressed && carried >= slideLandingSpeed)
            crouchBufferedUntil = Time.time + 0.25f;    // agachou um instante antes de tocar o chão: chega escorregando

        if (input.JumpPressed)
        {
            if (Time.time <= coyoteUntil && (coyoteAlong.sqrMagnitude > 1f || CanKick(coyoteNormal)))
            {
                WallJump(coyoteNormal, coyoteAlong);
                return;
            }
            // Com uma parede ao alcance, o Espaço salta dela. Indo contra a parede ou olhando para ela, ele nunca chuta
            // para trás: é quem quer subir, e o que vale é o pulo duplo
            bool near = NearestWall(position, 1.05f, out Vector3 nearNormal);
            if (near && CanKick(nearNormal) && Time.time - airborneSince > 0.12f)
            {
                WallJump(nearNormal, Vector3.ProjectOnPlane(velocity, nearNormal));
                return;
            }
            // O Espaço que vai virar pulo duplo não fica guardado: ele sairia de novo ao encostar na parede
            if (!movement.CanDoubleJump)
                jumpBufferedUntil = Time.time + movement.jumpBufferTime;
        }

        Vector3 heading = wish != Vector3.zero ? wish : velocity.sqrMagnitude > 1f ? velocity.normalized : transform.forward;
        if (Time.time < droppedUntil && wish == Vector3.zero)
            heading = transform.forward;    // soltou de propósito: cai olhando para a parede, e a próxima beirada vale
        if (TryGrabBar(heading, vy) || TryGrabLedge(heading, vy))
            return;
        if (wish == Vector3.zero || Time.time < wallReadyTime)
            return;
        float ground = sensor.GroundDistance(position, 1.5f);
        if (TryWallRun(velocity, wish, vy, ground))
            return;

        // Parede de frente
        if (!sensor.FindWall(position, wish, 1f, true, out Vector3 point, out Vector3 normal) || Vector3.Dot(wish, -normal) < 0.6f)
            return;
        if (!(usedWallUp && IsLastWall(point, normal)) && vy > -3f && sensor.Cast(position + Vector3.up * 3.1f, -normal, 1.4f, out _))
            StartWallRunUp(point, normal, vy);
        else if (vy < -0.5f && ground > 0.7f)
            StartWallSlide(point, normal, -vy);
    }

    private bool NearestWall(Vector3 position, float distance, out Vector3 normal)
    {
        normal = Vector3.zero;
        float best = float.MaxValue;
        for (int i = 0; i < 8; i++)
        {
            Vector3 direction = Quaternion.AngleAxis(i * 45f, Vector3.up) * transform.forward;
            if (!sensor.FindWall(position, direction, distance, false, out Vector3 point, out Vector3 n))
                continue;
            float d = Vector3.Dot(position - point, n);
            if (d < best)
            {
                best   = d;
                normal = n;
            }
        }
        return best < float.MaxValue;
    }

    // ---- Correr na parede ----

    private bool TryWallRun(Vector3 velocity, Vector3 wish, float vy, float ground)
    {
        float speed = velocity.magnitude;
        if (speed < wallRunMinSpeed || vy < -9f || ground < 0.35f)
            return false;
        Vector3 forward = velocity / speed;
        for (int i = 0; i < 6; i++)
        {
            float angle = (i % 2 == 0 ? 1f : -1f) * (90f - 25f * (i / 2)); // de lado primeiro, depois mais para a frente
            Vector3 direction = Quaternion.AngleAxis(angle, Vector3.up) * forward;
            if (!sensor.FindWall(transform.position, direction, 1.25f, true, out Vector3 point, out Vector3 normal))
                continue;
            Vector3 tangent = Vector3.ProjectOnPlane(forward, normal);
            if (Vector3.Dot(forward, -normal) > 0.75f || Vector3.Dot(forward, normal) > 0.35f || tangent.sqrMagnitude < 0.01f)
                continue;
            tangent.Normalize();
            if (Vector3.Dot(wish, tangent) < 0.3f || IsLastWall(point, normal))
                continue;

            StartWallRun(point, normal, tangent, speed, Mathf.Clamp(vy * 0.4f + 1.8f, 0.5f, 4f));
            return true;
        }
        return false;
    }

    private void StartWallRun(Vector3 point, Vector3 normal, Vector3 tangent, float speed, float rise)
    {
        along      = tangent;
        wallNormal = normal;
        wallPoint  = point;
        side       = Vector3.Dot(Vector3.Cross(Vector3.up, tangent), -normal) > 0f ? 1f : -1f;
        runSpeed   = Mathf.Clamp(speed, wallRunSpeed, movement.TopSpeed);
        vertical   = rise;
        Earn("Corrida na parede", 0.1f);
        Enter(State.WallRun, side > 0f ? "P-WallRun-R" : "P-WallRun-L", 0.12f, runSpeed / WallRunClipSpeed);
    }

    // A mesma parede só vale de novo depois de tocar o chão ou outra parede
    private bool IsLastWall(Vector3 point, Vector3 normal) => hasLastWall && SamePlane(point, normal, lastWallPoint, lastWallNormal);

    private static bool SamePlane(Vector3 pointA, Vector3 normalA, Vector3 pointB, Vector3 normalB)
    {
        return Vector3.Dot(normalA, normalB) > 0.95f && Mathf.Abs(Vector3.Dot(pointA - pointB, normalA)) < 0.4f;
    }

    private void RememberWall()
    {
        hasLastWall    = true;
        lastWallNormal = wallNormal;
        lastWallPoint  = wallPoint;
    }

    private void UpdateWallRun(float dt)
    {
        if (input.JumpPressed || Time.time <= jumpBufferedUntil)
        {
            WallJump(wallNormal, along * runSpeed);
            return;
        }
        if (sensor.FindWall(transform.position, -wallNormal, WallSide + 0.7f, false, out Vector3 point, out Vector3 normal))
        {
            lostTime   = 0f;
            wallPoint  = point;
            wallNormal = Vector3.Slerp(wallNormal, normal, 1f - Mathf.Exp(-12f * dt)).normalized; // acompanha paredes curvas
            along      = Vector3.ProjectOnPlane(along, wallNormal).normalized;
        }
        else
            lostTime += dt;
        releasedTime = Vector3.Dot(movement.MoveDirection, along) > 0.1f ? 0f : releasedTime + dt;

        if (momentum != null)
        {
            momentum.Build(0.1f);
            runSpeed = Mathf.Max(runSpeed, Mathf.MoveTowards(runSpeed, movement.TopSpeed, 3f * momentum.Amount * dt));
        }
        carried   = runSpeed;
        vertical += wallRunGravity * (1f - 0.3f * Momentum01) * dt;
        float gap = Vector3.Dot(transform.position - wallPoint, wallNormal);
        Vector3 toLane = wallNormal * Mathf.Clamp((WallSide - gap) * 9f, -5f, 5f);
        CollisionFlags contact = capsule.Move((along * runSpeed + toLane + Vector3.up * vertical) * dt);
        Face(along, dt);
        movement.SetExternalVelocity(along * runSpeed);
        Step(0.733f / 2f * WallRunClipSpeed / runSpeed, dt);

        bool blocked = sensor.FindWall(transform.position, along, 0.9f, false, out _, out Vector3 ahead) && Vector3.Dot(ahead, along) < -0.6f;
        if (vertical < 0f && ((contact & CollisionFlags.Below) != 0 || sensor.GroundDistance(transform.position, 0.3f) < 0.12f))
        {
            LeaveToGround(along * runSpeed);
            return;
        }
        // Direcional contra a parede: vira a corrida para cima. Quina: segue subindo pela parede que apareceu à frente.
        // As duas gastam a subida, que só volta no chão, numa beirada ou numa barra
        if (!usedWallUp && stateTime > 0.15f && lostTime <= 0f && Vector3.Dot(InputDirection, -wallNormal) > 0.85f)
        {
            StartWallRunUp(wallPoint, wallNormal, Mathf.Max(vertical, 0f));
            return;
        }
        if (blocked && !usedWallUp && sensor.FindWall(transform.position, along, 0.9f, true, out Vector3 corner, out ahead))
        {
            StartWallRunUp(corner, ahead, Mathf.Max(vertical, 0f));
            return;
        }
        float longest = wallRunTime * (1f + (momentum != null ? momentum.wallTimeBonus * momentum.Amount : 0f));
        if (stateTime < longest && lostTime < 0.07f && releasedTime < 0.2f && !blocked)
            return;
        RememberWall();
        coyoteNormal = wallNormal;
        coyoteAlong  = along * runSpeed;
        LeaveToAir(blocked ? Vector3.up * vertical : along * runSpeed + wallNormal * 0.8f + Vector3.up * vertical);
        coyoteUntil = Time.time + wallCoyoteTime;
    }

    private void Step(float interval, float dt)
    {
        stepTimer += dt;
        if (stepTimer < interval)
            return;
        stepTimer -= interval;
        if (steps != null)
            steps.ExternalStep();
    }

    // Subir correndo uma parede de frente: rende uns 2,5 m e acaba num apoio, num salto ou escorregando
    private void StartWallRunUp(Vector3 point, Vector3 normal, float vy)
    {
        usedWallUp = true;
        wallNormal = normal;
        wallPoint  = point;
        // A velocidade da corrida vira altura
        vertical   = Mathf.Max(vy, wallUpSpeed + wallUpCarry * Mathf.InverseLerp(movement.moveSpeed, movement.sprintTopSpeed + 3.8f, carried));
        wallKicked = false;
        RememberKeys(normal);
        RememberWall();
        Enter(State.WallRunUp, "P-WallRun-Up", 0.1f, 1.4f);
    }

    private void UpdateWallRunUp(float dt)
    {
        if (input.JumpPressed && stateTime > 0.08f)
        {
            input.JumpPressed = false;
            UpdateLook(wallNormal);
            if (lookingOut)
            {
                JumpOut();
                return;
            }
            // Olhando para a parede, o Espaço é mais um impulso para cima (gasta o pulo duplo). Depois dele, não faz nada
            if (!wallKicked && movement.CanDoubleJump)
            {
                wallKicked = true;
                movement.SpendDoubleJump();
                vertical = Mathf.Max(vertical, wallUpSpeed * 0.85f);
                WallStepped?.Invoke();
            }
        }
        // Soltou o direcional: freia e escorrega
        releasedTime = movement.HasMoveInput ? 0f : releasedTime + dt;
        vertical += (releasedTime > 0.1f ? wallUpGravity * 2.5f : wallUpGravity) * dt;
        SetClipSpeed(Mathf.Clamp(vertical / 5f, 0.7f, 2f));
        bool onWall = StickToWall(dt, vertical);
        if ((capsule.collisionFlags & CollisionFlags.Above) != 0)
            vertical = Mathf.Min(vertical, 0f);     // teto: sem isto ele correria parado contra a parede
        Step(0.24f, dt);
        if (TryGrabLedge(-wallNormal, Mathf.Min(vertical, 0f)))
            return;
        // Direcional para o lado: a subida vira corrida lateral, com a altura que ainda resta
        Vector3 across = Vector3.ProjectOnPlane(InputDirection, wallNormal);
        if (onWall && stateTime > 0.12f && vertical > 0.5f && across.magnitude > 0.88f)
        {
            StartWallRun(wallPoint, wallNormal, across.normalized, Mathf.Max(wallRunSpeed, carried * 0.9f), Mathf.Clamp(vertical * 0.5f, 1.5f, 4f));
            return;
        }
        lostTime = onWall ? 0f : lostTime + dt;     // uma fresta ou um quadro sem parede não derruba ninguém
        if (lostTime > 0.08f)
            LeaveToAir(Vector3.up * Mathf.Min(vertical, 4f));
        else if (vertical < 0.5f)
            StartWallSlide(wallPoint, wallNormal, 0f);
    }

    // ---- Deslizar pela parede ----

    private void StartWallSlide(Vector3 point, Vector3 normal, float fallSpeed)
    {
        wallNormal = normal;
        wallPoint  = point;
        vertical   = -Mathf.Min(fallSpeed, 8f);
        along      = Vector3.zero;
        // Caindo contra a parede o corpo bate e amassa; no fim da subida ele já está nela e só cede
        bool impact = fallSpeed > 0.4f;
        if (impact)
            RememberKeys(normal);
        UpdateLook(normal);
        bool buffered = Time.time <= jumpBufferedUntil && lookingOut;
        slideLean = slideFast = 0f;
        SetSlideBlend();
        Enter(State.WallSlide, impact ? "P-WallSlideIn" : "P-WallSlide", impact ? 0.07f : 0.22f);
        if (buffered)
            JumpOut();
    }

    private void UpdateWallSlide(float dt)
    {
        UpdateLook(wallNormal);
        Vector2 keys = WallKeys(wallNormal);
        if (input.JumpPressed)
        {
            input.JumpPressed = false;
            if (lookingOut)
            {
                JumpOut();
                return;
            }
            if (ReachUpFromSlide(keys.x))
                return;
        }
        // Com W ele procura sozinho um apoio logo acima, de tempos em tempos
        moveHeld = keys.y > 0.5f ? moveHeld + dt : 0f;
        if (moveHeld > holdDelay.x)
        {
            moveHeld = 0f;
            if (ReachUpFromSlide(keys.x))
                return;
        }
        // A parede não segura ninguém: o corpo desce sempre, o lado leva junto, e com Shift solta o peso
        vertical = Mathf.MoveTowards(vertical, input.SprintHeld ? -wallSlideFastSpeed : -wallSlideSpeed, 16f * dt);
        along = Vector3.MoveTowards(along, Mathf.Abs(keys.x) > 0.4f ? WallRight * (Mathf.Sign(keys.x) * wallSlideSteer) : Vector3.zero, 9f * dt);
        SetClipSpeed(Mathf.Clamp(-vertical / wallSlideSpeed, 0.8f, 1.45f));
        slideLean = Mathf.MoveTowards(slideLean, wallSlideSteer > 0f ? Vector3.Dot(along, transform.right) / wallSlideSteer : 0f, 5f * dt);
        slideFast = Mathf.MoveTowards(slideFast, Mathf.InverseLerp(wallSlideSpeed + 0.5f, wallSlideFastSpeed, -vertical), 4f * dt);
        SetSlideBlend();
        bool onWall = StickToWall(dt, vertical, along);
        if (sensor.GroundDistance(transform.position, 0.5f) < 0.12f)
        {
            LeaveToGround(Vector3.zero, 0.2f);
            return;
        }
        // Os pés chegaram ao topo de um apoio: sem isto a cápsula encalharia na quina dele
        if (sensor.GroundDistance(transform.position - wallNormal * 0.3f, 0.5f) < 0.12f)
        {
            capsule.Move(-wallNormal * 0.2f);
            LeaveToGround(Vector3.zero, 0.2f);
            return;
        }
        lostTime = onWall ? 0f : lostTime + dt;
        if (lostTime < 0.06f && !input.CrouchPressed)
            return;
        if (input.CrouchPressed)
            wallReadyTime = Time.time + 0.45f;
        LeaveToAir(wallNormal * 0.3f + Vector3.up * vertical);
        coyoteNormal = wallNormal;
        coyoteAlong  = Vector3.zero;
        coyoteUntil  = Time.time + wallCoyoteTime;
        grabReadyTime = Time.time + 0.2f;
    }

    private void SetSlideBlend()
    {
        if (animator == null)
            return;
        animator.SetFloat(SideHash, slideLean);
        animator.SetFloat(FastHash, slideFast);
    }

    // Mantém o corpo na distância da animação e sobe ou desce. Devolve se ainda há parede.
    private bool StickToWall(float dt, float verticalSpeed, Vector3 lateral = default)
    {
        bool found = sensor.FindWall(transform.position, -wallNormal, 1.4f, false, out Vector3 point, out Vector3 normal);
        if (found)
        {
            wallPoint  = point;
            wallNormal = normal;
        }
        float gap = Vector3.Dot(transform.position - wallPoint, wallNormal);
        capsule.Move((wallNormal * Mathf.Clamp((Wall - gap) * 12f, -5f, 5f) + Vector3.up * verticalSpeed + lateral) * dt);
        Face(-wallNormal, dt, 18f);
        movement.SetExternalVelocity(Vector3.zero);
        return found;
    }

    // ---- Saltar da parede ----

    private void WallJump(Vector3 normal, Vector3 along)
    {
        along.y = 0f;
        Vector3 direction = normal;
        Vector3 wish = InputDirection;
        if (Vector3.Dot(FlatView, normal) > 0.3f)
            direction = FlatView;                               // olhando para fora, salta para lá
        else if (wish != Vector3.zero && Vector3.Dot(wish, normal) > -0.5f)
            direction = (normal + wish * 0.7f).normalized;      // o direcional entorta o salto, sem virar de volta para a parede
        LeapOff(normal, along.sqrMagnitude > 9f ? along * 0.97f + normal * wallJumpAway : direction * (wallJumpAway + 1f), 1f);
    }

    private void LeapOff(Vector3 normal, Vector3 velocity, float height)
    {
        input.JumpPressed = false;
        wallNormal = normal;
        if (!IsActive)
            wallPoint = transform.position - normal * WallSide;
        wallPoint.y = transform.position.y + 0.5f;
        RememberWall();
        // Repetir na mesma parede rende menos e não devolve o pulo duplo: para subir sem parar é preciso duas paredes
        bool repeated  = hasJumpWall && SamePlane(wallPoint, normal, jumpWallPoint, jumpWallNormal);
        hasJumpWall    = true;
        jumpWallPoint  = wallPoint;
        jumpWallNormal = normal;

        velocity = Vector3.ClampMagnitude(velocity, movement.TopSpeed);
        Earn("Salto da parede", repeated ? 0.03f : 0.13f);
        Vector3 flat = velocity;
        velocity.y = Mathf.Sqrt(2f * wallJumpHeight * height * (repeated ? 0.7f : 1f) * -movement.gravity);

        bool facingWall = Vector3.Dot(transform.forward, -normal) > 0.6f;
        float side = Vector3.Dot(transform.right, -normal);
        string kick = lookingOut && lookSide < 0f ? "P-WallKick-L" : "P-WallKick";
        capsule.enabled = true;
        if (facingWall)
        {
            // O clipe começa de frente para a parede e vira no ar: a raiz gira já, e o corpo gira na animação
            movement.SnapFacing(flat, 180f);
            LeaveToAir(velocity, null, 0f, wallJumpSteerLock, !repeated);
            Play(kick, 0f);
        }
        else
            LeaveToAir(velocity, side > 0f ? "P-WallJump-R" : "P-WallJump-L", 0.06f, wallJumpSteerLock, !repeated);
        coyoteUntil   = -1f;
        grabReadyTime = Time.time + 0.15f;
        WallJumped?.Invoke();
    }

    // ---- Beiradas ----

    private Vector3 HangPosition => ledge.edge + ledge.normal * Wall - Vector3.up * Hang;

    private bool TryGrabLedge(Vector3 heading, float vy)
    {
        if (Time.time < grabReadyTime || vy > 5f)
            return false;
        float highest = Time.time < droppedUntil ? Mathf.Min(3.05f, droppedHeight - 0.4f - transform.position.y) : 3.05f;
        if (highest < 0.6f || !sensor.FindLedge(transform.position, heading, 1.05f, 0.5f, highest, out ParkourSensor.Ledge found) || Vector3.Dot(heading, -found.normal) < 0.35f)
            return false;
        float height = found.edge.y - transform.position.y;
        if (height < 1.9f)
        {
            // Quase lá: apoia e sobe (só com o direcional para a frente; subindo rápido, o próprio pulo resolve)
            if (vy > 2f || !movement.HasMoveInput || !found.canStand || found.depth < 0.35f || sensor.GroundDistance(transform.position, 1f) < 0.4f)
                return false;
            ledge = found;
            var obstacle = new ParkourSensor.Obstacle
            {
                face = found.edge, normal = found.normal, height = height, depth = found.depth,
                distance = Vector3.Dot(transform.position - found.edge, found.normal), canStand = true,
            };
            StartMantle(obstacle, Mathf.Max(7f, carried));
            return true;
        }
        ledge = found;
        Vector3 hang = HangPosition;
        bool feetBlocked = sensor.GroundDistance(hang + Vector3.up * 1f, 1.1f) < 1f;
        if (feetBlocked)                    // baixo demais para pendurar: sobe direto
        {
            if (!found.canStand)
                return false;
            StartLedgeClimb();
            return true;
        }
        if (!sensor.HasRoom(hang, standHeight, 0.3f) && !HasHangRoom(hang, found.normal))
            return false;
        Enter(State.LedgeHang, "P-LedgeGrab", 0.07f);
        capsule.enabled = false;
        grabbing  = true;
        hangClip  = "P-LedgeGrab";
        moveHeld  = edgeHeld = 0f;
        moveWish  = 0;
        shimmy    = 0f;
        RememberKeys(found.normal);
        pathStart = transform.position;
        movement.SetExternalVelocity(Vector3.zero);
        ResetWallMemory();
        LedgeGrabbed?.Invoke();
        return true;
    }

    private void UpdateLedgeHang(float dt)
    {
        if (cornerTime >= 0f)
        {
            UpdateCorner(dt);
            return;
        }

        UpdateLook(ledge.normal);
        Vector2 keys  = WallKeys(ledge.normal);
        Vector3 right = LedgeRight;
        bool jump = (input.JumpPressed || Time.time <= jumpBufferedUntil) && stateTime > 0.1f;
        if (jump)
        {
            jumpBufferedUntil = -1f;
            input.JumpPressed = false;
            wallNormal = ledge.normal;
            wallPoint  = ledge.edge;
            if (lookingOut)
            {
                JumpOut();
                return;
            }
        }
        if (input.CrouchPressed)
        {
            // C desce rente à parede e agarra o apoio seguinte, se houver
            input.CrouchPressed = false;
            LeaveToAir(ledge.normal * 0.15f + Vector3.down * 1f, "P-LedgeDrop");
            droppedHeight = ledge.edge.y;
            droppedUntil  = Time.time + 1.5f;
            grabReadyTime = Time.time + 0.1f;
            return;
        }
        if (MoveBetweenHolds(keys, jump))
            return;

        // Andar pendurado: cada passo confere se a beirada continua; na ponta, vira a quina ou passa para o apoio do lado
        bool seeking = moveWish == 1 && seekSide != 0f;
        float wanted = stateTime <= 0.3f ? 0f : seeking ? seekSide : Mathf.Abs(keys.x) > 0.5f ? Mathf.Sign(keys.x) : 0f;
        if (wanted != 0f)
        {
            Vector3 next = HangPosition + right * (wanted * shimmySpeed * dt);
            Vector3 body = next + right * (wanted * 0.35f);
            bool holds   = sensor.FindLedge(body, -ledge.normal, 1.1f, Hang - 0.3f, Hang + 0.3f, out _)
                           & sensor.FindLedge(next, -ledge.normal, 1.1f, Hang - 0.3f, Hang + 0.3f, out ParkourSensor.Ledge ahead);
            if (holds && Vector3.Dot(ahead.normal, ledge.normal) > 0.7f && HasHangRoom(body, ledge.normal))
            {
                ledge    = ahead;
                edgeHeld = 0f;
            }
            else if (!seeking && StartCorner(right * wanted, wanted))
                return;
            else
            {
                edgeHeld += dt;
                if (edgeHeld > holdDelay.x && StartSideHop(right * wanted, true, seeking ? 0f : -1.2f))
                    return;
                if (edgeHeld > holdDelay.x)
                    edgeHeld = 0f;
                wanted = 0f;
            }
        }
        shimmy = wanted;
        PlayHang(lookingOut ? (lookSide > 0f ? "P-LedgeLook-R" : "P-LedgeLook-L") : wanted > 0f ? "P-LedgeRight" : wanted < 0f ? "P-LedgeLeft" : hangClip == "P-LedgeGrab" ? "P-LedgeGrab" : "P-LedgeHang");

        carried = Mathf.MoveTowards(carried, 0f, 6f * dt);      // pendurado, a velocidade da chegada se perde
        // Chega à pegada em um décimo de segundo, sem teleporte
        float t = grabbing ? Smooth(0f, 0.12f, stateTime) : 1f;
        grabbing = t < 1f;
        transform.position = Vector3.Lerp(pathStart, HangPosition, t);
        Face(-ledge.normal, dt, 18f);
    }

    private void PlayHang(string clip, float speed = 1f)
    {
        if (clip == hangClip)
            return;
        hangClip = clip;
        SetClipSpeed(shimmySpeed / ShimmyClipSpeed * speed);
        Play(clip, 0.15f);
    }

    // ---- Quinas ----

    private Vector3 LedgeRight => Vector3.Cross(Vector3.up, -ledge.normal);

    private static Vector3 HangAt(ParkourSensor.Ledge at) => at.edge + at.normal * Wall - Vector3.up * Hang;

    private bool StartCorner(Vector3 direction, float turnSide)
    {
        Vector3 origin = HangPosition;
        // Por dentro: há outra parede logo à frente, com beirada na mesma altura
        bool found = sensor.FindLedge(origin, direction, 1.3f, Hang - 0.25f, Hang + 0.25f, out ParkourSensor.Ledge next)
                     && Vector3.Dot(next.normal, -direction) > 0.8f;
        if (!found)
        {
            // Por fora: a beirada acaba e continua do outro lado da quina
            float end = -1f;
            for (float d = 0.1f; d <= 1f && end < 0f; d += 0.1f)
                if (!sensor.FindLedge(origin + direction * d, -ledge.normal, 1.1f, Hang - 0.3f, Hang + 0.3f, out _))
                    end = d;
            if (end < 0f)
                return false;
            Vector3 beyond = origin + direction * (end + 0.6f) - ledge.normal * (Wall + 0.42f);
            found = sensor.FindLedge(beyond, -direction, 1.2f, Hang - 0.25f, Hang + 0.25f, out next) && Vector3.Dot(next.normal, direction) > 0.8f;
        }
        if (!found || !HasHangRoom(HangAt(next), next.normal))
            return false;
        cornerFrom = ledge;
        cornerTo   = next;
        cornerTime = 0f;
        PlayHang(turnSide > 0f ? "P-LedgeRight" : "P-LedgeLeft", 1.25f);
        return true;
    }

    // As mãos acompanham a borda até a quina e seguem pela outra face, com o corpo girando em volta
    private void UpdateCorner(float dt)
    {
        cornerTime += dt;
        float t = Smooth(0f, 1f, cornerTime / CornerTime);
        Vector3 move  = Vector3.ProjectOnPlane(cornerTo.edge - cornerFrom.edge, cornerFrom.normal);
        Vector3 pivot = cornerFrom.edge + new Vector3(move.x, 0f, move.z);
        Vector3 edge  = Vector3.Lerp(Vector3.Lerp(cornerFrom.edge, pivot, t), Vector3.Lerp(pivot, cornerTo.edge, t), t);
        Vector3 normal = Vector3.Slerp(cornerFrom.normal, cornerTo.normal, t).normalized;
        transform.position = edge + normal * Wall - Vector3.up * Hang;
        Face(-normal, dt, 25f);
        if (cornerTime < CornerTime)
            return;
        ledge      = cornerTo;
        cornerTime = -1f;
        grabbing   = false;
        stateTime  = 0.35f;     // já está seguro na beirada: dá para continuar andando
    }

    // ---- De uma beirada para outra ----

    // Procura para o lado: de preferência uma beirada separada desta; senão, avança pela mesma (menos com onlyAcross).
    // lowest: quanto abaixo desta ela pode estar; shortest: o menor avanço que vale pela mesma
    private bool StartSideHop(Vector3 direction, bool onlyAcross = false, float lowest = -1.2f, float shortest = 1.1f)
    {
        Vector3 origin = HangPosition, last = ledge.edge;
        bool gap = false, hasSame = false, found = false;
        ParkourSensor.Ledge same = default, target = default;
        for (float d = 0.4f; d <= ledgeHopReach && !found; d += 0.2f)
        {
            if (!sensor.FindLedge(origin + direction * d, -ledge.normal, 1.3f, Hang + lowest - 0.05f, Hang + 1.1f, out ParkourSensor.Ledge ahead)
                || Vector3.Dot(ahead.normal, ledge.normal) < 0.7f)
            {
                gap = true;
                continue;
            }
            gap |= Mathf.Abs(ahead.edge.y - last.y) > 0.15f || Mathf.Abs(Vector3.Dot(ahead.edge - last, ledge.normal)) > 0.25f;
            last = ahead.edge;
            if (!HasHangRoom(HangAt(ahead), ahead.normal))
                continue;
            if (!gap)
            {
                if (d > shortest && d < 1.8f)
                {
                    same    = ahead;
                    hasSame = true;
                }
                continue;
            }
            // Um passo para dentro, para caberem as duas mãos
            bool inner = sensor.FindLedge(origin + direction * (d + 0.35f), -ledge.normal, 1.3f, Hang + lowest - 0.05f, Hang + 1.1f, out ParkourSensor.Ledge deeper)
                         && Mathf.Abs(deeper.edge.y - ahead.edge.y) < 0.1f && HasHangRoom(HangAt(deeper), deeper.normal);
            target = inner ? deeper : ahead;
            found  = inner || d > 0.9f;
        }
        if (!found && hasSame && !onlyAcross)
        {
            target = same;
            found  = true;
        }
        Vector3 path = target.edge - ledge.edge;
        if (!found || sensor.Cast(origin + Vector3.up * 1.25f, path.normalized, path.magnitude, out _))
            return false;
        StartHop(target, Vector3.Dot(direction, transform.right) > 0f ? "P-LedgeHopRight" : "P-LedgeHopLeft");
        return true;
    }

    private void StartHop(ParkourSensor.Ledge target, string clip)
    {
        hopTarget  = target;
        pathStart  = transform.position;
        pathEnd    = HangAt(target);
        pathRate   = Mathf.Lerp(1.25f, 1f, Mathf.InverseLerp(1f, 3f, Vector3.Distance(pathStart, pathEnd)));
        grabbing   = true;      // até as mãos chegarem
        Enter(State.LedgeHop, clip, 0.06f, pathRate);
    }

    private void UpdateLedgeHop(float dt)
    {
        if (input.JumpPressed)
            jumpBufferedUntil = Time.time + 0.3f;
        float t    = stateTime * pathRate / HopTime;
        float move = Smooth(0.22f, 0.74f, t);
        float rise = pathEnd.y - pathStart.y;
        float arc  = rise > 0.4f ? 0.12f : rise < -1.2f ? 0f : 0.3f;     // para baixo o corpo só cede
        transform.position = Vector3.Lerp(pathStart, pathEnd, move) + Vector3.up * (arc * Mathf.Sin(Mathf.PI * move));
        if (t > 0.22f)
            Face(-hopTarget.normal, dt, 16f);
        if (t > 0.72f && grabbing)
        {
            grabbing = false;
            LedgeGrabbed?.Invoke();
        }
        if (t < 1f)
            return;
        float buffered = jumpBufferedUntil;
        ledge = hopTarget;
        Enter(State.LedgeHang, "P-LedgeHang", 0.12f);
        jumpBufferedUntil = buffered;
        hangClip  = "P-LedgeHang";
        moveHeld  = edgeHeld = 0f;
        stateTime = 0.1f;
        transform.position = HangPosition;
    }

    // ---- Barras e cipós ----

    private bool TryGrabBar(Vector3 heading, float vy)
    {
        if (Time.time < grabReadyTime || vy > 8f)
            return false;
        // Disparando, a barra passa em poucos quadros e as mãos só chegariam à altura dela depois: vale a altura
        // que o pulo ainda vai ganhar, e quanto mais rápido, mais de longe os braços vão buscá-la
        Vector3 hands = transform.position + Vector3.up * (Hang - 0.2f);
        float speed   = movement.PlanarVelocity.magnitude;
        float rise    = vy > 0f ? Mathf.Min(vy * vy / (-2f * movement.gravity), 0.9f) : 0f;
        if (!SwingPoint.Find(hands, barReach + speed * 0.04f, 0.7f, 0.55f + rise, Time.time < leftVineUntil ? leftVine : null, out SwingPoint found, out Vector3 point))
            return false;
        Vector3 toBar = ParkourSensor.Flat(point - hands);
        if (Vector3.Distance(new Vector3(point.x, hands.y, point.z), hands) > 0.5f && Vector3.Dot(heading, toBar) < 0f)
            return false;       // já passou dela
        Vector3 hang = point - Vector3.up * Hang;
        if (sensor.GroundDistance(hang + Vector3.up, 1.2f) < 1f)
            return false;       // baixa demais: os pés arrastariam
        Vector3 way = movement.PlanarVelocity;
        if (found is SwingBar rail)
        {
            Vector3 across = Vector3.Cross(rail.Axis, Vector3.up);
            way = Vector3.Dot(across, heading) >= 0f ? across : -across;
        }
        else if (way.magnitude < 2f)
            way = heading;
        TakeBar(found, point, ParkourSensor.Flat(way));
        // O corpo já é um pêndulo: o ângulo sai de onde ele está, e a velocidade com que chegou vira balanço
        float angle   = Mathf.Clamp(AngleOfBody(), -62f, 25f);
        float ahead   = Mathf.Max(0f, Vector3.Dot(movement.PlanarVelocity, barForward));
        float radians = angle * Mathf.Deg2Rad;
        GrabBar(angle, Mathf.Max(ahead * Mathf.Cos(radians) + vy * Mathf.Sin(radians), ahead * 0.75f, 2.5f), -Mathf.Min(ahead * 1.7f, 24f));
        return true;
    }

    // Balanço na barra: graus à frente da vertical, e se soltar agora é a hora exata
    public float BarAngle => state == State.BarSwing ? barAngle : 0f;
    public float BarAmplitude => state == State.BarSwing ? SwingAmplitude() : 0f;
    public bool OnVine => state == State.BarSwing && vine != null;
    public bool VineClimbing => OnVine && vineClimbing;
    public float VineGrip => OnVine ? barGrip : 0f;
    public Vector3 SwingForward => barForward;
    public bool BarGoingForward => state == State.BarSwing && barSpin > 0f;
    public bool InBarWindow => state == State.BarSwing && barSpin > 0f && barAngle > barWindow.x - 6f && barAngle < barWindow.y;

    private void TakeBar(SwingPoint next, Vector3 hand, Vector3 forward)
    {
        bar        = next;
        vine       = next as SwingVine;
        barForward = forward;
        barPoint   = vine != null ? vine.transform.position : hand;
        barGrip    = vine != null ? Mathf.Clamp(Vector3.Distance(barPoint, hand), vine.MinGrip, vine.MaxGrip) : 0f;
    }

    // Comprimento do pêndulo, do pivô ao quadril: no cipó ele é maior, e o balanço, mais largo e mais lento
    private float SwingLength => barGrip + BarBody;
    private float MaxAmplitude => vine != null ? vineMaxAmplitude : barMaxAmplitude;
    private Vector3 SwingDirection(float angle) => SwingDirection(barForward, angle);
    private static Vector3 SwingDirection(Vector3 forward, float angle) => forward * Mathf.Sin(angle * Mathf.Deg2Rad) - Vector3.up * Mathf.Cos(angle * Mathf.Deg2Rad);
    private Vector3 BarHand => barPoint + SwingDirection(barAngle) * barGrip;

    private float AngleOfBody()
    {
        Vector3 body = barPoint - transform.position - Vector3.up * (Hang - BarBody);
        return -Mathf.Atan2(Vector3.Dot(body, barForward), Mathf.Max(0.4f, body.y)) * Mathf.Rad2Deg;
    }

    // lag: quanto o corpo chega atrasado em relação ao cipó
    private void GrabBar(float angle, float speed, float lag)
    {
        barAngle  = angle;
        barSpin   = speed / SwingLength * Mathf.Rad2Deg;
        barLag    = vine != null ? lag : 0f;
        barLagSpin = vineClimb = vineTurning = 0f;
        vineClimbing  = false;
        vineShiftFree = false;      // quem chega disparando ainda está com o Shift apertado
        barExact  = false;
        barOffset = transform.position - BarRoot(barPoint, angle, SwingLength);
        carried   = Mathf.Max(carried, speed);
        Enter(State.BarSwing, vine != null ? "P-VineSwing" : "P-BarSwing", 0.1f);
        barQueued       = false;
        barStroke       = 0;
        barWorked       = barSpent = false;
        barWay          = 1f;
        barEffort       = 1f;       // chega com o corpo já chutando
        Vector3 view    = ViewForward();
        barView         = Vector3.Dot(view, barForward) < -0.2f ? -1f : 1f;
        capsule.enabled = false;
        LimitSwing(MaxAmplitude);
        PoseOnBar();
        ResetWallMemory();
        LedgeGrabbed?.Invoke();
    }

    // Onde fica a raiz com o corpo pendurado neste ângulo: ela acompanha o quadril, então soltar não desloca ninguém
    private Vector3 BarRoot(Vector3 point, float angle, float length)
    {
        return point + SwingDirection(angle) * length - Vector3.up * (Hang - BarBody);
    }

    // Amplitude (graus) em que o balanço de agora chegaria ao parar no alto
    private float SwingAmplitude()
    {
        float spin = barSpin * Mathf.Deg2Rad;
        float rise = spin * spin * SwingLength / (2f * barGravity);
        return Mathf.Acos(Mathf.Clamp(Mathf.Cos(barAngle * Mathf.Deg2Rad) - rise, -1f, 1f)) * Mathf.Rad2Deg;
    }

    // Velocidade (graus/s) que este ângulo tem num balanço da amplitude dada
    private float SpinFor(float amplitude)
    {
        float drop = Mathf.Cos(barAngle * Mathf.Deg2Rad) - Mathf.Cos(amplitude * Mathf.Deg2Rad);
        return Mathf.Sqrt(Mathf.Max(0f, 2f * barGravity / SwingLength * drop)) * Mathf.Rad2Deg;
    }

    private void LimitSwing(float amplitude)
    {
        if (SwingAmplitude() > amplitude)
            barSpin = Mathf.Sign(barSpin) * SpinFor(amplitude);
    }

    private Vector3 ViewForward()
    {
        Transform view = movement.cameraTransform != null ? movement.cameraTransform : transform;
        return ParkourSensor.Flat(view.forward);
    }

    // W e S valem como na tela: W empurra para longe da câmera. De lado para a barra, continua valendo o último sentido
    private float BarPush()
    {
        if (vine != null)
            return input.Move.y;        // o cipó já aponta para onde a câmera olha
        float facing = Vector3.Dot(ViewForward(), barForward);
        if (Mathf.Abs(facing) > 0.4f)
            barView = Mathf.Sign(facing);
        return input.Move.y * barView;
    }

    // Balançar é trabalho de quem joga: cada impulso só soma indo para o lado do movimento, e vale uma vez. Segurar W não
    // mantém o balanço, é preciso alternar com S. Solto, ele morre aos poucos
    private void SwingBody(float dt, float push)
    {
        int stroke = push > 0.3f ? 1 : push < -0.3f ? -1 : 0;
        if (stroke != barStroke)
        {
            barStroke = stroke;
            barWorked = barSpent = false;
        }
        bool pushing = false;
        float pull = barGravity / SwingLength;
        float drag = barDrag * Mathf.Sqrt(BarBody / SwingLength);   // a mesma perda por balanço, seja ele curto ou longo
        int parts  = Mathf.Max(1, Mathf.CeilToInt(dt * 240f));      // mesmo balanço em qualquer FPS
        for (int i = 0; i < parts; i++)
        {
            float h = dt / parts;
            if (barStroke != 0 && !barSpent)
            {
                if (barSpin * barStroke > 0f)
                    barWorked = true;
                else if (barWorked)
                    barSpent = true;        // o corpo já voltou: este impulso acabou
                // Contra o movimento o corpo freia pela metade: adiantar a tecla um pouco não estraga o balanço
                float force = barSpent ? 0f : barSpin * barStroke >= 0f || Mathf.Abs(barSpin) < 15f ? 1f : 0.5f;
                barSpin += barStroke * force * barPump * pull * Mathf.Rad2Deg * h;
                pushing |= force >= 1f;
            }
            barSpin  -= pull * Mathf.Sin(barAngle * Mathf.Deg2Rad) * Mathf.Rad2Deg * h;
            if (SwingAmplitude() > 3f)      // nunca fica imóvel: pendurado, o corpo ainda oscila um pouco
                barSpin *= Mathf.Exp(-drag * h);
            barAngle += barSpin * h;
        }
        LimitSwing(MaxAmplitude);
        barEffort = Mathf.MoveTowards(barEffort, pushing ? 1f : 0f, dt * (pushing ? 6f : 1.8f));
    }

    // O quadro do clipe sai do pêndulo; o que faltar ou sobrar do ângulo gira o corpo inteiro em volta da barra
    private void PoseOnBar()
    {
        float amplitude = Mathf.Max(8f, SwingAmplitude());
        float fastest   = Mathf.Sqrt(2f * barGravity / SwingLength * (1f - Mathf.Cos(amplitude * Mathf.Deg2Rad))) * Mathf.Rad2Deg;
        float phase     = Mathf.Atan2(barAngle / amplitude, barSpin / Mathf.Max(1f, fastest));
        // Pouco balanço, pouco gesto. Quem se impulsiona chuta com vontade mesmo saindo do lugar
        float gesture   = Mathf.Max(Mathf.Clamp01(amplitude / (vine != null ? VineClipSwing : BarClipSwing)), 0.7f * barEffort);
        if (animator != null)
        {
            animator.SetFloat(PhaseHash, Mathf.Repeat(vineClimbing ? vineClimb : phase / (2f * Mathf.PI), 1f));
            animator.SetFloat(SwingHash, gesture);
            animator.SetFloat(KickHash, barEffort);
        }

        float held = 1f - Smooth(0f, 0.16f, stateTime);
        transform.position = BarRoot(barPoint, barAngle, SwingLength) + barOffset * held;
        // Na barra o clipe já traz parte do giro; no cipó o corpo segue o cipó
        Vector3 hand = BarHand;
        float tilt   = vine != null ? barAngle + barLag : barAngle - BarClipSwing * gesture * Mathf.Sin(phase);
        if (vine != null)
            vine.Hold(hand, SwingDirection(tilt), barGrip);
        if (locomotion != null && locomotion.isActiveAndEnabled)
            locomotion.AnchorPose(hand - Vector3.up * Hang, hand, tilt, Vector3.Cross(Vector3.up, barForward));
        else
            transform.position = hand - Vector3.up * Hang;
        movement.SetExternalVelocity(barForward * (barSpin * Mathf.Deg2Rad * SwingLength * Mathf.Cos(barAngle * Mathf.Deg2Rad)));
    }

    // Shift + W ou S: sobe ou desce pelo cipó. O balanço continua, sem impulso
    private bool ClimbVine(float dt)
    {
        vineShiftFree |= !input.SprintHeld;
        bool climbing = vineShiftFree && input.SprintHeld && !barQueued && Mathf.Abs(input.Move.y) > 0.3f;
        if (climbing)
        {
            float way = Mathf.Sign(input.Move.y);
            climbing  = way > 0f ? barGrip > vine.MinGrip + 0.01f
                                 : barGrip < vine.MaxGrip - 0.01f && sensor.GroundDistance(BarRoot(barPoint, 0f, SwingLength) + Vector3.up, 1.3f) >= 1.1f;
            if (climbing)
            {
                float last = vineClimb;
                vineClimb += way * dt / vineClimbTime;
                barGrip    = Mathf.Clamp(barGrip - VineRise * (Pulled(vineClimb) - Pulled(last)), vine.MinGrip, vine.MaxGrip);
            }
        }
        if (climbing != vineClimbing)
        {
            vineClimbing = climbing;
            if (!climbing)
                vineClimb = 0f;
            Play(climbing ? "P-VineClimb" : "P-VineSwing", 0.15f);
        }
        return climbing;
    }

    // Quanto o corpo já subiu, em ciclos: só sobe no trecho em que as pernas empurram
    private static float Pulled(float cycles) => Mathf.Floor(cycles) + Smooth(VinePullFrom, VinePullTo, Mathf.Repeat(cycles, 1f));

    // O balanço vai para onde a câmera olha. Quanto mais rápido o corpo já passa, menos ele pode ir para o lado
    private void AimVine(float dt)
    {
        Vector3 view = ViewForward();
        if (Vector3.Dot(view, barForward) < -0.17f)
        {
            // Câmera do outro lado: é o mesmo balanço visto de trás. O corpo dá meia-volta no cipó sem mudar de movimento
            barForward  = -barForward;
            barAngle    = -barAngle;
            barSpin     = -barSpin;
            barLag      = -barLag;
            barLagSpin  = -barLagSpin;
            if (locomotion != null)
                locomotion.SmoothNextCut();
        }
        float reach = SwingLength * Mathf.Abs(Mathf.Sin(barAngle * Mathf.Deg2Rad));
        float side  = Mathf.Max(5f, VineSideSpeed - 0.5f * Mathf.Abs(barSpin) * Mathf.Deg2Rad * SwingLength);
        float limit = Mathf.Min(vineTurn, side / Mathf.Max(reach, 0.1f) * Mathf.Rad2Deg);
        float turn  = Mathf.Clamp(Vector3.SignedAngle(barForward, view, Vector3.up) * 12f, -limit, limit);
        vineTurning = Mathf.MoveTowards(vineTurning, turn, 1200f * dt);     // arranca aos poucos e para sem passar do ponto
        if (Mathf.Abs(vineTurning) > Mathf.Abs(turn))
            vineTurning = turn;
        Vector3 way = Quaternion.AngleAxis(vineTurning * dt, Vector3.up) * barForward;
        if (WallBetween(VineRoot(barForward, barAngle), VineRoot(way, barAngle), out _))
            vineTurning = 0f;
        else
            barForward = way;
    }

    private Vector3 VineRoot(Vector3 forward, float angle) => barPoint + SwingDirection(forward, angle) * SwingLength - Vector3.up * (Hang - BarBody);

    private bool WallBetween(Vector3 start, Vector3 end, out Vector3 way)
    {
        way = ParkourSensor.Flat(end - start);
        float distance = new Vector2(end.x - start.x, end.z - start.z).magnitude;
        return distance > 1e-4f && (sensor.Cast(start + Vector3.up * 0.35f, way, distance + Wall, out _) || sensor.Cast(start + Vector3.up * 1.5f, way, distance + Wall, out _));
    }

    // O balanço do cipó é largo: uma parede no caminho devolve o corpo
    private void BounceVine(float angle)
    {
        if (!WallBetween(VineRoot(barForward, angle), VineRoot(barForward, barAngle), out Vector3 way))
            return;
        barAngle = angle;
        if (barSpin * Vector3.Dot(way, barForward) > 0f)
        {
            barLagSpin += barSpin * 0.6f;
            barSpin    *= -0.35f;
        }
    }

    private void UpdateBarSwing(float dt)
    {
        if (bar == null || !bar.isActiveAndEnabled)
        {
            LeaveToAir(Vector3.zero);
            return;
        }
        if (vine != null)
            AimVine(dt);
        float push      = BarPush();
        float lastAngle = barAngle;
        if (bar is SwingBar rail)
        {
            // Para os lados, as mãos andam pela barra
            float sideways = input.Move.x * barView * (Vector3.Dot(Vector3.Cross(Vector3.up, barForward), rail.Axis) > 0f ? 1f : -1f);
            if (Mathf.Abs(sideways) > 0.6f)
                barPoint = rail.ClosestPoint(barPoint + rail.Axis * (Mathf.Sign(sideways) * 0.8f * dt));
        }
        else
        {
            if (ClimbVine(dt))
                push = 0f;
            float h = Mathf.Min(dt, 0.033f);
            barLagSpin += (-70f * barLag - 9f * barLagSpin) * h;
            barLag      = Mathf.Clamp(barLag + barLagSpin * h, -40f, 40f);
        }
        SwingBody(barQueued ? dt * (barSpin < 0f || barAngle < 0f ? 1.7f : 1.2f) : dt, push);   // com o Espaço já dado, o corpo se apressa
        if (vine != null)
            BounceVine(lastAngle);
        PoseOnBar();
        if (vine != null)
            transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(barForward), 600f * dt);
        else
            Face(barForward, dt, 18f);
        // A velocidade da chegada vale para a primeira saída; depois, o que conta é o balanço
        if (stateTime > 0.6f)
            carried = Mathf.Lerp(carried, 0f, 1f - Mathf.Exp(-1.2f * dt));

        if (input.CrouchPressed)
        {
            ForgetVine();
            LeaveToAir(movement.PlanarVelocity * 0.5f + Vector3.down);
            grabReadyTime = Time.time + 0.45f;
            return;
        }
        if (input.JumpPressed)
        {
            input.JumpPressed = false;
            barQueued = true;
            barExact  = InBarWindow;
            // Atrás da barra, voltando e com S: sai de costas para onde vinha. Fora isso, o Espaço é sempre para a frente
            barWay    = push < -0.5f && barSpin < 0f && barAngle < 0f ? -1f : 1f;
        }
        if (barQueued && stateTime > 0.06f)
            TryReleaseBar(barWay);
    }

    // O cipó que acabou de soltar acompanha o corpo: sem isto ele seria agarrado de novo
    private void ForgetVine()
    {
        leftVine      = vine;
        leftVineUntil = Time.time + 1f;
    }

    // Espaço cedo demais fica guardado até a hora boa da subida; na hora exata rende o máximo; já voltando, ainda vale,
    // com menos força. way: -1 para sair de costas para onde o balanço aponta
    private void TryReleaseBar(float way)
    {
        float angle     = barAngle * way;
        bool rising     = barSpin * way > 0f;
        float amplitude = SwingAmplitude();
        float quality;
        if (amplitude < 14f)
        {
            ReleaseBar(0f, way);        // quase parado: só um pulinho
            return;
        }
        if (rising)
        {
            if (angle < Mathf.Min(barWindow.x + (barExact ? 0f : 8f), amplitude * 0.8f))
                return;
            quality = barExact ? 1f : 0.72f;
        }
        else if (angle > 6f)
            quality = Mathf.Lerp(0.3f, 0.7f, angle / Mathf.Max(20f, amplitude));
        else
            return;
        ReleaseBar(quality, way);
    }

    private void ReleaseBar(float quality, float way)
    {
        bool exact = barExact && way > 0f;
        if (way < 0f)
        {
            barForward = -barForward;
            quality   *= 0.8f;
        }
        // O que o balanço tem embaixo, onde ele é mais rápido: balançar mais leva mais longe
        float amplitude = SwingAmplitude();
        float swing     = Mathf.Sqrt(2f * barGravity * SwingLength * (1f - Mathf.Cos(amplitude * Mathf.Deg2Rad)));
        float planar    = Mathf.Min(Mathf.Max(carried, swing) * Mathf.Lerp(barKeepSpeed.x, barKeepSpeed.y, quality), movement.TopSpeed);
        SwingPoint from = bar;
        Vector3 at    = BarHand;
        barQueued     = false;
        ForgetVine();
        Earn(vine != null ? "Cipó" : "Barra", exact ? 0.22f : 0.09f, exact);
        BarReleased?.Invoke(exact);
        WallJumped?.Invoke();
        if (way > 0f && StartBarLeap(from, at, planar))
            return;
        Vector3 velocity = barForward * planar;
        velocity.y = Mathf.Sqrt(2f * Mathf.Lerp(barReleaseHeight.x, barReleaseHeight.y, quality) * Mathf.Lerp(0.4f, 1f, amplitude / 35f) * -movement.gravity);
        if (way < 0f)
            movement.SnapFacing(barForward);
        LeaveToAir(velocity, null, 0f, 0.15f);
        Play("JumpFlip", 0.1f);     // do corpo inclinado para a cambalhota: o corte é dissolvido pelo Motion Matching
        grabReadyTime = Time.time + 0.25f;
    }

    // Outra barra ou outro cipó no rumo: o arco é medido para as mãos chegarem nela, e o corpo se abre para agarrar
    private bool StartBarLeap(SwingPoint from, Vector3 at, float planar)
    {
        if (!SwingPoint.FindAhead(from, at, barForward, barLeapReach, out SwingPoint next, out Vector3 point))
            return false;
        Vector3 path = point - at;
        path.y = 0f;
        Vector3 way  = path.normalized;
        barForward   = way;
        Vector3 to   = BarRoot(point, next is SwingVine ? VineCatch : BarCatch, BarBody) - transform.position;
        float rise   = to.y;
        to.y = 0f;
        if (to.magnitude > planar * 0.7f * 1.1f)
            return false;       // balanço fraco demais para chegar lá
        if (Vector3.Dot(to, way) < 0.3f || sensor.Cast(transform.position + Vector3.up * 1.3f, to.normalized, to.magnitude, out _))
            return false;
        leapTime     = Mathf.Clamp(to.magnitude / planar, 0.34f, 0.7f);
        leapVelocity = to / leapTime;
        leapVelocity.y = rise / leapTime - 0.5f * movement.gravity * leapTime;
        leapBar      = next;
        leapPoint    = point;
        pathStart    = transform.position;
        Enter(State.BarLeap, next is SwingVine ? "P-VineLeap" : "P-BarLeap", 0.08f);
        if (animator != null)
            animator.SetFloat(PhaseHash, 0f);
        return true;
    }

    private void UpdateBarLeap(float dt)
    {
        float t = Mathf.Min(stateTime, leapTime);
        Vector3 velocity = leapVelocity + Vector3.up * (movement.gravity * t);
        transform.position = pathStart + leapVelocity * t + Vector3.up * (0.5f * movement.gravity * t * t);
        movement.SetExternalVelocity(leapVelocity);
        Face(barForward, dt, 18f);
        if (animator != null)
            animator.SetFloat(PhaseHash, Mathf.Clamp(stateTime / leapTime, 0f, 0.999f));

        bool gone = leapBar == null || !leapBar.isActiveAndEnabled;
        if (gone || input.CrouchPressed)        // S não cancela o voo: é a tecla do ritmo do balanço
        {
            LeaveToAir(velocity);
            grabReadyTime = Time.time + 0.3f;
            return;
        }
        // Espaço no fim do voo já vale para a próxima: sai dela na hora boa
        if (input.JumpPressed)
        {
            input.JumpPressed = false;
            barQueued = stateTime > leapTime * 0.5f;
        }
        if (stateTime < leapTime)
            return;
        bool queued = barQueued;
        TakeBar(leapBar, leapPoint, barForward);
        float angle   = vine != null ? AngleOfBody() : BarCatch;
        float radians = angle * Mathf.Deg2Rad;
        float planar  = new Vector3(leapVelocity.x, 0f, leapVelocity.z).magnitude;
        GrabBar(angle, Mathf.Max(planar * Mathf.Cos(radians) + velocity.y * Mathf.Sin(radians), planar * 0.75f), VineCatch - angle);
        barQueued = queued;
    }

    private void StartLedgeClimb()
    {
        float inside  = ledge.depth > 1.2f ? ClimbForward - Wall : Mathf.Max(0.2f, ledge.depth * 0.5f);
        pathStart     = transform.position;
        pathEnd       = ledge.edge - ledge.normal * inside;
        pathDirection = -ledge.normal;
        pathRate      = (input.SprintHeld ? 1.25f : 1f) + 0.3f * Momentum01;
        pathExitSpeed = input.SprintHeld ? Mathf.Clamp(carried * 0.92f, 9f, movement.TopSpeed) : 5f;
        Earn("Subida", 0.1f);
        pathEndsOnGround = true;
        BeginPath(State.LedgeClimb, "P-LedgeClimb", 0.1f);
    }

    // ---- Escorregar no chão ----

    // Há logo à frente um lugar em que só se cabe agachado?
    private bool LowPassage(Vector3 direction, float reach)
    {
        for (float d = 0f; d <= reach; d += 0.4f)
        {
            Vector3 feet = transform.position + direction * d;
            float ground = sensor.GroundDistance(feet + Vector3.up * 0.7f, 1.6f);
            if (float.IsInfinity(ground))
                continue;
            feet.y += 0.7f - ground;
            if (!sensor.HasRoom(feet, standHeight, 0.35f))
                return sensor.HasRoom(feet, standHeight * 0.5f, 0.35f);
        }
        return false;
    }

    private void StartGroundSlide(float speed, Vector3 direction)
    {
        along        = direction;
        slideSpeed   = Mathf.Clamp(speed + 1.5f, Mathf.Min(10f, speed + 3f), movement.TopSpeed + 1.5f);
        Earn("Escorregada", 0.05f);
        slideExiting = false;
        Enter(State.GroundSlide, "P-SlideStart", 0.08f);
        SetCrouched(true);
    }

    private void UpdateGroundSlide(float dt)
    {
        // Com embalo ela desliza mais longe; levantando, quase não freia
        slideSpeed = Mathf.Max(slideExiting ? 6.5f : 4f, slideSpeed - slideFriction * (slideExiting ? 0.3f : 1f - 0.45f * Momentum01) * dt);
        Vector3 wish = InputDirection;
        if (wish != Vector3.zero && Vector3.Dot(wish, along) > 0f)
            along = Vector3.RotateTowards(along, wish, 1.1f * dt, 0f);
        Face(along, dt);
        float height  = transform.position.y;
        bool grounded = MoveOnGround(along * slideSpeed, dt, out bool blocked);
        // Ladeira abaixo a escorregada ganha velocidade e não acaba
        float slope = grounded ? (height - transform.position.y) / Mathf.Max(slideSpeed * dt, 1e-4f) : 0f;
        if (slope > 0.12f && slope < 1.2f && !slideExiting)
        {
            slideSpeed = Mathf.Min(slideSpeed + (slideFriction + slope * 14f) * dt, movement.TopSpeed + 2f);
            if (momentum != null)
                momentum.Build(momentum.downhillGain * slope);
            stateTime  = Mathf.Min(stateTime, slideMaxTime * 0.6f);
        }
        bool canStand = slideExiting || sensor.HasRoom(transform.position, standHeight, 0.35f);

        if (!grounded)
        {
            if (canStand)
                LeaveToAir(along * slideSpeed + Vector3.down * 2f);
            return;
        }
        if (input.JumpPressed && canStand)
        {
            // Salto longo: o corpo já está lançado, então sai mais rápido do que escorregava
            Earn("Salto longo", 0.12f);
            LeaveToGround(along * Mathf.Min(slideSpeed + 2f, movement.TopSpeed + 1f));
            movement.Jump();
            input.JumpPressed = false;
            return;
        }
        if (!slideExiting)
        {
            bool finish = stateTime > slideMaxTime || slideSpeed < 5f || blocked || (!input.CrouchHeld && stateTime > 0.45f);
            if (!finish)
                return;
            // Levantar aqui seria bater a cabeça na viga: continua escorregando até passar dela
            if (!blocked && LowPassage(along, slideSpeed * 0.45f))
            {
                slideSpeed = Mathf.Max(slideSpeed, 6f);
                return;
            }
            // Acabou a escorregada debaixo de um teto baixo: segue agachado até ter altura para levantar
            if (!canStand)
            {
                crawlClip = "P-CrawlIdle";
                Enter(State.Crawl, crawlClip, 0.25f);
                return;
            }
            slideExiting = true;
            stateTime    = 0f;
            SetCrouched(false);
            Play("P-SlideExit", 0.1f);
        }
        else if (stateTime > SlideExitTime)
            LeaveToGround(movement.HasMoveInput ? along * Mathf.Max(slideSpeed, movement.moveSpeed) : along * 2f, 0.12f);
    }

    private void UpdateCrawl(float dt)
    {
        Vector3 wish = InputDirection;
        slideSpeed   = Mathf.MoveTowards(slideSpeed, wish != Vector3.zero ? crawlSpeed : 0f, 14f * dt);
        if (wish != Vector3.zero)
        {
            along = wish;
            Face(wish, dt, 9f);
        }
        Vector3 before = transform.position;
        bool grounded  = MoveOnGround(along * slideSpeed, dt, out _);
        Vector3 moved  = transform.position - before;
        moved.y = 0f;
        // Contra a parede ele não sai do lugar: para de dar passos
        bool walking = slideSpeed > 0.6f && moved.magnitude > 0.3f * slideSpeed * dt;
        SetClipSpeed(walking ? slideSpeed / CrawlClipSpeed : 1f);
        string clip = walking ? "P-Crawl" : "P-CrawlIdle";
        if (clip != crawlClip)
        {
            crawlClip = clip;
            Play(clip, 0.2f);
        }
        if (!sensor.HasRoom(transform.position, standHeight, 0.35f))
            return;
        if (grounded)
            LeaveToGround(along * slideSpeed, 0.25f);
        else
            LeaveToAir(along * slideSpeed + Vector3.down * 2f);
    }

    // Move colado no chão. Devolve se ainda há chão; blocked: bateu numa parede.
    private bool MoveOnGround(Vector3 velocity, float dt, out bool blocked)
    {
        Vector3 before = transform.position;
        capsule.Move((velocity + Vector3.down * 6f) * dt);
        Vector3 moved = transform.position - before;
        moved.y = 0f;
        blocked = velocity.magnitude > 3f && moved.magnitude < velocity.magnitude * dt * 0.35f;
        bool grounded = capsule.isGrounded || sensor.GroundDistance(transform.position, 0.6f) < 0.45f;
        movement.SetExternalVelocity(velocity, grounded);
        return grounded;
    }

    // ---- Pulo carregado ----

    private void StartCharging()
    {
        runSpeed        = movement.PlanarVelocity.magnitude;
        along           = runSpeed > 0.1f ? movement.PlanarVelocity / runSpeed : transform.forward;
        announcedCharge = false;
        Enter(State.Charging, "P-Charge", 0.15f, 0.8f / Mathf.Max(0.1f, chargeTime));
    }

    private void UpdateCharging(float dt)
    {
        runSpeed *= Mathf.Exp(-9f * dt);
        if (movement.HasMoveInput)
            Face(InputDirection, dt, 10f);
        if (!MoveOnGround(along * runSpeed, dt, out _))
        {
            LeaveToAir(along * runSpeed);
            return;
        }
        if (Charge >= 1f && !announcedCharge)
        {
            announcedCharge = true;
            FullyCharged?.Invoke();
        }
        if (input.CrouchHeld && !input.JumpPressed)
            return;
        input.JumpPressed = false;
        if (stateTime < 0.12f)              // um toque só agacha e levanta
        {
            LeaveToGround(along * runSpeed);
            return;
        }
        float charge = Charge;
        Vector3 wish = InputDirection;
        Vector3 velocity = wish * Mathf.Lerp(leapSpeed.x, leapSpeed.y, charge);
        velocity.y = Mathf.Sqrt(2f * Mathf.Lerp(leapHeight.x, leapHeight.y, charge) * -movement.gravity);
        if (wish != Vector3.zero)
            movement.SnapFacing(wish);
        LeaveToAir(velocity, "P-Leap", 0.05f, wish != Vector3.zero ? 0.15f : 0f);
        ThirdPersonCamera.Shake(0.12f + 0.15f * charge);
        Earn("Pulo carregado", 0.1f * charge);
        Leaped?.Invoke(charge);
    }

    // ---- Pouso forte ----

    private bool CanLandInto => !IsActive && isActiveAndEnabled && !movement.JumpBuffered && !movement.IsActionLocked && (combat == null || !combat.IsBusy);

    private void OnLanded(float impact)
    {
        // C segurado no ar (ou apertado um instante antes do chão): chega escorregando, e a queda vira velocidade
        float speed = movement.PlanarVelocity.magnitude;
        if (impact > 3f && speed >= slideLandingSpeed && (input.CrouchHeld || Time.time <= crouchBufferedUntil) && CanLandInto)
        {
            crouchBufferedUntil = -1f;
            StartGroundSlide(speed + Mathf.Max(0f, impact - heavyLanding) * 0.3f, movement.PlanarVelocity.normalized);
            movement.SetExternalVelocity(along * slideSpeed, true);
            return;
        }
        bool soft = impact >= softLanding && impact < heavyLanding && !movement.HasMoveInput && combat != null && combat.LocomotionStance == 1;
        if ((impact < heavyLanding && !soft) || !CanLandInto)
            return;
        if (soft)
        {
            along    = transform.forward;
            runSpeed = 0f;
            Enter(State.SoftLand, "LandArmed", 0.05f);
        }
        else if (movement.HasMoveInput)
        {
            along    = InputDirection;
            // Quem rola transforma a queda em velocidade
            runSpeed = Mathf.Clamp(movement.PlanarVelocity.magnitude + (impact - heavyLanding) * 0.3f, 7f, movement.TopSpeed);
            Earn("Rolamento", 0.14f);
            Enter(State.LandRoll, "P-LandRoll", 0.05f, 1.15f);
            Rolled?.Invoke();
        }
        else
        {
            along    = transform.forward;
            runSpeed = 0f;
            Enter(State.HeroLand, "P-HeroLand", 0.05f);
        }
        movement.SetExternalVelocity(along * runSpeed, true);
    }

    private void UpdateLanding(float dt)
    {
        bool roll = state == State.LandRoll;
        Face(along, dt, 20f);
        if (!MoveOnGround(along * runSpeed, dt, out _))
        {
            LeaveToAir(along * runSpeed);
            return;
        }
        bool soft  = state == State.SoftLand;
        float free = roll ? 0.5f : soft ? 0.08f : 0.3f;   // a partir daqui, qualquer comando interrompe a animação
        if (input.JumpPressed && stateTime > free)
        {
            LeaveToGround(along * runSpeed);
            movement.Jump();
            input.JumpPressed = false;
        }
        else if (roll ? stateTime > 0.62f : stateTime > (soft ? SoftLandTime : 0.95f) || (movement.HasMoveInput && stateTime > free))
            LeaveToGround(along * (movement.HasMoveInput ? Mathf.Max(runSpeed, 3f) : runSpeed * 0.4f), 0.2f);
    }
}
