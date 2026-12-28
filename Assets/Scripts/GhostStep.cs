using System.Collections.Generic;
using UnityEngine;

// Passo fantasma: o contra-ataque depois de um aparo ou de uma esquiva perfeita. Num piscar o player
// contorna o inimigo por um arco, deixando um rastro de imagens do corpo, surge nas costas dele e golpeia.
// O caminho é conferido antes: sem parede no meio e com chão embaixo. Sem espaço atrás, tenta os flancos;
// sem espaço nenhum, golpeia de onde está.
[DefaultExecutionOrder(-52)] // antes do PlayerCombat: ao chegar, o golpe começa no mesmo frame
[RequireComponent(typeof(PlayerCombat))]
public class GhostStep : MonoBehaviour
{
    [Tooltip("Duração do contorno (s, em tempo real mesmo na câmera lenta)")]
    public float duration = 0.12f;
    [Tooltip("Preparação do golpe depois de chegar (s)")]
    public float windup = 0.22f;
    [Tooltip("Pose do corpo no caminho (estado e ponto do clipe), com arma e sem")]
    public string armedState = "Q-Sword-Dash";
    [Range(0f, 1f)] public float armedPose = 0.08f;
    public string unarmedState = "Q-Melee-Knee";
    [Range(0f, 1f)] public float unarmedPose = 0.2f;
    [Tooltip("Paredes e chão")]
    public LayerMask worldMask = ~0;

    [ColorUsage(false, true)] public Color trailColor = new Color(0.3f, 0.65f, 1f) * 0.55f;

    private PlayerCombat combat;
    private ThirdPersonController controller;
    private Animator animator;
    private MotionMatchingLocomotion locomotion;
    private PlayerDefense defense;
    private readonly Collider[] overlaps = new Collider[16];
    private readonly List<Collider> ignored = new List<Collider>();

    private Health target;
    private AttackData attack;
    private float elapsed, startAngle, sweep, startRadius, endRadius;

    public bool IsActive { get; private set; }

    private void Awake()
    {
        combat     = GetComponent<PlayerCombat>();
        controller = GetComponent<ThirdPersonController>();
        animator   = GetComponent<Animator>();
        locomotion = GetComponent<MotionMatchingLocomotion>();
        defense    = GetComponent<PlayerDefense>();
    }

    private void OnDisable()
    {
        if (IsActive)
            Finish();
    }

    // Começa o contra-ataque. false = agora não dá (caído, já em outra ação encenada)
    public bool Begin(Health enemy, AttackData counter)
    {
        if (IsActive || !isActiveAndEnabled || !combat.BeginScripted())
            return false;
        target  = enemy;
        attack  = counter;
        elapsed = 0f;
        DefenseEffects.Step();
        if (!FindPath())
        {
            Strike();
            return true;
        }

        IsActive = true;
        AfterImage.Play(gameObject, duration + 0.05f, trailColor);
        IgnoreEnemies(true);
        // O corpo já entra no arranque; a diferença de pose é dissolvida pelo Motion Matching
        bool armed = combat.IsArmed;
        animator.Play(armed ? armedState : unarmedState, 0, armed ? armedPose : unarmedPose);
        if (locomotion != null)
            locomotion.SmoothNextCut();
        return true;
    }

    // ---- Caminho ----

    private bool FindPath()
    {
        Vector3 center = target.transform.position;
        Vector3 from   = transform.position - center;
        from.y = 0f;
        if (from.sqrMagnitude < 0.01f)
            from = target.transform.forward;
        startRadius = from.magnitude;
        startAngle  = Mathf.Atan2(from.x, from.z) * Mathf.Rad2Deg;

        WeaponMoveset set = combat.CurrentMoveset;
        float bodies = controller.Controller.radius + 0.15f;
        if (target.TryGetComponent(out CharacterController other))
            bodies += other.radius * other.transform.lossyScale.x;
        endRadius = Mathf.Max(set != null ? set.idealDistance : 1.4f, bodies);

        // Costas pelo lado mais curto, costas pelo outro lado, flancos
        float back   = target.transform.eulerAngles.y + 180f;
        float near   = Mathf.DeltaAngle(startAngle, back);
        if (TrySweep(near) || TrySweep(near > 0f ? near - 360f : near + 360f))
            return true;
        float left = Mathf.DeltaAngle(startAngle, back + 80f), right = Mathf.DeltaAngle(startAngle, back - 80f);
        return Mathf.Abs(left) < Mathf.Abs(right) ? TrySweep(left) || TrySweep(right) : TrySweep(right) || TrySweep(left);
    }

    private bool TrySweep(float degrees)
    {
        sweep = degrees;
        Vector3 previous = transform.position;
        int steps = Mathf.Clamp(Mathf.CeilToInt(Mathf.Abs(degrees) / 20f), 3, 14);
        for (int i = 1; i <= steps; i++)
        {
            Vector3 point = PointAt(i / (float)steps);
            if (!IsFree(point, previous))
                return false;
            previous = point;
        }
        return true;
    }

    // Arco em volta do inimigo: abre um pouco no meio para não atravessar o corpo dele
    private Vector3 PointAt(float t)
    {
        float angle  = (startAngle + sweep * t) * Mathf.Deg2Rad;
        float radius = Mathf.Lerp(startRadius, endRadius, t) + 0.35f * Mathf.Sin(t * Mathf.PI);
        Vector3 center = target.transform.position;
        return new Vector3(center.x + Mathf.Sin(angle) * radius, transform.position.y, center.z + Mathf.Cos(angle) * radius);
    }

    private bool IsFree(Vector3 point, Vector3 previous)
    {
        CharacterController c = controller.Controller;
        float r = c.radius * 0.9f;
        Vector3 low = point + Vector3.up * (r + c.stepOffset + 0.05f), high = point + Vector3.up * (c.height - r);
        int count = Physics.OverlapCapsuleNonAlloc(low, high, r, overlaps, worldMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
            if (IsWorld(overlaps[i]))
                return false;
        // Parede fina entre um ponto e o outro
        Vector3 chest = Vector3.up * 1.2f;
        if (Physics.Linecast(previous + chest, point + chest, out RaycastHit wall, worldMask, QueryTriggerInteraction.Ignore) && IsWorld(wall.collider))
            return false;
        // Chão na mesma altura: não cai da plataforma nem sobe num caixote
        return Physics.Raycast(point + Vector3.up * 0.8f, Vector3.down, out RaycastHit ground, 1.4f, worldMask, QueryTriggerInteraction.Ignore)
               && Mathf.Abs(ground.point.y - transform.position.y) < 0.5f;
    }

    private bool IsWorld(Collider hit) =>
        !hit.transform.IsChildOf(transform) && hit.GetComponentInParent<Health>() == null;

    // ---- Movimento ----

    private void Update()
    {
        if (!IsActive || Time.deltaTime <= 0f)
            return;
        if (!combat.IsScripted || target == null || !target.isActiveAndEnabled || target.IsDead)
        {
            // Retrocesso, troca de estado ou o inimigo sumiu: acaba aqui, sem golpe
            Finish();
            combat.EndScripted(0.15f);
            return;
        }

        // Tempo real: na câmera lenta da esquiva perfeita o player é o único rápido
        elapsed += Time.deltaTime / Mathf.Max(0.1f, Time.timeScale);
        float t = Mathf.Clamp01(elapsed / duration);
        controller.Nudge(PointAt(t * t * (3f - 2f * t)) - transform.position);
        controller.SnapFacing(target.transform.position - transform.position);
        if (t >= 1f)
        {
            Finish();
            Strike();
        }
    }

    private void Finish()
    {
        IsActive = false;
        IgnoreEnemies(false);
    }

    private void Strike()
    {
        if (target != null)
            controller.SnapFacing(target.transform.position - transform.position);
        defense.StartingCounter = true;
        bool started = combat.StartCounter(attack, target, windup);
        defense.StartingCounter = false;
        if (!started)
            combat.EndScripted(0.15f);
    }

    private void IgnoreEnemies(bool ignore)
    {
        if (ignore)
        {
            ignored.Clear();
            foreach (TrainingDummy dummy in TrainingDummy.All)
                if (dummy.TryGetComponent(out Collider hit))
                    ignored.Add(hit);
        }
        foreach (Collider hit in ignored)
            if (hit != null && hit.enabled && hit.gameObject.activeInHierarchy && controller.Controller.enabled)
                Physics.IgnoreCollision(controller.Controller, hit, ignore);
        if (!ignore)
            ignored.Clear();
    }
}
