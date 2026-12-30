using System;
using UnityEngine;

// Agarrão dos punhos: E perto de um inimigo de pé. Os dois tocam animações em par (pacotes Brawler e Martial Art).
//   Preso, o clique bate (o último golpe já solta), o botão direito arremessa, o direcional vira e empurra o
//   inimigo, e a esquiva larga. Demorou, ele se solta. Quem tem armadura (Bruto) se solta na hora.
//   O arremesso derruba quem estiver no caminho.
//
// Quem anda é o player; o inimigo fica na distância que o par tem no clipe ("gap"). Como na finalização, tudo é
// conferido a cada frame: se o tempo volta ou o inimigo some, o par se desfaz.
[DefaultExecutionOrder(-54)] // depois da finalização e da defesa, antes do PlayerCombat: o E é consumido aqui
[RequireComponent(typeof(PlayerCombat), typeof(Health))]
public class Grapple : MonoBehaviour
{
    public enum Phase { None, Reach, Hold, Strike, Throw, Escape }

    [Serializable]
    public class Pair
    {
        public string playerState, enemyState;
        public AnimationClip clip;
        public float speed = 1f;
        [Tooltip("Distância entre os dois ao longo do clipe (0 a 1), em metros")]
        public AnimationCurve gap = AnimationCurve.Constant(0f, 1f, 0.8f);
        [Tooltip("Momentos (0 a 1) em que o golpe pega")]
        public float[] hits = new float[0];
        public float damage = 8f;
        [Range(0f, 1f)] public float endTime = 1f;
        public float rootMotionScale = 1f;

        public float Duration => clip != null ? clip.length / Mathf.Max(0.05f, speed) : 0.5f;
        public bool IsUsable => clip != null && !string.IsNullOrEmpty(playerState);
    }

    [Header("Alcance")]
    public float range = 1.9f;
    [Range(0f, 180f)] public float angle = 70f;
    [Tooltip("Tempo (s) até poder agarrar de novo")]
    public float cooldown = 0.5f;

    [Header("Preso")]
    [Tooltip("Tempo (s) até o inimigo se soltar")]
    public float holdTime = 2.4f;
    [Tooltip("Cada golpe segura o inimigo por mais este tempo (s)")]
    public float strikeBonus = 0.5f;
    public float walkSpeed = 1.5f;
    public float turnSpeed = 220f;

    [Header("Arremesso")]
    public float throwDistance = 5f;
    [Tooltip("Quem está a menos disto do corpo arremessado cai junto")]
    public float bowlRadius = 1.1f;
    public float bowlDamage = 10f;
    public float bowlTime = 0.55f;

    [Header("Animações em par")]
    public Pair reach = new Pair();
    public Pair hold = new Pair();
    public Pair walk = new Pair();
    public Pair[] strikes = new Pair[0];
    public Pair toss = new Pair();
    public Pair escape = new Pair();

    private static readonly int ActionSpeedHash = Animator.StringToHash("ActionSpeed");

    private PlayerCombat combat;
    private Health health;
    private ThirdPersonController controller;
    private MotionMatchingLocomotion locomotion;
    private Animator animator;
    private PlayerInputReader input;
    private ParkourController parkour;
    private PlayerDefense defense;
    private TimeRewind rewind;

    private TrainingDummy victim;
    private Collider victimCollider;
    private Pair pair;
    private float elapsed, heldUntil, readyAt, bowlUntil;
    private int strikeIndex, nextHit;
    private Vector3 throwLine; // para onde o inimigo vai, enquanto o player gira
    private bool finalBlow;     // o último golpe já soltou o inimigo: falta só terminar o movimento
    private bool walking, strikeQueued, tossQueued;
    private TrainingDummy thrown;

    public Phase Current { get; private set; }
    public bool IsActive => Current != Phase.None;
    public TrainingDummy Victim => victim;
    // Quem o E agarraria agora
    public TrainingDummy Target { get; private set; }

    public event Action<TrainingDummy> Caught;
    public event Action<TrainingDummy> Thrown;

    private void Awake()
    {
        combat     = GetComponent<PlayerCombat>();
        health     = GetComponent<Health>();
        controller = GetComponent<ThirdPersonController>();
        locomotion = GetComponent<MotionMatchingLocomotion>();
        animator   = GetComponent<Animator>();
        input      = GetComponent<PlayerInputReader>();
        parkour    = GetComponent<ParkourController>();
        defense    = GetComponent<PlayerDefense>();
        rewind     = FindFirstObjectByType<TimeRewind>();
    }

    private void OnDisable()
    {
        Target = null;
        if (IsActive)
            Finish(0.1f);
    }

    private void Update()
    {
        if (Time.deltaTime <= 0f)
            return;
        UpdateBowling();
        if (IsActive)
        {
            Target = null;
            UpdatePair(Time.deltaTime);
            return;
        }
        Target = FindTarget();
        if (Target == null || input == null || !input.InteractPressed || !combat.CancelForDefense(true))
            return;
        input.InteractPressed = false; // o mesmo E não pega arma nem entra na arena
        Begin(Target);
    }

    private TrainingDummy FindTarget()
    {
        if (combat.IsArmed || Time.time < readyAt || !reach.IsUsable || !hold.IsUsable || health.IsDead || combat.IsScripted || combat.IsStaggered
            || !controller.IsGrounded || controller.ExternallyDriven || (defense != null && defense.CanFinish)
            || (rewind != null && rewind.IsRewinding) || (parkour != null && parkour.IsActive))
            return null;
        TrainingDummy best = null;
        float bestScore = float.MaxValue;
        foreach (TrainingDummy dummy in TrainingDummy.All)
        {
            if (!CanHold(dummy))
                continue;
            Vector3 to = dummy.transform.position - transform.position;
            if (Mathf.Abs(to.y) > 0.6f)
                continue;
            to.y = 0f;
            float turn = Vector3.Angle(transform.forward, to);
            if (to.magnitude > range || turn > angle)
                continue;
            float score = to.magnitude + turn / 90f - (controller.LockTarget == dummy.transform ? 2f : 0f);
            if (score < bestScore)
            {
                bestScore = score;
                best      = dummy;
            }
        }
        return best;
    }

    private static bool CanHold(TrainingDummy dummy) =>
        dummy != null && dummy.isActiveAndEnabled && dummy.IsStanding && !dummy.Held && !dummy.Health.IsDead;

    // ---- Etapas ----

    public bool Begin(TrainingDummy dummy)
    {
        if (IsActive || !CanHold(dummy) || !combat.BeginScripted())
            return false;
        victim      = dummy;
        strikeIndex = 0;
        walking     = strikeQueued = tossQueued = false;
        controller.SnapFacing(ToVictim(out _));
        Play(Phase.Reach, reach, 0.06f);
        // Os outros esperam a cena: o player não apanha com as mãos ocupadas
        SparringAI.HoldOthers(victim.transform, victim.GetComponent<SparringAI>(), reach.Duration + 0.3f);
        return true;
    }

    private void Play(Phase next, Pair with, float fade)
    {
        Current = next;
        pair    = with;
        elapsed = 0f;
        nextHit = 0;
        finalBlow = false;
        controller.SetActionLock(true, with.rootMotionScale);
        if (animator != null)
        {
            animator.SetFloat(ActionSpeedHash, with.speed);
            MotionMatchingLocomotion.Cut(animator, locomotion, Animator.StringToHash(with.playerState), fade);
        }
        if (victim != null && victim.Held && !string.IsNullOrEmpty(with.enemyState))
            victim.PlayState(with.enemyState, fade);
    }

    private void Toss()
    {
        throwLine = ToVictim(out _);
        controller.ClearFacing();
        Play(Phase.Throw, toss, 0.1f);
        controller.ActionTurns = true;
    }

    private void Catch()
    {
        victimCollider = victim.GetComponent<Collider>();
        if (victim.TryGetComponent(out SparringAI ai))
            ai.Interrupt(0.6f);
        victim.Hold(true, true);
        SetCollision(false);
        ThirdPersonCamera.Shake(0.15f);
        HitStop.Request(0.05f);
        Caught?.Invoke(victim);
        if (victim.armored)
        {
            Play(Phase.Escape, escape, 0.1f);
            return;
        }
        heldUntil = Time.time + holdTime;
        Play(Phase.Hold, hold, 0.12f);
    }

    private Vector3 ToVictim(out float distance)
    {
        Vector3 to = victim.transform.position - transform.position;
        to.y = 0f;
        distance = to.magnitude;
        return distance > 0.01f ? to / distance : transform.forward;
    }

    private void UpdatePair(float dt)
    {
        bool lost = victim == null || !victim.isActiveAndEnabled || (rewind != null && rewind.IsRewinding)
                    || (Current != Phase.Reach && !finalBlow && !victim.Held);
        if (!combat.IsScripted || lost)
        {
            Finish(0.2f);
            return;
        }
        elapsed += dt;
        float n = elapsed / pair.Duration;
        if (Current != Phase.Reach)
            SparringAI.HoldOthers(victim.transform, victim.GetComponent<SparringAI>(), 0.6f);
        switch (Current)
        {
            case Phase.Reach:
                UpdateReach(n);
                break;
            case Phase.Hold:
                UpdateHold(dt);
                break;
            case Phase.Strike:
                if (!finalBlow)
                    ReadActions();
                UpdateHits(n);
                if (Current == Phase.Strike && (n >= pair.endTime || (finalBlow && n >= pair.endTime * 0.7f && WantsOut())))
                    EndStrike();
                break;
            case Phase.Throw:
                UpdateHits(n);
                if (n >= pair.endTime || (!victim.Held && n >= pair.endTime * 0.85f && WantsOut()))
                    Finish(0.2f);
                break;
            case Phase.Escape:
                UpdateHits(n);
                if (n >= pair.endTime)
                    Finish(0.2f);
                break;
        }
    }

    private void UpdateReach(float n)
    {
        Vector3 to = ToVictim(out float distance);
        controller.SetFacing(to, 900f);
        float grab = pair.hits.Length > 0 ? pair.hits[0] : 0.5f;
        if (nextHit == 0 && n >= grab)
        {
            nextHit = 1;
            if (CanHold(victim) && distance <= range && Vector3.Angle(transform.forward, to) <= angle)
            {
                Catch();
                return;
            }
        }
        if (n >= pair.endTime)
            Finish(0.2f);
    }

    private void ReadActions()
    {
        if (input == null)
            return;
        strikeQueued |= input.AttackPressed;
        tossQueued   |= input.HeavyPressed || input.InteractPressed;
        // O PlayerCombat não pode guardar o clique para depois do agarrão
        input.AttackPressed = input.HeavyPressed = input.InteractPressed = false;
    }

    private void UpdateHold(float dt)
    {
        ReadActions();
        if (input != null && input.DodgePressed)
        {
            LetGo(0.8f);
            return;
        }
        if (tossQueued && toss.IsUsable)
        {
            Toss();
            return;
        }
        if (strikeQueued && strikes.Length > 0)
        {
            strikeQueued = false;
            heldUntil   += strikeBonus;
            Play(Phase.Strike, strikes[strikeIndex % strikes.Length], 0.07f);
            strikeIndex++;
            return;
        }
        if (Time.time >= heldUntil)
        {
            Play(Phase.Escape, escape, 0.1f);
            return;
        }
        // O direcional vira o par; para a frente, empurra o inimigo
        bool wants = false;
        if (controller.HasMoveInput)
        {
            Vector3 way = controller.MoveDirection.normalized;
            controller.SetFacing(way, turnSpeed);
            wants = walk.IsUsable && Vector3.Angle(transform.forward, way) < 60f;
        }
        else
            controller.ClearFacing();
        if (wants != walking)
        {
            walking = wants;
            float left = heldUntil;
            Play(Phase.Hold, walking ? walk : hold, 0.15f);
            heldUntil = left;
        }
        if (walking)
            controller.Nudge(transform.forward * (walkSpeed * dt));
    }

    private void EndStrike()
    {
        if (tossQueued && toss.IsUsable)
        {
            Toss();
            return;
        }
        if (strikeIndex >= strikes.Length)
        {
            LetGo(0f);
            return;
        }
        walking = false;
        Play(Phase.Hold, hold, 0.12f);
    }

    // ---- Golpes ----

    private void UpdateHits(float n)
    {
        while (nextHit < pair.hits.Length && n >= pair.hits[nextHit])
        {
            nextHit++;
            if (Current == Phase.Escape)
            {
                Break();
                return;
            }
            bool last = nextHit == pair.hits.Length && (Current == Phase.Throw || strikeIndex >= strikes.Length);
            Damage(last);
            if (last || victim.Health.IsDead)
                return;
        }
    }

    private void Damage(bool last)
    {
        Vector3 to = ToVictim(out _);
        bool flung = Current == Phase.Throw;
        if (last)
        {
            finalBlow = true;
            Free();
        }
        var info = new DamageInfo
        {
            amount    = pair.damage,
            point     = victim.transform.position + Vector3.up * (victim.headHeight * (flung ? 0.45f : 0.6f)) - to * 0.25f,
            direction = to,
            knockback = !last ? 0f : flung ? throwDistance : 2.5f,
            heavy     = last,
            reaction  = last ? HitReaction.Knockback : HitReaction.Normal,
            source    = gameObject
        };
        if (victim.Health.TakeDamage(info))
            combat.ReportHit(info, victim.Health, flung ? "Arremesso" : "Golpe no agarrão");
        HitEffects.Spawn(info.point, to, last);
        HitStop.Request(last ? 0.09f : 0.05f);
        ThirdPersonCamera.Shake(last ? 0.35f : 0.18f);
        if (!flung || !last)
            return;
        thrown    = victim;
        bowlUntil = Time.time + bowlTime;
        Thrown?.Invoke(victim);
    }

    // O corpo arremessado leva os outros junto
    private void UpdateBowling()
    {
        if (thrown == null || Time.time >= bowlUntil)
        {
            thrown = null;
            return;
        }
        for (int i = TrainingDummy.All.Count - 1; i >= 0; i--)
        {
            TrainingDummy other = TrainingDummy.All[i];
            if (other == thrown || !CanHold(other))
                continue;
            Vector3 to = other.transform.position - thrown.transform.position;
            if (Mathf.Abs(to.y) > 1.5f)
                continue;
            to.y = 0f;
            if (to.magnitude > bowlRadius)
                continue;
            Vector3 away = to.sqrMagnitude > 1e-4f ? to.normalized : transform.forward;
            var info = new DamageInfo
            {
                amount = bowlDamage, point = other.transform.position + Vector3.up * 1.2f, direction = away, knockback = 2.5f,
                heavy = true, reaction = HitReaction.Knockback, source = gameObject
            };
            if (!other.Health.TakeDamage(info))
                continue;
            combat.ReportHit(info, other.Health, "Boliche");
            HitEffects.Spawn(info.point, away, true);
        }
    }

    // ---- Fim ----

    // O inimigo se solta com um tranco: os dois recuam
    private void Break()
    {
        Vector3 to = ToVictim(out _);
        ThirdPersonCamera.Shake(0.2f);
        HitEffects.Spawn(victim.transform.position + Vector3.up * 1.5f - to * 0.4f, -to, false);
    }

    private void LetGo(float push)
    {
        TrainingDummy freed = victim;
        Vector3 to = ToVictim(out _);
        Finish(0.15f);
        if (push > 0f && freed != null)
            freed.Shove(to, push);
    }

    private void Free()
    {
        SetCollision(true);
        if (victim != null)
            victim.Hold(false);
    }

    private bool WantsOut() =>
        input != null && (controller.HasMoveInput || input.AttackPressed || input.HeavyPressed || input.DodgePressed || input.JumpPressed);

    private void Finish(float fade)
    {
        bool holding = victim != null && victim.Held;
        Free();
        if (holding && !victim.Health.IsDead)
            victim.PlayState(victim.idleState, 0.25f);
        Current        = Phase.None;
        victim         = null;
        victimCollider = null;
        readyAt        = Time.time + cooldown;
        SparringAI.ReleaseOthers();
        controller.ClearFacing();
        combat.EndScripted(fade);
        combat.GrantInvulnerability(0.3f);
    }

    private void SetCollision(bool on)
    {
        if (victimCollider != null && victimCollider.enabled && victimCollider.gameObject.activeInHierarchy && controller.Controller.enabled)
            Physics.IgnoreCollision(controller.Controller, victimCollider, !on);
    }

    // Depois da animação e do passo do player: o inimigo vai para o lugar dele no par
    private void LateUpdate()
    {
        if (!IsActive || victim == null || !victim.Held || Time.deltaTime <= 0f)
            return;
        float n = Mathf.Repeat(elapsed / pair.Duration, 1f);
        if (Current != Phase.Hold)
            n = Mathf.Clamp01(elapsed / pair.Duration);
        Vector3 ahead  = Current == Phase.Throw ? throwLine : transform.forward;
        Vector3 wanted = transform.position + ahead * pair.gap.Evaluate(n);
        Vector3 step   = wanted - victim.transform.position;
        step.y = 0f;
        Vector3 asked = Vector3.ClampMagnitude(step, 7f * Time.deltaTime);
        Vector3 moved = victim.Push(asked);
        // O inimigo encostou na parede: quem cede é o player
        Vector3 missing = asked - moved;
        if (missing.magnitude > 0.01f)
            controller.Nudge(-missing);
        victim.transform.rotation = Quaternion.RotateTowards(victim.transform.rotation, Quaternion.LookRotation(-ahead), 900f * Time.deltaTime);
    }
}
