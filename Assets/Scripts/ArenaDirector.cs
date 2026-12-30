using System;
using System.Collections.Generic;
using UnityEngine;
using Random = UnityEngine.Random;

// Um tipo de inimigo da arena. Todos usam o mesmo prefab; aqui fica o que muda.
[Serializable]
public class EnemyProfile
{
    public string name = "Comum";
    [Tooltip("Quanto ocupa do orçamento da onda")]
    public int cost = 1;
    public int firstWave = 1;
    public float health = 90f;
    public float damage = 12f;
    public float speed = 4.8f;
    public float telegraph = 0.6f;
    public Vector2 cooldown = new Vector2(1.6f, 3f);
    public float attackSpeed = 1f;
    [Tooltip("Tamanho em relação ao prefab")]
    public float scale = 1f;
    [Tooltip("Cor do corpo. Transparente mantém a do prefab")]
    public Color color = Color.clear;
    [Tooltip("Golpe leve não interrompe")]
    public bool armored;
    public bool heavyHits;
    [Tooltip("Postura: quanto aguenta de aparos e golpes antes de ficar aberto à finalização")]
    public float posture = 60f;
    [Tooltip("Golpes deste tipo (vazio = os do prefab)")]
    public SparringAI.AttackOption[] attacks;
}

// Arena: ondas sem fim de inimigos, cada vez mais caras, até o player cair sem ter como voltar no tempo.
// Começa no marco (este objeto) com F. Enquanto dura, os bonecos de treino da cena ficam guardados.
public class ArenaDirector : MonoBehaviour
{
    public enum Phase { Waiting, Break, Fighting, Over }

    public GameObject enemyPrefab;
    public EnemyProfile[] profiles =
    {
        new EnemyProfile(),
        new EnemyProfile { name = "Ágil", cost = 2, firstWave = 2, health = 55f, damage = 9f, speed = 6.4f, telegraph = 0.45f,
                           cooldown = new Vector2(0.9f, 1.8f), attackSpeed = 1.25f, scale = 0.88f, color = new Color(0.1f, 0.62f, 0.5f) },
        new EnemyProfile { name = "Bruto", cost = 3, firstWave = 3, health = 240f, damage = 28f, speed = 3.6f, telegraph = 0.95f,
                           cooldown = new Vector2(2.2f, 3.6f), attackSpeed = 0.8f, scale = 1.3f, color = new Color(0.2f, 0.13f, 0.3f),
                           armored = true, heavyHits = true },
    };

    [Header("Ondas")]
    public int maxAlive = 6;
    public float breakTime = 4f;
    [Range(0f, 1f)] public float healBetweenWaves = 0.3f;
    public float spawnInterval = 0.4f;
    [Tooltip("Distância do player em que os inimigos surgem")]
    public Vector2 spawnRadius = new Vector2(8f, 12f);
    public LayerMask groundMask = ~0;

    [Header("Marco")]
    public float useDistance = 2.6f;
    public Transform crystal;
    [Tooltip("Guarda o recorde entre partidas")]
    public bool saveRecord = true;

    private const string RecordWaveKey  = "arena.recorde.onda";
    private const string RecordKillsKey = "arena.recorde.inimigos";
    private const float ComboGap = 2.5f;
    private const float UndoWindow = 4f;    // caído com carga para voltar no tempo
    private const float DefeatDelay = 1.8f; // caído sem carga
    private const float LostTime = 6f;      // longe do player por este tempo: ressurge perto

    private class Fighter
    {
        public TrainingDummy dummy;
        public Action<DamageInfo> died;
        public float lostFor;
    }

    private PlayerCombat player;
    private PlayerInputReader input;
    private Health playerHealth;
    private TimeRewind rewind;
    private readonly List<Fighter> fighters = new List<Fighter>();
    private readonly List<EnemyProfile> pending = new List<EnemyProfile>();
    private readonly List<GameObject> stored = new List<GameObject>();
    private readonly Dictionary<EnemyProfile, Material> painted = new Dictionary<EnemyProfile, Material>();
    private readonly RaycastHit[] sight = new RaycastHit[16];
    private readonly Collider[] overlaps = new Collider[16];
    private float timer, spawnTimer, deadFor, lastHitTime = -999f;
    private int combo;

    public Phase State { get; private set; }
    public int Wave { get; private set; }
    public int Kills { get; private set; }
    public int BestCombo { get; private set; }
    public int RecordWave { get; private set; }
    public int RecordKills { get; private set; }
    public bool IsNewRecord { get; private set; }
    public int Alive => fighters.Count;
    public int Remaining => fighters.Count + pending.Count;
    public bool IsRunning => State == Phase.Break || State == Phase.Fighting;

    public event Action<int> WaveStarted;
    public event Action Finished;

    private void Start()
    {
        player = FindFirstObjectByType<PlayerCombat>();
        if (player != null)
        {
            input        = player.GetComponent<PlayerInputReader>();
            playerHealth = player.GetComponent<Health>();
            rewind       = player.GetComponent<TimeRewind>();
            player.HitLanded += OnHitLanded;
        }
        RecordWave  = PlayerPrefs.GetInt(RecordWaveKey, 0);
        RecordKills = PlayerPrefs.GetInt(RecordKillsKey, 0);
    }

    private void OnDisable()
    {
        CombatHUD.SetPrompt(this, null);
        HitStop.SetFrozen(this, false);
        AttackTokens.Max = AttackTokens.DefaultMax;
    }

    private void OnDestroy()
    {
        if (player != null)
            player.HitLanded -= OnHitLanded;
        foreach (Material material in painted.Values)
            Destroy(material);
    }

    private void Update()
    {
        if (player == null)
            return;
        UpdateCrystal(Time.deltaTime);

        switch (State)
        {
            case Phase.Waiting:
                UpdateWaiting();
                break;
            case Phase.Break:
                timer -= Time.deltaTime;
                if (timer <= 0f)
                    StartWave(Wave + 1);
                break;
            case Phase.Fighting:
                UpdateFighting(Time.deltaTime);
                break;
        }
        if (IsRunning)
            CheckDefeat(Time.deltaTime);
    }

    // Durante a partida o cristal some: na altura do peito, ele tapava o personagem na câmera
    private void UpdateCrystal(float dt)
    {
        if (crystal == null)
            return;
        if (crystalSize == Vector3.zero)
            crystalSize = crystal.localScale;
        crystalShown = Mathf.MoveTowards(crystalShown, IsRunning ? 0f : 1f, dt / 0.35f);
        crystal.localScale = crystalSize * Mathf.SmoothStep(0f, 1f, crystalShown);
        if (crystal.gameObject.activeSelf != crystalShown > 0f)
            crystal.gameObject.SetActive(crystalShown > 0f);
        crystal.Rotate(0f, (IsRunning ? 400f : 45f) * dt, 0f, Space.World);
    }

    private Vector3 crystalSize;
    private float crystalShown = 1f;

    private void UpdateWaiting()
    {
        Vector3 away = player.transform.position - transform.position;
        bool near = Mathf.Abs(away.y) < 2f && new Vector2(away.x, away.z).magnitude <= useDistance && !playerHealth.IsDead;
        CombatHUD.SetPrompt(this, near ? "[E] Entrar na arena" : null);
        if (near && input.InteractPressed)
            StartArena();
    }

    // ---- Partida ----

    public void StartArena()
    {
        if (IsRunning)
            return;
        Clear();
        CombatHUD.SetPrompt(this, null);
        foreach (TrainingDummy dummy in FindObjectsByType<TrainingDummy>(FindObjectsSortMode.None))
        {
            stored.Add(dummy.gameObject);
            dummy.gameObject.SetActive(false);
        }
        Kills = BestCombo = combo = Wave = 0;
        IsNewRecord = false;
        deadFor     = 0f;
        player.StayDown = true;
        State = Phase.Break;
        timer = breakTime * 0.5f;
    }

    // Depois de perder: mesma arena, do começo
    public void Retry()
    {
        Leave();
        StartArena();
    }

    // Volta ao treino livre
    public void Leave()
    {
        bool wasDead = playerHealth.IsDead;
        Clear();
        State = Phase.Waiting;
        playerHealth.ResetHealth();
        if (wasDead)
            player.ResetAction();
    }

    private void Clear()
    {
        foreach (Fighter fighter in fighters)
            if (fighter.dummy != null)
            {
                fighter.dummy.Health.Died -= fighter.died;
                Destroy(fighter.dummy.gameObject);
            }
        fighters.Clear();
        pending.Clear();
        foreach (GameObject dummy in stored)
            if (dummy != null)
                dummy.SetActive(true);
        stored.Clear();
        player.StayDown  = false;
        AttackTokens.Max = AttackTokens.DefaultMax;
        HitStop.SetFrozen(this, false);
    }

    private void StartWave(int wave)
    {
        Wave  = wave;
        State = Phase.Fighting;
        AttackTokens.Max = wave >= 6 ? AttackTokens.DefaultMax + 1 : AttackTokens.DefaultMax;
        pending.Clear();
        pending.AddRange(BuildWave(wave));
        spawnTimer = 0f;
        WaveStarted?.Invoke(wave);
    }

    // Sorteia inimigos até gastar o orçamento da onda. Os tipos novos aparecem com certeza na estreia.
    public List<EnemyProfile> BuildWave(int wave)
    {
        var chosen = new List<EnemyProfile>();
        int budget = 2 + wave;
        foreach (EnemyProfile profile in profiles)
            if (profile.firstWave == wave && wave > 1 && profile.cost <= budget)
            {
                chosen.Add(profile);
                budget -= profile.cost;
            }
        while (budget > 0)
        {
            List<EnemyProfile> affordable = new List<EnemyProfile>();
            foreach (EnemyProfile profile in profiles)
                if (profile.firstWave <= wave && profile.cost <= budget)
                    affordable.Add(profile);
            if (affordable.Count == 0)
                break;
            EnemyProfile pick = affordable[Random.Range(0, affordable.Count)];
            chosen.Add(pick);
            budget -= Mathf.Max(1, pick.cost);
        }
        return chosen;
    }

    private void UpdateFighting(float dt)
    {
        spawnTimer -= dt;
        if (pending.Count > 0 && fighters.Count < maxAlive && spawnTimer <= 0f)
        {
            spawnTimer = spawnInterval;
            if (FindSpot(out Vector3 spot))
            {
                Spawn(pending[0], spot);
                pending.RemoveAt(0);
            }
        }

        foreach (Fighter fighter in fighters)
        {
            // Caiu do mapa ou ficou preso atrás de alguma coisa
            Vector3 away = fighter.dummy.transform.position - player.transform.position;
            bool lost = fighter.dummy.IsStanding && (away.magnitude > spawnRadius.y + 4f || Mathf.Abs(away.y) > 6f);
            fighter.lostFor = lost ? fighter.lostFor + dt : 0f;
            if (fighter.lostFor > LostTime && FindSpot(out Vector3 spot))
            {
                Place(fighter.dummy, spot);
                fighter.lostFor = 0f;
            }
        }

        if (Remaining == 0)
        {
            State = Phase.Break;
            timer = breakTime;
            if (!playerHealth.IsDead)
                playerHealth.Restore(playerHealth.Current + playerHealth.maxHealth * healBetweenWaves);
        }
    }

    private void CheckDefeat(float dt)
    {
        if (!playerHealth.IsDead || (rewind != null && rewind.IsRewinding))
        {
            deadFor = 0f;
            return;
        }
        deadFor += dt;
        if (deadFor < (rewind != null && rewind.CanUndoDeath ? UndoWindow : DefeatDelay))
            return;

        State       = Phase.Over;
        IsNewRecord = Wave > RecordWave || (Wave == RecordWave && Kills > RecordKills);
        if (IsNewRecord)
        {
            RecordWave  = Wave;
            RecordKills = Kills;
            if (saveRecord)
            {
                PlayerPrefs.SetInt(RecordWaveKey, Wave);
                PlayerPrefs.SetInt(RecordKillsKey, Kills);
                PlayerPrefs.Save();
            }
        }
        HitStop.SetFrozen(this, true);
        Finished?.Invoke();
    }

    private void OnHitLanded(DamageInfo info, Health target)
    {
        combo       = Time.unscaledTime - lastHitTime <= ComboGap ? combo + 1 : 1;
        lastHitTime = Time.unscaledTime;
        if (IsRunning)
            BestCombo = Mathf.Max(BestCombo, combo);
    }

    // ---- Inimigos ----

    private void Spawn(EnemyProfile profile, Vector3 spot)
    {
        GameObject enemy = Instantiate(enemyPrefab, spot, Quaternion.identity);
        enemy.name = profile.name;
        enemy.transform.localScale *= profile.scale;

        var dummy = enemy.GetComponent<TrainingDummy>();
        dummy.respawns  = false;
        dummy.armored   = profile.armored;
        dummy.turnSpeed = 360f;
        dummy.headHeight *= profile.scale;
        dummy.Health.maxHealth = profile.health;
        dummy.Health.ResetHealth();

        var ai = enemy.GetComponent<SparringAI>();
        ai.chase         = true;
        ai.chaseSpeed    = profile.speed;
        ai.damage        = profile.damage;
        ai.telegraphTime = profile.telegraph;
        ai.cooldown      = profile.cooldown;
        ai.attackSpeed   = profile.attackSpeed;
        ai.heavyHits     = profile.heavyHits;
        ai.attackRange  *= Mathf.Max(1f, profile.scale);
        ai.hitRange     *= Mathf.Max(1f, profile.scale);
        if (profile.heavyHits)
            ai.knockback *= 2f;
        if (profile.attacks != null && profile.attacks.Length > 0)
            ai.SetAttacks(profile.attacks);
        if (enemy.TryGetComponent(out EnemyPosture posture))
            posture.Configure(profile.posture);

        // Só o corpo: espada e escudo ficam com as cores deles
        if (profile.color.a > 0f)
            foreach (SkinnedMeshRenderer body in enemy.GetComponentsInChildren<SkinnedMeshRenderer>())
                body.sharedMaterial = Painted(profile, body.sharedMaterial);

        var fighter = new Fighter { dummy = dummy };
        fighter.died = _ =>
        {
            Kills++;
            fighters.Remove(fighter);
        };
        dummy.Health.Died += fighter.died;
        fighters.Add(fighter);
        Place(dummy, spot);
    }

    private void Place(TrainingDummy dummy, Vector3 spot)
    {
        var body = dummy.GetComponent<CharacterController>();
        Vector3 toPlayer = player.transform.position - spot;
        toPlayer.y = 0f;
        if (body != null)
            body.enabled = false;
        dummy.transform.SetPositionAndRotation(spot, toPlayer.sqrMagnitude > 0.01f ? Quaternion.LookRotation(toPlayer) : Quaternion.identity);
        if (body != null)
            body.enabled = true;
        HitEffects.Spawn(spot + Vector3.up * 1.2f, Vector3.up, true);
    }

    private Material Painted(EnemyProfile profile, Material original)
    {
        if (!painted.TryGetValue(profile, out Material material))
        {
            material = new Material(original) { color = profile.color };
            painted.Add(profile, material);
        }
        return material;
    }

    // Um lugar no chão, à vista do player e sem nada em cima
    private bool FindSpot(out Vector3 spot)
    {
        Vector3 origin = player.transform.position;
        float ground = Physics.Raycast(origin + Vector3.up, Vector3.down, out RaycastHit under, 30f, groundMask, QueryTriggerInteraction.Ignore)
            ? under.point.y : origin.y;
        for (int i = 0; i < 24; i++)
        {
            // Em lugar apertado aceita mais perto
            float radius = Random.Range(spawnRadius.x, spawnRadius.y) * (i < 12 ? 1f : 0.6f);
            Vector3 point = origin + Quaternion.Euler(0f, Random.Range(0f, 360f), 0f) * Vector3.forward * radius;
            point.y = ground + 3f;
            if (!Physics.Raycast(point, Vector3.down, out RaycastHit hit, 6f, groundMask, QueryTriggerInteraction.Ignore)
                || Mathf.Abs(hit.point.y - ground) > 1.2f || hit.normal.y < 0.8f || hit.collider.GetComponentInParent<Health>() != null)
                continue;
            Vector3 feet = hit.point + Vector3.up * 0.05f;
            if (Physics.OverlapCapsuleNonAlloc(feet + Vector3.up * 0.8f, feet + Vector3.up * 2f, 0.6f, overlaps, groundMask, QueryTriggerInteraction.Ignore) > 0
                || Blocked(new Vector3(origin.x, ground + 1.2f, origin.z), feet + Vector3.up * 1.2f))
                continue;
            spot = feet;
            return true;
        }
        spot = origin;
        return false;
    }

    private bool Blocked(Vector3 from, Vector3 to)
    {
        Vector3 path = to - from;
        int count = Physics.RaycastNonAlloc(from, path.normalized, sight, path.magnitude, groundMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
            if (sight[i].collider.GetComponentInParent<Health>() == null)
                return true;
        return false;
    }
}
