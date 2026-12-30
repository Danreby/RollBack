using UnityEngine;

// Corpo derrubado não cabe na cápsula em pé: perto de uma parede, cabeça, quadril ou pernas entravam nela.
// Enquanto ele cai, fica deitado ou se levanta, o personagem cede o espaço que o corpo ocupa de verdade.
// De pé, colado numa parede: o tronco também cede espaço, e a mão ou o pé que passaria dela dobra antes.
[DefaultExecutionOrder(9)] // depois da animação, antes dos ajustes de pose (10 em diante)
[RequireComponent(typeof(CharacterController))]
public class BodyRoom : MonoBehaviour
{
    [Tooltip("Espaço (m) entre o osso e a parede")]
    public float skin = 0.13f;
    [Tooltip("O máximo (m) que o corpo cede num quadro")]
    public float maxStep = 0.25f;

    [Tooltip("O máximo (m) que o corpo cede num quadro, de pé")]
    public float standingStep = 0.25f;
    [Tooltip("Espaço (m) entre a cabeça e a parede, andando e correndo")]
    public float walkingSkin = 0.05f;
    [Tooltip("Espaço (m) entre a mão ou o pé e a parede, de pé")]
    public float limbSkin = 0.07f;
    [Tooltip("Velocidade (m/s) com que a mão ou o pé recua da parede: num golpe (rápido como ele) e fora dele")]
    public float strikeLimbSpeed = 40f;
    public float limbSpeed = 15f;
    [Tooltip("Velocidade (m/s) com que volta à animação")]
    public float limbReturn = 7f;

    private struct Limb
    {
        public Transform upper, lower, end;
        public Vector3 offset;
    }

    private const int CoreParts = 3;        // cabeça, quadril e peito vêm primeiro
    private static readonly HumanBodyBones[] Parts =
    {
        HumanBodyBones.Head, HumanBodyBones.Hips, HumanBodyBones.Chest,
        HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot, HumanBodyBones.LeftHand, HumanBodyBones.RightHand,
    };
    private static readonly RaycastHit[] hits = new RaycastHit[12];

    private readonly Transform[] parts = new Transform[Parts.Length];
    private CharacterController controller;
    private TrainingDummy dummy;
    private PlayerCombat combat;
    private ParkourController parkour;
    private readonly Limb[] limbs = new Limb[4];
    private bool ready;

    private void Awake()
    {
        controller = GetComponent<CharacterController>();
        dummy      = GetComponent<TrainingDummy>();
        combat     = GetComponent<PlayerCombat>();
        parkour    = GetComponent<ParkourController>();
        var animator = GetComponent<Animator>();
        if (animator == null || !animator.isHuman)
            return;
        for (int i = 0; i < Parts.Length; i++)
            parts[i] = animator.GetBoneTransform(Parts[i]);
        limbs[0] = Make(animator, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand);
        limbs[1] = Make(animator, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand);
        limbs[2] = Make(animator, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot);
        limbs[3] = Make(animator, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot);
        ready = true;
    }

    private static Limb Make(Animator animator, HumanBodyBones upper, HumanBodyBones lower, HumanBodyBones end)
    {
        return new Limb { upper = animator.GetBoneTransform(upper), lower = animator.GetBoneTransform(lower), end = animator.GetBoneTransform(end) };
    }

    private bool Lying => dummy != null ? !dummy.IsStanding : combat != null && combat.IsDown;

    private void LateUpdate()
    {
        if (!ready || !controller.enabled || Time.deltaTime <= 0f)
            return;
        // No parkour quem cuida da parede é o SurfaceContact
        bool climbing = parkour != null && parkour.IsActive;
        bool lying    = Lying;
        if (lying)
            GiveRoom(parts.Length, maxStep, skin);
        else if (!climbing)
        {
            bool acting = dummy != null || !controller.isGrounded || combat != null && combat.IsBusy;
            GiveRoom(CoreParts, standingStep, acting ? skin : walkingSkin);
        }
        float speed = dummy != null || combat != null && combat.IsBusy ? strikeLimbSpeed : limbSpeed;
        for (int i = 0; i < limbs.Length; i++)
            BendLimb(ref limbs[i], !lying && !climbing, speed);
    }

    private void BendLimb(ref Limb limb, bool active, float speed)
    {
        if (limb.upper == null || limb.lower == null || limb.end == null)
            return;
        Vector3 wanted = active ? Overlap(limb.end.position, limbSkin) : Vector3.zero;
        if (wanted.sqrMagnitude <= limb.offset.sqrMagnitude)
            speed = limbReturn;
        limb.offset = Vector3.MoveTowards(limb.offset, wanted, speed * Time.deltaTime);
        if (limb.offset.sqrMagnitude < 1e-6f)
            return;
        Quaternion keep = limb.end.rotation;
        TwoBoneIK.Solve(limb.upper, limb.lower, limb.end, limb.end.position + limb.offset);
        limb.end.rotation = keep;
    }

    private void GiveRoom(int count, float step, float space)
    {
        Vector3 give = Vector3.zero;
        for (int i = 0; i < count; i++)
        {
            if (parts[i] == null)
                continue;
            Vector3 push = Overlap(parts[i].position, space);
            if (push.sqrMagnitude > give.sqrMagnitude)
                give = push;
        }
        if (give.sqrMagnitude > 1e-6f)
            controller.Move(Vector3.ClampMagnitude(give, step));
    }

    // Quanto o osso passou da parede que existe entre ele e o centro do personagem
    private Vector3 Overlap(Vector3 bone, float skin)
    {
        Vector3 from = transform.position;
        from.y = Mathf.Max(bone.y, from.y + 0.25f);
        Vector3 reach = bone - from;
        reach.y = 0f;
        float length = reach.magnitude;
        if (length < 0.05f)
            return Vector3.zero;
        reach /= length;
        int count = Physics.RaycastNonAlloc(from, reach, hits, length + skin, ~0, QueryTriggerInteraction.Ignore);
        Vector3 push = Vector3.zero;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = hits[i];
            if (Mathf.Abs(hit.normal.y) > 0.5f || hit.collider is CharacterController || hit.collider.attachedRigidbody != null
                || hit.collider.GetComponentInParent<Health>() != null)
                continue;
            Vector3 normal = new Vector3(hit.normal.x, 0f, hit.normal.z).normalized;
            float depth = (length + skin - hit.distance) * -Vector3.Dot(reach, normal);
            if (depth > push.magnitude)
                push = normal * depth;
        }
        return push;
    }
}
