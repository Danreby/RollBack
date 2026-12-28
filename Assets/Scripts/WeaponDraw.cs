using System.Collections.Generic;
using UnityEngine;

// Sacar, guardar e a postura de luta parado, tudo na camada UpperBody (as pernas seguem na locomoção).
//
// Sacar e guardar: ao trocar de arma, o braço leva a arma da mão às costas (Sheath) e tira a nova de lá
// (Unsheath). A arma muda de lugar no quadro em que a mão chega atrás do ombro. O PlayerCombat já considera
// a arma nova na mão desde o começo, então a troca nunca atrasa um golpe: atacar, esquivar, apanhar,
// escalar ou voltar no tempo corta a animação e a arma vai direto para a mão. A última arma guardada fica à
// vista nas costas; as outras somem, como antes.
//
// Postura: parado em luta, o tronco assume a pose da arma (WeaponMoveset): à espera, alerta quando um
// inimigo perto arma um golpe, e cansado com a vida baixa. Andar ou agir devolve o corpo à locomoção.
//
// A camada é uma só e outros também a usam (guarda, tranco): se um estado que não é daqui estiver
// tocando nela, este script larga a camada e espera ela ficar livre.
[DefaultExecutionOrder(89)] // depois da arma do parkour (WeaponSheath, 88), antes do rastro (MeleeWeapon, 90)
public class WeaponDraw : MonoBehaviour
{
    [Header("Sacar e guardar")]
    public string sheathState = "WeaponSheath";
    public string unsheathState = "WeaponUnsheath";
    public AnimationClip sheathClip;
    public AnimationClip unsheathClip;
    [Tooltip("Velocidade dos dois estados (a mesma do Animator)")]
    public float speed = 1.7f;
    [Tooltip("Fração do clipe de guardar em que a mão solta a arma nas costas")]
    [Range(0f, 1f)] public float putTime = 0.42f;
    [Tooltip("Fração do clipe de sacar em que a mão fecha no cabo")]
    [Range(0f, 1f)] public float grabTime = 0.28f;
    [Tooltip("Fração do clipe de sacar em que o braço já pode voltar para a locomoção")]
    [Range(0f, 1f)] public float drawnTime = 0.62f;
    [Tooltip("Altura (m) mínima da ponta da arma nas costas: agachado, ela escorrega para cima em vez de furar o chão")]
    public float tipClearance = 0.3f;
    [Tooltip("O máximo (m) que ela escorrega")]
    public float maxTipLift = 0.45f;
    [Tooltip("Tempo (s) da arma entre a mão e as costas")]
    public float moveTime = 0.12f;
    [Tooltip("Tempo (s) quando a animação é interrompida por um golpe, dano ou esquiva")]
    public float snapTime = 0.05f;

    [Header("Parado em luta")]
    [Tooltip("Abaixo desta velocidade (m/s) conta como parado")]
    public float stillSpeed = 0.4f;
    [Tooltip("Tempo (s) parado antes de assumir a postura")]
    public float settleTime = 0.15f;
    [Range(0f, 1f)] public float stanceWeight = 0.9f;
    [Tooltip("Vida (0 a 1) abaixo da qual fica cansado")]
    [Range(0f, 1f)] public float tiredHealth = 0.3f;
    [Tooltip("Pose do tronco no ar, armado e em luta (estado da camada UpperBody)")]
    public string airState = "Stance-Aerial";
    [Tooltip("Depois de um golpe no ar, a volta à pose")]
    public string airRecoverState = "Stance-AerialRec";
    public AnimationClip airRecoverClip;
    [Tooltip("Tempo (s) no ar antes de assumir a pose")]
    public float airDelay = 0.12f;
    [Tooltip("Um inimigo armando o golpe a menos disto (m) deixa em alerta")]
    public float alertDistance = 7f;

    private enum Move { None, Sheath, Unsheath }

    private PlayerCombat combat;
    private ThirdPersonController controller;
    private MotionMatchingLocomotion locomotion;
    private ParkourController parkour;
    private TimeRewind rewind;
    private WeaponSheath sheath;
    private Health health;
    private Animator animator;
    private Transform chest;
    private Quaternion chestToTorso;
    private int layer = -1;

    private readonly HashSet<MeleeWeapon> known = new HashSet<MeleeWeapon>();
    private MeleeWeapon held;       // a que o PlayerCombat diz estar na mão
    private MeleeWeapon stowed;     // a que aparece nas costas
    private float heldBack;         // 0 na mão, 1 nas costas
    private float heldSide = 1f;
    private float stowedBack = 1f;
    private float stowedSide = 1f;  // ombro: 1 direito, -1 esquerdo (o direito é o da arma da mão no parkour)
    private float blendTime;
    private Move move;
    private float moveClock;

    private string playing;         // estado desta classe na camada (null = nenhum)
    private int playingHash;
    private int playedFrame;
    private float stillSince;
    private float airSince;
    private float lastAirAttack = -10f;

    // 1 com a arma na mão, 0 com ela nas costas
    public float HandWeight => 1f - heldBack;
    public bool IsMoving => move != Move.None;
    public MeleeWeapon Stowed => stowed;
    // Postura tocando agora (null = nenhuma)
    public string Stance => move == Move.None ? playing : null;

    private void Awake()
    {
        combat     = GetComponent<PlayerCombat>();
        controller = GetComponent<ThirdPersonController>();
        locomotion = GetComponent<MotionMatchingLocomotion>();
        parkour    = GetComponent<ParkourController>();
        rewind     = GetComponent<TimeRewind>();
        sheath     = GetComponent<WeaponSheath>();
        health     = GetComponent<Health>();
        animator   = GetComponent<Animator>();
        chest = animator.GetBoneTransform(HumanBodyBones.UpperChest);
        if (chest == null)
            chest = animator.GetBoneTransform(HumanBodyBones.Chest);
        if (combat == null || controller == null || locomotion == null || sheath == null || chest == null)
        {
            enabled = false;
            return;
        }
        chestToTorso = Quaternion.Inverse(chest.rotation) * transform.rotation;
        layer        = animator.GetLayerIndex(locomotion.upperBodyLayer);
    }

    private void OnEnable()
    {
        combat.WeaponChanged  += OnWeaponChanged;
        combat.ArsenalChanged += OnArsenalChanged;
        combat.AttackStarted  += OnAttackStarted;
        combat.DodgeStarted   += Interrupt;
        combat.Hurt           += OnHurt;
        held = combat.Weapon;
        OnArsenalChanged();
    }

    private void OnDisable()
    {
        if (combat == null)
            return;
        combat.WeaponChanged  -= OnWeaponChanged;
        combat.ArsenalChanged -= OnArsenalChanged;
        combat.AttackStarted  -= OnAttackStarted;
        combat.DodgeStarted   -= Interrupt;
        combat.Hurt           -= OnHurt;
    }

    private void OnAttackStarted(AttackData attack, int index) => Interrupt();
    private void OnHurt(DamageInfo info) => Interrupt();

    // ---- Troca de arma ----

    private void OnWeaponChanged(MeleeWeapon next)
    {
        MeleeWeapon previous = held;
        bool pickedUp = next != null && !known.Contains(next); // vem voando do chão para a mão
        bool animate  = CanAnimate && !pickedUp;

        // A da mão vai para as costas; a que estava lá some, a não ser que seja a que vai ser sacada
        if (stowed != null && stowed != next && stowed != previous)
            Show(stowed, false);
        float nextBack = next != null && stowed == next ? stowedBack : 1f;
        float previousBack = heldBack;
        heldSide = next != null && stowed == next ? stowedSide : 1f;
        held   = next;
        stowed = previous != null && previous != next ? previous : stowed == next ? null : stowed;
        if (stowed != null)
            Show(stowed, true);
        if (stowed == previous && previous != null)
        {
            stowedBack = previousBack;
            stowedSide = 1f;
        }

        blendTime = moveTime;
        if (animate && previous != null && previousBack < 0.5f)
        {
            heldBack = next != null ? nextBack : 0f;
            Begin(Move.Sheath);
        }
        else if (animate && next != null)
        {
            heldBack = nextBack;
            Begin(Move.Unsheath);
        }
        else
        {
            heldBack = 0f;
            move     = Move.None;
        }
    }

    private void OnArsenalChanged()
    {
        known.Clear();
        bool stillOwned = false;
        foreach (MeleeWeapon w in combat.Arsenal)
        {
            known.Add(w);
            stillOwned |= w == stowed;
        }
        if (!stillOwned)
            stowed = null; // largada: quem a mostra agora é o WeaponPickup
    }

    private bool CanAnimate => isActiveAndEnabled && layer >= 0 && !combat.IsBusy && controller.InFreeLocomotion
                               && (parkour == null || !parkour.IsActive) && (rewind == null || !rewind.IsRewinding) && !ForeignLayer();

    private void Begin(Move next)
    {
        move      = next;
        moveClock = next == Move.Sheath || heldBack >= 0.5f ? 0f : grabTime;
        PlayLayer(next == Move.Sheath ? sheathState : unsheathState, 0.08f, 1f);
    }

    // Corta a animação: a arma da mão vai para a mão e a outra para as costas em snapTime
    private void Interrupt()
    {
        if (move != Move.None)
            blendTime = snapTime;
        move = Move.None;
        StopLayer(0.08f);
        stillSince = Time.time;
    }

    private static float Length(AnimationClip clip) => clip != null ? clip.length : 1f;

    private void UpdateMove(float dt)
    {
        if (move == Move.None)
            return;
        if (!CanAnimate)
        {
            Interrupt();
            return;
        }
        moveClock += dt * speed / Length(move == Move.Sheath ? sheathClip : unsheathClip);
        if (move == Move.Sheath && moveClock >= putTime + (held != null ? 0.06f : 0.2f))
        {
            if (held != null)
                Begin(Move.Unsheath);
            else
                Finish();
        }
        else if (move == Move.Unsheath && moveClock >= drawnTime)
            Finish();
    }

    private void Finish()
    {
        move       = Move.None;
        stillSince = Time.time;
        StopLayer(0.22f);
    }

    // ---- Camada do tronco ----

    private void PlayLayer(string state, float fade, float weight)
    {
        locomotion.PlayUpperBody(state, fade, weight);
        playing     = state;
        playingHash = Animator.StringToHash(state);
        playedFrame = Time.frameCount;
    }

    private void StopLayer(float fade)
    {
        if (playing != null && !ForeignLayer())
            locomotion.StopUpperBody(fade);
        playing = null;
    }

    // Outra parte do jogo (guarda, tranco) está usando a camada
    private bool ForeignLayer()
    {
        if (layer < 0)
            return true;
        if (locomotion.UpperBodyWeight <= 0.01f || Time.frameCount - playedFrame < 2)
            return false;
        int state = animator.IsInTransition(layer) ? animator.GetNextAnimatorStateInfo(layer).shortNameHash
                                                   : animator.GetCurrentAnimatorStateInfo(layer).shortNameHash;
        return state != playingHash;
    }

    // ---- Postura ----

    private void UpdateStance()
    {
        if (move != Move.None)
            return;
        if (ForeignLayer())
        {
            playing    = null;
            stillSince = Time.time;
            return;
        }
        Vector3 velocity = controller.Controller.velocity;
        velocity.y = 0f;
        bool still = controller.InFreeLocomotion && !combat.IsBusy && combat.InCombat && !controller.HasMoveInput
                     && velocity.sqrMagnitude < stillSpeed * stillSpeed && (parkour == null || !parkour.IsActive)
                     && (rewind == null || !rewind.IsRewinding);
        if (controller.IsGrounded)
            airSince = Time.time;
        else if (combat.IsAttacking)
            lastAirAttack = Time.time;
        bool floating = !controller.IsGrounded && held != null && !combat.IsBusy && combat.InCombat
                        && (parkour == null || !parkour.IsActive) && (rewind == null || !rewind.IsRewinding);
        if (!still)
        {
            stillSince = Time.time;
            if (!floating || string.IsNullOrEmpty(airState))
                StopLayer(0.15f);
            else if (Time.time - airSince >= airDelay)
            {
                bool recovering = airRecoverClip != null && Time.time - lastAirAttack < airRecoverClip.length;
                string pose = recovering ? airRecoverState : airState;
                if (playing != pose)
                    PlayLayer(pose, recovering ? 0.12f : 0.2f, stanceWeight);
            }
            return;
        }
        if (Time.time - stillSince < settleTime)
            return;
        string wanted = StanceState();
        if (string.IsNullOrEmpty(wanted))
            StopLayer(0.25f);
        else if (wanted != playing)
            PlayLayer(wanted, playing == null ? 0.3f : 0.18f, stanceWeight);
    }

    private string StanceState()
    {
        WeaponMoveset set = combat.CurrentMoveset;
        if (set == null)
            return null;
        if (health != null && !string.IsNullOrEmpty(set.tiredState) && health.Current < health.maxHealth * tiredHealth)
            return set.tiredState;
        if (!string.IsNullOrEmpty(set.alertState) && Threatened())
            return set.alertState;
        return set.combatIdleState;
    }

    private bool Threatened()
    {
        for (int i = 0; i < SparringAI.All.Count; i++)
        {
            SparringAI enemy = SparringAI.All[i];
            if ((enemy.IsTelegraphing || enemy.IsAttacking)
                && (enemy.transform.position - transform.position).sqrMagnitude < alertDistance * alertDistance)
                return true;
        }
        return false;
    }

    // ---- Loop ----

    private void Update()
    {
        UpdateMove(Time.deltaTime);
        UpdateStance();
    }

    private void LateUpdate()
    {
        bool heldInHand   = move == Move.None || (move == Move.Unsheath && moveClock >= grabTime);
        bool stowedInHand = move == Move.Sheath && moveClock < putTime;
        float step = Time.deltaTime / Mathf.Max(0.01f, blendTime);
        heldBack   = Mathf.MoveTowards(heldBack, held == null || heldInHand ? 0f : 1f, step);
        stowedBack = Mathf.MoveTowards(stowedBack, stowedInHand ? 0f : 1f, step);
        heldSide   = Mathf.MoveTowards(heldSide, 1f, 6f * Time.deltaTime);
        stowedSide = Mathf.MoveTowards(stowedSide, held != null ? -1f : 1f, stowedBack >= 1f ? 6f * Time.deltaTime : 0f);

        Quaternion torso = chest.rotation * chestToTorso;
        if (held != null && heldBack > 0f)
            Place(held, torso, heldSide, heldBack);
        if (stowed != null && stowedBack > 0f)
            Place(stowed, torso, stowedSide, stowedBack);
    }

    private void Place(MeleeWeapon weapon, Quaternion torso, float side, float back)
    {
        back = Mathf.SmoothStep(0f, 1f, back);
        PlaceOne(weapon, torso, side, back);
        if (weapon.offhand != null && weapon.offhand != weapon)
            PlaceOne(weapon.offhand, torso, -side, back);
    }

    // O mesmo lugar nas costas que o WeaponSheath usa no parkour
    private void PlaceOne(MeleeWeapon weapon, Quaternion torso, float side, float back)
    {
        Vector3 blade = sheath.bladeDirection;
        Vector3 grip  = sheath.gripOffset;
        blade.x *= side;
        grip.x  *= side;
        Quaternion local    = Quaternion.LookRotation(weapon.gripAxis, Vector3.right);
        Quaternion rotation = Quaternion.LookRotation(torso * blade, torso * Vector3.back) * Quaternion.Inverse(local);
        Transform t = weapon.transform;
        Vector3 handPosition    = t.position;
        Quaternion handRotation = t.rotation;
        t.rotation = rotation;
        Vector3 position = chest.position + torso * grip - (t.TransformPoint(weapon.mainHandGrip) - handPosition);
        Vector3 tip = position + (weapon.TipWorld - handPosition);
        Vector3 up  = (weapon.BaseWorld - weapon.TipWorld).normalized;
        float low   = transform.position.y + tipClearance - tip.y;
        if (low > 0f && up.y > 0f)
            position += up * Mathf.Min(low / Mathf.Max(up.y, 0.35f), maxTipLift);
        t.SetPositionAndRotation(Vector3.Lerp(handPosition, position, back), Quaternion.Slerp(handRotation, rotation, back));
    }

    private static void Show(MeleeWeapon weapon, bool visible)
    {
        if (weapon.TryGetComponent(out WeaponPickup pickup))
            pickup.SetHolstered(!visible);
    }
}
