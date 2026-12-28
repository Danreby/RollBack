using System;
using MotionMatching;
using UnityEngine;

// Movimentos únicos da corrida, por cima do Motion Matching (que só conhece ciclos):
// - saída e parada da corrida normal: o tronco puxa as pernas para começar e o corpo senta para parar;
// - arrancada: o corpo cai para a frente e empurra o chão antes de engatar a disparada;
// - freada: soltou o direcional em velocidade, o corpo vira de lado e derrapa;
// - meia-volta: pediu o lado oposto correndo, crava o pé, gira e explode para o outro lado.
// São capturas de movimento (Unity Kinematica Demo, ACCAD, CMU). A arrancada e a saída da meia-volta avançam pela distância que o
// personagem percorreu de verdade, então os pés empurram o chão em vez de patinar.
// Qualquer golpe, pulo ou parkour interrompe na hora.
[DefaultExecutionOrder(-30)] // depois do PlayerCombat e do ParkourController, antes do ThirdPersonController
[RequireComponent(typeof(ThirdPersonController))]
public class RunMoves : MonoBehaviour
{
    public enum Move { None, Start, Stop, Launch, Skid, Pivot }

    [Serializable]
    public class Clip
    {
        [Tooltip("Estado do Animator")]
        public string state;
        public float duration = 1f;
        [Tooltip("Avanço acumulado do quadril (m), 30 quadros por segundo")]
        public float[] distance = new float[0];
        [Tooltip("Giro acumulado da raiz (graus), 30 quadros por segundo")]
        public float[] yaw = new float[0];

        public bool IsValid => !string.IsNullOrEmpty(state) && distance != null && distance.Length > 1;

        private static float Sample(float[] values, float time)
        {
            if (values == null || values.Length == 0)
                return 0f;
            float f = Mathf.Clamp(time * 30f, 0f, values.Length - 1);
            int i = Mathf.Min((int)f, values.Length - 1), j = Mathf.Min(i + 1, values.Length - 1);
            return Mathf.Lerp(values[i], values[j], f - i);
        }

        public float YawAt(float time) => Sample(yaw, time);
        // Velocidade (m/s) da captura neste instante, medida em 0,1 s para não tremer com a passada
        public float SpeedAt(float time)
        {
            float a = Mathf.Max(0f, time - 0.05f), b = Mathf.Min(duration, time + 0.05f);
            return b > a ? Mathf.Abs(Sample(distance, b) - Sample(distance, a)) / (b - a) : 0f;
        }
    }

    [Header("Corrida normal")]
    public Clip start = new Clip();
    public float startFrom = 0.33f;
    public float startUntil = 1.15f;
    public Vector2 startRate = new Vector2(1f, 1.8f);
    public Clip stop = new Clip();
    [Tooltip("Velocidade mínima (m/s) para parar com o corpo em vez de só diminuir o passo")]
    public float stopSpeed = 5f;
    public float stopFrom = 0.75f;
    public float stopRate = 1.3f;

    [Header("Arrancada")]
    public Clip launch = new Clip();
    [Tooltip("Vindo parado ou andando, começa neste instante do clipe (s)")]
    public float launchFrom = 0.13f;
    [Tooltip("Já correndo, entra neste instante com o pé esquerdo no chão (s)")]
    public float launchLeftStep = 0.77f;
    [Tooltip("O mesmo com o pé direito")]
    public float launchRightStep = 0.4f;
    [Tooltip("Instante em que a disparada normal assume (s)")]
    public float launchUntil = 1.3f;
    [Tooltip("Limites da reprodução: o começo é mais rápido que a captura, mas sem virar borrão")]
    public Vector2 launchRate = new Vector2(1f, 1.7f);

    [Header("Freada")]
    public Clip skid = new Clip();
    [Tooltip("Velocidade mínima (m/s) para derrapar ao soltar o direcional")]
    public float skidSpeed = 9f;
    public float skidFrom = 0.3f;
    public float skidRate = 1.2f;
    [Tooltip("Meia-vida (s) da velocidade derrapando: maior = escorrega mais longe")]
    public float skidHalflife = 0.2f;

    [Header("Meia-volta")]
    [Tooltip("Girando para a direita")]
    public Clip pivot = new Clip();
    [Tooltip("Girando para a esquerda")]
    public Clip pivotLeft = new Clip();
    [Tooltip("Velocidade mínima (m/s) para cravar o pé em vez de só virar")]
    public float pivotSpeed = 5.5f;
    [Tooltip("Ângulo (graus) entre a corrida e o direcional a partir do qual vira meia-volta")]
    public float pivotAngle = 125f;
    public float pivotFrom = 0.2f;
    [Tooltip("Instante do clipe em que o corpo para e começa a voltar (s)")]
    public float pivotPlant = 0.74f;
    public float pivotUntil = 1.6f;
    [Tooltip("Tempo (s) para frear até o pé cravar")]
    public float pivotBrakeTime = 0.24f;
    [Tooltip("Tempo (s) da explosão para o outro lado")]
    public float pivotBurstTime = 0.32f;
    public Vector2 pivotRate = new Vector2(1.3f, 2.6f);

    private ThirdPersonController movement;
    private MotionMatchingLocomotion locomotion;
    private Animator animator;
    private float clock;        // instante no clipe
    private float elapsed;
    private int state;
    private bool wasSprinting;
    private Vector3 pivotVelocity, pivotDirection;
    private Quaternion pivotStart;
    private float pivotTurn;
    private Clip playing;
    private bool hadInput;
    private float cooldown;

    public Move Current { get; private set; }
    public bool IsPlaying => Current != Move.None;
    // Quanto a derrapagem levanta de poeira agora (0 a 1)
    public float SkidAmount { get; private set; }

    public event Action<Move> Started;

    private void Awake()
    {
        movement   = GetComponent<ThirdPersonController>();
        locomotion = GetComponent<MotionMatchingLocomotion>();
        animator   = GetComponent<Animator>();
    }

    private void OnEnable()  { movement.Teleported += Cancel; }
    private void OnDisable() { movement.Teleported -= Cancel; Cancel(); }

    private void Update()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f)
            return;
        cooldown  -= dt;
        SkidAmount = 0f;

        bool free = movement.InFreeLocomotion && !movement.IsStrafing;
        if (!free)
        {
            // Golpe, pulo ou parkour: quem começou já escolheu a animação dele
            Cancel();
            wasSprinting = movement.IsSprinting;
            hadInput     = movement.HasMoveInput;
            return;
        }

        Vector3 velocity = movement.PlanarVelocity;
        float speed      = velocity.magnitude;
        TryStart(velocity, speed);
        wasSprinting = movement.IsSprinting;
        hadInput     = movement.HasMoveInput;

        switch (Current)
        {
            case Move.Start:  UpdateStart(speed, dt); break;
            case Move.Stop:   UpdateStop(dt); break;
            case Move.Launch: UpdateLaunch(speed, dt); break;
            case Move.Skid:   UpdateSkid(speed, dt); break;
            case Move.Pivot:  UpdatePivot(dt); break;
        }
        if (IsPlaying)
        {
            animator.Play(state, 0, Mathf.Clamp(clock / playing.duration, 0f, 0.999f));
            elapsed += dt;
        }
    }

    private void TryStart(Vector3 velocity, float speed)
    {
        bool input = movement.HasMoveInput;
        if (Current != Move.Pivot && pivot.IsValid && input && speed > pivotSpeed && cooldown <= 0f)
        {
            float angle = Vector3.SignedAngle(velocity, movement.MoveDirection, Vector3.up);
            if (Mathf.Abs(angle) > pivotAngle)
            {
                BeginPivot(velocity, angle);
                return;
            }
        }
        if ((!IsPlaying || Current == Move.Start || Current == Move.Stop) && launch.IsValid && movement.IsSprinting && !wasSprinting && speed < movement.sprintSpeed * 0.85f)
        {
            // Correndo, entra no passo certo: o pé que está no chão continua no chão
            MotionMatcher matcher = locomotion != null ? locomotion.Matcher : null;
            float from = speed < movement.moveSpeed * 0.55f ? launchFrom
                       : matcher != null && matcher.RightFootContact && !matcher.LeftFootContact ? launchRightStep : launchLeftStep;
            Begin(Move.Launch, launch, from);
        }
        else if (Current != Move.Skid && skid.IsValid && !input && speed > skidSpeed && Current != Move.Pivot)
            Begin(Move.Skid, skid, skidFrom);
        else if (!IsPlaying && stop.IsValid && !input && hadInput && speed > stopSpeed)
            Begin(Move.Stop, stop, stopFrom);
        else if (!IsPlaying && start.IsValid && input && !hadInput && !movement.IsWalking && !movement.IsSprinting && speed < 1.5f
                 && Vector3.Angle(transform.forward, movement.MoveDirection) < 70f)
            Begin(Move.Start, start, startFrom);
    }

    private void Begin(Move move, Clip clip, float from)
    {
        Current      = move;
        clock        = from;
        elapsed      = 0f;
        playing      = clip;
        state        = Animator.StringToHash(clip.state);
        if (locomotion != null)
        {
            locomotion.ExternalPose = true;
            // As capturas são de gente de mãos vazias: o braço da arma segue a corrida armada do banco.
            // Na freada ele fica com a captura, aberto para equilibrar.
            locomotion.HoldWeapon(move == Move.Skid ? 0f : movement.IsSprinting ? movement.sprintSpeed : movement.moveSpeed);
            locomotion.SmoothNextCut();
        }
        Started?.Invoke(move);
    }

    // Avança o clipe na velocidade em que o personagem anda de verdade
    private float MatchedRate(Clip clip, float speed, Vector2 limits) =>
        Mathf.Clamp(speed / Mathf.Max(0.5f, clip.SpeedAt(clock)), limits.x, limits.y);

    private void UpdateStart(float speed, float dt)
    {
        clock += MatchedRate(start, speed, startRate) * dt;
        if (clock >= startUntil || !movement.HasMoveInput || movement.IsWalking)
            End();
    }

    private void UpdateStop(float dt)
    {
        clock += stopRate * dt;
        if (clock >= stop.duration || movement.HasMoveInput)
            End();
    }

    private void UpdateLaunch(float speed, float dt)
    {
        clock += MatchedRate(launch, speed, launchRate) * dt;
        if (clock >= launchUntil || !movement.IsSprinting)
            End();
    }

    private void UpdateSkid(float speed, float dt)
    {
        if (movement.HasMoveInput)
        {
            End();
            return;
        }
        movement.OverrideHalflife(skidHalflife);
        SkidAmount = Mathf.InverseLerp(1.5f, movement.sprintSpeed, speed);
        clock     += skidRate * dt;
        if (clock >= skid.duration)
            End();
    }

    private void BeginPivot(Vector3 velocity, float angle)
    {
        bool left = angle < 0f && pivotLeft.IsValid;
        pivotVelocity  = velocity;
        pivotStart     = Quaternion.LookRotation(velocity);
        pivotTurn      = angle < 0f && !left ? 360f + angle : angle;
        pivotDirection = movement.MoveDirection.normalized;
        Begin(Move.Pivot, left ? pivotLeft : pivot, pivotFrom);
    }

    private void UpdatePivot(float dt)
    {
        if (elapsed > pivotBrakeTime)
        {
            // Já saindo: soltou ou mudou de ideia, devolve o controle
            if (!movement.HasMoveInput || Vector3.Angle(movement.MoveDirection, pivotDirection) > 60f)
            {
                End();
                return;
            }
        }

        float goal = movement.IsSprinting ? movement.sprintSpeed : movement.moveSpeed;
        float now  = elapsed + dt;
        Vector3 velocity;
        if (now < pivotBrakeTime)
        {
            float k  = now / pivotBrakeTime;
            velocity = pivotVelocity * (1f - k) * (1f - k * 0.35f);
            clock    = Mathf.Lerp(pivotFrom, pivotPlant, k);
            SkidAmount = 1f - k * 0.5f;
        }
        else
        {
            float k  = Mathf.Clamp01((now - pivotBrakeTime) / pivotBurstTime);
            velocity = pivotDirection * (goal * Mathf.SmoothStep(0f, 1f, Mathf.Sqrt(k)));
            clock   += MatchedRate(playing, velocity.magnitude, pivotRate) * dt;
        }
        float turned = pivotTurn * Mathf.Clamp01(Mathf.Abs(playing.YawAt(clock)) / 180f);
        movement.OverrideMotion(velocity, pivotStart * Quaternion.AngleAxis(turned, Vector3.up));
        if (clock >= pivotUntil)
            End();
    }

    private void End()
    {
        if (!IsPlaying)
            return;
        if (Current == Move.Pivot)
            cooldown = 0.25f;
        Release();
        animator.Play("Locomotion", 0, 0f);
    }

    // Interrompido por outra ação: solta sem tocar no Animator
    private void Cancel()
    {
        if (IsPlaying)
            Release();
    }

    private void Release()
    {
        Current    = Move.None;
        SkidAmount = 0f;
        if (locomotion != null)
        {
            locomotion.ExternalPose = false;
            locomotion.HoldWeapon(0f);
        }
    }
}
