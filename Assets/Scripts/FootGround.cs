using UnityEngine;

// Pés no chão. Os golpes vêm de pacotes feitos para outros corpos: num passo fundo, o pé entrava até 12 cm no
// piso, e numa rampa ainda mais. Aqui o pé que entrou no chão sobe até ele e o joelho dobra. Só empurra para
// fora: pé no ar continua onde a animação pôs. Serve para o player e para os inimigos.
[DefaultExecutionOrder(13)] // depois do contato com a parede (12), antes da cópia da pose para o modelo visível (80)
public class FootGround : MonoBehaviour
{
    [Tooltip("Do osso do tornozelo à sola (m, em escala 1)")]
    public float ankleHeight = 0.09f;
    [Tooltip("Do osso dos dedos à sola (m, em escala 1)")]
    public float toeHeight = 0.025f;
    [Tooltip("Correção máxima (m)")]
    public float maxLift = 0.35f;

    private struct Leg
    {
        public Transform upper, lower, foot, toe;
        public float lift;
    }

    private readonly Leg[] legs = new Leg[2];
    private static readonly RaycastHit[] hits = new RaycastHit[8];
    private ThirdPersonController movement;
    private ParkourController parkour;
    private TrainingDummy dummy;
    private Transform hips;
    private bool ready;

    private void Awake()
    {
        movement = GetComponent<ThirdPersonController>();
        parkour  = GetComponent<ParkourController>();
        dummy    = GetComponent<TrainingDummy>();
        var animator = GetComponent<Animator>();
        if (animator == null || !animator.isHuman)
            return;
        hips    = animator.GetBoneTransform(HumanBodyBones.Hips);
        legs[0] = Make(animator, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes);
        legs[1] = Make(animator, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, HumanBodyBones.RightToes);
        ready   = true;
        foreach (Leg leg in legs)
            ready &= leg.upper != null && leg.lower != null && leg.foot != null && leg.toe != null;
    }

    private static Leg Make(Animator animator, HumanBodyBones upper, HumanBodyBones lower, HumanBodyBones foot, HumanBodyBones toe)
    {
        return new Leg
        {
            upper = animator.GetBoneTransform(upper), lower = animator.GetBoneTransform(lower),
            foot = animator.GetBoneTransform(foot), toe = animator.GetBoneTransform(toe),
        };
    }

    private bool OnGround => dummy != null ? dummy.IsStanding : movement != null && movement.IsGrounded && (parkour == null || !parkour.IsActive);

    private void LateUpdate()
    {
        float dt = Time.deltaTime;
        if (!ready || dt <= 0f)
            return;
        bool on = OnGround;
        for (int i = 0; i < legs.Length; i++)
        {
            ref Leg leg = ref legs[i];
            float wanted = on ? Mathf.Min(maxLift, Mathf.Max(Sunk(leg.foot.position, ankleHeight), Sunk(leg.toe.position, toeHeight))) : 0f;
            leg.lift = Mathf.Max(wanted, Mathf.Lerp(leg.lift, wanted, 1f - Mathf.Exp(-25f * dt)));
            if (leg.lift < 0.002f)
                continue;
            Quaternion keep = leg.foot.rotation;
            TwoBoneIK.Solve(leg.upper, leg.lower, leg.foot, leg.foot.position + Vector3.up * leg.lift);
            leg.foot.rotation = keep;
        }
    }

    // Quanto (m) a sola está abaixo do piso naquele ponto
    private float Sunk(Vector3 bone, float skin)
    {
        float sole = bone.y - skin * transform.lossyScale.y;
        float floor = transform.position.y;
        // Bem acima do nível do personagem não há o que corrigir, a não ser numa rampa ou degrau
        if (sole > floor + maxLift)
            return 0f;
        int count = Physics.RaycastNonAlloc(new Vector3(bone.x, hips.position.y, bone.z), Vector3.down, hits, 2f, ~0, QueryTriggerInteraction.Ignore);
        float best = float.NegativeInfinity;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = hits[i];
            if (hit.normal.y < 0.6f || hit.collider is CharacterController || hit.collider.attachedRigidbody != null
                || Mathf.Abs(hit.point.y - floor) > maxLift)
                continue;
            best = Mathf.Max(best, hit.point.y);
        }
        // Pé para fora de uma beirada: não há piso, fica como está
        return float.IsNegativeInfinity(best) ? 0f : Mathf.Max(0f, best - sole);
    }
}
