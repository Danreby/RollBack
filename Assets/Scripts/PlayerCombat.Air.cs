using System;
using UnityEngine;

// Parte do PlayerCombat com o combate aéreo:
//   - pisar no inimigo (Espaço no ar perto dele): sobe de novo e devolve golpes aéreos, pulo duplo e esquiva
//     no ar. Também corta um golpe aéreo que acertou, então dá para recomeçar o combo lá em cima;
//   - esquiva no ar (Ctrl), uma por pulo;
//   - o combo aéreo mantém o personagem na altura do alvo e o último golpe o joga para baixo;
//   - o golpe de queda persegue o alvo na horizontal;
//   - mergulho (para a frente + pesado, alvo longe): cai em diagonal e o corte sai na chegada.
// As duas manobras usam o estado Dodge: invencibilidade, cancelamento por dano e retrocesso já valem para ele.
public partial class PlayerCombat
{
    private enum AirMove { None, Dash, Step }

    [Header("Pisar no inimigo")]
    public string enemyStepState = "EnemyStep";
    [Tooltip("Distância horizontal máxima (m) até o inimigo")]
    public float stepRadius = 1.8f;
    [Tooltip("Altura (m) que o impulso alcança")]
    public float stepHeight = 1.9f;
    [Tooltip("Tempo (s) com o pé apoiado antes do impulso")]
    public float stepContactTime = 0.07f;
    [Tooltip("Dano num inimigo que está no ar (é o que o mantém flutuando)")]
    public float stepDamage = 3f;

    [Header("Esquiva no ar")]
    public string airDashState = "AirDash";
    [Tooltip("Duração (s) da esquiva no ar")]
    public float airDashDuration = 0.34f;
    [Tooltip("Velocidade (m/s) no começo (x) e no fim (y)")]
    public Vector2 airDashSpeed = new Vector2(21f, 7f);

    [Header("Combo aéreo e queda")]
    [Tooltip("Velocidade máxima (m/s) para igualar a altura do alvo no combo aéreo")]
    public float airMatchSpeed = 9f;
    [Tooltip("O golpe de queda corre atrás do alvo nesta velocidade (m/s) e até esta distância (m)")]
    public Vector2 slamTrack = new Vector2(15f, 5f);
    [Tooltip("Mergulho: distância mínima (x) e máxima (y) do alvo, em metros")]
    public Vector2 diveRange = new Vector2(3f, 10f);
    [Tooltip("Velocidade (m/s) do mergulho na horizontal")]
    public float diveSpeed = 28f;

    public event Action<Health> EnemyStepped;
    public event Action AirDashed;

    private AirMove airMove;
    private bool airDashUsed;
    private Vector3 airMoveDirection;
    private Vector3 stepFrom, stepTo;
    private Health stepTarget;
    private float stepReadyTime;
    private float slamTracked;
    private bool diving;
    private float diveLeft;

    public bool CanAirDash => !airDashUsed && !controller.IsGrounded && !controller.ExternallyDriven;
    public bool IsAirDashing => state == ActionState.Dodge && airMove == AirMove.Dash;
    public bool IsEnemyStepping => state == ActionState.Dodge && airMove == AirMove.Step;

    private void UpdateAir()
    {
        if (controller.IsGrounded || controller.ExternallyDriven)
        {
            airDashUsed = false;
            if (controller.ExternallyDriven)
                airAttacksUsed = 0;
        }
        // Do repouso, no ar: pisar vem antes do pulo duplo
        if (state == ActionState.None && input != null && input.JumpPressed && !controller.ExternallyDriven)
            TryEnemyStep();
    }

    // ---- Pisar no inimigo ----

    private bool TryEnemyStep()
    {
        if (controller.IsGrounded || Time.time < stepReadyTime)
            return false;
        Health foe = FindStepTarget();
        if (foe == null)
            return false;

        input.JumpPressed = false; // este Espaço não pode virar também pulo duplo ou pulo na parede
        LeaveAttack();
        state          = ActionState.Dodge;
        airMove        = AirMove.Step;
        actionTime     = 0f;
        actionDuration = Mathf.Max(0.02f, stepContactTime) * 2f;
        stepTarget     = foe;
        stepReadyTime  = Time.time + 0.25f;

        // O pé procura o ombro ou a cabeça, sem teleportar: no máximo um passo curto
        Vector3 from = Flat(transform.position - foe.transform.position);
        float top    = foe.transform.position.y + FoeHeight(foe);
        float height = Mathf.Clamp(transform.position.y, top - 1.1f, top);
        Vector3 side = from.sqrMagnitude > 0.01f ? from.normalized : -transform.forward;
        stepFrom = transform.position;
        stepTo   = foe.transform.position + side * Mathf.Min(from.magnitude, 0.95f);
        stepTo.y = height;
        stepTo   = stepFrom + Vector3.ClampMagnitude(stepTo - stepFrom, 1.1f);

        controller.SetActionLock(true, 0f);
        controller.GravityScale = 0f;
        controller.SetVerticalVelocity(0f);
        controller.LeaveGround(stepContactTime + 0.05f);
        if (from.sqrMagnitude > 0.05f && !controller.HasMoveInput)
            controller.SetFacing(-from, 720f);
        PlayAir(enemyStepState, 0.04f, 0f, 0.35f);
        return true;
    }

    private Health FindStepTarget()
    {
        Health best = null;
        float bestDistance = stepRadius;
        foreach (Health candidate in Health.Active)
        {
            if (candidate == null || candidate == health || candidate.IsDead)
                continue;
            Vector3 to = candidate.transform.position - transform.position;
            float distance = Flat(to).magnitude;
            float above    = -to.y;
            bool inAir     = candidate.TryGetComponent(out IAirborneTarget air) && air.IsAirborne;
            // Em pé, os pés do player precisam estar acima do joelho; os dois no ar, basta estar perto
            if (distance > bestDistance || above < (inAir ? -1.3f : 0.55f) || above > FoeHeight(candidate) + 1.4f)
                continue;
            bestDistance = distance;
            best         = candidate;
        }
        return best;
    }

    private static float FoeHeight(Health foe)
    {
        return foe.TryGetComponent(out TrainingDummy dummy) ? dummy.HeadPosition.y - foe.transform.position.y : 2.3f;
    }

    // ---- Esquiva no ar ----

    private void StartAirDash()
    {
        LeaveAttack();
        airMoveDirection = controller.HasMoveInput ? controller.MoveDirection.normalized : transform.forward;
        controller.SnapFacing(airMoveDirection);
        controller.ClearFacing();
        state          = ActionState.Dodge;
        airMove        = AirMove.Dash;
        actionTime     = 0f;
        actionDuration = airDashDuration;
        airDashUsed    = true;
        dodgeReadyTime = Time.time + airDashDuration;
        controller.SetActionLock(true, 0f);
        controller.GravityScale = 0f;
        controller.SetVerticalVelocity(0f);
        PlayAir(airDashState, 0.05f, 0.3f, 1.7f);
        AfterImage.Play(gameObject, 0.22f);
        ThirdPersonCamera.Punch(2f);
        DodgeStarted?.Invoke();
        AirDashed?.Invoke();
    }

    // Larga o golpe em andamento sem passar pela pose de queda
    private void LeaveAttack()
    {
        ResetSwing();
        ClearVariantState();
        ClosePause();
        ClearAttackBuffers();
        dodgeBufferedUntil = -1f;
        currentAttack  = null;
        attackTarget   = null;
        attackPushable = null;
        carryMomentum  = Vector3.zero;
        comboIndex     = -1;
        playbackRate   = 1f;
        slamPhase      = SlamPhase.None;
    }

    private void PlayAir(string stateName, float fade, float from, float speed)
    {
        if (animator == null)
            return;
        animator.SetFloat(ActionSpeedHash, speed);
        // Quem corre ou cai está longe da pose de pisar: numa mistura de poucos centésimos os braços giravam 77
        // graus num quadro. A diferença escorrega a partir da pose e do embalo de agora
        if (locomotion != null && locomotion.isActiveAndEnabled && locomotion.mode != MotionMatchingLocomotion.Mode.Animator)
        {
            animator.PlayInFixedTime(stateName, 0, from);
            locomotion.SmoothNextCut();
        }
        else
            animator.CrossFadeInFixedTime(stateName, fade, 0, from);
    }

    // ---- As duas manobras ----

    private void UpdateAirMove(float dt, float n)
    {
        if (airMove == AirMove.Step)
        {
            float t = Mathf.Clamp01(actionTime / Mathf.Max(0.02f, stepContactTime));
            Vector3 wanted = Vector3.Lerp(stepFrom, stepTo, 1f - (1f - t) * (1f - t));
            controller.SetVerticalVelocity(0f);
            controller.Nudge(wanted - transform.position);
            if (t >= 1f)
                KickOff();
            return;
        }

        float speed = Mathf.Lerp(airDashSpeed.x, airDashSpeed.y, n * n);
        controller.SetVerticalVelocity(0f);
        controller.Nudge(airMoveDirection * (speed * dt));
        if (n >= 0.5f)
        {
            bool jump = input != null && input.JumpPressed;
            if (jump && TryEnemyStep())
                return;
            if (AnyAttackBuffered || jump)
            {
                LeaveAirDash();
                return; // o golpe guardado (ou o pulo duplo) sai já do estado livre
            }
        }
        if (n >= 1f || (controller.IsGrounded && n > 0.3f))
            LeaveAirDash();
    }

    private void LeaveAirDash()
    {
        // Os pedidos guardados sobrevivem ao fim da esquiva
        EndAction(0.15f);
        controller.SetMomentum(airMoveDirection * airDashSpeed.y);
        if (AnyAttackBuffered)
            TryStartFromNeutral();
    }

    // O pé empurra: tudo que se gasta num pulo volta
    private void KickOff()
    {
        Health foe = stepTarget;
        stepTarget = null;
        ClearVariantState();
        state          = ActionState.None;
        airAttacksUsed = 0;
        airDashUsed    = false;
        dodgeReadyTime = 0f;
        controller.SetActionLock(false);
        if (animator != null)
            animator.SetFloat(ActionSpeedHash, 1f);
        Vector3 velocity = controller.HasMoveInput ? controller.MoveDirection * 5.5f : Vector3.zero;
        velocity.y = Mathf.Sqrt(2f * stepHeight * -controller.gravity);
        Vector3 foot = transform.position;
        controller.Launch(velocity);
        HitEffects.Ring(foot, 2.6f, new Color(0.7f, 0.92f, 1f));
        HitStop.Request(0.045f);
        ThirdPersonCamera.Kick(Vector3.down, 0.1f);

        if (foe != null && !foe.IsDead)
        {
            bool inAir = foe.TryGetComponent(out IAirborneTarget air) && air.IsAirborne;
            HitShake.Play(foe, 0.08f, 0.1f, Vector3.down);
            if (inAir && foe.CanBeHit)
                foe.TakeDamage(new DamageInfo
                {
                    amount      = stepDamage,
                    point       = foot,
                    direction   = transform.forward,
                    launchHeight = 0.4f,
                    airborneHit = true,
                    source      = gameObject
                });
            EnemyStepped?.Invoke(foe);
        }
        RefreshInvulnerability();
    }

    // ---- Combo aéreo ----

    // Mantém o personagem na altura do alvo: subindo depois de um pisão ele não passa por cima,
    // e um alvo que flutua mais alto é alcançado.
    private void HoldAirHeight(float dt, float n)
    {
        if (attackTarget == null || attackTarget.IsDead || dash != Dash.None || n >= currentAttack.LastHitWindowEnd)
            return;
        if (Flat(attackTarget.transform.position - transform.position).magnitude > lungeMaxDistance)
            return;
        bool inAir    = attackTarget.TryGetComponent(out IAirborneTarget air) && air.IsAirborne;
        float height  = attackTarget.transform.position.y - transform.position.y;
        // Alvo no chão: basta não ficar alto demais para a lâmina alcançar
        if (!inAir)
        {
            if (height > -1.7f)
                return;
            height += 1.3f;
        }
        else if (Mathf.Abs(height) < 0.12f)
            return;
        float wanted = Mathf.Clamp(height * 9f, -airMatchSpeed, airMatchSpeed);
        controller.SetVerticalVelocity(Mathf.MoveTowards(controller.VerticalVelocity, wanted, 160f * dt));
    }

    // Último golpe da sequência aérea: crava no chão um alvo que está no ar
    private void FinishAirCombo(ref DamageInfo info, bool targetInAir)
    {
        if (chain != Chain.Air || !targetInAir || info.reaction != HitReaction.Normal)
            return;
        WeaponMoveset set = CurrentMoveset;
        if (set == null || set.airCombo == null || set.airCombo.Length < 2 || currentAttack != set.airCombo[set.airCombo.Length - 1])
            return;
        if (currentAttack.hitWindows == null || swingWindow != currentAttack.hitWindows.Length - 1)
            return;
        info.reaction = HitReaction.Slam;
        info.heavy    = true;
    }

    // ---- Golpe de queda ----

    private void TrackSlam(float dt, float distance, Vector3 toTarget)
    {
        if (slamPhase == SlamPhase.Rising && actionTime <= dt * 1.5f)
            slamTracked = 0f;
        if (slamPhase == SlamPhase.Impact || float.IsInfinity(distance))
            return;
        controller.SetFacing(toTarget, 720f);
        float gap = distance - contactDistance - 0.15f;
        if (gap <= 0f || slamTracked >= slamTrack.y)
            return;
        float step = Mathf.Min(gap, slamTrack.x * dt, slamTrack.y - slamTracked);
        slamTracked += step;
        controller.Nudge(toTarget * step);
    }

    // ---- Mergulho ----

    private bool StartDive(WeaponMoveset set)
    {
        if (!IsValid(set.dive) || !controller.HasMoveInput)
            return false;
        Health target = FindDiveTarget();
        if (target == null)
            return false;
        nextLabel = "Mergulho";
        StartAttack(set.dive, Chain.Special, 0);
        diving   = true;
        diveLeft = -1f;
        AimAt(target);
        ThirdPersonCamera.Punch(3f);
        AfterImage.Play(gameObject, 0.3f);
        StingerStarted?.Invoke();
        return true;
    }

    // Travado, só o alvo da mira; sem trava, o mais próximo na direção do input. Precisa estar no chão e abaixo
    private Health FindDiveTarget()
    {
        Vector3 wanted = controller.MoveDirection.normalized;
        Health locked = LockedTarget();
        Health best = null;
        float bestScore = float.MaxValue;
        foreach (Health candidate in Health.Active)
        {
            if (candidate == null || candidate == health || candidate.IsDead || (locked != null && candidate != locked))
                continue;
            Vector3 to = candidate.transform.position - transform.position;
            float distance = Flat(to).magnitude;
            float angle    = Vector3.Angle(wanted, Flat(to));
            if (distance < diveRange.x || distance > diveRange.y || to.y > 0.3f || angle > towardAngle * (locked != null ? 1f : 0.8f))
                continue;
            if (candidate.TryGetComponent(out IAirborneTarget air) && air.IsAirborne)
                continue;
            float score = distance + angle * 0.1f;
            if (score < bestScore)
            {
                bestScore = score;
                best      = candidate;
            }
        }
        return best;
    }

    // A queda e o avanço acabam juntos: chega ao chão já na distância do golpe, de qualquer altura
    private void UpdateDive(float dt, float distance, Vector3 toTarget)
    {
        if (slamPhase == SlamPhase.Impact)
        {
            controller.GravityScale = 1f;
            return;
        }
        bool aimed = !float.IsInfinity(distance);
        if (aimed)
            controller.SetFacing(toTarget, 720f);
        if (slamPhase != SlamPhase.Diving)
            return;

        float stop = Mathf.Max(contactDistance + 0.15f, CurrentMoveset != null ? CurrentMoveset.idealDistance : 0f);
        float gap  = aimed ? Mathf.Clamp(distance - stop, 0f, diveRange.y) : 0f;
        float drop = aimed ? Mathf.Max(0f, transform.position.y - attackTarget.transform.position.y) : 0f;
        if (diveLeft < 0f)
            diveLeft = Mathf.Max(gap / diveSpeed, drop / slamDiveSpeed, 0.1f);
        float left = Mathf.Max(diveLeft, dt);

        controller.GravityScale = 0f;
        controller.SetVerticalVelocity(diveLeft > dt && aimed ? -drop / left : -slamDiveSpeed);
        controller.Nudge(toTarget * Mathf.Min(gap, gap * dt / left, diveSpeed * 1.3f * dt));
        diveLeft = Mathf.Max(0f, diveLeft - dt);

        // O corte do clipe começa a tempo de acabar no chão, e espera na pose de impacto se o chão demorar
        AttackData attack = currentAttack;
        float swing = (attack.slamImpactTime - attack.slamHoldTime) * actionDuration;
        playbackRate = diveLeft <= swing && NormalizedTime < attack.slamImpactTime - 0.005f ? 1f : 0f;
        if (animator != null)
            animator.SetFloat(ActionSpeedHash, attack.speed * playbackRate);
    }
}
