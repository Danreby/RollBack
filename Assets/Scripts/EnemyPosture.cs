using System.Collections.Generic;
using UnityEngine;

// Postura do inimigo: cada golpe gasta um pouco e cada aparo gasta muito. Vazia, ele fica cambaleando,
// sem armadura e aberto à finalização (Finisher). Volta sozinha depois de um tempo sem apanhar.
[RequireComponent(typeof(Health), typeof(TrainingDummy))]
public class EnemyPosture : MonoBehaviour
{
    public float maxPosture = 60f;
    [Tooltip("Quanto do dano de um golpe leve sai também da postura")]
    public float lightScale = 0.5f;
    public float heavyScale = 1f;
    [Tooltip("Espera (s) sem apanhar para começar a voltar")]
    public float recoverDelay = 3f;
    [Tooltip("Tempo (s) para encher de zero a cheia")]
    public float recoverTime = 3f;
    [Tooltip("Tempo (s) cambaleando quando quebra")]
    public float breakTime = 3.2f;

    public static readonly List<EnemyPosture> All = new List<EnemyPosture>();

    private Health health;
    private TrainingDummy dummy;
    private SparringAI ai;
    private bool pendingBreak;
    private float brokenUntil;
    private float recoverAt;

    public Health Health => health;
    public TrainingDummy Dummy => dummy;
    public float Current { get; private set; }
    public float Normalized => maxPosture > 0f ? Current / maxPosture : 1f;
    public bool IsBroken { get; private set; }
    // Quebrado, de pé e livre: dá para finalizar
    public bool CanBeFinished => IsBroken && !health.IsDead && dummy.IsStanding && !dummy.Held && isActiveAndEnabled;

    private void Awake()
    {
        health  = GetComponent<Health>();
        dummy   = GetComponent<TrainingDummy>();
        ai      = GetComponent<SparringAI>();
        Current = maxPosture;
    }

    private void OnEnable()
    {
        All.Add(this);
        health.Damaged += OnDamaged;
        health.Revived += Refill;
    }

    private void OnDisable()
    {
        All.Remove(this);
        health.Damaged -= OnDamaged;
        health.Revived -= Refill;
    }

    public void Configure(float posture)
    {
        maxPosture = Mathf.Max(1f, posture);
        Refill();
    }

    private void OnDamaged(DamageInfo info)
    {
        float loss = info.postureDamage > 0f ? info.postureDamage : info.amount * (info.heavy ? heavyScale : lightScale);
        Damage(loss);
    }

    public void Damage(float amount)
    {
        if (IsBroken || health.IsDead)
            return;
        recoverAt = Time.time + recoverDelay;
        Current   = Mathf.Max(0f, Current - amount);
        // No ar ou caído a quebra espera: ele levanta já cambaleando
        pendingBreak = Current <= 0f;
        if (pendingBreak && dummy.IsStanding)
            Break();
    }

    private void Break()
    {
        pendingBreak = false;
        IsBroken     = true;
        brokenUntil  = Time.time + breakTime;
        if (ai != null)
            ai.Interrupt(breakTime);
        dummy.Open(breakTime, dummy.stunnedState, dummy.parriedState, 0.85f);
        DefenseEffects.PostureBreak(transform.position + Vector3.up * (dummy.headHeight * 0.62f));
    }

    // A finalização acabou sem matar (Bruto): recomeça de postura cheia
    public void Restore()
    {
        dummy.CloseOpening();
        Refill();
    }

    private void Refill()
    {
        IsBroken     = false;
        pendingBreak = false;
        Current      = maxPosture;
    }

    private void Update()
    {
        if (health.IsDead)
        {
            IsBroken = pendingBreak = false;
            return;
        }
        if (pendingBreak && dummy.IsStanding)
            Break();
        if (IsBroken)
        {
            // Lançado enquanto cambaleava: a contagem segue; preso na finalização, espera ela terminar
            if (Time.time >= brokenUntil && !dummy.Held)
                Refill();
            return;
        }
        if (!pendingBreak && Time.time >= recoverAt)
            Current = Mathf.Min(maxPosture, Current + maxPosture / Mathf.Max(0.1f, recoverTime) * Time.deltaTime);
    }
}
