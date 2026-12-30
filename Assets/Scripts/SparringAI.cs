using UnityEngine;

// Boneco de sparring: um boneco de treino que também ataca, para testar defesa e esquiva.
//
// Cada golpe tem duas partes: a preparação (o começo do clipe, esticado: arma o golpe e segura) e a
// soltura, em velocidade cheia. Assim o instante do acerto é conhecido desde o começo, e o clarão em
// forma de estrela sai sempre GlintLead segundos antes dele. A cor diz o que fazer:
//   branco   = golpe comum: bloqueia, apara ou esquiva;
//   azul     = dá para bloquear, mas custa muita energia; aparar rende mais;
//   vermelho = atravessa a guarda e o aparo: só esquiva.
// Golpes marcados "chained" na tabela emendam no anterior e saem em sequência. Aparado no meio dela, o
// golpe só quica e o próximo vem; aparado no último, o inimigo fica aberto.
//
// Se o player estiver no meio da esquiva, com os frames de invencibilidade, é uma ESQUIVA PERFEITA: o
// tempo fica lento por um instante (ideia do "SlowTime" do RPG Character Mecanim Animation Pack).
// Apanhar interrompe o ataque do boneco, então dá para "ganhar a troca" golpeando primeiro.
//
// Com "chase" ligado (inimigos da arena) ele persegue o player, rodeia enquanto espera a vez
// (AttackTokens) e avança no golpe. Sem ele, fica no lugar.
[RequireComponent(typeof(TrainingDummy))]
public class SparringAI : MonoBehaviour
{
    [Tooltip("Desligado, vira um boneco de treino comum")]
    public bool aggressive = true;
    [Tooltip("Começa um ataque quando o player está mais perto que isso (centro a centro)")]
    public float attackRange = 3.2f;
    [Tooltip("Espera (s) entre um ataque e outro (sorteado entre x e y)")]
    public Vector2 cooldown = new Vector2(1.6f, 3f);

    [Header("Aviso")]
    [Tooltip("Tempo (s) armando o golpe e girando para o player antes dele sair")]
    public float telegraphTime = 0.6f;
    public float telegraphTurnSpeed = 400f;
    [Tooltip("Brilho do corpo durante o aviso, na cor do golpe. O aviso principal é a estrela")]
    public float telegraphIntensity = 0.8f;

    [Header("Golpe")]
    public string attackState = "Attack";
    public AnimationClip attackClip;
    public float attackSpeed = 1f;
    [Tooltip("Janela do golpe, em tempo normalizado da animação")]
    public Vector2 hitWindow = new Vector2(0.22f, 0.34f);
    public float damage = 15f;
    public float knockback = 0.8f;
    [Tooltip("Alcance do golpe na janela (centro a centro)")]
    public float hitRange = 3.4f;
    [Range(0f, 180f)] public float hitAngle = 65f;
    [Tooltip("Estado de guarda entre os ataques")]
    public string guardState = "Idle";

    [Tooltip("Golpe pesado: empurra mais e treme mais a câmera")]
    public bool heavyHits;
    [Tooltip("Golpes a mais, sorteados junto com o de cima")]
    public AttackOption[] extraAttacks;
    [Tooltip("Tabela de golpes. Preenchida, substitui os golpes de cima")]
    public AttackOption[] attacks;
    [Tooltip("Tempo (s) entre um acerto e o próximo dentro de uma sequência")]
    public float chainGap = 0.62f;
    [Tooltip("Peso do golpe azul na guarda (1 = golpe comum)")]
    public float blueGuardCost = 2.2f;
    [Tooltip("Tempo (s) aberto depois de aparado")]
    public float parriedTime = 1.8f;

    [Header("Perseguição")]
    [Tooltip("Persegue o player em vez de esperar parado")]
    public bool chase;
    public float chaseSpeed = 4.8f;
    public float circleSpeed = 1.3f;
    [Tooltip("Distância em que rodeia o player enquanto espera a vez")]
    public float circleDistance = 5f;
    public float acceleration = 14f;
    [Tooltip("Avanço (m/s) durante o golpe, até encostar")]
    public float lungeSpeed = 5f;
    [Tooltip("Espaço (m) que mantém dos outros inimigos")]
    public float spacing = 2.2f;

    [Header("Andar (estados do Animator)")]
    [Tooltip("Mistura caminhada e trote pelo parâmetro MoveSpeed")]
    public string moveState = "Move";
    public string walkBackState = "WalkBack";
    public string walkLeftState = "WalkLeft";
    public string walkRightState = "WalkRight";
    [Tooltip("Salto para trás depois de bater de perto (vazio = não recua)")]
    public string retreatState;
    [Range(0f, 1f)] public float retreatChance = 0.6f;

    public enum AttackKind { Common, Blue, Red }

    // Um golpe da tabela. Só estado, clipe, janela e velocidade são obrigatórios; zero nos outros = padrão
    [System.Serializable]
    public struct AttackOption
    {
        public string state;
        public AnimationClip clip;
        public Vector2 hitWindow;
        public float speed;
        [Tooltip("Common = branco. Blue = bloquear custa caro. Red = atravessa a guarda")]
        public AttackKind kind;
        [Tooltip("Emenda no golpe anterior da tabela (sequência)")]
        public bool chained;
        [Tooltip("Multiplica o dano do inimigo (0 = 1)")]
        public float damageScale;
        [Tooltip("Peso no sorteio (0 = 1)")]
        public float weight;
        [Tooltip("De que osso sai o clarão. Hips = a arma da mão direita")]
        public HumanBodyBones glintBone;
        [Tooltip("Clipe que chega correndo: velocidade (m/s) da passada enquanto arma o golpe")]
        public float approach;
    }

    // Medidas dos clipes da Quaternius no boneco em escala 1: velocidade (m/s) e duração (s)
    private const float WalkSpeed = 1.05f, WalkLength = 1.33f, JogSpeed = 6.1f, JogLength = 0.93f;
    // Passos em guarda (pacote da DoubleL): m/s do pé apoiado
    private const float GuardSideSpeed = 1.45f, GuardBackSpeed = 1.37f;
    // Salto para trás: trecho no ar (s do clipe), distância (m) e duração (s) no jogo
    private const float RetreatFrom = 0.12f, RetreatTo = 0.5f, RetreatDistance = 2.2f, RetreatTime = 0.85f;
    // Na caminhada da Quaternius o pé apoiado anda menos que a média do clipe. Com este ganho ele para no chão
    private const float StrideGain = 1.22f;
    private static readonly int MoveSpeedId = Animator.StringToHash("MoveSpeed");

    // Antecedência do clarão: sempre a mesma, para dar para aprender
    public const float GlintLead = 0.45f;
    private const float ReadyFraction = 0.62f;  // até onde do caminho para o acerto vai a preparação
    private const float ChainFollow = 0.12f;    // o golpe anterior ainda anda isto antes do próximo armar
    private const float ContactDistance = 1.9f;
    private const float ApproachLimit = 3.5f; // não alcançou neste tempo: devolve a vez

    private enum Phase { Idle, Telegraph, Attack }

    private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
    private static readonly int AttackSpeedId = Animator.StringToHash("AttackSpeed");

    private TrainingDummy dummy;
    private EnemyPosture posture;
    private PlayerDefense defense;
    private Transform weaponPoint;
    private AttackOption[] table;
    private AttackOption[] basicTable;
    private int strike;          // golpe atual na tabela
    private int lastPick = -1;
    private float readyTime;     // s do clipe em que a preparação segura
    private float prepareTime;   // s de preparação do golpe atual
    private float impactTime;    // s do começo da preparação até o acerto
    private float followUntil;   // sequência: fim do golpe anterior
    private bool glinted;
    private Health health;
    private Animator animator;
    private const string PointName = "PontoDoGolpe";
    private Renderer[] renderers;
    private MaterialPropertyBlock block;
    private PlayerCombat player;
    private Health playerHealth;
    private Phase phase;
    private float phaseTime;
    private float nextAttackTime;
    private bool resolved;
    private AttackOption attack;
    private Vector3 velocity;
    private string moving;
    private float movingSince;
    private float turnSince;
    private float side = 1f;
    private float sideUntil;
    private float retreatStart = -1f;

    public static readonly System.Collections.Generic.List<SparringAI> All = new System.Collections.Generic.List<SparringAI>();

    public bool IsTelegraphing => phase == Phase.Telegraph;
    public bool IsAttacking => phase == Phase.Attack;
    public AttackKind CurrentKind => attack.kind;
    // Quanto falta (s) para o golpe em andamento acertar; infinito fora de um golpe
    public float TimeToImpact => phase == Phase.Idle || resolved || followUntil > 0f ? float.PositiveInfinity : impactTime - phaseTime;

    // Finalização em andamento: os outros largam o golpe, abrem espaço e assistem
    private static Transform stage;
    private static SparringAI stageActor;
    private static float stageUntil;

    public static bool OnHold => stage != null && Time.time < stageUntil;

    public static void HoldOthers(Transform center, SparringAI actor, float seconds)
    {
        stage      = center;
        stageActor = actor;
        stageUntil = Time.time + seconds;
        for (int i = All.Count - 1; i >= 0; i--)
            if (All[i] != actor && All[i].phase != Phase.Idle)
                All[i].Interrupt(0.5f);
    }

    public static void ReleaseOthers()
    {
        stage = null;
    }

    private void Awake()
    {
        dummy     = GetComponent<TrainingDummy>();
        health    = GetComponent<Health>();
        animator  = GetComponent<Animator>();
        renderers = GetComponentsInChildren<Renderer>();
        block     = new MaterialPropertyBlock();
        posture   = GetComponent<EnemyPosture>();
        FindWeapon();
    }

    // De novo quando a arma muda (EnemyStyle)
    public void FindWeapon()
    {
        if (weaponPoint != null && weaponPoint.name == PointName)
            Destroy(weaponPoint.gameObject);
        weaponPoint = FindWeaponPoint();
    }

    // Ponto do clarão na arma: perto da ponta do que o boneco segura na mão direita
    private Transform FindWeaponPoint()
    {
        Transform hand = animator != null && animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.RightHand) : null;
        if (hand == null)
            return transform;
        MeshRenderer held = hand.GetComponentInChildren<MeshRenderer>();
        if (held == null)
            return hand;
        Bounds b = held.localBounds;
        Vector3 size = b.size, axis = size.x > size.y && size.x > size.z ? Vector3.right : size.y > size.z ? Vector3.up : Vector3.forward;
        Vector3 reach = axis * (Vector3.Dot(b.extents, axis) * 0.8f);
        Vector3 a = b.center + reach, c = b.center - reach;
        Vector3 handLocal = held.transform.InverseTransformPoint(hand.position);
        var point = new GameObject(PointName).transform;
        point.SetParent(held.transform, false);
        point.localPosition = (a - handLocal).sqrMagnitude > (c - handLocal).sqrMagnitude ? a : c;
        return point;
    }

    // Troca os golpes do inimigo (perfil da arena, moveset de inimigo)
    public void SetAttacks(AttackOption[] options)
    {
        attacks  = options;
        lastPick = -1;
    }

    private void OnEnable()
    {
        All.Add(this);
        health.Damaged += OnInterrupted;
        health.Died    += OnInterrupted;
    }

    private void OnDisable()
    {
        All.Remove(this);
        AttackTokens.Release(this);
        health.Damaged -= OnInterrupted;
        health.Died    -= OnInterrupted;
        ClearGlow();
    }

    private void Start()
    {
        player = FindFirstObjectByType<PlayerCombat>();
        if (player != null)
        {
            playerHealth = player.GetComponent<Health>();
            defense      = player.GetComponent<PlayerDefense>();
        }
        nextAttackTime = Time.time + Random.Range(cooldown.x, cooldown.y);
        dummy.PlayState(guardState, 0.2f);
    }

    // Apanhou (ou caiu): o ataque é cancelado e o boneco espera antes de tentar de novo
    private void OnInterrupted(DamageInfo info)
    {
        if (dummy.Shrugs(info))
            return;
        Interrupt(0f);
    }

    // Larga o golpe em andamento, devolve a vez e espera "seconds" além do intervalo normal
    public void Interrupt(float seconds)
    {
        StopMoving();
        AttackTokens.Release(this);
        bool attacking = phase != Phase.Idle;
        if (attacking)
            ClearGlow();
        if (animator != null)
            animator.speed = 1f;
        phase            = Phase.Idle;
        followUntil      = 0f;
        retreatStart     = -1f;
        dummy.facePlayer = true;
        nextAttackTime   = Time.time + seconds + Random.Range(cooldown.x, cooldown.y);
        if (attacking && !dummy.IsStunned)
            dummy.PlayState(guardState, 0.2f); // interrompido sem apanhar: não fica preso na pose do golpe
    }

    // O player aparou o golpe: a sequência acaba ali, a arma quica e ele fica atordoado
    public void Parried(Vector3 away)
    {
        if (phase != Phase.Attack)
            return;
        resolved = true;
        if (posture != null)
        {
            posture.Damage(30f * (attack.kind == AttackKind.Blue ? 1.6f : 1f));
            if (posture.IsBroken)
                return;
        }
        Interrupt(parriedTime);
        dummy.Open(parriedTime, dummy.stunnedState, dummy.parriedState, 0.55f);
        dummy.Shove(away, 0.7f);
    }

    private bool HasNext => table != null && strike + 1 < table.Length && table[strike + 1].chained;

    private void Update()
    {
        if (player == null || playerHealth == null)
            return;

        if (OnHold && stageActor != this)
        {
            BackOff(Time.deltaTime);
            return;
        }

        switch (phase)
        {
            case Phase.Idle:
                if (retreatStart >= 0f)
                {
                    UpdateRetreat();
                    break;
                }
                if (chase)
                    UpdateChase(Time.deltaTime);
                if (aggressive && CanAttack())
                {
                    if (chase)
                        StopMoving();
                    phase = Phase.Telegraph;
                    ChooseAttack();
                    dummy.facePlayer = false; // o giro do aviso é feito aqui, mais rápido
                }
                break;
            case Phase.Telegraph:
                UpdateTelegraph(Time.deltaTime);
                break;
            case Phase.Attack:
                UpdateAttack(Time.deltaTime);
                break;
        }
    }

    // Bateu de perto: salta para trás e reabre a distância
    private bool StartRetreat()
    {
        if (!chase || string.IsNullOrEmpty(retreatState) || Random.value > retreatChance)
            return false;
        Vector3 toPlayer = player.transform.position - transform.position;
        toPlayer.y = 0f;
        // Atrás precisa haver chão: não salta de uma beirada nem contra a parede
        Vector3 landing = transform.position - transform.forward * (RetreatDistance + 0.4f) + Vector3.up;
        if (toPlayer.magnitude > 3f || !Physics.Raycast(landing, Vector3.down, 1.8f, ~0, QueryTriggerInteraction.Ignore)
            || Physics.SphereCast(transform.position + Vector3.up, 0.3f, -transform.forward, out _, RetreatDistance, ~0, QueryTriggerInteraction.Ignore))
            return false;
        retreatStart = Time.time;
        dummy.PlayState(retreatState, 0.08f);
        return true;
    }

    private void UpdateRetreat()
    {
        float t = Time.time - retreatStart;
        if (t >= RetreatTime || !dummy.IsStanding || dummy.IsStunned)
        {
            retreatStart = -1f;
            StopMoving();
            return;
        }
        dummy.WalkVelocity = t >= RetreatFrom && t < RetreatTo ? -transform.forward * (RetreatDistance / (RetreatTo - RetreatFrom)) : Vector3.zero;
    }

    // Durante a finalização: recua até abrir uma roda e fica olhando
    private void BackOff(float dt)
    {
        AttackTokens.Release(this);
        nextAttackTime = Mathf.Max(nextAttackTime, stageUntil + Random.Range(0.3f, 1.2f));
        if (!chase || !dummy.IsStanding || dummy.IsStunned)
            return;
        Vector3 away = transform.position - stage.position;
        away.y = 0f;
        float distance = away.magnitude;
        Vector3 wanted = distance < 5f && distance > 0.01f ? away / distance * (circleSpeed * 1.6f) : Vector3.zero;
        velocity = Vector3.MoveTowards(velocity, wanted, acceleration * dt);
        dummy.WalkVelocity = velocity;
        AnimateWalk();
    }

    private bool CanAttack()
    {
        if (chase && !AttackTokens.Has(this))
            return false;
        if (Time.time < nextAttackTime || !dummy.IsStanding || dummy.IsStunned || playerHealth.IsDead)
            return false;
        Vector3 toPlayer = player.transform.position - transform.position;
        return Mathf.Abs(toPlayer.y) < 1.5f && new Vector2(toPlayer.x, toPlayer.z).magnitude <= attackRange;
    }

    private void UpdateChase(float dt)
    {
        if (!dummy.IsStanding || dummy.IsStunned)
        {
            StopMoving();
            return;
        }
        Vector3 toPlayer = player.transform.position - transform.position;
        toPlayer.y = 0f;
        float distance = toPlayer.magnitude;
        Vector3 forward = distance > 0.01f ? toPlayer / distance : transform.forward;

        bool hadTurn = AttackTokens.Has(this);
        bool myTurn = aggressive && !playerHealth.IsDead && Time.time >= nextAttackTime
                      && distance < circleDistance + 2.5f && AttackTokens.TryTake(this);
        if (myTurn && !hadTurn)
            turnSince = Time.time;
        if (hadTurn && (!myTurn || Time.time - turnSince > ApproachLimit))
        {
            AttackTokens.Release(this);
            nextAttackTime = Time.time + 1f;
            myTurn = false;
        }

        Vector3 wanted;
        if (myTurn)
            wanted = distance > attackRange * 0.85f ? forward * chaseSpeed : Vector3.zero;
        else if (distance > circleDistance + 1.5f)
            wanted = forward * chaseSpeed;
        else
        {
            if (Time.time > sideUntil)
            {
                side      = Random.value < 0.5f ? -1f : 1f;
                sideUntil = Time.time + Random.Range(1.5f, 3.5f);
            }
            wanted = Vector3.Cross(Vector3.up, forward) * (side * circleSpeed)
                     + forward * (Mathf.Clamp(distance - circleDistance, -1f, 1f) * circleSpeed);
        }

        foreach (SparringAI other in All)
        {
            if (other == this)
                continue;
            Vector3 away = transform.position - other.transform.position;
            away.y = 0f;
            float gap = away.magnitude;
            if (gap < spacing && gap > 0.01f)
                wanted += away / gap * ((1f - gap / spacing) * chaseSpeed);
        }

        velocity = Vector3.MoveTowards(velocity, Vector3.ClampMagnitude(wanted, chaseSpeed), acceleration * dt);
        dummy.WalkVelocity = velocity;
        AnimateWalk();
    }

    private void AnimateWalk()
    {
        // Velocidade como se o boneco estivesse em escala 1, a mesma em que os clipes foram medidos
        float speed   = velocity.magnitude / transform.lossyScale.y;
        Vector3 local = transform.InverseTransformDirection(velocity);
        string wanted = guardState;
        float rate    = 1f;
        if (speed > 0.25f)
        {
            if (Mathf.Abs(local.x) > Mathf.Abs(local.z))
            {
                wanted = local.x > 0f ? walkRightState : walkLeftState;
                rate   = speed / (GuardSideSpeed * StrideGain);
            }
            else if (local.z < 0f)
            {
                wanted = walkBackState;
                rate   = speed / (GuardBackSpeed * StrideGain);
            }
            else
            {
                // A mistura não anda exatamente na velocidade pedida: o ritmo corrige, e os pés não patinam
                wanted = moveState;
                float run    = Mathf.InverseLerp(WalkSpeed, JogSpeed, speed);
                float stride = Mathf.Lerp(WalkSpeed * WalkLength, JogSpeed * JogLength, run);
                rate = speed * Mathf.Lerp(WalkLength, JogLength, run) / stride;
                if (animator != null)
                    animator.SetFloat(MoveSpeedId, speed);
            }
        }
        // Sem ficar trocando de passo a cada variação pequena de direção
        if (wanted != moving && Time.time - movingSince > 0.25f)
        {
            moving      = wanted;
            movingSince = Time.time;
            dummy.PlayState(wanted, 0.2f);
        }
        if (animator != null)
            animator.speed = moving == wanted ? Mathf.Clamp(rate * StrideGain, 0.6f, 2.2f) : 1f;
    }

    private void StopMoving()
    {
        velocity           = Vector3.zero;
        dummy.WalkVelocity = Vector3.zero;
        moving             = null;
        movingSince        = 0f;
        if (chase && animator != null)
            animator.speed = 1f;
    }

    // ---- Golpe ----

    // Os campos antigos (um golpe e os extras) viram uma tabela quando não há outra
    private AttackOption[] BasicTable()
    {
        if (basicTable != null)
            return basicTable;
        int extra = extraAttacks != null ? extraAttacks.Length : 0;
        basicTable = new AttackOption[extra + 1];
        basicTable[0] = new AttackOption { state = attackState, clip = attackClip, hitWindow = hitWindow, speed = 1f };
        for (int i = 0; i < extra; i++)
            basicTable[i + 1] = extraAttacks[i];
        return basicTable;
    }

    private void ChooseAttack()
    {
        table = attacks != null && attacks.Length > 0 ? attacks : BasicTable();
        float total = 0f;
        for (int i = 0; i < table.Length; i++)
            total += Weight(i);
        float roll = Random.value * total;
        int pick = 0;
        for (int i = 0; i < table.Length; i++)
        {
            float w = Weight(i);
            if (w <= 0f)
                continue;
            pick = i;
            roll -= w;
            if (roll <= 0f)
                break;
        }
        lastPick = pick;
        BeginStrike(pick, telegraphTime);
    }

    // Só o primeiro golpe de cada sequência entra no sorteio; repetir o último é menos provável
    private float Weight(int i)
    {
        if (table[i].chained)
            return 0f;
        return (table[i].weight > 0f ? table[i].weight : 1f) * (i == lastPick ? 0.35f : 1f);
    }

    // Arma o golpe: "seconds" de preparação até soltar
    private void BeginStrike(int index, float seconds)
    {
        strike = index;
        attack = table[index];
        attack.speed = Mathf.Max(0.05f, (attack.speed > 0f ? attack.speed : 1f) * attackSpeed);
        float contact = attack.hitWindow.x * (attack.clip != null ? attack.clip.length : 1f);
        readyTime   = contact * ReadyFraction;
        float release = (contact - readyTime) / attack.speed;
        prepareTime = Mathf.Max(seconds, GlintLead + 0.02f - release, 0.05f);
        impactTime  = prepareTime + release;
        phaseTime   = 0f;
        followUntil = 0f;
        glinted     = false;
        resolved    = false;
        dummy.PlayState(attack.state, 0.1f);
        SetRate(2f * readyTime / prepareTime);
    }

    private void SetRate(float rate)
    {
        if (animator != null)
            animator.SetFloat(AttackSpeedId, rate);
    }

    private static Color KindColor(AttackKind kind) =>
        kind == AttackKind.Red ? DefenseEffects.RedColor : kind == AttackKind.Blue ? DefenseEffects.BlueColor : new Color(0.55f, 0.5f, 0.42f);

    // Preparação: sobe depressa e segura no alto, girando para o player
    private void Prepare(float dt)
    {
        FacePlayer(telegraphTurnSpeed, dt);
        float t = Mathf.Clamp01(phaseTime / prepareTime);
        float rate = 2f * readyTime * (1f - t) / prepareTime;
        SetRate(rate);
        if (chase && attack.approach > 0f)
        {
            // O clipe chega correndo: o corpo avança no ritmo da passada
            Vector3 toPlayer = player.transform.position - transform.position;
            toPlayer.y = 0f;
            dummy.WalkVelocity = toPlayer.magnitude > ContactDistance ? transform.forward * (attack.approach * rate) : Vector3.zero;
        }
        SetGlow(KindColor(attack.kind) * (telegraphIntensity * t * t));
    }

    private void UpdateGlint()
    {
        if (glinted || phaseTime < impactTime - GlintLead)
            return;
        glinted = true;
        Transform bone = attack.glintBone == HumanBodyBones.Hips || animator == null || !animator.isHuman
            ? weaponPoint : animator.GetBoneTransform(attack.glintBone);
        DefenseEffects.Glint(bone != null ? bone : weaponPoint, attack.kind);
    }

    private void UpdateTelegraph(float dt)
    {
        phaseTime += dt;
        Prepare(dt);
        UpdateGlint();
        if (phaseTime >= prepareTime)
        {
            ClearGlow();
            SetRate(attack.speed);
            phase = Phase.Attack;
        }
    }

    private void UpdateAttack(float dt)
    {
        phaseTime += dt;
        if (followUntil > 0f)
        {
            // Fim do golpe anterior da sequência; depois arma o próximo no ritmo de chainGap
            dummy.WalkVelocity = Vector3.zero;
            if (phaseTime >= followUntil)
            {
                BeginStrike(strike + 1, 0f);
                prepareTime = Mathf.Max(prepareTime, chainGap - ChainFollow - (impactTime - prepareTime));
                impactTime  = prepareTime + (attack.hitWindow.x * (attack.clip != null ? attack.clip.length : 1f) - readyTime) / attack.speed;
            }
            return;
        }

        UpdateGlint();
        if (phaseTime < prepareTime)
        {
            Prepare(dt);
            return;
        }
        if (phaseTime - dt < prepareTime)
        {
            ClearGlow();
            SetRate(attack.speed);
        }

        float length = attack.clip != null ? attack.clip.length : 1f;
        float n = (readyTime + (phaseTime - prepareTime) * attack.speed) / length;
        if (chase)
        {
            Vector3 toPlayer = player.transform.position - transform.position;
            toPlayer.y = 0f;
            bool lunging = n < attack.hitWindow.y && toPlayer.magnitude > ContactDistance;
            dummy.WalkVelocity = lunging ? transform.forward * lungeSpeed : Vector3.zero;
        }

        if (!resolved && n >= attack.hitWindow.x)
        {
            bool done = TryHitPlayer();
            if (phase != Phase.Attack)
                return; // aparado (ou a postura quebrou): já está em outra
            if (done || n > attack.hitWindow.y)
                resolved = true;
        }

        if (resolved && HasNext && followUntil <= 0f && phaseTime >= impactTime)
        {
            followUntil = Mathf.Max(phaseTime, impactTime + ChainFollow);
            return;
        }

        if (n >= 0.95f)
        {
            phase            = Phase.Idle;
            StopMoving();
            AttackTokens.Release(this);
            dummy.facePlayer = true;
            nextAttackTime   = Time.time + Random.Range(cooldown.x, cooldown.y);
            if (!StartRetreat())
                dummy.PlayState(guardState, 0.25f);
        }
    }

    // Devolve true quando o golpe foi resolvido (acertou, foi defendido ou o player esquivou de forma perfeita)
    private bool TryHitPlayer()
    {
        Vector3 toPlayer = player.transform.position - transform.position;
        float height = toPlayer.y;
        toPlayer.y = 0f;
        float distance = toPlayer.magnitude;
        if (distance > hitRange || Mathf.Abs(height) > 1.6f || Vector3.Angle(transform.forward, toPlayer) > hitAngle
            || !HitPath.IsClear(transform, player.transform))
            return false;

        if (playerHealth.Invulnerable)
        {
            // Pegaria em cheio, mas o player está nos frames de invencibilidade da esquiva
            if (player.IsDodging)
                player.NotifyPerfectDodge(health);
            return true;
        }

        bool red   = attack.kind == AttackKind.Red;
        bool heavy = heavyHits || red;
        var info = new DamageInfo
        {
            amount      = damage * (attack.damageScale > 0f ? attack.damageScale : 1f),
            point       = player.transform.position + Vector3.up * 1.4f,
            direction   = distance > 1e-3f ? toPlayer / distance : transform.forward,
            knockback   = red ? Mathf.Max(knockback, 1.6f) : knockback,
            heavy       = heavy,
            unblockable = red,
            guardCost   = attack.kind == AttackKind.Blue ? blueGuardCost : 1f,
            source      = gameObject,
        };
        if (playerHealth.TakeDamage(info) && (defense == null || defense.LastResult == PlayerDefense.Result.Hit))
            HitEffects.Spawn(info.point - info.direction * 0.3f, info.direction, heavy);
        return true;
    }

    private void FacePlayer(float degreesPerSecond, float dt)
    {
        Vector3 toPlayer = player.transform.position - transform.position;
        toPlayer.y = 0f;
        if (toPlayer.sqrMagnitude > 0.01f)
            transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(toPlayer), degreesPerSecond * dt);
    }

    private void SetGlow(Color emission)
    {
        foreach (Renderer r in renderers)
        {
            if (r == null)
                continue;
            r.GetPropertyBlock(block);
            block.SetColor(EmissionColorId, emission);
            r.SetPropertyBlock(block);
        }
    }

    private void ClearGlow()
    {
        if (renderers == null)
            return;
        foreach (Renderer r in renderers)
            if (r != null)
                r.SetPropertyBlock(null);
    }
}
