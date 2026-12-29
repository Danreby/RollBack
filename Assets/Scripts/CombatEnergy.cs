using System;
using UnityEngine;

// Energia de combate do player (0 a 100). Uma barra só, com regras que dá para ver:
//   gasta: bloquear um golpe (proporcional ao dano; azul custa mais), golpe pesado e escalar;
//   ganha: golpe leve que acerta, aparo, esquiva perfeita, troca de arma no meio da luta;
//   sozinha: volta devagar depois de um instante sem gastar.
// Zerou bloqueando: a guarda quebra (PlayerDefense). Golpe pesado sem energia sai mais fraco, nunca trava.
[RequireComponent(typeof(PlayerCombat), typeof(Health))]
public class CombatEnergy : MonoBehaviour
{
    public float max = 100f;

    [Header("Gasto")]
    [Tooltip("Cada golpe da sequência pesada")]
    public float heavyCost = 10f;
    [Tooltip("Dano do golpe pesado dado sem energia")]
    [Range(0f, 1f)] public float tiredDamage = 0.6f;

    [Header("Ganho")]
    [Tooltip("Cada golpe leve que acerta")]
    public float lightHitGain = 4f;
    [Tooltip("Esquiva perfeita")]
    public float perfectDodgeGain = 25f;
    [Tooltip("Troca de arma durante a luta")]
    public float weaponSwitchGain = 6f;
    [Tooltip("Espera (s) para a troca de arma render de novo")]
    public float weaponSwitchCooldown = 4f;

    [Header("Volta sozinha")]
    [Tooltip("Espera (s) sem gastar")]
    public float regenDelay = 1.2f;
    [Tooltip("Por segundo")]
    public float regen = 14f;
    [Tooltip("Mínimo com que volta depois do retrocesso do tempo")]
    public float afterRewind = 40f;

    private PlayerCombat combat;
    private Health health;
    private TimeRewind rewind;
    private PlayerDefense defense;
    private float regenAt;
    private float switchReadyAt;

    public float Current { get; private set; }
    public float Normalized => max > 0f ? Current / max : 0f;
    // Último gasto que não coube (a barra pisca em vermelho)
    public float LastDeniedTime { get; private set; } = -99f;
    // O golpe pesado em andamento saiu sem energia
    public bool Tired { get; private set; }

    public event Action Emptied;

    private void Awake()
    {
        combat  = GetComponent<PlayerCombat>();
        health  = GetComponent<Health>();
        defense = GetComponent<PlayerDefense>();
        rewind  = FindFirstObjectByType<TimeRewind>();
        Current = max;
    }

    private void OnEnable()
    {
        combat.AttackStarted += OnAttackStarted;
        combat.HitLanded     += OnHitLanded;
        combat.PerfectDodged += OnPerfectDodged;
        combat.WeaponChanged += OnWeaponChanged;
        health.Revived       += Refill;
        if (rewind != null)
            rewind.Ended += OnRewound;
    }

    private void OnDisable()
    {
        combat.AttackStarted -= OnAttackStarted;
        combat.HitLanded     -= OnHitLanded;
        combat.PerfectDodged -= OnPerfectDodged;
        combat.WeaponChanged -= OnWeaponChanged;
        health.Revived       -= Refill;
        if (rewind != null)
            rewind.Ended -= OnRewound;
    }

    private void Update()
    {
        if (Time.time >= regenAt && !health.IsDead)
            Current = Mathf.Min(max, Current + regen * Time.deltaTime);
    }

    // Gasta. Se não couber, a barra vai a zero e devolve false
    public bool Spend(float amount)
    {
        regenAt = Time.time + regenDelay;
        if (Current >= amount)
        {
            Current -= amount;
            return true;
        }
        Current        = 0f;
        LastDeniedTime = Time.unscaledTime;
        Emptied?.Invoke();
        return false;
    }

    // Pendurado na parede: não gasta, mas também não volta
    public void HoldBreath() => regenAt = Mathf.Max(regenAt, Time.time + 0.3f);

    public void Gain(float amount)
    {
        Current = Mathf.Min(max, Current + amount);
    }

    public void Set(float value)
    {
        Current = Mathf.Clamp(value, 0f, max);
    }

    private void Refill() => Current = max;

    private void OnRewound()
    {
        Current = Mathf.Max(Current, afterRewind);
        regenAt = Time.time;
    }

    private void OnAttackStarted(AttackData attack, int index)
    {
        WeaponMoveset set = combat.CurrentMoveset;
        bool pays = set != null && ((set.heavyCombo != null && Array.IndexOf(set.heavyCombo, attack) >= 0)
                                    || (attack == set.charged && PlayerDefense.IsUsable(attack)))
                    && !(defense != null && defense.StartingCounter); // o contra-ataque é prêmio: não gasta
        Tired = pays && !Spend(heavyCost);
    }

    private void OnHitLanded(DamageInfo info, Health target)
    {
        if (!info.heavy)
            Gain(lightHitGain);
    }

    private void OnPerfectDodged() => Gain(perfectDodgeGain);

    private void OnWeaponChanged(MeleeWeapon weapon)
    {
        if (!combat.InCombat || Time.time < switchReadyAt)
            return;
        switchReadyAt = Time.time + weaponSwitchCooldown;
        Gain(weaponSwitchGain);
    }
}
