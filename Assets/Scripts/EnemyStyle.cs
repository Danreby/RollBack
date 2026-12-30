using UnityEngine;

// Dá a cada inimigo o conjunto do seu tipo (EnemyMoveset): golpes, guarda, reações e queda. O tipo é o nome
// do objeto (a ArenaDirector batiza o inimigo com o nome do perfil); sem um conjunto com esse nome, vale o
// "fallback", e sem ele o inimigo fica como no prefab.
[DefaultExecutionOrder(-20)] // antes de SparringAI.Start, que já toca a guarda
[RequireComponent(typeof(TrainingDummy))]
public class EnemyStyle : MonoBehaviour
{
    public EnemyMoveset[] movesets;
    [Tooltip("Conjunto de quem não tem um com o próprio nome (bonecos de sparring da cena)")]
    public EnemyMoveset fallback;

    private const float ShrugTime = 0.45f;
    private const float MaxBodyTime = 1.5f; // s no chão antes de sumir: a arena conta com o corpo fora em 2 s

    private TrainingDummy dummy;
    private SparringAI ai;
    private Health health;
    private Animator animator;
    private EnemyPosture posture;
    private int frontIndex, heavyIndex;
    private int stateBeforeShrug;
    private float shrugUntil;

    public EnemyMoveset Current { get; private set; }

    private void Awake()
    {
        dummy    = GetComponent<TrainingDummy>();
        ai       = GetComponent<SparringAI>();
        health   = GetComponent<Health>();
        animator = GetComponent<Animator>();
        posture  = GetComponent<EnemyPosture>();
    }

    private void Start()
    {
        EnemyMoveset set = fallback;
        if (movesets != null)
            foreach (EnemyMoveset m in movesets)
                if (m != null && m.profile == name)
                    set = m;
        if (set != null)
            Apply(set);
        // Depois do TrainingDummy na fila do evento: aqui a reação comum já foi escolhida e pode ser trocada
        health.Damaged += OnDamaged;
    }

    private void OnDestroy()
    {
        if (health != null)
            health.Damaged -= OnDamaged;
    }

    public void Apply(EnemyMoveset set)
    {
        Current = set;
        if (set.hitFront != null && set.hitFront.Length > 0)
        {
            dummy.hitFrontState  = set.hitFront[0].state;
            dummy.hitFront2State = set.hitFront[set.hitFront.Length > 1 ? 1 : 0].state;
        }
        Use(ref dummy.hitBackState, set.hitBack);
        Use(ref dummy.hitLeftState, set.hitLeft);
        Use(ref dummy.hitRightState, set.hitRight);
        if (set.deaths != null && set.deaths.Length > 0)
        {
            EnemyMoveset.Pose death = set.deaths[Random.Range(0, set.deaths.Length)];
            dummy.knockdownState = death.state;
            if (death.clip != null) // some só depois de a queda aparecer inteira
                dummy.vanishDelay = Mathf.Clamp(death.clip.length * 0.85f, dummy.vanishDelay, Mathf.Max(dummy.vanishDelay, MaxBodyTime));
        }
        if (!string.IsNullOrEmpty(set.getUpState))
            dummy.kipUpState = set.getUpState;

        if (ai != null)
        {
            if (set.guards != null && set.guards.Length > 0)
            {
                ai.guardState   = set.guards[Random.Range(0, set.guards.Length)].state;
                dummy.idleState = ai.guardState;
            }
            if (!string.IsNullOrEmpty(set.moveState))
                ai.moveState = set.moveState;
            ai.retreatState = set.retreat.state;
            ApplyAttacks(set);
        }
        ApplyLook(set);
    }

    private void ApplyAttacks(EnemyMoveset set)
    {
        if (set.attacks == null || set.attacks.Length == 0)
            return;
        ai.SetAttacks(System.Array.ConvertAll(set.attacks, Convert));
    }

    public static SparringAI.AttackOption Convert(EnemyMoveset.Strike s) => new SparringAI.AttackOption
    {
        state       = s.state,
        clip        = s.clip,
        hitWindow   = s.hitWindow,
        speed       = s.speed,
        kind        = (SparringAI.AttackKind)s.kind,
        damageScale = s.damage,
        chained     = s.chained,
        weight      = s.weight,
        glintBone   = s.glintBone,
        approach    = s.approach,
    };

    private static void Use(ref string state, EnemyMoveset.Pose pose)
    {
        if (!string.IsNullOrEmpty(pose.state))
            state = pose.state;
    }

    // O modelo já vem com espada e escudo: aqui só mostra, esconde, muda o tamanho ou troca a arma
    private void ApplyLook(EnemyMoveset set)
    {
        if (animator == null || !animator.isHuman)
            return;
        Transform left = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
        if (left != null)
            foreach (MeshRenderer shield in left.GetComponentsInChildren<MeshRenderer>(true))
                shield.enabled = set.showShield;
        Transform right = animator.GetBoneTransform(HumanBodyBones.RightHand);
        if (right != null)
        {
            foreach (MeshRenderer weapon in right.GetComponentsInChildren<MeshRenderer>(true))
            {
                weapon.transform.localScale *= Mathf.Max(0.1f, set.weaponScale);
                if (set.weaponMesh == null || !weapon.TryGetComponent(out MeshFilter filter))
                    continue;
                filter.sharedMesh     = set.weaponMesh;
                weapon.sharedMaterial = set.weaponMaterial;
            }
            if (ai != null)
                ai.FindWeapon();
        }
    }

    private void OnDamaged(DamageInfo info)
    {
        // De postura quebrada ou preso numa finalização, a pose é da defesa
        if (Current == null || health.IsDead || !dummy.IsStanding || dummy.Held || (posture != null && posture.IsBroken))
            return;
        if (dummy.Shrugs(info))
        {
            Shrug();
            return;
        }
        // Reveza as reações de frente e troca a de golpe forte pela do tipo
        EnemyMoveset.Pose[] front = Current.hitFront;
        if (front != null && front.Length > 2)
        {
            frontIndex = (frontIndex + 1) % front.Length;
            dummy.hitFrontState  = front[frontIndex].state;
            dummy.hitFront2State = front[(frontIndex + 1) % front.Length].state;
        }
        bool fromFront = Vector3.Dot(transform.forward, info.direction) < -0.5f;
        if (info.heavy && fromFront && Current.hitHeavy != null && Current.hitHeavy.Length > 0)
        {
            heavyIndex = (heavyIndex + 1) % Current.hitHeavy.Length;
            dummy.PlayState(Current.hitHeavy[heavyIndex].state, 0.04f);
        }
    }

    // Armadura: levanta a arma e segura o golpe sem largar o que fazia
    private void Shrug()
    {
        if (animator == null || string.IsNullOrEmpty(Current.shrug.state) || Time.time < shrugUntil
            || (ai != null && (ai.IsAttacking || ai.IsTelegraphing)))
            return;
        stateBeforeShrug = animator.IsInTransition(0) ? animator.GetNextAnimatorStateInfo(0).fullPathHash
                                                      : animator.GetCurrentAnimatorStateInfo(0).fullPathHash;
        shrugUntil = Time.time + ShrugTime;
        dummy.PlayState(Current.shrug.state, 0.06f);
    }

    private void Update()
    {
        if (shrugUntil <= 0f || Time.time < shrugUntil)
            return;
        shrugUntil = 0f;
        // Só volta se nada mais trocou a animação nesse meio-tempo
        if (dummy.IsStanding && !animator.IsInTransition(0) && animator.GetCurrentAnimatorStateInfo(0).IsName(Current.shrug.state))
            animator.CrossFadeInFixedTime(stateBeforeShrug, 0.2f, 0);
    }
}
