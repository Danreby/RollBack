using System;
using UnityEngine;

// Embalo: cresce quando os movimentos se emendam e some quando o personagem para, bate ou apanha.
// Correr sozinho enche só o começo da barra. O resto vem do parkour (parede, barra, mureta, rolamento, ladeira),
// e repetir o mesmo movimento rende menos do que variar.
// Com embalo a disparada passa do limite normal, o pulo sobe mais, a parede segura por mais tempo e o primeiro
// golpe em corrida bate mais forte (e gasta parte dele).
[DefaultExecutionOrder(-45)] // antes do ParkourController (-40) e do ThirdPersonController (0), que leem daqui
[RequireComponent(typeof(ThirdPersonController))]
public class Momentum : MonoBehaviour
{
    [Header("Ganhar")]
    [Tooltip("Até onde a disparada sozinha enche a barra")]
    [Range(0f, 1f)] public float runningLimit = 0.25f;
    [Tooltip("Quanto a disparada enche por segundo")]
    public float runningGain = 0.08f;
    [Tooltip("Quanto uma ladeira de 45 graus enche por segundo, descendo")]
    public float downhillGain = 0.55f;
    [Tooltip("Rendimento do mesmo movimento feito duas vezes seguidas")]
    [Range(0f, 1f)] public float repeatFactor = 0.4f;

    [Header("Perder")]
    [Tooltip("Tempo (s) que o embalo se mantém depois do último movimento")]
    public float holdTime = 2.2f;
    [Tooltip("Perda por segundo ainda correndo")]
    public float decay = 0.11f;
    [Tooltip("Perda por segundo devagar ou parado")]
    public float slowDecay = 0.8f;
    [Tooltip("Abaixo desta velocidade (m/s) conta como devagar")]
    public float slowSpeed = 5f;
    [Tooltip("Quanto se perde ao levar um golpe")]
    public float hitLoss = 0.5f;

    [Header("O que ele muda (com a barra cheia)")]
    [Tooltip("Velocidade (m/s) além do limite normal da disparada")]
    public float speedBonus = 3.8f;
    [Tooltip("Altura a mais no pulo (fração)")]
    public float jumpBonus = 0.25f;
    [Tooltip("Tempo a mais correndo na parede (fração)")]
    public float wallTimeBonus = 0.4f;
    [Tooltip("Dano a mais no primeiro golpe em corrida (fração)")]
    public float strikeBonus = 0.7f;
    [Tooltip("Quanto do embalo esse golpe gasta (fração)")]
    [Range(0f, 1f)] public float strikeCost = 0.5f;

    private ThirdPersonController movement;
    private ParkourController parkour;
    private PlayerCombat combat;
    private float heldUntil, recentSpeed;
    private string lastMove;

    // 0 a 1
    public float Amount { get; private set; }
    // O embalo que aparece agora: cheio na barra, mas parado, não borra a tela
    public float Shown { get; private set; }
    public float SpeedBonus => speedBonus * Amount;
    public bool IsFull => Amount > 0.985f;

    // Movimento que rendeu embalo, quanto rendeu e se foi na hora exata
    public event Action<string, float, bool> Gained;
    public event Action Filled;

    private void Awake()
    {
        movement = GetComponent<ThirdPersonController>();
        parkour  = GetComponent<ParkourController>();
        combat   = GetComponent<PlayerCombat>();
    }

    private void OnEnable()
    {
        movement.Teleported += Clear;
        if (combat != null)
        {
            combat.Hurt          += OnHurt;
            combat.PerfectDodged += OnPerfectDodge;
        }
    }

    private void OnDisable()
    {
        movement.Teleported -= Clear;
        if (combat != null)
        {
            combat.Hurt          -= OnHurt;
            combat.PerfectDodged -= OnPerfectDodge;
        }
    }

    private void OnHurt(DamageInfo info) => Lose(hitLoss);
    private void OnPerfectDodge() => Gain("Esquiva perfeita", 0.2f);

    public void Clear()
    {
        Amount    = Shown = recentSpeed = 0f;
        lastMove  = null;
        heldUntil = -1f;
    }

    public void Gain(string move, float amount, bool perfect = false)
    {
        if (!isActiveAndEnabled || amount <= 0f)
            return;
        if (move == lastMove && !perfect)
            amount *= repeatFactor;
        lastMove  = move;
        heldUntil = Time.time + holdTime;
        bool full = IsFull;
        Amount    = Mathf.Clamp01(Amount + amount);
        Gained?.Invoke(move, amount, perfect);
        if (!full && IsFull)
            Filled?.Invoke();
    }

    // Aos poucos, sem contar como movimento (correr, descer uma ladeira, a parede enquanto dura)
    public void Build(float perSecond, float limit = 1f)
    {
        if (!isActiveAndEnabled || Amount >= limit)
            return;
        Amount    = Mathf.Min(limit, Amount + perSecond * Time.deltaTime);
        heldUntil = Mathf.Max(heldUntil, Time.time + 0.3f);
    }

    public void Lose(float amount) => Amount = Mathf.Max(0f, Amount - amount);

    // Força do golpe que sai agora (0 a 1), gastando parte do embalo. Só vale vindo em velocidade
    public float Strike()
    {
        if (!isActiveAndEnabled || recentSpeed < movement.moveSpeed + 1f)
            return 0f;
        float strike = Amount;
        Amount *= 1f - strikeCost;
        return strike;
    }

    private void Update()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f)
            return;
        bool driven = parkour != null && parkour.IsActive;
        float speed = movement.IsActionLocked ? movement.PlanarVelocity.magnitude : movement.SeenVelocity.magnitude;
        recentSpeed = speed > recentSpeed ? speed : Mathf.Lerp(recentSpeed, speed, 1f - Mathf.Exp(-9f * dt));

        if (!driven && movement.InFreeLocomotion && movement.IsSprinting && speed > movement.sprintSpeed * 0.9f)
        {
            if (movement.Slope > 0.08f)
                Build(downhillGain * movement.Slope);
            else
                Build(runningGain, runningLimit);
        }

        if (Time.time > heldUntil)
        {
            bool busy = combat != null && combat.IsBusy;
            // Pendurado ou no meio de um salto o corpo está parado, mas o movimento não acabou
            float loss = driven && parkour.IsCommitted ? decay * 0.5f : busy ? slowDecay * 0.35f : speed < slowSpeed ? slowDecay
                       : speed < movement.moveSpeed + 1f ? decay * 2.5f : decay;
            float floor = movement.IsSprinting && speed > movement.sprintSpeed * 0.9f ? Mathf.Min(Amount, runningLimit) : 0f;
            Amount = Mathf.Max(floor, Amount - loss * dt);
            if (Amount <= 0f)
                lastMove = null;
        }
        float visible = Amount * Mathf.InverseLerp(movement.moveSpeed, movement.sprintTopSpeed, recentSpeed);
        Shown = Mathf.Lerp(Shown, visible, 1f - Mathf.Exp(-5f * dt));
    }
}
