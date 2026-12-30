using System.Collections.Generic;
using UnityEngine;

// O voo de uma arma arremessada (WeaponThrow). Vai girando, ou de ponta se for de haste, crava no inimigo ou no
// cenário e fica lá até ser chamada ou pega. A volta faz uma curva até a mão, passa por paredes e corta quem encontrar.
// A arma não vira filha do inimigo: se ele sumir, ela cai no chão em vez de sumir junto.
[DefaultExecutionOrder(87)] // depois da pose final dos personagens, antes do rastro da arma (90)
public class ThrownWeapon : MonoBehaviour
{
    private enum State { Idle, Flying, Stuck, Returning }

    private const float SpinSpeed = 1350f, Homing = 200f, Gravity = 9f, StraightRange = 12f, MaxRange = 45f;
    private const float BodyRadius = 0.35f, ReturnRadius = 0.6f, Depth = 0.28f;

    private static readonly RaycastHit[] hits = new RaycastHit[24];

    private WeaponThrow thrower;
    private State state;
    private Vector3 pivotLocal, point, velocity, spinAxis;
    private float spinAngle, travelled, delay, clock, duration;
    private bool pointFirst, firstStep;
    private Health target;

    private Transform host;
    private Health hostHealth;
    private Vector3 hostPosition;
    private Quaternion hostRotation;

    private Vector3 from, bend;
    private readonly HashSet<Health> struck = new HashSet<Health>();

    public MeleeWeapon Weapon { get; private set; }
    public WeaponPickup Pickup { get; private set; }
    public bool IsFlying => state == State.Flying;
    public bool IsReturning => state == State.Returning;
    public bool IsStuck => state == State.Stuck;
    public Health Host => state == State.Stuck ? hostHealth : null;

    public void Fly(WeaponThrow by, MeleeWeapon weapon, Vector3 aim, Health at)
    {
        thrower    = by;
        Weapon     = weapon;
        Pickup     = GetComponent<WeaponPickup>();
        target     = at;
        pointFirst = weapon.thrownAsSpear;
        pivotLocal = Vector3.Lerp(weapon.mainHandGrip, weapon.bladeTip, pointFirst ? 0.5f : 0.42f);
        point      = transform.TransformPoint(pivotLocal);
        velocity   = (aim - point).normalized * by.speed;
        travelled  = 0f;
        spinAngle  = pointFirst ? 0f : -80f;   // sai da mão com a lâmina ainda para cima
        firstStep  = true;
        host       = null;
        hostHealth = null;
        state      = State.Flying;
        SetAxis();
        Pose(point, spinAngle);
        weapon.SetTrail(true);
    }

    public void Return(float after)
    {
        if (state == State.Returning)
            return;
        point = transform.TransformPoint(pivotLocal);
        from  = point;
        Vector3 to = thrower.HandPosition - from;
        Vector3 side = Vector3.Cross(Vector3.up, to).normalized;
        // Curva aberta o bastante para se ver, sem desviar de quem está entre os dois
        bend     = side * Mathf.Min(to.magnitude * 0.1f, 0.9f) + Vector3.up * Mathf.Min(to.magnitude * 0.05f, 0.5f);
        duration = Mathf.Clamp(to.magnitude / thrower.returnSpeed, 0.28f, 0.95f);
        delay    = after;
        clock    = 0f;
        struck.Clear();
        state    = State.Returning;
        Pickup.Lift(thrower.GetComponent<PlayerCombat>());
        if (hostHealth != null)
        {
            // Arrancada do corpo: mais um corte, puxando o inimigo para perto
            Health pulled = hostHealth;
            struck.Add(pulled);
            Strike(pulled, point, to.normalized, thrower.returnDamage, 1.1f, true);
        }
        host       = null;
        hostHealth = null;
        velocity   = to.normalized;
        SetAxis();
        Weapon.SetTrail(true);
    }

    private void Update()
    {
        if (Time.deltaTime <= 0f)
            return;
        if (Pickup != null && Pickup.IsEquipped)
            state = State.Idle;
        if (state == State.Flying)
            UpdateFlight(Time.deltaTime);
        else if (state == State.Returning)
            UpdateReturn(Time.deltaTime);
    }

    private void LateUpdate()
    {
        if (state != State.Stuck || ReferenceEquals(host, null))
            return;
        if (host == null || !host.gameObject.activeInHierarchy)
        {
            Fall(Vector3.zero);
            return;
        }
        transform.SetPositionAndRotation(host.TransformPoint(hostPosition), host.rotation * hostRotation);
    }

    // ---- Ida ----

    private void UpdateFlight(float dt)
    {
        if (target != null && !target.IsDead && target.isActiveAndEnabled)
        {
            Vector3 to = TargetLock.AimPoint(target) - point;
            if (Vector3.Dot(to, velocity) > 0f)
                velocity = Vector3.RotateTowards(velocity, to.normalized * velocity.magnitude, Homing * Mathf.Deg2Rad * dt, 0f);
        }
        else if (travelled > StraightRange)
            velocity += Vector3.down * (Gravity * dt);
        SetAxis();

        // O primeiro trecho sai do peito: um inimigo colado no personagem está atrás do ponto em que a mão abre
        Vector3 start = firstStep ? thrower.transform.position + Vector3.up * 1.4f : point;
        Vector3 next  = point + velocity * dt;
        firstStep  = false;
        travelled += velocity.magnitude * dt;
        if (Sweep(start, next))
            return;
        point = next;
        if (!pointFirst)
            spinAngle += SpinSpeed * dt;
        Pose(point, spinAngle);
        if (travelled > MaxRange)
            Fall(velocity * 0.3f);
    }

    private bool Sweep(Vector3 start, Vector3 end)
    {
        Vector3 path = end - start;
        float length = path.magnitude, wallAt = float.MaxValue, bodyAt = float.MaxValue;
        if (length < 1e-4f)
            return false;
        Vector3 dir = path / length;
        RaycastHit wall = default, body = default;
        Health victim = null;

        int count = Physics.RaycastNonAlloc(start, dir, hits, length, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
            if (hits[i].distance < wallAt && IsScenery(hits[i].collider))
            {
                wall   = hits[i];
                wallAt = wall.distance;
            }
        count = Physics.SphereCastNonAlloc(start, BodyRadius, dir, hits, length, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            Health found = Victim(hits[i].collider);
            if (found == null || hits[i].distance >= bodyAt)
                continue;
            body   = hits[i];
            bodyAt = body.distance;
            victim = found;
        }
        if (victim != null && bodyAt <= wallAt)
        {
            HitBody(victim, body.distance > 0f ? body.point : TargetLock.AimPoint(victim), dir);
            return true;
        }
        if (wallAt == float.MaxValue)
            return false;
        HitWall(wall, dir);
        return true;
    }

    private Health Victim(Collider collider)
    {
        Health found = collider.GetComponentInParent<Health>();
        return found != null && found.gameObject != thrower.Owner && found.CanBeHit ? found : null;
    }

    private bool IsScenery(Collider collider) =>
        !(collider is CharacterController) && collider.GetComponentInParent<Health>() == null && collider.GetComponentInParent<WeaponPickup>() == null;

    private void HitBody(Health victim, Vector3 at, Vector3 dir)
    {
        if (!Strike(victim, at, dir, thrower.damage, thrower.knockback, false))
        {
            Fall(-velocity * 0.12f + Vector3.up * 3.5f);    // aparada: volta quicando
            return;
        }
        ThirdPersonCamera.Shake(0.22f);
        HitStop.Request(0.07f);
        // O corpo é mais fino que a cápsula de colisão: a ponta vai até o meio dele
        Vector3 centre = victim.transform.position;
        Vector3 tip = new Vector3(centre.x, at.y, centre.z) + dir * 0.12f;
        Embed(tip, dir);
        var animator = victim.GetComponentInChildren<Animator>();
        Transform chest = animator != null && animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.Chest) : null;
        Follow(chest != null ? chest : victim.transform, victim);
    }

    private void HitWall(RaycastHit wall, Vector3 dir)
    {
        // Quase de raspão ela entraria deitada na parede
        Vector3 into = Vector3.Angle(dir, -wall.normal) > 65f ? Vector3.RotateTowards(-wall.normal, dir, 65f * Mathf.Deg2Rad, 0f) : dir;
        Embed(wall.point + into * Depth, into);
        HitEffects.Spawn(wall.point, -into, false);
        ThirdPersonCamera.Shake(0.08f);
        if (wall.rigidbody != null)
            Follow(wall.collider.transform, null);
    }

    private void Embed(Vector3 tip, Vector3 dir)
    {
        velocity = dir;
        SetAxis();
        Quaternion rotation = Rotation(0f);
        transform.SetPositionAndRotation(tip - rotation * Vector3.Scale(Weapon.bladeTip, transform.lossyScale), rotation);
        Weapon.SetTrail(false);
        host       = null;
        hostHealth = null;
        state      = State.Stuck;
        Pickup.Rest();
        thrower.ReportStuck(this, tip);
    }

    private void Follow(Transform to, Health victim)
    {
        host         = to;
        hostHealth   = victim;
        hostPosition = to.InverseTransformPoint(transform.position);
        hostRotation = Quaternion.Inverse(to.rotation) * transform.rotation;
    }

    private void Fall(Vector3 speed)
    {
        Weapon.SetTrail(false);
        host       = null;
        hostHealth = null;
        state      = State.Stuck;
        Pickup.Fall(speed, spinAxis * 9f);
        thrower.ReportStuck(this, transform.position);
    }

    private bool Strike(Health victim, Vector3 at, Vector3 dir, float amount, float push, bool returning)
    {
        Vector3 flat = new Vector3(dir.x, 0f, dir.z).normalized;
        bool airborne = victim.TryGetComponent(out IAirborneTarget flying) && flying.IsAirborne;
        var info = new DamageInfo
        {
            amount = amount * Weapon.damageMultiplier, point = at, direction = flat, knockback = push, heavy = !returning,
            reaction = returning ? HitReaction.Normal : HitReaction.Heavy, airborneHit = airborne, source = thrower.Owner,
        };
        if (!victim.CanBeHit || !victim.TakeDamage(info))
            return false;
        HitEffects.Impact(at, dir, Vector3.up, info.heavy, false);
        thrower.ReportHit(info, victim, returning);
        return true;
    }

    // ---- Volta ----

    private void UpdateReturn(float dt)
    {
        delay -= dt;
        if (delay > 0f)
            return;
        clock = Mathf.Min(1f, clock + dt / duration);
        float t = clock * clock * (1.6f - 0.6f * clock);    // arranca devagar e chega depressa
        Vector3 to   = thrower.HandPosition;
        Vector3 next = Vector3.Lerp(from, to, t) + bend * Mathf.Sin(t * Mathf.PI);
        Vector3 step = next - point;
        if (step.sqrMagnitude > 1e-6f)
        {
            velocity = step / dt;
            SetAxis();
            int count = Physics.SphereCastNonAlloc(point, ReturnRadius, step.normalized, hits, step.magnitude, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                Health found = Victim(hits[i].collider);
                if (found != null && struck.Add(found) && Strike(found, hits[i].distance > 0f ? hits[i].point : TargetLock.AimPoint(found), step.normalized, thrower.returnDamage, 0.8f, true))
                    HitStop.Request(0.04f);
            }
        }
        point      = next;
        spinAngle += SpinSpeed * dt;
        Pose(point, spinAngle);
        if (clock < 1f)
            return;
        Weapon.SetTrail(false);
        if (thrower.Receive(this))
            state = State.Idle;
        else
            Fall(Vector3.up);
    }

    // ---- Pose ----

    // Gira no plano vertical do voo, com o lado chato da lâmina para os lados
    private void SetAxis()
    {
        Vector3 side = Vector3.Cross(Vector3.up, velocity);
        if (side.sqrMagnitude > 1e-4f)
            spinAxis = side.normalized;
        else if (spinAxis == Vector3.zero)
            spinAxis = Vector3.right;
    }

    private Quaternion Rotation(float degrees)
    {
        Vector3 blade = Quaternion.AngleAxis(degrees, spinAxis) * velocity.normalized;
        return Quaternion.LookRotation(blade, spinAxis) * Quaternion.Inverse(Quaternion.LookRotation(Weapon.gripAxis, Vector3.right));
    }

    private void Pose(Vector3 at, float degrees)
    {
        Quaternion rotation = Rotation(degrees);
        transform.SetPositionAndRotation(at - rotation * Vector3.Scale(pivotLocal, transform.lossyScale), rotation);
    }
}
