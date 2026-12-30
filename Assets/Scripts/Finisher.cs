using System;
using UnityEngine;

// Finalização: com um inimigo de postura quebrada por perto, F junta os dois numa animação em par.
// O player se alinha, o inimigo fica preso e acompanha o passo dos golpes, os outros abrem uma roda, a
// câmera enquadra o par e o último golpe sai em câmera lenta. Invencível do começo ao fim.
// Mata comuns e Ágeis; nos blindados (Bruto) tira 60% da vida máxima. Cura 10% da vida do player.
//
// A animação vem do moveset da arma (finisher); vazio, da tabela "moves" daqui. Tudo é conferido a cada
// frame: se o tempo volta, o inimigo some ou outra coisa toma o controle, a cena é desfeita sem golpe.
[DefaultExecutionOrder(-56)] // antes da defesa e do PlayerCombat: o F é consumido aqui primeiro
[RequireComponent(typeof(PlayerCombat), typeof(Health))]
public class Finisher : MonoBehaviour
{
    [Serializable]
    public class Move
    {
        [Tooltip("Arma dona desta finalização")]
        public WeaponMoveset moveset;
        public AttackData attack;
        [Tooltip("Distância entre os dois (0 = a ideal da arma)")]
        public float distance;
        [Tooltip("Ponto do clipe em que ela começa (0 a 1)")]
        [Range(0f, 1f)] public float startTime;
    }

    [Tooltip("Distância máxima para finalizar")]
    public float range = 3.2f;
    [Tooltip("Tempo (s) de alinhamento")]
    public float alignTime = 0.18f;
    [Tooltip("Parte da vida máxima tirada de quem tem armadura")]
    [Range(0f, 1f)] public float armoredDamage = 0.6f;
    [Range(0f, 1f)] public float heal = 0.1f;
    [Tooltip("Dano dos golpes antes do último (nunca matam)")]
    public float partialDamage = 6f;
    [Tooltip("Câmera lenta no último golpe: duração, velocidade e volta")]
    public Vector3 slowMotion = new Vector3(0.45f, 0.22f, 0.4f);
    [Tooltip("Finalizações calibradas por arma. Se o moveset traz outro clipe, os dois revezam")]
    public Move[] moves = new Move[0];

    private static readonly int ActionSpeedHash = Animator.StringToHash("ActionSpeed");

    private PlayerCombat combat;
    private Health health;
    private ThirdPersonController controller;
    private Animator animator;
    private PlayerInputReader input;
    private ParkourController parkour;
    private TimeRewind rewind;

    private EnemyPosture victim;
    private Collider victimCollider;
    private AttackData attack;
    private float distance, startTime, elapsed, duration, startGap, moved, requestUntil, stunAgainAt;
    private int nextHit;
    private bool struck;

    // Quem dá para finalizar agora (nulo = ninguém)
    public EnemyPosture Target { get; private set; }
    public bool IsActive { get; private set; }
    // O último golpe já pegou
    public bool HasStruck => struck;
    // Conta as finalizações: as armas com duas versões revezam
    public int Variation { get; set; }

    public event Action<EnemyPosture> Started;
    public event Action<EnemyPosture> Struck;

    private void Awake()
    {
        combat     = GetComponent<PlayerCombat>();
        health     = GetComponent<Health>();
        controller = GetComponent<ThirdPersonController>();
        animator   = GetComponent<Animator>();
        input      = GetComponent<PlayerInputReader>();
        parkour    = GetComponent<ParkourController>();
        rewind     = FindFirstObjectByType<TimeRewind>();
    }

    private void OnDisable()
    {
        Target = null;
        if (IsActive)
            End();
    }

    private void Update()
    {
        if (Time.deltaTime <= 0f)
            return;
        if (IsActive)
        {
            Target = null;
            UpdateMove(Time.deltaTime);
            return;
        }

        Target = FindTarget();
        if (Target == null)
        {
            requestUntil = 0f;
            return;
        }
        if (input != null && input.InteractPressed)
        {
            input.InteractPressed = false; // o mesmo F não pega arma nem entra na arena
            requestUntil = Time.time + 0.35f;
        }
        // No meio de um golpe, o pedido espera a hora em que dá para cortar
        if (Time.time < requestUntil && combat.CancelForDefense(true))
            Begin(Target);
    }

    private EnemyPosture FindTarget()
    {
        if (health.IsDead || combat.IsScripted || combat.IsStaggered || !controller.IsGrounded || controller.ExternallyDriven
            || (rewind != null && rewind.IsRewinding) || (parkour != null && parkour.IsActive))
            return null;
        EnemyPosture best = null;
        float bestScore = range;
        foreach (EnemyPosture posture in EnemyPosture.All)
        {
            if (!posture.CanBeFinished)
                continue;
            Vector3 to = posture.transform.position - transform.position;
            if (Mathf.Abs(to.y) > 0.9f)
                continue;
            to.y = 0f;
            float gap = to.magnitude;
            if (gap > range)
                continue;
            // O alvo travado e quem está na frente ganham dos outros
            float score = gap + Vector3.Angle(transform.forward, to) / 180f;
            if (controller.LockTarget == posture.transform)
                score -= 2f;
            if (best == null || score < bestScore)
            {
                bestScore = score;
                best      = posture;
            }
        }
        return best;
    }

    // ---- Começo ----

    private bool Choose()
    {
        WeaponMoveset set = combat.CurrentMoveset;
        startTime = 0f;
        distance = set != null ? set.idealDistance : 1.4f;
        Move pick = null;
        foreach (Move move in moves)
        {
            if (!PlayerDefense.IsUsable(move.attack))
                continue;
            if (move.moveset == set)
            {
                pick = move;
                break;
            }
            // Arma sem entrada própria: serve a de outra arma da mesma postura
            if (pick == null || (set != null && move.moveset != null && move.moveset.locomotionStance == set.locomotionStance))
                pick = move;
        }
        // A arma que traz um clipe próprio reveza com a finalização calibrada para o par
        bool own = set != null && PlayerDefense.IsUsable(set.finisher) && (pick == null || pick.moveset != set || pick.attack.clip != set.finisher.clip);
        if (own && (pick == null || pick.moveset != set || Variation % 2 == 1))
        {
            attack    = set.finisher;
            startTime = attack.freeStart;
            return true;
        }
        if (pick == null)
            return false;
        attack    = pick.attack;
        startTime = pick.startTime;
        if (pick.distance > 0f)
            distance = pick.distance;
        return true;
    }

    public bool Begin(EnemyPosture enemy)
    {
        if (IsActive || enemy == null || !enemy.CanBeFinished || !Choose() || !combat.BeginScripted())
            return false;
        victim         = enemy;
        victimCollider = enemy.GetComponent<Collider>();
        elapsed        = 0f;
        moved          = 0f;
        nextHit        = 0;
        struck         = false;
        requestUntil   = 0f;
        stunAgainAt    = 0f;
        duration       = attack.Duration;
        startGap       = Gap(out Vector3 toEnemy);
        distance       = Mathf.Max(distance, controller.Controller.radius + BodyRadius(enemy) + 0.1f);
        IsActive       = true;
        Variation++;
        Target         = null;

        enemy.Dummy.Hold(true);
        SetCollision(false);
        SparringAI.HoldOthers(enemy.transform, enemy.GetComponent<SparringAI>(), duration + 1f);
        ThirdPersonCamera.Frame(transform, enemy.transform, 0.4f);

        controller.SnapFacing(toEnemy);
        controller.SetActionLock(true, attack.rootMotionScale);
        animator.SetFloat(ActionSpeedHash, attack.speed);
        MotionMatchingLocomotion.Cut(animator, GetComponent<MotionMatchingLocomotion>(), Animator.StringToHash(attack.stateName), 0.1f, startTime);
        Started?.Invoke(enemy);
        return true;
    }

    private static float BodyRadius(EnemyPosture enemy) =>
        enemy.TryGetComponent(out CharacterController body) ? body.radius * enemy.transform.lossyScale.x : 0.4f;

    private float Gap(out Vector3 toEnemy)
    {
        toEnemy   = victim.transform.position - transform.position;
        toEnemy.y = 0f;
        float gap = toEnemy.magnitude;
        toEnemy   = gap > 0.01f ? toEnemy / gap : transform.forward;
        return gap;
    }

    // ---- Durante ----

    private void UpdateMove(float dt)
    {
        bool lost = victim == null || !victim.isActiveAndEnabled || (!struck && (victim.Health.IsDead || !victim.Dummy.Held));
        if (!combat.IsScripted || (lost && !struck))
        {
            End();
            combat.EndScripted(0.2f);
            return;
        }

        elapsed += dt;
        float n = startTime + (duration > 0f ? elapsed / duration : 1f);
        if (!struck)
        {
            ThirdPersonCamera.Frame(transform, victim.transform, 0.35f);
            Gap(out Vector3 toEnemy);
            controller.SetFacing(toEnemy, 900f);
            Quaternion facing = Quaternion.LookRotation(-toEnemy);
            victim.transform.rotation = Quaternion.RotateTowards(victim.transform.rotation, facing, 900f * dt);
            // Beirada ou parede na frente: os golpes saem no lugar, sem avançar
            controller.SetActionLock(true, elapsed < alignTime || !GroundAhead(toEnemy) ? 0f : attack.rootMotionScale);
            Align(toEnemy);
            UpdateHits(n);
        }
        if (stunAgainAt > 0f && !struck && Time.time >= stunAgainAt)
        {
            stunAgainAt = 0f;
            victim.Dummy.PlayState(victim.Dummy.stunnedState, 0.2f);
        }

        bool wants = input != null && (controller.HasMoveInput || input.AttackPressed || input.HeavyPressed || input.DodgePressed || input.JumpPressed);
        if (n >= attack.endTime || (struck && n >= attack.recoveryTime && wants))
        {
            End();
            combat.EndScripted(0.25f);
            combat.GrantInvulnerability(0.4f);
        }
    }

    // O player desliza até a distância do par; o inimigo não é puxado
    private void Align(Vector3 toEnemy)
    {
        float t = Mathf.Clamp01(elapsed / Mathf.Max(0.01f, alignTime));
        float wanted = Mathf.Max(0f, startGap - distance) * (t * t * (3f - 2f * t));
        if (wanted > moved)
        {
            controller.Nudge(toEnemy * (wanted - moved));
            moved = wanted;
        }
    }

    // Depois da animação e do root motion: o inimigo cede ao passo do player e o par anda junto
    private void LateUpdate()
    {
        if (!IsActive || struck || victim == null || Time.deltaTime <= 0f)
            return;
        float gap = Gap(out Vector3 toEnemy);
        float missing = distance - gap;
        if (missing <= 0.005f)
            return;
        float step = Mathf.Min(missing, 9f * Time.deltaTime);
        if (GroundAhead(toEnemy))
            step -= victim.Dummy.Push(toEnemy * step).magnitude;
        // O inimigo não tem para onde ir (parede, beirada): quem cede é o player
        if (step > 0.01f)
            controller.Nudge(-toEnemy * step);
    }

    private bool GroundAhead(Vector3 direction)
    {
        Vector3 probe = victim.transform.position + direction * 0.9f + Vector3.up * 0.6f;
        return Physics.Raycast(probe, Vector3.down, 1.3f, ~0, QueryTriggerInteraction.Ignore);
    }

    private void UpdateHits(float n)
    {
        int count = attack.hitWindows != null ? attack.hitWindows.Length : 0;
        MeleeWeapon weapon = combat.Weapon;
        if (weapon != null)
            weapon.SetTrail(n >= attack.FirstHitWindowStart - 0.04f && n <= attack.LastHitWindowEnd, attack.strikeHand);
        if (count == 0)
        {
            if (n >= 0.4f)
                Strike();
            return;
        }
        while (nextHit < count && !struck)
        {
            Vector2 window = attack.hitWindows[nextHit];
            if (n < Mathf.Lerp(window.x, window.y, 0.35f))
                return;
            nextHit++;
            if (nextHit == count)
                Strike();
            else
                PartialHit();
        }
    }

    private Vector3 HitPoint(Vector3 toEnemy) =>
        victim.transform.position + Vector3.up * (victim.Dummy.headHeight * 0.55f) - toEnemy * 0.3f;

    private void PartialHit()
    {
        Gap(out Vector3 toEnemy);
        var info = new DamageInfo
        {
            amount = Mathf.Min(partialDamage, victim.Health.Current - 1f),
            point = HitPoint(toEnemy), direction = toEnemy, source = gameObject
        };
        if (info.amount > 0f && victim.Health.TakeDamage(info))
            combat.ReportHit(info, victim.Health);
        HitEffects.Spawn(info.point, toEnemy, false);
        HitStop.Request(0.05f);
        ThirdPersonCamera.Shake(0.15f);
        stunAgainAt = Time.time + 0.3f;
    }

    private void Strike()
    {
        struck = true;
        Gap(out Vector3 toEnemy);
        Health enemy = victim.Health;
        bool spared  = victim.Dummy.armored;
        SetCollision(true);
        victim.Dummy.Hold(false);
        var info = new DamageInfo
        {
            amount       = spared ? Mathf.Max(1f, enemy.maxHealth * armoredDamage) : enemy.Current + 1f,
            point        = HitPoint(toEnemy),
            direction    = toEnemy,
            knockback    = Mathf.Max(attack.knockback, 2.2f),
            heavy        = true,
            reaction     = attack.reaction == HitReaction.Normal ? HitReaction.Knockback : attack.reaction,
            launchHeight = attack.launchHeight,
            source       = gameObject
        };
        enemy.Invulnerable = false;
        if (enemy.TakeDamage(info))
            combat.ReportHit(info, enemy);
        if (!enemy.IsDead)
            victim.Restore();
        health.Restore(health.Current + health.maxHealth * heal);

        DefenseEffects.Execution(info.point, toEnemy);
        HitEffects.Spawn(info.point, toEnemy, true);
        HitStop.Request(0.12f);
        HitStop.RequestSlowMotion(slowMotion.x, slowMotion.y, slowMotion.z);
        ThirdPersonCamera.Punch(12f);
        ThirdPersonCamera.Shake(0.6f);
        ThirdPersonCamera.Frame(transform, victim.transform, slowMotion.x + 0.35f);
        controller.ClearFacing();
        controller.SetActionLock(true, 0f);
        Struck?.Invoke(victim);
    }

    // ---- Fim (terminou ou foi desfeita) ----

    private void End()
    {
        IsActive = false;
        SetCollision(true);
        SparringAI.ReleaseOthers();
        if (victim != null && !struck)
            victim.Dummy.Hold(false); // o resto do tempo cambaleando continua valendo
        if (combat.Weapon != null)
            combat.Weapon.SetTrail(false);
        victim         = null;
        victimCollider = null;
    }

    private void SetCollision(bool on)
    {
        if (victimCollider != null && victimCollider.enabled && victimCollider.gameObject.activeInHierarchy && controller.Controller.enabled)
            Physics.IgnoreCollision(controller.Controller, victimCollider, !on);
    }
}
