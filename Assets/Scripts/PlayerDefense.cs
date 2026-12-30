using System;
using UnityEngine;

// Defesa do player: guarda, aparo, contra-ataque e a reação de quem apanha.
//
//   Segurar V (ou o botão lateral do mouse) levanta a guarda na hora e mantém o player andando devagar,
//   de frente para quem ataca. Golpe pela frente para na guarda: quase sem dano, mas gasta energia; sem
//   energia, a guarda quebra. Apertar pouco antes do golpe apara: sem dano, a energia volta e o inimigo perde
//   postura e fica atordoado, mesmo no meio de uma sequência. Apertar várias vezes seguidas encolhe a janela, então martelar o botão não apara tudo.
//   Depois de um aparo ou de uma esquiva perfeita, o clique leve vira contra-ataque (GhostStep).
//
// A guarda não é um estado de ação: o PlayerCombat continua livre, a locomoção anda por baixo e o tronco
// fica na camada UpperBody. Por isso qualquer golpe sai direto dela. Golpe vermelho atravessa tudo.
[DefaultExecutionOrder(-55)] // antes do PlayerCombat: pode consumir o clique e cortar a ação no mesmo frame
[RequireComponent(typeof(PlayerCombat), typeof(Health), typeof(CombatEnergy))]
public class PlayerDefense : MonoBehaviour
{
    // O que aconteceu com o último golpe recebido
    public enum Result { Hit, Blocked, Broken, Parried }

    // Reação de dano do corpo inteiro (estado da camada base)
    [Serializable]
    public struct HurtReaction
    {
        public string state;
        public AnimationClip clip;
        public float speed;
        [Tooltip("A partir daqui (0 a 1) esquiva, golpe e guarda já cortam")]
        [Range(0f, 1f)] public float cancelTime;
        [Tooltip("Animação de frente: o corpo vira para quem bateu")]
        public bool faceAttacker;
    }

    [Serializable]
    public class ReactionSet
    {
        public HurtReaction light, front, frontAlt, back, left, right, heavy, heavyAlt;
    }

    // Poses do tronco (estados da camada UpperBody) de um tipo de arma
    [Serializable]
    public class GuardPose
    {
        public string guard, block, parry;
    }

    [Header("Guarda")]
    [Tooltip("Graus para cada lado que a guarda cobre")]
    [Range(0f, 180f)] public float guardAngle = 75f;
    [Tooltip("Parte do dano que passa por um bloqueio")]
    [Range(0f, 1f)] public float blockedDamage = 0.15f;
    [Tooltip("Energia gasta por ponto de dano bloqueado")]
    public float energyPerDamage = 1.1f;
    public float guardSpeed = 2.2f;
    public float guardTurnSpeed = 900f;
    public float raiseTime = 0.06f;
    public float lowerTime = 0.18f;
    [Tooltip("Um toque rápido mantém a guarda por este tempo")]
    public float tapTime = 0.24f;
    [Tooltip("Distância em que a guarda procura um inimigo para encarar")]
    public float faceRange = 8f;
    [Tooltip("Recuo (m) ao bloquear")]
    public float blockPush = 0.3f;

    [Header("Aparo")]
    [Tooltip("Guarda apertada até este tempo (s) antes do golpe")]
    public float parryWindow = 0.24f;
    [Tooltip("Janela quando o aperto anterior foi em falso há pouco tempo")]
    public float mashWindow = 0.1f;
    [Tooltip("Por quanto tempo (s) um aperto em falso encolhe a janela do seguinte")]
    public float mashTime = 0.45f;
    [Range(0f, 180f)] public float parryAngle = 110f;
    public float parryEnergy = 22f;
    public float blueParryEnergy = 30f;

    [Header("Contra-ataque")]
    [Tooltip("Tempo (s) para clicar depois do aparo ou da esquiva perfeita")]
    public float counterTime = 0.9f;
    public float counterDamage = 1.5f;
    public float counterRange = 6f;

    [Header("Guarda quebrada")]
    [Tooltip("Parte do dano que passa quando a guarda quebra")]
    [Range(0f, 1f)] public float brokenDamage = 0.5f;
    [Tooltip("Energia devolvida depois da quebra")]
    public float energyAfterBreak = 35f;
    public HurtReaction guardBreak;

    [Header("Reações")]
    [Tooltip("Golpe de frente com menos dano que isto é leve")]
    public float lightDamage = 10f;
    [Tooltip("Mais rápido que isto (m/s), golpe que não é pesado só dá um tranco no tronco")]
    public float flinchSpeed = 4f;
    public string flinchState = "D-Flinch";
    public float flinchTime = 0.3f;
    public ReactionSet armed = new ReactionSet();
    public ReactionSet unarmed = new ReactionSet();

    [Header("Poses do tronco")]
    public GuardPose fistsPose = new GuardPose { guard = "D-Guard-Fists", block = "D-Block-Fists", parry = "D-Parry-Fists" };
    public GuardPose twoHandsPose = new GuardPose { guard = "D-Guard-2H", block = "D-Block-2H", parry = "D-Parry-2H" };
    public GuardPose oneHandPose = new GuardPose { guard = "D-Guard-1H", block = "D-Block-1H", parry = "D-Parry-1H" };

    private const float PushTime = 0.16f;

    private PlayerCombat combat;
    private Health health;
    private CombatEnergy energy;
    private ThirdPersonController controller;
    private MotionMatchingLocomotion locomotion;
    private ParkourController parkour;
    private PlayerInputReader input;
    private TimeRewind rewind;
    private GhostStep ghost;
    private Finisher finisher;

    private bool guardUp;
    private float pressedAt = -99f;
    private float pressWindow;
    private bool pressWorked = true;
    private bool pressPending;
    private float keepUntil;
    private float flinchUntil;
    private bool breaking;
    private bool alternate;
    private float refillAt;
    private Vector3 pushVelocity;
    private float pushDecay;
    private Health counterTarget;
    private float counterUntil;
    private bool countering;

    public bool IsGuarding => guardUp;
    public Result LastResult { get; private set; }
    // Há um inimigo de postura quebrada ao alcance (o F é da finalização)
    public bool CanFinish => finisher != null && finisher.Target != null;
    public bool CounterReady => Time.time < counterUntil && IsCounterTarget(counterTarget);
    public Health CounterTarget => counterTarget;
    // Ligado só enquanto o GhostStep começa o golpe do contra-ataque
    public bool StartingCounter { get; set; }
    // Entra no dano de cada acerto do player (PlayerCombat.ApplyHit)
    public float DamageScale => (countering ? counterDamage : 1f) * (energy.Tired ? energy.tiredDamage : 1f);

    public event Action<DamageInfo> Blocked;
    public event Action<DamageInfo> Parried;
    public event Action GuardBroken;

    private void Awake()
    {
        combat     = GetComponent<PlayerCombat>();
        health     = GetComponent<Health>();
        energy     = GetComponent<CombatEnergy>();
        controller = GetComponent<ThirdPersonController>();
        locomotion = GetComponent<MotionMatchingLocomotion>();
        parkour    = GetComponent<ParkourController>();
        input      = GetComponent<PlayerInputReader>();
        ghost      = GetComponent<GhostStep>();
        finisher   = GetComponent<Finisher>();
        rewind     = FindFirstObjectByType<TimeRewind>();
    }

    private void OnEnable()
    {
        health.Filter        = OnIncoming;
        combat.PerfectDodged += OnPerfectDodged;
        combat.AttackStarted += OnAttackStarted;
    }

    private void OnDisable()
    {
        health.Filter        = null;
        combat.PerfectDodged -= OnPerfectDodged;
        combat.AttackStarted -= OnAttackStarted;
        LowerGuard(0.1f);
    }

    private void Update()
    {
        if (Time.deltaTime <= 0f)
            return; // menu aberto
        if (refillAt > 0f && Time.time >= refillAt)
        {
            refillAt = 0f;
            energy.Set(Mathf.Max(energy.Current, energyAfterBreak));
        }
        if (health.IsDead || (rewind != null && rewind.IsRewinding))
        {
            LowerGuard(0.1f);
            pushVelocity = Vector3.zero;
            counterUntil = 0f;
            keepUntil    = 0f;
            pressPending = false;
            return;
        }

        if (input.GuardPressed)
        {
            bool mashing = !pressWorked && Time.time - pressedAt < mashTime;
            pressWindow  = mashing ? mashWindow : parryWindow;
            pressedAt    = Time.time;
            pressWorked  = false;
            pressPending = true;
            keepUntil    = Mathf.Max(keepUntil, Time.time + tapTime);
        }

        UpdateGuard();
        UpdateCounter();

        if (pushVelocity.sqrMagnitude > 1e-4f)
        {
            controller.Nudge(pushVelocity * Time.deltaTime);
            pushVelocity = Vector3.MoveTowards(pushVelocity, Vector3.zero, pushDecay * Time.deltaTime);
        }
        if (flinchUntil > 0f && Time.time >= flinchUntil)
        {
            flinchUntil = 0f;
            if (!guardUp && locomotion != null)
                locomotion.StopUpperBody(0.15f);
        }
    }

    // ---- Guarda ----

    private void UpdateGuard()
    {
        bool wants = input.GuardHeld || Time.time < keepUntil;
        if (pressPending && Time.time - pressedAt > 0.35f)
            pressPending = false; // apertou no meio de um golpe comprido: o pedido expira

        if (guardUp && (!wants || combat.IsBusy || !controller.IsGrounded || controller.ExternallyDriven))
            LowerGuard(combat.IsBusy ? 0.08f : lowerTime);

        if (!guardUp && wants && CanRaise())
        {
            pressPending = false;
            RaiseGuard(GuardState);
        }
        if (guardUp)
        {
            Vector3 direction = GuardFacing();
            controller.GuardDirection = direction;
            controller.GuardSpeed     = guardSpeed;
            controller.SetFacing(direction, guardTurnSpeed);
        }
    }

    private bool CanRaise()
    {
        if (combat.IsScripted)
            return false;
        if (parkour != null && parkour.IsActive && (!pressPending || !parkour.YieldToCombat()))
            return false;
        return combat.CancelForDefense(pressPending);
    }

    private GuardPose StancePose
    {
        get
        {
            int stance = combat.LocomotionStance;
            return stance == 1 ? twoHandsPose : stance == 2 ? oneHandPose : fistsPose;
        }
    }

    // Cada arma pode trazer a própria guarda; o que ela deixa vazio vem da postura
    private string GuardState => Own(combat.CurrentMoveset != null ? combat.CurrentMoveset.guardState : null, StancePose.guard);
    private string BlockState => Own(combat.CurrentMoveset != null ? combat.CurrentMoveset.blockState : null, StancePose.block);
    private string ParryState => Own(combat.CurrentMoveset != null ? combat.CurrentMoveset.parryState : null, StancePose.parry);

    private static string Own(string state, string fallback) => string.IsNullOrEmpty(state) ? fallback : state;

    private void RaiseGuard(string state)
    {
        guardUp     = true;
        flinchUntil = 0f;
        if (locomotion != null)
            locomotion.PlayUpperBody(state, raiseTime);
    }

    private void LowerGuard(float fade)
    {
        if (!guardUp)
            return;
        guardUp = false;
        controller.GuardDirection = Vector3.zero;
        controller.ClearFacing();
        if (locomotion != null)
            locomotion.StopUpperBody(fade);
    }

    // Primeiro quem vai acertar já; depois o alvo travado; depois o inimigo mais próximo
    private Vector3 GuardFacing()
    {
        Vector3 best = Vector3.zero;
        float   soonest = 0.9f;
        foreach (SparringAI ai in SparringAI.All)
        {
            Vector3 to = Flat(ai.transform.position - transform.position);
            if (ai.TimeToImpact < soonest && to.magnitude < faceRange)
            {
                soonest = ai.TimeToImpact;
                best    = to;
            }
        }
        if (best != Vector3.zero)
            return best.normalized;
        if (controller.LockTarget != null)
            best = Flat(controller.LockTarget.position - transform.position);
        else
        {
            float nearest = faceRange;
            foreach (Health enemy in Health.Active)
            {
                if (enemy == health || enemy.IsDead)
                    continue;
                Vector3 to = Flat(enemy.transform.position - transform.position);
                if (to.magnitude < nearest && Mathf.Abs(enemy.transform.position.y - transform.position.y) < 2f)
                {
                    nearest = to.magnitude;
                    best    = to;
                }
            }
        }
        if (best.sqrMagnitude > 0.01f)
            return best.normalized;
        return controller.IsGuarding ? controller.GuardDirection : transform.forward;
    }

    private static Vector3 Flat(Vector3 v)
    {
        v.y = 0f;
        return v;
    }

    // ---- Golpe chegando ----

    // Chamado pela vida antes de tirar qualquer coisa. false = o golpe não aconteceu
    private bool OnIncoming(ref DamageInfo info)
    {
        LastResult = Result.Hit;
        breaking   = false;
        Vector3 from  = Flat(-info.direction);
        float   angle = from.sqrMagnitude > 1e-4f ? Vector3.Angle(transform.forward, from) : 0f;
        if (info.unblockable)
        {
            LowerGuard(0.05f);
            keepUntil = 0f;
            return true;
        }
        if (Time.time - pressedAt <= pressWindow && angle <= parryAngle && !combat.IsScripted && CanParryNow())
        {
            Parry(info, from);
            return false;
        }
        WeaponMoveset set = combat.CurrentMoveset;
        if (guardUp && angle <= guardAngle + (set != null ? set.guardExtraAngle : 0f))
            return Block(ref info);
        return true;
    }

    private bool CanParryNow()
    {
        if (guardUp)
            return true;
        if (parkour != null && parkour.IsActive && !parkour.YieldToCombat())
            return false;
        return combat.CancelForDefense(true, true);
    }

    private bool Block(ref DamageInfo info)
    {
        WeaponMoveset set = combat.CurrentMoveset;
        float cost    = info.amount * energyPerDamage * (info.guardCost > 0f ? info.guardCost : 1f) * (set != null ? set.guardEnergy : 1f);
        bool  strong  = info.guardCost > 1f || info.heavy;
        Vector3 point = transform.position + Vector3.up * 1.6f + transform.forward * 0.6f;

        if (!energy.Spend(cost))
        {
            LastResult     = Result.Broken;
            breaking       = true;
            info.amount   *= brokenDamage;
            info.knockback = Mathf.Max(info.knockback, 1f);
            refillAt       = Time.time + 0.9f;
            keepUntil      = 0f;
            LowerGuard(0.05f);
            DefenseEffects.GuardBreak(point);
            HitStop.Request(0.1f);
            GuardBroken?.Invoke();
            return true;
        }

        LastResult   = Result.Blocked;
        info.blocked = true;
        info.amount  = Mathf.Min(info.amount * blockedDamage * (set != null ? set.guardDamage : 1f), health.Current - 1f); // bloqueando não se morre
        if (locomotion != null)
            locomotion.PlayUpperBody(BlockState, 0.03f);
        // Recuo que começa forte e para sozinho em PushTime
        float push   = blockPush * (strong ? 2f : 1f);
        pushVelocity = Flat(info.direction).normalized * (2f * push / PushTime);
        pushDecay    = 2f * push / (PushTime * PushTime);
        DefenseEffects.Block(point, -info.direction, strong);
        HitStop.Request(strong ? 0.07f : 0.04f);
        ThirdPersonCamera.Shake(strong ? 0.25f : 0.12f);
        Blocked?.Invoke(info);
        return info.amount > 0f;
    }

    private void Parry(DamageInfo info, Vector3 from)
    {
        LastResult  = Result.Parried;
        pressWorked = true;
        bool strong = info.guardCost > 1f;
        Vector3 toward = from.sqrMagnitude > 1e-4f ? from.normalized : transform.forward;

        energy.Gain(strong ? blueParryEnergy : parryEnergy);
        // Aparando de lado, o corpo encara o golpe no mesmo instante
        controller.SnapFacing(toward);
        keepUntil = Mathf.Max(keepUntil, Time.time + 0.4f);
        RaiseGuard(ParryState);
        pressPending = false;
        controller.GuardDirection = toward;

        DefenseEffects.Parry(transform.position + Vector3.up * 1.65f + toward * 0.85f, toward, strong);
        HitStop.Request(strong ? 0.13f : 0.1f);
        ThirdPersonCamera.Punch(strong ? 8f : 6f);
        ThirdPersonCamera.Shake(0.3f);

        if (info.source != null)
        {
            if (info.source.TryGetComponent(out Health attacker))
                ReadyCounter(attacker);
            if (info.source.TryGetComponent(out SparringAI ai))
                ai.Parried(toward);
        }
        Parried?.Invoke(info);
    }

    // ---- Contra-ataque ----

    private void ReadyCounter(Health target)
    {
        counterTarget = target;
        counterUntil  = Time.time + counterTime;
    }

    private void OnPerfectDodged()
    {
        Health target = combat.LastEvaded;
        if (target == null)
        {
            float nearest = counterRange;
            foreach (Health enemy in Health.Active)
            {
                float distance = Vector3.Distance(enemy.transform.position, transform.position);
                if (enemy != health && !enemy.IsDead && distance < nearest)
                {
                    nearest = distance;
                    target  = enemy;
                }
            }
        }
        if (target != null)
            ReadyCounter(target);
    }

    private bool IsCounterTarget(Health target)
    {
        if (target == null || !target.isActiveAndEnabled || target.IsDead)
            return false;
        if (target.TryGetComponent(out TrainingDummy dummy) && !dummy.IsStanding)
            return false;
        Vector3 to = target.transform.position - transform.position;
        return Mathf.Abs(to.y) < 1.5f && Flat(to).magnitude <= counterRange;
    }

    private void UpdateCounter()
    {
        if (!input.AttackPressed || ghost == null || !CounterReady || !controller.IsGrounded)
            return;
        AttackData attack = CounterAttack();
        if (attack == null || !ghost.Begin(counterTarget, attack))
            return;
        input.AttackPressed = false;
        counterUntil        = 0f;
        keepUntil           = 0f;
        LowerGuard(0.05f);
    }

    // O contra-ataque da arma; sem um próprio, o primeiro golpe pesado
    private AttackData CounterAttack()
    {
        WeaponMoveset set = combat.CurrentMoveset;
        if (set == null)
            return null;
        if (IsUsable(set.counter))
            return set.counter;
        if (set.heavyCombo != null && set.heavyCombo.Length > 0 && IsUsable(set.heavyCombo[0]))
            return set.heavyCombo[0];
        return set.lightCombo != null && set.lightCombo.Length > 0 && IsUsable(set.lightCombo[0]) ? set.lightCombo[0] : null;
    }

    public static bool IsUsable(AttackData attack) =>
        attack != null && attack.clip != null && !string.IsNullOrEmpty(attack.stateName);

    private void OnAttackStarted(AttackData attack, int index)
    {
        countering = StartingCounter;
    }

    // ---- Apanhar ----

    // Correndo, golpe que não é pesado só sacode o tronco: o player não para. true = tratado aqui
    public bool Flinch(DamageInfo info)
    {
        if (breaking || info.heavy || info.unblockable || locomotion == null || combat.IsBusy || !controller.InFreeLocomotion
            || controller.PlanarVelocity.magnitude < flinchSpeed)
            return false;
        flinchUntil = Time.time + flinchTime;
        locomotion.PlayUpperBody(flinchState, 0.04f);
        combat.GrantInvulnerability(0.5f);
        return true;
    }

    public HurtReaction ChooseReaction(DamageInfo info)
    {
        if (!guardUp && flinchUntil > 0f && locomotion != null)
            locomotion.StopUpperBody(0.05f);
        LowerGuard(0.05f);
        flinchUntil = 0f;
        if (breaking)
        {
            breaking = false;
            return guardBreak;
        }
        ReactionSet set = combat.CurrentMoveset != null && combat.CurrentMoveset.animatorPose > 0.5f ? armed : unarmed;
        Vector3 from = transform.InverseTransformDirection(Flat(-info.direction).normalized);
        if (from.z <= -0.6f)
            return set.back;
        if (Mathf.Abs(from.x) > 0.6f && !info.heavy)
            return from.x > 0f ? set.right : set.left;
        alternate = !alternate;
        if (info.heavy)
            return alternate ? set.heavy : set.heavyAlt;
        if (info.amount < lightDamage)
            return set.light;
        return alternate ? set.front : set.frontAlt;
    }
}
