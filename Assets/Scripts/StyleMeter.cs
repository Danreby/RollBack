using System;
using System.Collections.Generic;
using UnityEngine;

// Medidor de estilo, de D a SSS, e os pontos da arena.
// Variar rende: golpe novo, outra arma, no ar, direcional, carregado, pisão, esquiva perfeita. Repetir o mesmo
// rende cada vez menos. A nota cai com o tempo (mais rápido nas altas) e levar dano derruba duas.
// Outros sistemas somam com StyleMeter.Award("Aparo", 25f), ou Add no componente.
[RequireComponent(typeof(PlayerCombat))]
public class StyleMeter : MonoBehaviour
{
    public static readonly string[] Letters = { "D", "C", "B", "A", "S", "SS", "SSS" };

    [Tooltip("Pontos para subir cada nota")]
    public float rankSize = 100f;
    [Tooltip("Pontos perdidos por segundo: x na nota D, y a mais por nota")]
    public Vector2 decay = new Vector2(9f, 6f);
    [Tooltip("Sem fazer nada por este tempo (s) a nota cai mais rápido")]
    public float idleTime = 2f;
    public float idleDecay = 2.5f;
    [Tooltip("Notas perdidas ao levar um golpe")]
    public int ranksLostWhenHit = 2;
    [Tooltip("Quantas ações recentes contam como repetição")]
    [Range(1, 16)] public int memory = 8;
    [Tooltip("Quanto cada repetição recente tira do rendimento")]
    public float repeatPenalty = 0.8f;
    [Tooltip("Multiplicador dos pontos da arena em cada nota")]
    public float[] scoreMultipliers = { 1f, 1.25f, 1.5f, 2f, 2.5f, 3f, 4f };
    [Tooltip("Pontos da arena por inimigo derrotado (antes do multiplicador)")]
    public int killScore = 100;

    [Header("Último inimigo da onda")]
    [Tooltip("Câmera lenta: duração (s, tempo real) e escala do tempo")]
    public Vector2 finalBlow = new Vector2(0.7f, 0.22f);

    // Ação somada: nome e quanto rendeu (0 a 1 do valor cheio)
    public event Action<string, float> ActionScored;
    public event Action<int, bool> RankChanged;
    public event Action FinalBlow;

    public float Value { get; private set; }
    public int Rank { get; private set; }
    public string Letter => Letters[Rank];
    // Quanto falta para a próxima nota (0 a 1)
    public float Progress => Mathf.Clamp01(Value / rankSize - Rank);
    public bool IsActive => Value > 1f;
    public float Multiplier => scoreMultipliers[Mathf.Min(Rank, scoreMultipliers.Length - 1)];
    // Pontos da partida na arena
    public int Score { get; private set; }

    // O do player em cena (nulo se não houver)
    public static StyleMeter Active => instance;

    private static StyleMeter instance;
    private PlayerCombat combat;
    private ParkourController parkour;
    private ArenaDirector arena;
    private readonly List<string> recent = new List<string>();
    private float lastActionTime = -999f;

    public static void Award(string action, float points)
    {
        if (instance != null)
            instance.Add(action, points);
    }

    private void Awake()
    {
        combat = GetComponent<PlayerCombat>();
        parkour = GetComponent<ParkourController>();
        arena  = FindFirstObjectByType<ArenaDirector>();
    }

    private void OnEnable()
    {
        instance = this;
        combat.HitLanded     += OnHit;
        combat.EnemyStepped  += OnStep;
        combat.PerfectDodged += OnPerfectDodge;
        combat.Hurt          += OnHurt;
        if (parkour != null)
        {
            parkour.WallJumped += OnWallJump;
            parkour.Vaulted    += OnVault;
            parkour.Rolled     += OnRoll;
            parkour.Leaped     += OnLeap;
        }
        if (arena != null)
            arena.WaveStarted += OnWave;
    }

    private void OnDisable()
    {
        if (instance == this)
            instance = null;
        combat.HitLanded     -= OnHit;
        combat.EnemyStepped  -= OnStep;
        combat.PerfectDodged -= OnPerfectDodge;
        combat.Hurt          -= OnHurt;
        if (parkour != null)
        {
            parkour.WallJumped -= OnWallJump;
            parkour.Vaulted    -= OnVault;
            parkour.Rolled     -= OnRoll;
            parkour.Leaped     -= OnLeap;
        }
        if (arena != null)
            arena.WaveStarted -= OnWave;
    }

    private void Update()
    {
        // Tempo do jogo: a pausa do impacto, o menu e o retrocesso não gastam a nota
        float rate = decay.x + decay.y * Rank;
        if (Time.time - lastActionTime > idleTime)
            rate *= idleDecay;
        SetValue(Value - rate * Time.deltaTime);
    }

    // Soma uma ação. O mesmo nome repetido há pouco rende menos.
    public void Add(string action, float points)
    {
        if (string.IsNullOrEmpty(action) || points <= 0f)
            return;
        int repeats = 0;
        foreach (string old in recent)
            if (old == action) repeats++;
        recent.Add(action);
        if (recent.Count > memory)
            recent.RemoveAt(0);

        float yield = 1f / (1f + repeats * repeatPenalty);
        lastActionTime = Time.time;
        SetValue(Value + points * yield);
        ActionScored?.Invoke(action, yield);
    }

    public void ResetStyle()
    {
        recent.Clear();
        SetValue(0f);
    }

    private void SetValue(float value)
    {
        Value = Mathf.Clamp(value, 0f, rankSize * Letters.Length - 0.01f);
        int rank = Mathf.Clamp(Mathf.FloorToInt(Value / rankSize), 0, Letters.Length - 1);
        if (rank == Rank)
            return;
        bool up = rank > Rank;
        Rank = rank;
        RankChanged?.Invoke(rank, up);
    }

    private void OnHit(DamageInfo info, Health target)
    {
        float points = 9f + Mathf.Min(info.amount, 45f) * 0.55f;
        if (info.airborneHit)
            points *= 1.3f;
        if (combat.IsVariant)
            points *= 1.4f;
        else if (info.reaction == HitReaction.Launch || info.reaction == HitReaction.Slam || info.reaction == HitReaction.Knockback)
            points *= 1.25f;

        // Pontos com a nota de antes do golpe: quem mantém o estilo alto é quem ganha
        bool running = arena != null && arena.IsRunning;
        if (running)
            Score += Mathf.RoundToInt((info.amount + (target.IsDead ? killScore : 0)) * Multiplier);
        // Trocar de arma conta como ação diferente mesmo com o golpe de mesmo nome
        string action = string.IsNullOrEmpty(combat.MoveLabel) ? "Golpe" : combat.MoveLabel;
        Add(action, points * (UsedWithOtherWeapon(action) ? 1.3f : 1f));

        if (running && target.IsDead && arena.State == ArenaDirector.Phase.Fighting && arena.Remaining == 0)
        {
            HitStop.RequestSlowMotion(finalBlow.x, finalBlow.y, 0.45f);
            ThirdPersonCamera.Punch(6f);
            ThirdPersonCamera.Frame(transform, target.transform, finalBlow.x);
            FinalBlow?.Invoke();
        }
    }

    private WeaponMoveset lastMoveset;

    private bool UsedWithOtherWeapon(string action)
    {
        bool changed = lastMoveset != null && lastMoveset != combat.CurrentMoveset;
        lastMoveset = combat.CurrentMoveset;
        if (changed)
            recent.Remove(action);
        return changed;
    }

    private void OnStep(Health foe) => Add("Pisão", 14f);
    private void OnPerfectDodge() => Add("Esquiva perfeita", 40f);

    // Parkour no meio da luta segura a nota. Fora dela não rende: correr pelo mapa não é combate
    private void OnWallJump() => Flow("Salto da parede", 12f);
    private void OnVault() => Flow("Transposição", 10f);
    private void OnRoll() => Flow("Rolamento", 8f);
    private void OnLeap(float charge) => Flow("Salto alto", 8f);

    private void Flow(string action, float points)
    {
        if (IsActive)
            Add(action, points);
    }

    private void OnHurt(DamageInfo info)
    {
        if (Value > 0f)
            SetValue(Rank >= ranksLostWhenHit ? (Rank - ranksLostWhenHit + 0.5f) * rankSize : 0f);
    }

    private void OnWave(int wave)
    {
        if (wave > 1)
            return;
        Score = 0;
        ResetStyle();
    }
}
