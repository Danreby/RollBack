using UnityEngine;

// Inércia do corpo por cima da animação. Um clipe repete sempre o mesmo movimento; aqui o tronco, a cabeça e
// os braços atrasam quando o personagem acelera, passam do ponto quando ele para e absorvem pancadas (bater na
// parede, agarrar a beirada, pousar, acertar e levar golpe). São molas: cada parte tem o seu ritmo, então elas
// não chegam juntas.
//
// Mãos apoiadas (parede, beirada, barra) não saem do lugar: o tronco balança e os braços se ajustam por IK.
// Correndo no chão quem inclina o tronco é o BodyBalance; aqui entram as pancadas e os braços, que ficam para trás na
// arrancada e passam do corpo na freada.
// Tudo é somado à pose deste frame, que o Animator refaz no seguinte: nada acumula.
[DefaultExecutionOrder(10)] // depois da pose (-70) e do BodyBalance (0), antes da pegada da arma (50)
public class BodyFollowThrough : MonoBehaviour
{
    [Tooltip("Intensidade geral. 0 desliga")]
    [Range(0f, 2f)] public float amount = 1f;

    [Header("Tronco")]
    [Tooltip("Graus de atraso do tronco por m/s² de aceleração")]
    public float torsoLag = 0.32f;
    public float torsoMax = 16f;
    public float torsoFrequency = 2.1f;

    [Header("Braços soltos")]
    public float armLag = 0.75f;
    public float armMax = 32f;
    public float armFrequency = 1.6f;
    [Tooltip("Quanto dos braços soltos vale andando no chão (0 = só no ar)")]
    [Range(0f, 1f)] public float groundArms = 0.4f;

    [Tooltip("1 = para sem balançar; menor = passa do ponto e volta")]
    [Range(0.2f, 1f)] public float damping = 0.42f;

    [Header("Pancadas (graus/s por m/s)")]
    public float landingKick = 26f;
    public float hitKick = 190f;
    public float recoilKick = 85f;

    private struct Spring
    {
        public Vector2 value, velocity; // x: para a frente (+), y: para a direita (+), em graus

        public void Step(Vector2 target, float frequency, float damping, float dt)
        {
            float w   = 2f * Mathf.PI * frequency;
            int steps = Mathf.Max(1, Mathf.CeilToInt(dt * 120f)); // mesmo resultado em qualquer FPS
            float h   = dt / steps;
            for (int i = 0; i < steps; i++)
            {
                velocity += (w * w * (target - value) - 2f * damping * w * velocity) * h;
                value    += velocity * h;
            }
        }
    }

    private Transform neck, head;
    private Transform[] spine;
    private readonly Transform[] upper = new Transform[2], lower = new Transform[2], hand = new Transform[2];
    private readonly Vector3[] handPosition = new Vector3[2];
    private readonly Quaternion[] handRotation = new Quaternion[2];
    private Spring torso, arms, skull;
    private Vector3 lastPosition, velocity;
    private float torsoWeight, armWeight, planted;
    private bool ready;

    private ThirdPersonController movement;
    private ParkourController parkour;
    private PlayerCombat combat;
    private Health health;
    private ParkourController.State lastState;

    // Inclinação atual do tronco (graus), para testes
    public Vector2 TorsoAngle => torso.value;
    public Vector2 ArmAngle => arms.value * armWeight;

    private void Awake()
    {
        var animator = GetComponent<Animator>();
        movement = GetComponent<ThirdPersonController>();
        parkour  = GetComponent<ParkourController>();
        combat   = GetComponent<PlayerCombat>();
        health   = GetComponent<Health>();
        if (animator == null || !animator.isHuman)
            return;
        spine = System.Array.FindAll(new[]
        {
            animator.GetBoneTransform(HumanBodyBones.Spine), animator.GetBoneTransform(HumanBodyBones.Chest),
            animator.GetBoneTransform(HumanBodyBones.UpperChest),
        }, b => b != null);
        neck = animator.GetBoneTransform(HumanBodyBones.Neck);
        head = animator.GetBoneTransform(HumanBodyBones.Head);
        for (int i = 0; i < 2; i++)
        {
            upper[i] = animator.GetBoneTransform(i == 0 ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
            lower[i] = animator.GetBoneTransform(i == 0 ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
            hand[i]  = animator.GetBoneTransform(i == 0 ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
        }
        ready = spine.Length > 0 && head != null && upper[0] != null && upper[1] != null && hand[0] != null && hand[1] != null;
    }

    private void OnEnable()
    {
        ResetMotion();
        if (movement != null)
        {
            movement.Landed     += OnLanded;
            movement.Teleported += ResetMotion;
        }
        if (combat != null)
            combat.HitLanded += OnHitLanded;
        if (health != null)
            health.Damaged += OnDamaged;
    }

    private void OnDisable()
    {
        if (movement != null)
        {
            movement.Landed     -= OnLanded;
            movement.Teleported -= ResetMotion;
        }
        if (combat != null)
            combat.HitLanded -= OnHitLanded;
        if (health != null)
            health.Damaged -= OnDamaged;
    }

    public void ResetMotion()
    {
        torso = arms = skull = default;
        velocity     = Vector3.zero;
        lastPosition = transform.position;
    }

    // Empurrão no tronco: direção no mundo, força em graus/s
    public void Kick(Vector3 direction, float strength)
    {
        Vector3 local = transform.InverseTransformDirection(direction);
        var push = new Vector2(local.z, local.x) * strength;
        torso.velocity += push;
        arms.velocity  += push * 0.8f;
        skull.velocity -= push * 0.5f; // a cabeça fica para trás do tronco
    }

    private void OnLanded(float impact)        { Kick(transform.forward, landingKick * Mathf.Min(impact, 20f)); }
    private void OnDamaged(DamageInfo info)    { Kick(info.direction, hitKick * (info.heavy ? 1.6f : 1f)); }
    private void OnHitLanded(DamageInfo info, Health target) { Kick(-info.direction, recoilKick * (info.heavy ? 1.7f : 1f)); }

    private void LateUpdate()
    {
        if (!ready || amount <= 0f)
            return;
        float dt = Time.deltaTime;
        if (dt > 0f)
            Simulate(Mathf.Min(dt, 0.05f));
        Apply();
    }

    private void Simulate(float dt)
    {
        ParkourController.State state = parkour != null ? parkour.Current : ParkourController.State.None;
        if (state != lastState)
        {
            if (state == ParkourController.State.WallSlide && lastState != ParkourController.State.WallClimb || state == ParkourController.State.WallRunUp)
                Kick(transform.forward, 90f);
            else if (state == ParkourController.State.LedgeHang)
                Kick(transform.forward, 130f);
            else if (state == ParkourController.State.BarSwing)
                Kick(transform.forward, 60f);
            lastState = state;
        }

        Vector3 moved = transform.position - lastPosition;
        lastPosition  = transform.position;
        if (moved.magnitude > 2f)              // mudou de lugar de uma vez
        {
            velocity = Vector3.zero;
            return;
        }
        // Aceleração do corpo, filtrada (degraus e colisões dão saltos de um frame)
        Vector3 before = velocity;
        velocity = Vector3.Lerp(velocity, moved / dt, 1f - Mathf.Exp(-22f * dt));
        Vector3 acceleration = transform.InverseTransformDirection(Vector3.ClampMagnitude((velocity - before) / dt, 60f));

        bool hands    = parkour != null && parkour.HandsPlanted;
        bool grounded = movement == null || movement.InFreeLocomotion;
        bool action   = combat != null && combat.IsBusy;
        // No chão o BodyBalance já inclina o corpo; nos golpes a animação manda e sobra pouco
        float torsoTarget = grounded ? 0f : action ? 0.35f : 1f;
        float armTarget   = action || hands ? 0f : grounded ? groundArms : 1f;
        torsoWeight = Mathf.MoveTowards(torsoWeight, torsoTarget, dt * 5f);
        armWeight   = Mathf.MoveTowards(armWeight, armTarget, dt * 5f);
        planted     = Mathf.MoveTowards(planted, hands ? 1f : 0f, dt * 12f);

        // O que está solto fica para trás; caindo mais rápido os braços sobem, freando a queda o tronco dobra
        var lag = new Vector2(-acceleration.z + acceleration.y * 0.45f, -acceleration.x);
        torso.Step(Vector2.ClampMagnitude(lag * torsoLag, torsoMax) * torsoWeight, torsoFrequency, damping, dt);
        skull.Step(Vector2.ClampMagnitude(lag * torsoLag * 0.6f, torsoMax * 0.6f) * torsoWeight, torsoFrequency * 1.5f, damping, dt);
        arms.Step(Vector2.ClampMagnitude(lag * armLag, armMax) * armWeight, armFrequency, damping * 0.85f, dt);
        torso.value = Vector2.ClampMagnitude(torso.value, torsoMax * 1.6f);
        skull.value = Vector2.ClampMagnitude(skull.value, torsoMax * 1.4f);
        arms.value  = Vector2.ClampMagnitude(arms.value, armMax * 1.4f);
    }

    private Quaternion Tilt(Vector2 angle) => Quaternion.AngleAxis(angle.x, transform.right) * Quaternion.AngleAxis(-angle.y, transform.forward);

    private void Apply()
    {
        if (planted > 0f)
            for (int i = 0; i < 2; i++)
                hand[i].GetPositionAndRotation(out handPosition[i], out handRotation[i]);

        Quaternion part = Tilt(torso.value * (amount / spine.Length));
        foreach (Transform bone in spine)
            bone.rotation = part * bone.rotation;
        Quaternion look = Tilt((skull.value - torso.value * 0.5f) * (amount * 0.5f)); // a cabeça desfaz parte do balanço
        if (neck != null)
            neck.rotation = look * neck.rotation;
        head.rotation = look * head.rotation;

        float free = armWeight * (1f - planted) * amount;
        if (free > 0f)
            for (int i = 0; i < 2; i++)
            {
                Quaternion swing = Tilt(arms.value * (free * (i == 0 ? 1f : 0.82f)));
                upper[i].rotation = swing * upper[i].rotation;
                lower[i].rotation = Quaternion.Slerp(Quaternion.identity, swing, 0.45f) * lower[i].rotation;
            }

        if (planted > 0f)
            for (int i = 0; i < 2; i++)
            {
                TwoBoneIK.Solve(upper[i], lower[i], hand[i], Vector3.Lerp(hand[i].position, handPosition[i], planted));
                hand[i].rotation = Quaternion.Slerp(hand[i].rotation, handRotation[i], planted);
            }
    }
}
