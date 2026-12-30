using UnityEngine;

// Câmera orbital em terceira pessoa: o mouse gira, o scroll aproxima/afasta, ela colide
// com o cenário (não atravessa chão nem paredes), treme nos impactos e abre um pouco o
// campo de visão quando o personagem corre (sensação de velocidade).
// Com a mira travada (TargetLock) a câmera gira sozinha para enquadrar o player e o alvo: fica
// atrás do player olhando para o alvo, sobe/desce acompanhando um alvo lançado ao ar e se afasta
// quando os dois se separam. O mouse para cima/baixo ainda ajusta a altura.
// Esc solta o cursor; clicar na janela captura de novo.
public class ThirdPersonCamera : MonoBehaviour
{
    public Transform target;
    public float distance = 6f;
    public float minDistance = 2.5f;
    public float maxDistance = 10f;
    public float zoomSpeed = 4f;
    public float sensitivity = 3f;
    public bool invertY;
    public float minPitch = -30f;
    public float maxPitch = 70f;
    [Tooltip("Altura do ponto que a câmera orbita, acima dos pés do alvo")]
    public float pivotHeight = 1.9f;
    [Tooltip("Suavização do seguimento em segundos (0 = rígido)")]
    public float followSmoothTime = 0.05f;

    [Header("Colisão")]
    public LayerMask collisionMask = ~0;
    public float collisionRadius = 0.25f;
    public float collisionPadding = 0.1f;
    [Tooltip("Obstáculo mais fino que isto (m), com a câmera livre atrás dele, só puxa a câmera depois de thinGrace")]
    public float thinObstacle = 1.5f;
    [Tooltip("Tempo (s) que um poste pode passar na frente da câmera sem ela pular para perto")]
    public float thinGrace = 0.4f;

    [Header("Tremor")]
    [Tooltip("Deslocamento máximo do tremor, em metros")]
    public float shakeMagnitude = 0.35f;
    [Tooltip("Quanto do tremor some por segundo")]
    public float shakeDecay = 2f;

    [Header("Mira travada")]
    [Tooltip("Tempo (s) para a câmera cobrir metade do giro até enquadrar o alvo")]
    public float lockOnHalflife = 0.12f;
    [Tooltip("Inclinação da câmera com a mira travada (graus, para baixo)")]
    public float lockOnPitch = 14f;
    [Tooltip("Quanto o ponto de órbita vai na direção do alvo (0 = no player, 1 = no alvo)")]
    [Range(0f, 0.6f)] public float lockOnPivotBias = 0.25f;
    [Tooltip("Distância extra por metro de separação entre player e alvo")]
    public float lockOnDistancePerMeter = 0.25f;
    public float lockOnMaxExtraDistance = 4f;

    [Header("Mira do arremesso")]
    public float aimDistance = 3.2f;
    [Tooltip("Quanto (m) a câmera vai para o lado do ombro")]
    public float aimShift = 0.8f;

    [Header("Velocidade")]
    [Tooltip("Graus a mais de campo de visão correndo na velocidade máxima. 0 desliga")]
    public float sprintFovBoost = 20f;
    [Tooltip("FOV (graus) a mais com o embalo cheio")]
    public float momentumFov = 9f;
    [Tooltip("Graus extras de campo de visão que \"estouram\" ao começar a disparada e voltam logo")]
    public float sprintFovPunch = 9f;
    [Tooltip("Metros a mais de distância na velocidade máxima. Negativo aproxima: com o campo de visão mais aberto " +
             "o personagem fica do mesmo tamanho e o cenário passa mais rápido")]
    public float sprintDistanceBoost = -3f;
    [Tooltip("Quanto a câmera desce na velocidade máxima (m): perto do chão a velocidade parece maior")]
    public float sprintPivotDrop = 0.7f;
    [Tooltip("Inclinação (graus, para baixo) que a câmera busca na disparada quando está olhando mais de cima: " +
             "quase na horizontal, o chão passa rente à lente")]
    public float sprintPitch = 5f;
    [Tooltip("Arrancada: a câmera fica para trás este tanto (m) e depois alcança o personagem")]
    public float burstDistance = 1.5f;
    [Tooltip("Tempo (s) que a câmera leva para alcançar o personagem depois da arrancada")]
    public float burstRecovery = 0.55f;
    [Tooltip("Disparada sem mexer no mouse: a câmera gira até ficar atrás do personagem (graus/s, no máximo). 0 desliga")]
    public float sprintFollowSpeed = 75f;
    [Tooltip("Tempo (s) sem mexer no mouse para a câmera voltar a girar sozinha")]
    public float sprintFollowDelay = 0.6f;
    [Tooltip("Nas curvas a câmera abre espaço (m) para o lado aonde o personagem vai")]
    public float turnLookAhead = 0.9f;
    [Tooltip("Quão rápido o campo de visão acompanha a velocidade")]
    public float fovSharpness = 4f;

    [Header("Disparada: a câmera acompanha a corrida")]
    [Tooltip("Quanto a câmera \"afunda\" a cada passo na disparada (m), sincronizado com o contato dos pés")]
    public float stepBob = 0.13f;
    [Tooltip("Balanço lateral alternado a cada passo (graus)")]
    public float stepRoll = 1.1f;
    [Tooltip("Vibração contínua na velocidade máxima (m)")]
    public float runVibration = 0.025f;
    public float runVibrationFrequency = 17f;
    [Tooltip("Inclinação da câmera para dentro das curvas: graus por (grau/s de giro) na velocidade máxima")]
    public float turnBank = 0.03f;
    public float maxTurnBank = 7f;
    [Tooltip("A câmera fica para trás ao acelerar e adianta ao frear (m por m/s²)")]
    public float accelerationLag = 0.03f;
    public float maxAccelerationLag = 0.9f;
    [Tooltip("Pendurado e olhando para fora da parede, quanto a câmera vai para o lado (m)")]
    public float lookOutShift = 0.55f;
    [Header("Cena de finalização")]
    [Tooltip("Distância (m) da câmera quando enquadra dois personagens de perto")]
    public float frameDistance = 4.2f;
    public float framePitch = 9f;
    [Tooltip("Graus que o campo de visão fecha enquanto enquadra os dois")]
    public float frameZoom = 8f;

    private const float BobStep = 1f / 120f;

    private static ThirdPersonCamera instance;

    private Camera cam;
    private float baseFov;
    private ThirdPersonController targetController;
    private TargetLock targetLock;
    private ParkourController parkour;
    private WeaponThrow throwing;
    private float aimBlend;
    private float parkourRoll;
    private float pitchOffset;
    private float speedFactor;
    private Momentum momentum;

    private AnimationEventSink targetSteps;
    private float bob, bobVelocity;
    private float stepSide = 1f;
    private float roll, rollTarget;
    private float bank;
    private float lastTargetYaw;
    private Vector3 lastTargetVelocity;
    private Vector3 lagOffset;
    private float burst;            // 1 no instante da arrancada, cai até 0
    private float burstShown;       // o mesmo, com subida rápida em vez de instantânea
    private float smoothedFov;
    private float lastMouseTime = -999f;
    private float lookAhead;
    private float frameBlend;
    private float frameYaw;
    private bool wasSprinting;
    private float thinTime;
    private float outBlend, outShift, outSide = 1f;
    private WallGlass wallGlass;

    private float yaw;
    private float pitch = 15f;
    private float currentDistance;
    private Vector3 pivot;
    private Vector3 pivotVelocity;
    private float shakeTrauma;
    private readonly RaycastHit[] hits = new RaycastHit[16];

    public float Yaw => yaw;
    // 0 = correndo ou mais devagar, 1 = disparada na velocidade máxima (usado pelos efeitos de velocidade)
    public float SpeedFactor => speedFactor;
    // 1 no instante em que a disparada engata, caindo até 0 enquanto a câmera alcança o personagem
    public float Burst => burst;

    public static void Shake(float amount)
    {
        if (instance != null)
            instance.shakeTrauma = Mathf.Clamp01(instance.shakeTrauma + amount);
    }

    private void OnEnable()
    {
        instance = this;
    }

    private void OnDisable()
    {
        if (instance == this)
            instance = null;
        wallGlass?.Hide();
    }

    private void Start()
    {
        cam = GetComponent<Camera>();
        if (cam != null)
            baseFov = cam.fieldOfView;
        if (!TryGetComponent<CameraClearance>(out _))
            gameObject.AddComponent<CameraClearance>();
        if (target != null)
        {
        {
            targetController = target.GetComponent<ThirdPersonController>();
            momentum         = target.GetComponent<Momentum>();
        }
            targetLock       = target.GetComponent<TargetLock>();
            parkour          = target.GetComponent<ParkourController>();
            throwing         = target.GetComponent<WeaponThrow>();
            targetSteps      = target.GetComponent<AnimationEventSink>();
            if (targetSteps != null)
                targetSteps.Footstep += OnFootstep;
            lastTargetYaw = target.eulerAngles.y;
        }
        SetCursorLocked(true);
        SnapBehindTarget();
    }

    private void OnDestroy()
    {
        if (targetSteps != null)
            targetSteps.Footstep -= OnFootstep;
        wallGlass?.Release();
    }

    // Cada passo na disparada dá um "tranco" para baixo e alterna o balanço lateral.
    private void OnFootstep()
    {
        if (speedFactor < 0.05f)
            return;
        bobVelocity -= stepBob * 14f * speedFactor;
        stepSide     = -stepSide;
        rollTarget   = stepSide * stepRoll * speedFactor;
    }

    // Enquadra dois personagens por alguns instantes (finalizações): chega perto, desce e vai para o lado.
    public static void Frame(Transform first, Transform second, float seconds)
    {
        if (instance == null || first == null || second == null)
            return;
        if (instance.frameBlend <= 0f)
            instance.frameSide = 0f; // o lado é escolhido uma vez por cena, para a câmera não trocar no meio
        instance.frameFirst  = first;
        instance.frameSecond = second;
        instance.frameUntil  = Time.unscaledTime + seconds;
    }

    // Fecha o campo de visão por um instante (graus) e solta: aparo, golpe carregado, corte forte.
    public static void Punch(float degrees)
    {
        if (instance != null)
            instance.zoomPunch = Mathf.Max(instance.zoomPunch, degrees);
    }

    // Empurrão curto numa direção do mundo (a do golpe) que volta sozinho. strength: deslocamento em metros
    public static void Kick(Vector3 direction, float strength)
    {
        if (instance != null)
            instance.kickVelocity = Vector3.ClampMagnitude(instance.kickVelocity + direction.normalized * (strength * KickImpulse), 0.5f * KickImpulse);
    }

    // Mola criticamente amortecida: um impulso v desloca no máximo v / (e * 18)
    private const float KickStiffness = 324f, KickDamping = 36f, KickImpulse = 49f;
    private Vector3 kickOffset, kickVelocity;

    private Transform frameFirst, frameSecond;
    private Vector3 framePivot;
    private float frameUntil, frameSide, frameExtra;
    private float zoomPunch;

    // Apertar "travar" sem inimigo por perto: a câmera gira para trás do personagem.
    public static void RecenterBehindTarget()
    {
        if (instance != null && instance.target != null)
            instance.recenterUntil = Time.unscaledTime + 0.35f;
    }

    private float recenterUntil;

    // Coloca a câmera atrás do alvo na hora, sem suavização (início, teleporte, respawn).
    public void SnapBehindTarget()
    {
        if (target == null)
            return;
        yaw             = target.eulerAngles.y;
        pivot           = target.position + Vector3.up * pivotHeight;
        pivotVelocity   = Vector3.zero;
        currentDistance = distance;
        lagOffset       = Vector3.zero;
        bob = bobVelocity = roll = rollTarget = bank = lookAhead = burst = burstShown = 0f;
        lastTargetYaw   = target.eulerAngles.y;
        if (targetController != null)
            lastTargetVelocity = targetController.PlanarVelocity;
    }

    private void LateUpdate()
    {
        if (target == null)
            return;

        HandleCursor();
        // Tempo real: a câmera continua suave durante o hit stop. Gravando com passo fixo (captureDeltaTime),
        // o tempo real não tem relação com o do jogo e a câmera ficaria para trás.
        float dt = Time.captureDeltaTime > 0f ? Time.captureDeltaTime : Time.unscaledDeltaTime;
        bool locked = targetLock != null && targetLock.IsLocked;

        if (Cursor.lockState == CursorLockMode.Locked)
        {
            float mouseX = Input.GetAxis("Mouse X") * sensitivity * GameSettings.Sensitivity;
            float mouseY = Input.GetAxis("Mouse Y") * sensitivity * GameSettings.Sensitivity * (invertY ? -1f : 1f);
            if (Mathf.Abs(mouseX) + Mathf.Abs(mouseY) > 0.02f)
                lastMouseTime = Time.unscaledTime;
            if (locked)
                pitchOffset = Mathf.Clamp(pitchOffset - mouseY, -20f, 35f); // o mouse X troca de alvo (TargetLock)
            else
            {
                yaw   += mouseX;
                pitch -= mouseY;
            }
            distance = Mathf.Clamp(distance - Input.GetAxis("Mouse ScrollWheel") * zoomSpeed, minDistance, maxDistance);
        }

        Vector3 desiredPivot = target.position + Vector3.up * pivotHeight;
        float wantedDistance = distance;
        if (locked)
        {
            // Atrás do player, olhando para o alvo
            Vector3 aim     = targetLock.TargetPoint;
            Vector3 toAim   = aim - desiredPivot;
            Vector3 flat    = new Vector3(toAim.x, 0f, toAim.z);
            float separation = flat.magnitude;
            float blend     = 1f - Mathf.Exp(-0.693f * dt / Mathf.Max(0.01f, lockOnHalflife));
            if (separation > 0.3f)
            {
                float wantedYaw = Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg;
                yaw = Mathf.LerpAngle(yaw, wantedYaw, blend);
            }
            // Alvo acima (lançado): a câmera abaixa para olhar para cima; abaixo: sobe
            float elevation = Mathf.Atan2(toAim.y, Mathf.Max(separation, 1f)) * Mathf.Rad2Deg;
            float wantedPitch = lockOnPitch - elevation * 0.7f + pitchOffset;
            pitch = Mathf.LerpAngle(pitch, wantedPitch, blend);
            desiredPivot += Vector3.Lerp(Vector3.zero, toAim, lockOnPivotBias);
            wantedDistance += Mathf.Min(separation * lockOnDistancePerMeter, lockOnMaxExtraDistance);
        }
        else
        {
            pitchOffset = Mathf.MoveTowards(pitchOffset, 0f, dt * 40f);
            if (Time.unscaledTime < recenterUntil)
                yaw = Mathf.LerpAngle(yaw, target.eulerAngles.y, 1f - Mathf.Exp(-12f * dt));
        }
        pitch = Mathf.Clamp(pitch, minPitch, maxPitch);

        float shownPitch = pitch;
        if (targetController != null)
        {
            Vector3 v    = targetController.SeenVelocity;
            float wanted = Mathf.InverseLerp(targetController.moveSpeed, targetController.sprintSpeed, v.magnitude);
            speedFactor  = Mathf.Lerp(speedFactor, wanted * GameSettings.SpeedEffect, 1f - Mathf.Exp(-3.2f * dt));
            UpdateSpeedMotion(dt);
            if (!locked)
                FollowSprint(v, dt);
            wantedDistance = Mathf.Max(minDistance, wantedDistance + sprintDistanceBoost * speedFactor)
                             + burstDistance * burstShown * GameSettings.SpeedEffect;
            desiredPivot += Vector3.down * (sprintPivotDrop * speedFactor)
                            + Quaternion.Euler(0f, yaw, 0f) * Vector3.right * lookAhead;
            // Só abaixa quem está olhando de cima; o ângulo guardado não muda, então volta sozinho ao parar
            shownPitch = pitch - Mathf.Max(0f, pitch - sprintPitch) * 0.75f * speedFactor;
        }
        // Olhando para fora da parede, o corpo sai da frente da mira
        outBlend = Mathf.MoveTowards(outBlend, parkour != null && parkour.LookingOut ? 1f : 0f, dt * 3.5f);
        if (outBlend > 0f)
        {
            if (parkour.LookingOut)
                outSide = parkour.LookSide;
            outShift = Mathf.Lerp(outShift, outSide, 1f - Mathf.Exp(-8f * dt));
            desiredPivot += (Quaternion.Euler(0f, yaw, 0f) * Vector3.right * (outShift * lookOutShift) + Vector3.up * 0.2f) * Mathf.SmoothStep(0f, 1f, outBlend);
        }
        // Mirando um arremesso: por cima do ombro, com o centro da tela livre
        aimBlend = Mathf.MoveTowards(aimBlend, throwing != null && throwing.IsAiming && !locked ? 1f : 0f, dt * 5f);
        if (aimBlend > 0f)
        {
            float k = Mathf.SmoothStep(0f, 1f, aimBlend);
            desiredPivot  += (Quaternion.Euler(0f, yaw, 0f) * Vector3.right * aimShift + Vector3.up * 0.15f) * k;
            wantedDistance = Mathf.Lerp(wantedDistance, Mathf.Min(wantedDistance, aimDistance), k);
        }
        ApplyFrame(dt, ref desiredPivot, ref wantedDistance, ref shownPitch, out float shownYaw);

        pivot = followSmoothTime > 0f
            ? Vector3.SmoothDamp(pivot, desiredPivot + lagOffset, ref pivotVelocity, followSmoothTime, Mathf.Infinity, dt)
            : desiredPivot + lagOffset;

        // Correndo na parede a câmera tomba para o lado de fora, junto com o corpo
        parkourRoll = Mathf.Lerp(parkourRoll, parkour != null ? parkour.CameraRoll * GameSettings.SpeedEffect : 0f, 1f - Mathf.Exp(-7f * dt));
        Quaternion rotation = Quaternion.Euler(shownPitch, shownYaw, (bank + roll + parkourRoll) * (1f - frameBlend));
        Vector3 back        = rotation * Vector3.back;

        // Aproxima na hora (para nunca atravessar nada) e afasta suavemente.
        float allowed   = GetAllowedDistance(pivot, back, wantedDistance);
        // Um poste que passa correndo entre a câmera e o personagem não é motivo para ela pular para perto
        bool thin = allowed < wantedDistance - 0.05f && !(parkour != null && parkour.HasSurface) && IsThinObstacle(pivot, back, allowed, wantedDistance);
        thinTime  = thin ? thinTime + dt : 0f;
        if (thin && thinTime < thinGrace)
            allowed = wantedDistance;
        currentDistance = allowed < currentDistance
            ? allowed
            : Mathf.Lerp(currentDistance, allowed, 1f - Mathf.Exp(-6f * dt));

        Vector3 position = pivot + back * currentDistance;

        // Disparada: tranco de cada passo + vibração (mais forte quanto mais rápido)
        position += rotation * Vector3.up * (bob * GameSettings.SpeedEffect);
        if (speedFactor > 0.01f && runVibration > 0f)
        {
            float t = Time.unscaledTime * runVibrationFrequency;
            Vector3 vibration = new Vector3(Mathf.PerlinNoise(t, 0.17f) - 0.5f, Mathf.PerlinNoise(0.53f, t) - 0.5f, 0f);
            position += rotation * vibration * (2f * runVibration * speedFactor * speedFactor);
        }

        if (shakeTrauma > 0f)
        {
            float t       = Time.unscaledTime * 30f;
            Vector3 noise = new Vector3(Mathf.PerlinNoise(t, 0.3f) - 0.5f, Mathf.PerlinNoise(0.7f, t) - 0.5f, 0f);
            position     += rotation * noise * (2f * shakeTrauma * shakeMagnitude * GameSettings.Shake);
            rotation     *= Quaternion.Euler(0f, 0f, (Mathf.PerlinNoise(t, t) - 0.5f) * 4f * shakeTrauma * GameSettings.Shake);
            shakeTrauma   = Mathf.Max(0f, shakeTrauma - shakeDecay * dt);
        }

        for (float left = Mathf.Min(dt, 0.1f); left > 0f; left -= BobStep)
        {
            float step    = Mathf.Min(left, BobStep);
            kickVelocity += (-KickStiffness * kickOffset - KickDamping * kickVelocity) * step;
            kickOffset   += kickVelocity * step;
        }
        position += kickOffset * GameSettings.Shake;

        transform.SetPositionAndRotation(position, rotation);
        if (outBlend > 0f && parkour != null)
            (wallGlass ??= new WallGlass(target.GetComponent<Animator>())).Show(parkour, position, Mathf.SmoothStep(0f, 1f, outBlend));
        else
            wallGlass?.Hide();
        UpdateFieldOfView(dt);
    }

    // Disparada: sem a mão no mouse a câmera gira devagar até ficar atrás do personagem, e abre espaço para o
    // lado aonde ele vai. Correndo na direção da câmera ela não gira: a volta completa só atrapalharia.
    private void FollowSprint(Vector3 velocity, float dt)
    {
        float angle = velocity.sqrMagnitude > 1f
            ? Mathf.DeltaAngle(yaw, Mathf.Atan2(velocity.x, velocity.z) * Mathf.Rad2Deg) : 0f;
        float side  = Mathf.Sin(angle * Mathf.Deg2Rad);
        lookAhead   = Mathf.Lerp(lookAhead, side * turnLookAhead * speedFactor, 1f - Mathf.Exp(-3f * dt));

        if (targetController.IsSprinting && Time.unscaledTime - lastMouseTime > sprintFollowDelay)
            yaw += side * Mathf.InverseLerp(170f, 110f, Mathf.Abs(angle)) * sprintFollowSpeed * speedFactor * dt;
    }

    // Finalização: os dois quase de perfil, de perto e de baixo. Entra e sai misturando com o quadro normal.
    private void ApplyFrame(float dt, ref Vector3 wantedPivot, ref float wantedDistance, ref float shownPitch, out float shownYaw)
    {
        shownYaw = yaw;
        bool framing = Time.unscaledTime < frameUntil && frameFirst != null && frameSecond != null;
        if (framing)
        {
            Vector3 axis = frameSecond.position - frameFirst.position;
            axis.y       = 0f;
            framePivot   = (frameFirst.position + frameSecond.position) * 0.5f + Vector3.up * (pivotHeight * 0.75f);
            frameExtra   = axis.magnitude * 0.5f;
            if (axis.sqrMagnitude > 0.01f)
            {
                float line = Mathf.Atan2(axis.x, axis.z) * Mathf.Rad2Deg;
                if (frameSide == 0f)
                    frameSide = ChooseFrameSide(line);
                frameYaw = line + 62f * frameSide;
            }
        }
        frameBlend = Mathf.MoveTowards(frameBlend, framing ? 1f : 0f, dt / (framing ? 0.18f : 0.4f));
        if (frameBlend <= 0f)
            return;

        float k        = Mathf.SmoothStep(0f, 1f, frameBlend);
        wantedPivot    = Vector3.Lerp(wantedPivot, framePivot, k);
        wantedDistance = Mathf.Lerp(wantedDistance, frameDistance + frameExtra, k);
        shownPitch     = Mathf.LerpAngle(shownPitch, framePitch, k);
        shownYaw       = Mathf.LerpAngle(yaw, frameYaw, k);
    }

    // Dos dois lados possíveis, o que tem espaço; empatando, o mais perto de onde a câmera já está
    private float ChooseFrameSide(float line)
    {
        float Room(float side) => GetAllowedDistance(framePivot, Quaternion.Euler(framePitch, line + 62f * side, 0f) * Vector3.back, frameDistance);
        float right = Room(1f), left = Room(-1f);
        if (Mathf.Abs(right - left) > 0.6f)
            return right > left ? 1f : -1f;
        return Mathf.Abs(Mathf.DeltaAngle(yaw, line + 62f)) <= Mathf.Abs(Mathf.DeltaAngle(yaw, line - 62f)) ? 1f : -1f;
    }

    // Movimentos da câmera que vêm da velocidade do personagem (fora o tranco dos passos, que vem dos eventos).
    private void UpdateSpeedMotion(float dt)
    {
        // Mola do tranco dos passos (um pouco menos que criticamente amortecida: afunda e volta com um leve repique)
        // Em passos curtos: com um engasgo (dt grande) a integração direta explodiria e a câmera daria um salto.
        for (float left = Mathf.Min(dt, 0.1f); left > 0f; left -= BobStep)
        {
            float step   = Mathf.Min(left, BobStep);
            bobVelocity += (-220f * bob - 22f * bobVelocity) * step;
            bob         += bobVelocity * step;
        }
        rollTarget   = Mathf.MoveTowards(rollTarget, 0f, stepRoll * 2.5f * dt);
        roll         = Mathf.Lerp(roll, rollTarget, 1f - Mathf.Exp(-12f * dt));

        // Inclinação nas curvas: proporcional ao giro do personagem e à velocidade
        float yawNow  = target.eulerAngles.y;
        float yawRate = Time.deltaTime > 0f ? Mathf.DeltaAngle(lastTargetYaw, yawNow) / Time.deltaTime : 0f;
        lastTargetYaw = yawNow;
        float bankTarget = Mathf.Clamp(-yawRate * turnBank, -maxTurnBank, maxTurnBank) * speedFactor;
        bank = Mathf.Lerp(bank, bankTarget, 1f - Mathf.Exp(-4f * dt));

        // Atraso de aceleração: a câmera "fica para trás" na arrancada e adianta na freada
        Vector3 velocity = targetController.PlanarVelocity;
        if (Time.deltaTime > 0f)
        {
            Vector3 acceleration = (velocity - lastTargetVelocity) / Time.deltaTime;
            Vector3 wantedLag    = Vector3.ClampMagnitude(-acceleration * accelerationLag, maxAccelerationLag);
            lagOffset = Vector3.Lerp(lagOffset, wantedLag, 1f - Mathf.Exp(-5f * dt));
        }
        lastTargetVelocity = velocity;

        // Arrancada: o personagem escapa da câmera, o campo de visão estoura e ela alcança em seguida
        bool sprinting = targetController.IsSprinting && velocity.magnitude > targetController.moveSpeed * 0.8f;
        if (sprinting && !wasSprinting)
            burst = 1f;
        wasSprinting = sprinting;
        burst      = Mathf.MoveTowards(burst, 0f, dt / Mathf.Max(0.05f, burstRecovery));
        burstShown = Mathf.Lerp(burstShown, Mathf.SmoothStep(0f, 1f, burst), 1f - Mathf.Exp(-18f * dt));
    }

    private void UpdateFieldOfView(float dt)
    {
        if (cam == null)
            return;

        float boost = 0f;
        if (targetController != null)
        {
            float speed = targetController.SeenVelocity.magnitude;
            boost = (sprintFovBoost * Mathf.InverseLerp(targetController.moveSpeed, targetController.sprintSpeed, speed)
                     + momentumFov * (momentum != null ? momentum.Shown : 0f)) * GameSettings.SpeedEffect;
        }
        // Só a parte que acompanha a velocidade é suavizada: a arrancada e o golpe precisam estourar na hora
        smoothedFov = Mathf.Lerp(smoothedFov, boost, 1f - Mathf.Exp(-fovSharpness * dt));
        zoomPunch   = Mathf.Lerp(zoomPunch, 0f, 1f - Mathf.Exp(-9f * dt));
        cam.fieldOfView = baseFov + smoothedFov + sprintFovPunch * burstShown * GameSettings.SpeedEffect
                          - zoomPunch * GameSettings.Shake - frameZoom * Mathf.SmoothStep(0f, 1f, frameBlend);
    }

    private float GetAllowedDistance(Vector3 origin, Vector3 direction, float maxDistance)
    {
        int count     = Physics.SphereCastNonAlloc(origin, collisionRadius, direction, hits, maxDistance, collisionMask, QueryTriggerInteraction.Ignore);
        float allowed = maxDistance;

        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = hits[i];
            // distance 0 = esfera já começou encostando; ignorar evita a câmera "colapsar"
            if (hit.distance <= 0f || IsIgnored(hit.collider))
                continue;
            float reach = hit.distance - collisionPadding;
            if (parkour != null && parkour.LookingOut && IsClimbedWall(hit))
                reach = Mathf.Max(reach, DepthInside(hit.collider, origin + direction * hit.distance, direction, maxDistance - hit.distance) + hit.distance - collisionRadius - 0.1f);
            allowed = Mathf.Min(allowed, reach);
        }
        return Mathf.Max(allowed, 0.5f);
    }

    // Pendurado e olhando para fora, a câmera fica atrás do corpo, ou seja, dentro da parede: de lá ela é invisível.
    // Só não pode sair pelo outro lado, onde a parede taparia tudo
    private bool IsClimbedWall(in RaycastHit hit)
    {
        return Vector3.Dot(hit.normal, parkour.SurfaceNormal) > 0.9f && Mathf.Abs(Vector3.Dot(hit.point - parkour.SurfacePoint, parkour.SurfaceNormal)) < 0.5f;
    }

    private static float DepthInside(Collider wall, Vector3 entry, Vector3 direction, float most)
    {
        most += 1f;
        for (float d = 0.5f; d < most + 0.5f; d += 0.5f)
            if (wall.Raycast(new Ray(entry + direction * d, -direction), out RaycastHit exit, d - 0.05f) && Vector3.Dot(exit.normal, direction) > 0f)
                return d - exit.distance;
        return most;
    }

    // Fino e com espaço livre do outro lado, onde a câmera quer ficar
    private bool IsThinObstacle(Vector3 origin, Vector3 direction, float allowed, float wanted)
    {
        Vector3 end = origin + direction * wanted;
        int inside  = Physics.OverlapSphereNonAlloc(end, collisionRadius, overlaps, collisionMask, QueryTriggerInteraction.Ignore);
        bool slim = false;
        for (int i = 0; i < inside; i++)
        {
            if (IsIgnored(overlaps[i]))
                continue;
            // O próprio poste cruzando a câmera: ela o atravessa em vez de dar um tranco no último instante
            Vector3 size = overlaps[i].bounds.size;
            if (Mathf.Max(size.x, size.z) > thinObstacle)
                return false;
            slim = true;
        }
        if (slim)
            return true;
        float fromBehind = GetAllowedDistance(end, -direction, wanted);
        return fromBehind < wanted && wanted - allowed - fromBehind < thinObstacle;
    }

    private readonly Collider[] overlaps = new Collider[8];

    private bool IsIgnored(Collider col)
    {
        // Personagens (player, bonecos) e objetos soltos (espada caída) não empurram a câmera.
        if (col.transform.IsChildOf(target.root))
            return true;
        if (col.GetComponentInParent<Health>() != null)
            return true;
        Rigidbody body = col.attachedRigidbody;
        return body != null && !body.isKinematic;
    }

    // Com um menu aberto o mouse fica solto; o Esc é do menu (GameMenu)
    private void HandleCursor()
    {
        if (GameMenu.IsOpen)
        {
            if (Cursor.lockState == CursorLockMode.Locked)
                SetCursorLocked(false);
        }
        else if (GameMenu.JustClosed)
            SetCursorLocked(true);
        else if (!GameMenu.Exists && Input.GetKeyDown(KeyCode.Escape))
            SetCursorLocked(false);
        else if (Cursor.lockState != CursorLockMode.Locked && Input.GetMouseButtonDown(0) && Application.isFocused)
            SetCursorLocked(true);
    }

    private static void SetCursorLocked(bool locked)
    {
        Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible   = !locked;
    }
}
