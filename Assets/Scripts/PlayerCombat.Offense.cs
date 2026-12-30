using System;
using UnityEngine;

// Parte do PlayerCombat com as variações dos golpes no chão, no estilo Devil May Cry:
//   - direcionais: para o alvo + pesado = estocada que cobre a distância; para longe dele + pesado = lançador;
//   - lançador: botão segurado sobe junto com o alvo, toque lança e fica no chão;
//   - pesado segurado: golpe carregado (a preparação espera o botão soltar);
//   - pausa depois do 2º golpe leve: outra sequência, avisada por um brilho na arma;
//   - cancelamentos: depois do acerto, esquiva, pulo e guarda cortam o golpe; antes do corte, só a esquiva;
//   - troca de arma no meio da sequência: a próxima arma continua do mesmo ponto;
//   - golpes que saem do parkour e o avanço até o alvo.
// O ar (pisão, esquiva aérea, altura do combo) está em PlayerCombat.Air.cs.
public partial class PlayerCombat
{
    // Dash: o personagem viaja até o alvo com a pose do golpe segurada
    private enum Dash { None, Stinger, Leap }
    private enum Aim { Neutral, Toward, Away }

    [Header("Golpes direcionais")]
    [Tooltip("Até onde a estocada viaja (m)")]
    public float stingerRange = 7f;
    [Tooltip("Mais perto que a distância ideal da arma + isto, para a frente + pesado segue a sequência pesada comum")]
    public float stingerMinGap = 1f;
    public float stingerSpeed = 28f;
    [Tooltip("Direcional a menos deste ângulo (graus) da direção do alvo = para o alvo")]
    [Range(0f, 90f)] public float towardAngle = 50f;
    [Tooltip("Direcional a mais deste ângulo (graus) da direção do alvo = para longe dele")]
    [Range(90f, 180f)] public float awayAngle = 120f;
    [Tooltip("Lançador: botão ainda apertado depois deste tempo (s) = sobe junto com o alvo")]
    public float launcherHoldTime = 0.16f;

    [Header("Golpe carregado")]
    [Tooltip("Pesado segurado por este tempo (s) vira golpe carregado. Um toque mais curto sai normal, sem atraso")]
    public float chargeDelay = 0.18f;
    [Tooltip("Tempo (s) carregando até encher")]
    public float chargeFullTime = 0.7f;
    [Tooltip("Dano sem golpe carregado próprio (o pesado comum segurado): x = solto cedo, y = cheio")]
    public Vector2 heavyChargeDamage = new Vector2(1f, 1.8f);
    [Tooltip("Dano do golpe carregado da arma: x = solto cedo, y = cheio")]
    public Vector2 chargedDamage = new Vector2(0.6f, 1f);
    [Tooltip("Velocidade de giro (graus/s) para mirar enquanto carrega")]
    public float chargeTurnSpeed = 360f;

    [Header("Combo com pausa")]
    [Tooltip("Espera (s) depois da hora de encadear até a janela da pausa abrir (x) e quanto ela dura (y)")]
    public Vector2 pauseWindow = new Vector2(0.22f, 0.6f);

    [Header("Impacto")]
    [Tooltip("Dano que dá a pausa comum (hitStopDuration): golpes mais fracos param menos, mais fortes param mais")]
    public float referenceDamage = 11f;
    public float heavyReferenceDamage = 20f;
    [Tooltip("Pausa mínima e máxima (s) de um acerto")]
    public Vector2 hitStopRange = new Vector2(0.04f, 0.16f);
    [Tooltip("Empurrão da câmera na direção do corte (m): golpe leve e pesado")]
    public Vector2 cameraKick = new Vector2(0.05f, 0.16f);

    // Golpe carregado: encheu (uma vez) e soltou (0 a 1)
    public event Action ChargeFilled;
    public event Action<float> ChargeReleased;
    // A janela da pausa abriu: o próximo golpe leve segue por outra sequência
    public event Action PauseOpened;
    public event Action StingerStarted;

    private string nextLabel;
    private bool hitConfirmed, windowsClosed, switchedWeapon;
    private bool strikeFromInput, forceInputStrike;
    private bool chargeable, charging, chargeReleased, chargeWasFull;
    private float heavyHeldTime, chargeTime, chargePoint;
    private bool riseOnHold, riseDecided, staysDown, leapOnHold;
    private bool lateAim;
    private float lateAimUntil;
    private Dash dash;
    private float dashLeft, dashHoldPoint, dashStuck, dashSpeed;
    private float momentumDrag = momentumDecay;
    private int delayedIndex = -1;
    private int nextDelayed = -1;
    private float pauseOpensAt = -1f, pauseUntil = -1f;
    private bool pauseShown;
    private Health aimMemory;
    private float aimMemoryUntil;
    private float guardBufferedUntil = -1f, jumpBufferedUntil = -1f;
    private int slotBuffered;
    private float slotBufferedUntil;
    private int lastComboIndex = -1, lastComboLength;
    private float lastAttackTime = -999f;
    private int resumeIndex;
    private float resumeUntil = -1f;
    private Vector3 cutDirection;

    // O golpe já pode ser cortado por esquiva, pulo ou guarda: acertou, ou o corte já passou
    public bool CanCancelAttack => state == ActionState.Attack && currentAttack != null && !charging
                                   && (slamPhase == SlamPhase.None || slamPhase == SlamPhase.Impact)
                                   && (hitConfirmed || NormalizedTime >= currentAttack.LastHitWindowEnd);
    public bool IsCharging => charging;
    public float ChargeLevel => charging || chargeReleased ? Mathf.Clamp01(chargeTime / Mathf.Max(0.01f, chargeFullTime)) : 0f;
    public bool IsDashing => dash != Dash.None;
    public bool IsPauseOpen => Time.time <= pauseUntil && Time.time >= pauseOpensAt && pauseOpensAt >= 0f;
    // Nome do golpe em andamento, já com a variação ("Estocada", "Golpe carregado"): usado pelo medidor de estilo
    public string MoveLabel { get; private set; } = "";
    // Direcional, carregado, com pausa ou saído do parkour: vale mais estilo
    public bool IsVariant { get; private set; }

    // Ponto da arma (ou do punho) para brilhos
    public Vector3 StrikePoint
    {
        get
        {
            if (weapon != null)
                return Vector3.Lerp(weapon.BaseWorld, weapon.TipWorld, 0.8f);
            Transform hand = animator != null ? animator.GetBoneTransform(HumanBodyBones.RightHand) : null;
            return hand != null ? hand.position : transform.position + Vector3.up * 1.4f;
        }
    }

    // ---- Todo frame ----

    private void UpdateOffense(float dt)
    {
        ReadOffenseInput(dt);
        RememberAim();
        if (state == ActionState.Attack)
            lastAttackTime = Time.time;
        UpdatePause();
        UpdateAir();
    }

    private void ReadOffenseInput(float dt)
    {
        if (input == null)
            return;
        if (input.HeavyPressed)
        {
            RequestHeavy();
            strikeFromInput = true;
        }
        if (input.LauncherPressed)
        {
            RequestLauncher();
            strikeFromInput = true;
        }
        if (input.JumpPressed && state == ActionState.Attack)
            jumpBufferedUntil = Time.time + inputBufferTime;
        if (input.GuardPressed)
            guardBufferedUntil = Time.time + 0.2f;
        // No menu o botão parece solto: o golpe carregado espera o jogo voltar para decidir
        if (!input.Blocked)
            heavyHeldTime = input.HeavyHeld ? heavyHeldTime + dt : 0f;
    }

    // Quem o personagem encarava há pouco: puxando o direcional para trás ele vira em poucos quadros,
    // e "para longe do alvo" precisa continuar valendo para quem estava na frente dele.
    private void RememberAim()
    {
        Health facing = state == ActionState.Attack ? attackTarget
                      : state == ActionState.None || state == ActionState.Recovery ? FindTarget(transform.forward) : null;
        if (facing != null && !facing.IsDead)
        {
            aimMemory      = facing;
            aimMemoryUntil = Time.time + 0.3f;
        }
    }

    private Aim ReadAim(out Health target)
    {
        target = null;
        if (!controller.HasMoveInput)
            return Aim.Neutral;
        Vector3 wanted = controller.MoveDirection.normalized;
        Health locked = LockedTarget();
        if (locked != null)
        {
            target = locked;
            float angle = Vector3.Angle(wanted, Flat(locked.transform.position - transform.position));
            return angle <= towardAngle ? Aim.Toward : angle >= awayAngle ? Aim.Away : Aim.Neutral;
        }

        // Sem trava: alguém na direção do input é "para o alvo"
        float best = float.MaxValue;
        foreach (Health candidate in Health.Active)
        {
            if (candidate == null || candidate == health || candidate.IsDead)
                continue;
            Vector3 to = candidate.transform.position - transform.position;
            float distance = Flat(to).magnitude;
            float angle    = Vector3.Angle(wanted, Flat(to));
            if (distance > stingerRange + 1f || angle > towardAngle * 0.8f || Mathf.Abs(to.y) > 2f)
                continue;
            float score = distance + angle * 0.1f;
            if (score < best)
            {
                best   = score;
                target = candidate;
            }
        }
        if (target != null)
            return Aim.Toward;
        if (aimMemory == null || aimMemory.IsDead || Time.time > aimMemoryUntil)
            return Aim.Neutral;
        if (Vector3.Angle(wanted, Flat(aimMemory.transform.position - transform.position)) < awayAngle)
            return Aim.Neutral;
        target = aimMemory;
        return Aim.Away;
    }

    private static Vector3 Flat(Vector3 v)
    {
        v.y = 0f;
        return v;
    }

    // ---- Escolha do golpe ----

    // Do repouso: variações que passam na frente da sequência comum
    private bool StartVariant(WeaponMoveset set)
    {
        if (parkour != null && parkour.YieldedAt == Time.time && StartFromParkour(set))
            return true;
        if (!controller.IsGrounded)
            return false;
        if (HeavyBuffered && StartDirectional(set))
            return true;
        return AttackBuffered && IsPauseOpen && DashAttackAvailable(set) == null && StartDelayed(set, 0);
    }

    // No meio de uma sequência
    private bool ContinueVariant(WeaponMoveset set, AttackData attack, float n)
    {
        if (HeavyBuffered && StartDirectional(set))
            return true;
        if (AttackBuffered && delayedIndex < 0 && IsPauseOpen && StartDelayed(set, 0))
            return true;
        // Estocada, carregado e a sequência da pausa também seguem para o lançador
        if (LauncherBuffered && chain == Chain.Special && attack != set.launcher && IsValid(set.launcher))
        {
            StartAttack(set.launcher, Chain.Special, 0);
            return true;
        }
        if (delayedIndex < 0)
            return false;
        if (AttackBuffered && StartDelayed(set, delayedIndex + 1))
            return true;
        if (HeavyBuffered && set.heavyCombo != null)
            return StartChain(Chain.Heavy, Mathf.Min(delayedIndex + 3, set.heavyCombo.Length - 1));
        return false;
    }

    private bool StartDirectional(WeaponMoveset set)
    {
        Aim aim = ReadAim(out Health target);
        bool fromInput = strikeFromInput || forceInputStrike;
        if (aim == Aim.Toward && IsValid(set.stinger))
        {
            Vector3 to = target.transform.position - transform.position;
            if (Flat(to).magnitude < set.idealDistance + stingerMinGap || to.y > 2f)
                return false;
            StartStinger(set, target);
            return true;
        }
        if (aim == Aim.Away && IsValid(set.launcher))
        {
            forceInputStrike = fromInput;
            nextLabel = "Lançador";
            StartAttack(set.launcher, Chain.Special, 0);
            AimAt(target);
            return true;
        }
        return false;
    }

    private void StartStinger(WeaponMoveset set, Health target)
    {
        nextLabel = "Estocada";
        StartAttack(set.stinger, Chain.Special, 0);
        AimAt(target);
        BeginDash(Dash.Stinger, stingerRange, stingerSpeed, 0.4f);
        ThirdPersonCamera.Punch(3f);
        AfterImage.Play(gameObject, 0.3f);
        StingerStarted?.Invoke();
    }

    private bool StartDelayed(WeaponMoveset set, int index)
    {
        if (set.delayedCombo == null || index >= set.delayedCombo.Length || !IsValid(set.delayedCombo[index]))
            return false;
        nextLabel   = index == 0 ? "Golpe com pausa" : null;
        nextDelayed = index;
        StartAttack(set.delayedCombo[index], Chain.Special, index + 2);
        return true;
    }

    private void AimAt(Health target)
    {
        attackTarget   = target;
        attackPushable = target != null ? target.GetComponent<IPushable>() : null;
        UpdateSteerDirection();
    }

    // Sem direcional, o golpe fica no alvo em que já estava; com direcional, a direção manda mais
    private float TargetScore(Health candidate, float distance, float angle)
    {
        if (controller.HasMoveInput)
            return distance + angle * 0.09f;
        bool current = candidate == aimMemory && Time.time <= aimMemoryUntil;
        return distance + angle * 0.05f - (current ? 1.5f : 0f);
    }

    // Morreu antes de o corte sair: o golpe procura outro alvo em vez de seguir para o vazio
    private void KeepTarget(float n)
    {
        if (attackTarget != null && !attackTarget.IsDead)
            return;
        bool had = !ReferenceEquals(attackTarget, null);
        if (!had || n >= currentAttack.FirstHitWindowStart)
            return;
        AimAt(FindTarget(transform.forward));
        if (attackTarget == null)
            dashLeft = Mathf.Min(dashLeft, 2f);
    }

    // ---- Estado das variações ----

    // Chamado no começo de StartAttack, ainda com os pedidos guardados
    private void BeginVariantState(AttackData attack, Chain which, int index)
    {
        bool fromInput = strikeFromInput || forceInputStrike;
        bool heavyPress = which == Chain.Heavy && HeavyBuffered && fromInput;
        int delayed = nextDelayed;
        string label = nextLabel;
        bool paused = delayed == 0;

        ClearVariantState();
        ClosePause();
        delayedIndex = delayed;
        IsVariant    = label != null || delayed >= 0;
        MoveLabel    = label ?? attack.name;
        chargeable   = heavyPress;
        lateAim      = heavyPress && !controller.HasMoveInput;
        lateAimUntil = Time.time + 0.08f;
        riseOnHold   = attack.verticalRootMotion && fromInput;
        // Lançador sem subida no clipe (punhos): segurando, o salto sai por impulso junto com o golpe
        leapOnHold   = !attack.verticalRootMotion && fromInput && attack.reaction == HitReaction.Launch && controller.IsGrounded;
        resumeUntil  = -1f;

        if (which == Chain.Light || which == Chain.Heavy)
        {
            lastComboIndex  = index;
            lastComboLength = ChainAttacks(which).Length;
        }
        else
            lastComboIndex = paused ? 1 : -1;

        // 2º golpe leve: a pausa pode abrir depois dele
        WeaponMoveset set = CurrentMoveset;
        if (which == Chain.Light && index == 1 && set != null && set.delayedCombo != null && set.delayedCombo.Length > 0
            && IsValid(set.delayedCombo[0]))
            pauseOpensAt = Time.time + ComboTime(attack) * attack.Duration + pauseWindow.x;
    }

    private void ClearVariantState()
    {
        nextLabel        = null;
        nextDelayed      = -1;
        forceInputStrike = false;
        hitConfirmed     = false;
        windowsClosed    = false;
        switchedWeapon   = false;
        chargeable       = charging = chargeReleased = chargeWasFull = false;
        chargeTime       = 0f;
        riseOnHold       = riseDecided = staysDown = leapOnHold = false;
        lateAim          = false;
        dash             = Dash.None;
        diving           = false;
        delayedIndex     = -1;
        momentumDrag     = momentumDecay;
        cutDirection     = Vector3.zero;
        airMove          = AirMove.None;
        jumpBufferedUntil = -1f;
        IsVariant        = false;
    }

    private void ClosePause()
    {
        pauseOpensAt = pauseUntil = -1f;
        pauseShown   = false;
    }

    // ---- Durante o golpe ----

    // Hora de encadear. O lançador que ficou no chão acaba antes: o resto do clipe já é a pose no ar
    private float ComboTime(AttackData attack) => staysDown ? Mathf.Min(attack.comboTime, GroundLauncherCombo) : attack.comboTime;
    private const float GroundLauncherCombo = 0.4f, GroundLauncherEnd = 0.45f;

    private bool UpdateVariant(AttackData attack, float n, float dt)
    {
        // Direcional que chega um instante depois do botão ainda muda o golpe
        if (lateAim)
        {
            if (Time.time > lateAimUntil || charging)
                lateAim = false;
            else if (controller.HasMoveInput)
            {
                lateAim          = false;
                forceInputStrike = true;
                if (StartDirectional(CurrentMoveset))
                    return true;
                forceInputStrike = false;
            }
        }

        if (riseOnHold && !riseDecided && actionTime >= launcherHoldTime)
        {
            riseDecided = true;
            if (input != null && (input.LauncherHeld || input.HeavyHeld))
                controller.SetActionLock(true, attack.rootMotionScale, true);
            else
                staysDown = true;
        }
        if (leapOnHold && actionTime >= launcherHoldTime && n >= attack.FirstHitWindowStart)
        {
            leapOnHold = false;
            if (input != null && (input.LauncherHeld || input.HeavyHeld))
                controller.Launch(Vector3.up * Mathf.Sqrt(2f * attack.launchHeight * -controller.gravity));
        }
        if (staysDown && n >= GroundLauncherEnd && !AnyAttackBuffered)
        {
            EndAction(0.25f);
            return true;
        }

        if (chargeable && !charging && !chargeReleased && input != null && input.HeavyHeld
            && heavyHeldTime >= chargeDelay && n < attack.FirstHitWindowStart)
            BeginCharge(attack, n);
        if (charging)
            UpdateCharge(dt);
        return false;
    }

    private void BeginCharge(AttackData attack, float n)
    {
        WeaponMoveset set = CurrentMoveset;
        if (set != null && IsValid(set.charged) && attack != set.charged)
        {
            Health target = attackTarget;
            nextLabel = "Golpe carregado";
            StartAttack(set.charged, Chain.Special, 0);
            AimAt(target);
            attack = set.charged;
            n      = 0f;
        }
        MoveLabel   = "Golpe carregado";
        IsVariant   = true;
        charging    = true;
        chargeTime  = 0f;
        float hold  = attack.chargeHoldTime > 0f ? attack.chargeHoldTime : attack.FirstHitWindowStart * 0.6f;
        chargePoint = Mathf.Clamp(hold, Mathf.Min(n + 0.02f, attack.FirstHitWindowStart), attack.FirstHitWindowStart);
    }

    private void UpdateCharge(float dt)
    {
        chargeTime += dt;
        AimAt(FindTarget(DesiredDirection()));
        if (attackTarget == null)
            steerDirection = DesiredDirection();

        if (!chargeWasFull && ChargeLevel >= 1f)
        {
            chargeWasFull = true;
            HitEffects.Glint(StrikePoint, 2.2f, new Color(1f, 0.8f, 0.45f));
            HitEffects.Ring(transform.position + Vector3.up * 0.1f, 3f, new Color(1f, 0.75f, 0.4f));
            ThirdPersonCamera.Punch(2f);
            ThirdPersonCamera.Shake(0.12f);
            ChargeFilled?.Invoke();
        }
        if (input != null && (input.HeavyHeld || input.Blocked))
            return;
        charging       = false;
        chargeReleased = true;
        ChargeReleased?.Invoke(ChargeLevel);
    }

    // Velocidade extra da pose: segura na carga e na viagem da estocada, estala ao soltar
    private float HoldRate(float n)
    {
        if (charging)
        {
            // Vai parando aos poucos e nunca congela de todo: a pose continua viva
            float slow = Mathf.Max(0.02f, chargePoint * 0.5f);
            return Mathf.Clamp((chargePoint - n) / slow, 0.004f, 1f);
        }
        if (dash != Dash.None)
            return n >= dashHoldPoint ? 0.02f : 1.15f;
        if (n < currentAttack.FirstHitWindowStart && windUpRate < 1f)
            return windUpRate;
        return chargeReleased && n < currentAttack.LastHitWindowEnd ? 1.4f : 1f;
    }

    // Depois do acerto (ou do corte), esquiva, pulo e guarda cortam o golpe. Antes do corte, só a esquiva.
    // O que for apertado no meio do corte fica guardado até poder sair.
    private bool TryCancelAttack(AttackData attack, float n)
    {
        bool done   = CanCancelAttack;
        bool windUp = n < attack.FirstHitWindowStart;
        if (DodgeBuffered && (done || windUp) && CanStartDodge())
        {
            StartDodge();
            return true;
        }
        if (charging && input != null && input.JumpPressed && controller.IsGrounded)
            done = true;
        if (done && Time.time <= jumpBufferedUntil && CancelIntoJump())
            return true;
        if ((done || charging) && Time.time <= guardBufferedUntil && controller.IsGrounded)
        {
            guardBufferedUntil = -1f;
            EndAction(0.1f);
            return true;
        }

        if (!windUp && n < ComboTime(attack))
        {
            float keep = Time.time + 0.05f;
            if (AttackBuffered)   attackBufferedUntil   = Mathf.Max(attackBufferedUntil, keep);
            if (HeavyBuffered)    heavyBufferedUntil    = Mathf.Max(heavyBufferedUntil, keep);
            if (LauncherBuffered) launcherBufferedUntil = Mathf.Max(launcherBufferedUntil, keep);
        }
        if (!windUp && !done)
        {
            float keep = Time.time + 0.05f;
            if (DodgeBuffered)                      dodgeBufferedUntil = Mathf.Max(dodgeBufferedUntil, keep);
            if (Time.time <= jumpBufferedUntil)     jumpBufferedUntil  = Mathf.Max(jumpBufferedUntil, keep);
            if (Time.time <= guardBufferedUntil)    guardBufferedUntil = Mathf.Max(guardBufferedUntil, keep);
        }
        return false;
    }

    private bool CancelIntoJump()
    {
        if (!controller.IsGrounded && TryEnemyStep())
            return true;
        if (!controller.IsGrounded && !controller.CanDoubleJump)
            return false;
        // O aperto é entregue de novo ao controle do pulo, que roda depois deste script no mesmo frame
        EndAction(0.1f);
        input.JumpPressed = true;
        return true;
    }

    // ---- Avanço até o alvo ----

    private void UpdateApproach(float dt, float n, float distance, Vector3 toTarget)
    {
        if (dash != Dash.None)
        {
            UpdateDash(dt, n, distance, toTarget);
            return;
        }
        if (slamPhase != SlamPhase.None)
            return;
        if (chain == Chain.Air)
            HoldAirHeight(dt, n);
        float cut = currentAttack.FirstHitWindowStart;
        if (charging || currentAttack.carrySpeed > 0f || n >= cut || distance >= lungeMaxDistance)
            return;

        // O que falta até a distância de ataque, tirando o passo que a própria animação ainda vai dar,
        // repartido pelo tempo até o corte: o golpe chega junto com o personagem, mesmo se o alvo andar.
        WeaponMoveset set = CurrentMoveset;
        float reach = set == null ? 2f : chain == Chain.Air ? set.idealDistance + 0.3f : set.attackRange;
        float own   = animator != null
            ? currentAttack.rootTravel * animator.humanScale * currentAttack.rootMotionScale * (cut - n) * stepScale : 0f;
        float gap   = distance - reach - Mathf.Max(0f, own);
        if (gap <= 0f)
            return;
        float left  = (cut - n) * actionDuration / Mathf.Max(0.1f, playbackRate);
        controller.Nudge(toTarget * Mathf.Min(Mathf.Min(gap / Mathf.Max(left, dt), lungeTopSpeed) * dt, gap));
    }

    // holdAt: fração da primeira janela em que a pose espera a chegada (menor que 0 = logo antes dela)
    private void BeginDash(Dash kind, float range, float speed, float holdAt)
    {
        dash      = kind;
        dashLeft  = range;
        dashSpeed = speed;
        dashStuck = 0f;
        Vector2 first = currentAttack.hitWindows != null && currentAttack.hitWindows.Length > 0
            ? currentAttack.hitWindows[0] : new Vector2(0.25f, 0.4f);
        dashHoldPoint = holdAt < 0f ? Mathf.Max(0f, first.x - 0.02f) : Mathf.Lerp(first.x, first.y, holdAt);
    }

    private void UpdateDash(float dt, float n, float distance, Vector3 toTarget)
    {
        // A estocada recolhe a arma antes de disparar; o salto da parede sai na hora
        if (dash == Dash.Stinger && n < currentAttack.FirstHitWindowStart * 0.5f)
            return;
        WeaponMoveset set = CurrentMoveset;
        float ideal = set != null ? set.idealDistance : 1.4f;
        bool aimed  = !float.IsInfinity(distance);
        // A estocada para um pouco antes, com a arma esticada, mas nunca fora do alcance (punhos: 1,15 m)
        float ahead = dash == Dash.Stinger && set != null ? Mathf.Clamp(set.attackRange - ideal - 0.1f, 0f, 0.25f) : 0f;
        float gap   = Mathf.Min(aimed ? distance - ideal - ahead : dashLeft, dashLeft);
        if (gap <= 0.02f)
        {
            EndDash(0f);
            return;
        }

        // Alvo perto: a viagem dura pelo menos até a pose do golpe se formar
        float speed   = dashSpeed;
        float forming = (dashHoldPoint - n) * actionDuration / Mathf.Max(0.1f, playbackRate);
        if (forming > 0f)
            speed = Mathf.Min(speed, Mathf.Max(6f, gap / Mathf.Max(forming, dt)));
        float step   = Mathf.Min(speed * dt, gap);
        Vector3 move = (aimed ? toTarget : steerDirection.normalized) * step;
        if (dash == Dash.Leap)
        {
            float height = aimed ? attackTarget.transform.position.y + 0.5f - transform.position.y : 0f;
            move.y = Mathf.Clamp(height * step / gap, -step * 1.2f, step * 1.2f);
            controller.SetVerticalVelocity(0f);
        }
        else if (controller.IsGrounded)
            move.y = -0.3f * step; // descidas: a estocada acompanha o chão

        Vector3 before = transform.position;
        controller.Nudge(move);
        dashLeft -= step;
        if (step > 1e-4f)
            dashStuck = Flat(transform.position - before).magnitude < step * 0.3f ? dashStuck + dt : 0f;
        if (dashStuck > 0.05f)
            EndDash(0f);
    }

    // Na estocada e no salto da parede o golpe espera chegar perto: sem isto a ponta da arma já acertava
    // o alvo de longe, no meio da viagem. Quem estiver no caminho apanha normalmente.
    private bool StillFlyingTo(Health target)
    {
        if (dash == Dash.None || target != attackTarget)
            return false;
        float ideal = CurrentMoveset != null ? CurrentMoveset.idealDistance : 1.4f;
        return Flat(target.transform.position - transform.position).magnitude > ideal + 0.8f;
    }

    private void EndDash(float followThrough)
    {
        if (dash == Dash.None)
            return;
        if (dash == Dash.Leap)
            controller.GravityScale = Mathf.Min(currentAttack.airGravityScale, 0.3f);
        dash = Dash.None;
        carryMomentum = transform.forward * followThrough;
    }

    // ---- Pausa ----

    private void UpdatePause()
    {
        if (pauseOpensAt < 0f || pauseShown || Time.time < pauseOpensAt)
            return;
        bool chance = controller.IsGrounded && (state == ActionState.None || state == ActionState.Recovery || state == ActionState.Attack);
        WeaponMoveset set = CurrentMoveset;
        if (!chance || set == null || set.delayedCombo == null || set.delayedCombo.Length == 0)
        {
            ClosePause();
            return;
        }
        pauseShown = true;
        pauseUntil = Time.time + pauseWindow.y;
        HitEffects.Glint(StrikePoint, 0.9f, new Color(0.65f, 0.9f, 1f));
        PauseOpened?.Invoke();
    }

    // ---- Troca de arma no meio da sequência ----

    private void UpdateSlotInput(bool free)
    {
        if (input.WeaponSlotPressed > 0)
        {
            slotBuffered      = input.WeaponSlotPressed;
            slotBufferedUntil = Time.time + 0.5f;
        }
        if (slotBuffered == 0)
            return;
        if (Time.time > slotBufferedUntil)
        {
            slotBuffered = 0;
            return;
        }
        if (!free && !CanCancelAttack)
            return;
        int slot = slotBuffered;
        slotBuffered = 0;
        SwitchToSlot(slot);
    }

    // Golpe que já acertou (ou já cortou) segue tocando com a arma nova na mão, sem acertar de novo;
    // o próximo clique continua a sequência no moveset dela. Logo depois do golpe, o ponto também é lembrado.
    private bool KeepComboOnSwitch()
    {
        if (CanCancelAttack)
        {
            windowsClosed  = true;
            // Finalizador já dado: a outra arma começa do zero, em vez de repetir o dela
            AttackData[] attacks = ChainAttacks(chain);
            switchedWeapon = attacks != null && comboIndex + 1 < attacks.Length;
            return true;
        }
        if ((state == ActionState.None || state == ActionState.Recovery) && lastComboIndex >= 0 && Time.time - lastAttackTime < 0.5f)
        {
            resumeIndex = lastComboIndex + 1 < lastComboLength ? lastComboIndex + 1 : 0;
            resumeUntil = Time.time + 0.7f;
        }
        return false;
    }

    private int ResumeIndex() => Time.time <= resumeUntil ? resumeIndex : 0;

    private void ShowWeaponSwitch()
    {
        if (!isActiveAndEnabled || Time.timeSinceLevelLoad < 0.5f)
            return;
        HitEffects.Glint(StrikePoint, 1.3f, new Color(0.75f, 0.9f, 1f));
        if (weapon != null)
            HitEffects.Cut((weapon.BaseWorld + weapon.TipWorld) * 0.5f, weapon.TipWorld - weapon.BaseWorld, 1.7f, new Color(0.6f, 0.85f, 1f, 0.8f));
    }

    // ---- Golpes que saem do parkour ----

    private bool StartFromParkour(WeaponMoveset set)
    {
        switch (parkour.YieldedFrom)
        {
            case ParkourController.State.GroundSlide:
                return AttackBuffered && controller.IsGrounded && StartSlideAttack(set);
            case ParkourController.State.WallRun:
            case ParkourController.State.WallRunUp:
            case ParkourController.State.WallSlide:
            case ParkourController.State.LedgeHang:
            case ParkourController.State.BarSwing:
            case ParkourController.State.BarLeap:
                return StartWallAttack(set);
            default:
                return false;
        }
    }

    // Escorregando: o golpe sai sem perder o embalo
    private bool StartSlideAttack(WeaponMoveset set)
    {
        AttackData attack = IsValid(set.slideAttack) ? set.slideAttack
                          : IsValid(set.dashAttack) ? set.dashAttack
                          : set.lightCombo != null && set.lightCombo.Length > 0 ? set.lightCombo[0] : null;
        if (!IsValid(attack))
            return false;
        Vector3 velocity = controller.PlanarVelocity;
        nextLabel = "Golpe da escorregada";
        StartAttack(attack, Chain.Special, 0);
        carryMomentum = velocity.normalized * Mathf.Max(0f, velocity.magnitude - Mathf.Max(0f, attack.carrySpeed));
        momentumDrag  = 18f;
        return true;
    }

    // Da parede, da beirada ou da barra: salta na direção do alvo e golpeia ao chegar.
    // Pesado: golpe de queda, que já persegue o alvo (TrackSlam).
    private bool StartWallAttack(WeaponMoveset set)
    {
        Vector3 away = Flat(parkour.LastWallNormal);
        if (parkour.YieldedFrom == ParkourController.State.BarSwing || parkour.YieldedFrom == ParkourController.State.BarLeap || away.sqrMagnitude < 0.01f)
            away = transform.forward;
        away.Normalize();
        Health target = FindLeapTarget(away);
        Vector3 heading = target != null ? Flat(target.transform.position - transform.position)
                        : controller.HasMoveInput && Vector3.Dot(controller.MoveDirection, away) > -0.1f
                            ? controller.MoveDirection.normalized + away * 0.5f : away;

        bool heavy = HeavyBuffered && IsValid(set.slam);
        bool own   = !heavy && AttackBuffered && IsValid(set.wallAttack);
        AttackData attack = heavy ? set.slam
                          : own ? set.wallAttack
                          : AttackBuffered && set.airCombo != null && set.airCombo.Length > 0 ? set.airCombo[0] : null;
        if (!IsValid(attack))
            return false;

        controller.SnapFacing(heading);
        nextLabel = heavy ? "Queda da parede" : "Ataque da parede";
        StartAttack(attack, heavy ? Chain.Special : Chain.Air, heavy ? 0 : own ? -1 : 0);
        AimAt(target);
        if (target == null)
            steerDirection = heading.normalized;
        if (heavy)
        {
            carryMomentum = heading.normalized * 7f;
            momentumDrag  = 10f;
        }
        else if (target != null)
        {
            BeginDash(Dash.Leap, 9f, 20f, -1f);
            controller.GravityScale = 0f;
            AfterImage.Play(gameObject, 0.3f);
        }
        else
        {
            controller.SetVerticalVelocity(4f);
            carryMomentum = heading.normalized * 10f;
            momentumDrag  = 14f;
        }
        return true;
    }

    private Health FindLeapTarget(Vector3 away)
    {
        Health locked = LockedTarget();
        if (locked != null && Vector3.Distance(locked.transform.position, transform.position) < 10f
            && Vector3.Angle(away, Flat(locked.transform.position - transform.position)) < 100f)
            return locked;
        Health best = null;
        float bestScore = float.MaxValue;
        foreach (Health candidate in Health.Active)
        {
            if (candidate == null || candidate == health || candidate.IsDead)
                continue;
            Vector3 to = candidate.transform.position - transform.position;
            float distance = to.magnitude;
            Vector3 wanted = controller.HasMoveInput ? controller.MoveDirection.normalized + away : away;
            float angle = Vector3.Angle(wanted, Flat(to));
            if (distance > 9f || angle > 80f || to.y > 3f)
                continue;
            float score = distance + angle * 0.05f;
            if (score < bestScore)
            {
                bestScore = score;
                best      = candidate;
            }
        }
        return best;
    }

    // ---- Impacto ----

    private void NoteCut(Vector3 from, Vector3 to)
    {
        Vector3 travel = to - from;
        if (travel.sqrMagnitude > 0.0004f)
            cutDirection = travel.normalized;
    }

    // Ajustes do golpe na hora do acerto: carga, fim do combo aéreo
    private void TuneHit(ref DamageInfo info, bool targetInAir)
    {
        if (chargeReleased)
        {
            WeaponMoveset set = CurrentMoveset;
            Vector2 scale = set != null && currentAttack == set.charged ? chargedDamage : heavyChargeDamage;
            info.amount *= Mathf.Lerp(scale.x, scale.y, ChargeLevel);
            info.heavy   = true;
            if (chargeWasFull)
            {
                info.knockback *= 1.3f;
                if (info.reaction == HitReaction.Normal)
                    info.reaction = HitReaction.Heavy;
            }
        }
        FinishAirCombo(ref info, targetInAir);
    }

    private void ShowImpact(DamageInfo info, Health target)
    {
        hitConfirmed = true;
        if (dash != Dash.None)
            EndDash(5f);

        float weight = info.heavy ? heavyHitStopDuration * Mathf.Sqrt(info.amount / heavyReferenceDamage)
                                  : hitStopDuration * Mathf.Sqrt(info.amount / referenceDamage);
        if (chargeWasFull)
            weight += 0.03f;
        if (target.IsDead)
            weight += 0.03f;
        float pause = Mathf.Clamp(weight, hitStopRange.x, hitStopRange.y);
        HitStop.Request(pause);
        HitShake.Play(target, info.heavy ? 0.13f : 0.07f, pause + 0.05f, info.direction);

        Vector3 cut = cutDirection.sqrMagnitude > 0.01f ? cutDirection : info.direction;
        HitEffects.Impact(info.point, info.direction, cut, info.heavy, weapon == null);
        ThirdPersonCamera.Shake(info.heavy ? heavyCameraShake : cameraShake);
        ThirdPersonCamera.Kick(cut + info.direction * 0.5f, info.heavy ? cameraKick.y : cameraKick.x);
        if (chargeWasFull)
            ThirdPersonCamera.Punch(4f);
    }
}
