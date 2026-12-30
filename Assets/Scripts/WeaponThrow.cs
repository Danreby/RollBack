using System;
using System.Collections.Generic;
using UnityEngine;

// Arremesso de armas (clipes do pacote Human Throwing Animations).
//   F com arma na mão joga a arma no alvo travado, ou no inimigo mais à frente. Segurando F ele mira: a câmera chega
//   perto do ombro e a arma vai para onde ela aponta ao soltar (ou no clique; o botão direito desiste).
//   F de mãos vazias chama de volta tudo que foi jogado, e a arma acerta quem estiver no caminho.
//
// Parado, o arremesso usa o corpo inteiro. Andando ou no ar, só o tronco: as pernas seguem no que estavam fazendo.
// O voo é do ThrownWeapon. Cravada, a arma também pode ser pega do chão ou do corpo do inimigo, como qualquer outra.
[DefaultExecutionOrder(-53)] // depois da defesa e do agarrão, antes do PlayerCombat: o clique da mira é consumido aqui
[RequireComponent(typeof(PlayerCombat), typeof(Health))]
public class WeaponThrow : MonoBehaviour
{
    public enum Phase { None, WindUp, Aim, FollowThrough, Call, Catch }

    // Os estados existem com o mesmo nome na camada base e na UpperBody
    [Serializable]
    public class Motion
    {
        public string throwState, holdState;
        public AnimationClip clip;
        public float speed = 1.5f;
        [Tooltip("Quanto do avanço do clipe leva o personagem junto")]
        public float rootMotionScale;
        [Tooltip("Frações do clipe: onde entra, braço armado, a mão abre, e onde o corpo já está livre")]
        [Range(0f, 1f)] public float entry, ready = 0.28f, release = 0.41f, end = 0.62f;

        public float Rate => clip != null ? speed / clip.length : 2f;
        public bool IsUsable => clip != null && !string.IsNullOrEmpty(throwState);
    }

    [Header("Animações")]
    public Motion spin = new Motion();
    [Tooltip("Armas de haste (MeleeWeapon.thrownAsSpear): voam de ponta")]
    public Motion spear = new Motion();
    public string waitState, catchState;
    [Tooltip("Tempo (s) da pegada até o braço voltar para a locomoção")]
    public float catchTime = 0.35f;

    [Header("Arremesso")]
    public float speed = 27f;
    public float damage = 24f;
    public float knockback = 1.4f;
    [Tooltip("Alcance (m) da mira automática")]
    public float range = 22f;
    [Range(0f, 90f)] public float angle = 45f;
    [Tooltip("Mais rápido do que isto (m/s), ele joga sem parar de correr")]
    public float standSpeed = 1f;

    [Header("Mira")]
    public float aimSpeed = 2.6f;
    [Tooltip("Inimigo a menos destes graus do centro da tela puxa o arremesso")]
    public float aimAssist = 5f;

    [Header("Volta")]
    public float returnSpeed = 26f;
    public float returnDamage = 14f;
    [Tooltip("Tempo (s) entre uma arma e outra quando várias voltam juntas")]
    public float returnGap = 0.12f;

    private static readonly int ActionSpeedHash = Animator.StringToHash("ActionSpeed");
    private const float BufferTime = 0.25f, PromptTime = 4f;

    private PlayerCombat combat;
    private Health health;
    private ThirdPersonController controller;
    private MotionMatchingLocomotion locomotion;
    private Animator animator;
    private PlayerInputReader input;
    private ParkourController parkour;
    private PlayerDefense defense;
    private Grapple grapple;
    private TargetLock targetLock;
    private WeaponSheath sheath;
    private TimeRewind rewind;
    private Transform hand;

    private readonly List<ThrownWeapon> thrown = new List<ThrownWeapon>();
    private Motion motion;
    private MeleeWeapon held, toDraw;
    private bool wholeBody, aimed, steering;
    private float clock, bufferedUntil, catchUntil, drawUntil, promptUntil;
    private string promptText;

    public Phase Current { get; private set; }
    public bool IsAiming => Current == Phase.Aim;
    public Health Target { get; private set; }
    public IReadOnlyList<ThrownWeapon> Away => thrown;
    public Vector3 HandPosition => hand != null ? hand.position : transform.position + Vector3.up * 1.4f;
    public GameObject Owner => gameObject;

    public event Action<MeleeWeapon> Thrown;
    public event Action<MeleeWeapon> Caught;
    public event Action<Vector3> Stuck;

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
        grapple    = GetComponent<Grapple>();
        targetLock = GetComponent<TargetLock>();
        sheath     = GetComponent<WeaponSheath>();
        rewind     = FindFirstObjectByType<TimeRewind>();
        hand       = animator != null && animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.RightHand) : null;
    }

    private void OnDisable()
    {
        if (Current != Phase.None)
            Stop(0.1f);
        CombatHUD.SetPrompt(this, null);
    }

    private void Update()
    {
        // Menu aberto ou tempo voltando: o F solto ali não é um arremesso
        if (Current != Phase.None && (Rewinding || (input != null && input.Blocked)))
            Stop(0.1f);
        if (Time.deltaTime <= 0f || input == null)
            return;
        Forget();
        UpdatePrompt();
        DrawReturned();
        if (input.ThrowPressed)
            bufferedUntil = Time.time + BufferTime;

        switch (Current)
        {
            case Phase.None:
            case Phase.Call:
            case Phase.Catch:
                if (Current != Phase.None)
                    UpdateReturn();
                if (Time.time <= bufferedUntil)
                    TryStart();
                break;
            case Phase.WindUp:
                UpdateWindUp();
                break;
            case Phase.Aim:
                UpdateAim();
                break;
            case Phase.FollowThrough:
                UpdateFollowThrough();
                break;
        }
    }

    private bool Rewinding => rewind != null && rewind.IsRewinding;
    private bool Guarding => defense != null && defense.IsGuarding;
    private bool OnParkour => controller.ExternallyDriven || (parkour != null && parkour.IsActive);

    // ---- Começo ----

    private void TryStart()
    {
        if (health.IsDead || Rewinding || combat.IsStaggered)
            return;
        if (!combat.IsArmed)
        {
            bufferedUntil = -1f;
            Recall();
            return;
        }
        if (combat.IsScripted || OnParkour || (grapple != null && grapple.IsActive) || (combat.IsBusy && !combat.CanCancelAttack))
            return;
        Motion wanted = combat.Weapon.thrownAsSpear ? spear : spin;
        if (!wanted.IsUsable)
            return;
        bufferedUntil = -1f;
        motion = wanted;
        held   = combat.Weapon;
        aimed  = false;
        Target = FindTarget();
        if (combat.IsBusy && combat.BeginScripted())
            combat.EndScripted(0.05f);
        Swing(motion.entry, 0.07f);
    }

    // O arremesso a partir de um ponto do clipe: do começo, ou já com o braço armado depois da mira
    private void Swing(float from, float fade)
    {
        bool moving = !controller.IsGrounded || controller.HasMoveInput || controller.PlanarVelocity.magnitude > standSpeed;
        wholeBody = !moving || Guarding || Vector3.Angle(transform.forward, Flat(Direction())) > 70f;
        wholeBody = wholeBody && controller.IsGrounded && combat.BeginScripted(true);
        Current   = Phase.WindUp;
        clock     = from;
        if (wholeBody)
        {
            Steer(false);
            locomotion.StopUpperBody(fade);
            controller.SetActionLock(true, motion.rootMotionScale);
            animator.SetFloat(ActionSpeedHash, motion.speed);
            MotionMatchingLocomotion.Cut(animator, locomotion, Animator.StringToHash(motion.throwState), fade, from);
        }
        else
            locomotion.PlayUpperBody(motion.throwState, fade, 1f, from);
    }

    // Alguém tomou o corpo no meio: um golpe, a guarda, uma parede, uma pancada
    private bool Interrupted()
    {
        bool lost = wholeBody ? !combat.IsScripted : combat.IsBusy || OnParkour || Guarding;
        if (Current == Phase.WindUp || Current == Phase.Aim)
            lost |= combat.Weapon != held;
        if (lost)
            Stop(0.12f);
        return lost;
    }

    private void Stop(float fade)
    {
        bool whole = wholeBody, scripted = whole && combat.IsScripted;
        Current   = Phase.None;
        wholeBody = false;
        Target    = null;
        if (scripted)
            combat.EndScripted(Mathf.Max(fade, 0.15f));
        else if (!Guarding)     // a camada e o rumo do corpo já são da guarda
        {
            if (!whole)
                locomotion.StopUpperBody(fade);
            Steer(false);
        }
        steering = false;
    }

    // ---- Arremesso ----

    private void UpdateWindUp()
    {
        if (Interrupted())
            return;
        clock += Time.deltaTime * motion.Rate;
        if (clock < motion.release && Target != null && Target.IsDead)
            Target = aimed ? null : FindTarget();
        Face();
        if (!aimed && clock >= motion.ready && input.ThrowHeld)
            BeginAim();
        else if (clock >= motion.release)
            Launch();
    }

    private void Face()
    {
        Vector3 to = Flat(Direction());
        if (wholeBody)
            controller.SetFacing(to, 900f);
        else
            Steer(true, to, controller.moveSpeed);
    }

    // De frente para o alvo com as pernas livres: o mesmo passo da guarda
    private void Steer(bool on, Vector3 to = default, float limit = 0f)
    {
        if (on)
        {
            controller.GuardDirection = to;
            controller.GuardSpeed     = limit;
        }
        else if (steering)
            controller.GuardDirection = Vector3.zero;
        steering = on;
    }

    private void Launch()
    {
        MeleeWeapon weapon = held;
        Vector3 aim = AimPoint();
        combat.DropWeapon(weapon, true);
        Current = Phase.FollowThrough;
        Steer(false);

        if (!weapon.TryGetComponent(out ThrownWeapon flight))
            flight = weapon.gameObject.AddComponent<ThrownWeapon>();
        thrown.Remove(flight);
        thrown.Add(flight);
        flight.Fly(this, weapon, aim, Target);
        if (weapon.offhand != null && weapon.offhand.flatOnBack && sheath != null)
            sheath.Parked = weapon.offhand;
        ThirdPersonCamera.Kick(Flat(aim - transform.position), 0.5f);
        Thrown?.Invoke(weapon);
    }

    private void UpdateFollowThrough()
    {
        if (Interrupted())
            return;
        clock += Time.deltaTime * motion.Rate;
        bool wantsOut = wholeBody && clock >= motion.release + 0.06f
                        && (controller.HasMoveInput || input.AttackPressed || input.HeavyPressed || input.DodgePressed || input.JumpPressed || input.GuardPressed);
        if (clock >= motion.end || wantsOut)
            Stop(0.22f);
    }

    // ---- Mira ----

    private void BeginAim()
    {
        if (wholeBody)
            combat.EndScripted(0.12f);
        wholeBody = false;
        aimed     = true;
        Current   = Phase.Aim;
        locomotion.PlayUpperBody(motion.holdState, 0.12f);
    }

    private void UpdateAim()
    {
        if (Interrupted())
            return;
        if (input.HeavyPressed)
        {
            input.HeavyPressed = false;
            Stop(0.18f);
            return;
        }
        Target = targetLock != null && targetLock.IsLocked ? targetLock.Target : FindAimed();
        Steer(true, Flat(Direction()), aimSpeed);
        if (input.ThrowHeld && !input.AttackPressed)
            return;
        input.AttackPressed = false;
        Swing(motion.ready, 0.05f);
    }

    private static Camera View => Camera.main;

    private Health FindAimed()
    {
        Camera view = View;
        if (view == null)
            return null;
        Health best = null;
        float nearest = aimAssist;
        foreach (Health candidate in Health.Active)
        {
            if (candidate == health || candidate.IsDead)
                continue;
            Vector3 to = TargetLock.AimPoint(candidate) - view.transform.position;
            float off  = Vector3.Angle(view.transform.forward, to);
            // De perto o corpo ocupa mais graus da tela
            off -= Mathf.Atan2(0.45f, to.magnitude) * Mathf.Rad2Deg;
            if (off < nearest && Vector3.Distance(candidate.transform.position, transform.position) < range * 1.5f && HitPath.IsClear(transform, candidate.transform))
            {
                nearest = off;
                best    = candidate;
            }
        }
        return best;
    }

    private Health FindTarget()
    {
        if (targetLock != null && targetLock.IsLocked)
            return targetLock.Target;
        Vector3 look = View != null ? Flat(View.transform.forward) : transform.forward;
        Vector3 wish = controller.HasMoveInput ? controller.MoveDirection : transform.forward;
        Health best = null;
        float bestScore = float.MaxValue;
        foreach (Health candidate in Health.Active)
        {
            if (candidate == health || candidate.IsDead)
                continue;
            Vector3 to = candidate.transform.position - transform.position;
            float distance = to.magnitude, off = Mathf.Min(Vector3.Angle(look, Flat(to)), Vector3.Angle(wish, Flat(to)));
            if (distance > range || off > angle)
                continue;
            float score = distance / range + off / angle;
            if (score < bestScore && HitPath.IsClear(transform, candidate.transform))
            {
                bestScore = score;
                best      = candidate;
            }
        }
        return best;
    }

    private Vector3 Direction()
    {
        if (Target != null)
            return Target.transform.position - transform.position;
        return aimed && View != null ? View.transform.forward : transform.forward;
    }

    private Vector3 AimPoint()
    {
        Vector3 from = held.transform.position;
        if (Target != null)
        {
            Vector3 point = TargetLock.AimPoint(Target);
            if (Target.TryGetComponent(out CharacterController moving))
                point += Flat(moving.velocity, false) * (Vector3.Distance(from, point) / speed);
            return point;
        }
        if (!aimed || View == null)
            return from + Flat(Direction()) * 20f - Vector3.up * 0.8f;
        Transform eye = View.transform;
        float skip = Vector3.Dot(transform.position - eye.position, eye.forward) + 0.6f; // nada entre a câmera e o personagem
        Vector3 start = eye.position + eye.forward * Mathf.Max(0f, skip);
        return Physics.Raycast(start, eye.forward, out RaycastHit hit, 60f, ~0, QueryTriggerInteraction.Ignore) && hit.distance > 1f
            ? hit.point : start + eye.forward * 40f;
    }

    private static Vector3 Flat(Vector3 v, bool unit = true)
    {
        v.y = 0f;
        return unit ? v.normalized : v;
    }

    // ---- Volta ----

    public void Recall()
    {
        float delay = 0f;
        foreach (ThrownWeapon weapon in thrown)
        {
            if (weapon.IsReturning)
                continue;
            weapon.Return(delay);
            delay += returnGap;
        }
        if (delay <= 0f || combat.IsBusy || OnParkour || Guarding)
            return;
        Current = Phase.Call;
        locomotion.PlayUpperBody(waitState, 0.1f);
    }

    private void UpdateReturn()
    {
        if (Interrupted())
            return;
        if (Current == Phase.Call && !AnyReturning())
            Stop(0.2f);
        else if (Current == Phase.Catch && Time.time >= catchUntil)
            Stop(0.22f);
    }

    private bool AnyReturning()
    {
        foreach (ThrownWeapon weapon in thrown)
            if (weapon.IsReturning)
                return true;
        return false;
    }

    // Chamado pelo ThrownWeapon ao chegar à mão. A última vai para a mão; as outras, e a que chega no meio de um golpe
    // ou de uma parede, entram guardadas
    public bool Receive(ThrownWeapon weapon)
    {
        if (health.IsDead)
            return false;
        thrown.Remove(weapon);
        bool last = !AnyReturning();
        bool busy = combat.IsBusy || OnParkour || Guarding;
        bool stow = !last || busy || combat.IsArmed;
        if (sheath != null && sheath.Parked == weapon.Weapon.offhand)
            sheath.Parked = null;
        if (!weapon.Pickup.Equip(combat, stow))
            return false;
        if (last && busy && !combat.IsArmed)
        {
            toDraw    = weapon.Weapon;
            drawUntil = Time.time + 1.5f;
        }
        HitEffects.Glint(HandPosition, 1f, new Color(0.75f, 0.9f, 1f));
        if (last && !stow)
        {
            ThirdPersonCamera.Shake(0.08f);
            if (Current == Phase.Call)
            {
                Current    = Phase.Catch;
                catchUntil = Time.time + catchTime;
                locomotion.PlayUpperBody(catchState, 0.05f);
            }
        }
        Caught?.Invoke(weapon.Weapon);
        return true;
    }

    private void DrawReturned()
    {
        if (toDraw == null)
            return;
        if (combat.IsArmed || Time.time > drawUntil)
            toDraw = null;
        else if (!combat.IsBusy && !OnParkour && !Guarding)
        {
            combat.SwitchWeapon(toDraw);
            toDraw = null;
        }
    }

    // ---- Avisos dos voos ----

    public void ReportStuck(ThrownWeapon weapon, Vector3 point)
    {
        promptUntil = Time.time + PromptTime;
        promptText  = "[F] Chamar " + weapon.Weapon.DisplayName;
        Stuck?.Invoke(point);
    }

    public void ReportHit(DamageInfo info, Health target, bool returning) => combat.ReportHit(info, target, returning ? "Volta da arma" : "Arremesso");

    // Destruída com a cena, ou pega do chão com a tecla de sempre
    private void Forget()
    {
        for (int i = thrown.Count - 1; i >= 0; i--)
        {
            ThrownWeapon weapon = thrown[i];
            if (weapon != null && !weapon.Pickup.IsEquipped)
                continue;
            if (weapon != null && sheath != null && sheath.Parked == weapon.Weapon.offhand)
                sheath.Parked = null;
            thrown.RemoveAt(i);
        }
    }

    private void UpdatePrompt()
    {
        bool show = Time.time < promptUntil && thrown.Count > 0 && !combat.IsArmed && !AnyReturning();
        CombatHUD.SetPrompt(this, show ? promptText : null);
    }
}
