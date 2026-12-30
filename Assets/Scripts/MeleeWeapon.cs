using UnityEngine;

// Fica na arma. Define o conjunto de golpes, o segmento da lâmina usado na detecção de acerto,
// os pontos de pegada do cabo e liga o rastro (trail) durante os golpes. Selecione a arma na
// Scene para ver a lâmina em vermelho e o cabo em amarelo (com o ponto da mão de apoio).
[DefaultExecutionOrder(90)]   // depois da pose final da mão (WeaponGripIK, 50; HumanoidRetarget, 80)
public class MeleeWeapon : MonoBehaviour
{
    [Tooltip("Golpes desta arma (sequências leve/pesada, lançador, aéreos, queda, investida)")]
    public WeaponMoveset moveset;
    [Tooltip("Tecla de atalho (1 = punhos, 2 a 9 e 0 = armas; o 0 é o atalho 10)")]
    [Range(2, 10)] public int slot = 2;
    [Tooltip("Segunda arma na mão esquerda (lâmina ou escudo): também acerta e solta rastro")]
    public MeleeWeapon offhand;

    [Tooltip("Base da lâmina (perto da guarda), em coordenadas locais da arma")]
    public Vector3 bladeBase = new Vector3(0f, -0.14f, -0.14f);
    [Tooltip("Ponta da lâmina, em coordenadas locais da arma")]
    public Vector3 bladeTip = new Vector3(0f, 0.5f, 0.46f);
    [Tooltip("Raio da área de acerto ao redor da lâmina, em metros")]
    public float bladeRadius = 0.22f;
    public float damageMultiplier = 1f;
    public TrailRenderer trail;

    [Header("Pegada")]
    [Tooltip("Direção do cabo, do pomo para a lâmina, em coordenadas locais da arma")]
    public Vector3 gripAxis = new Vector3(-0.009f, 0.6358f, 0.7718f);
    [Tooltip("Centro do punho da mão principal (direita) no cabo, em coordenadas locais da arma")]
    public Vector3 mainHandGrip = new Vector3(0.0003f, -0.3406f, -0.2809f);
    [Tooltip("Centro do punho da mão de apoio (esquerda) nas animações de duas mãos, em coordenadas locais da arma")]
    public Vector3 offHandGrip = new Vector3(0.0014f, -0.4164f, -0.3729f);
    [Tooltip("A mão esquerda pode segurar o cabo (armas de duas mãos). Desligado em armas de uma mão")]
    public bool allowOffHandGrip = true;
    [Tooltip("Como a arma é levada na corrida")]
    public CarryStyle carryStyle = CarryStyle.None;
    [Tooltip("Arma de haste: arremessada de ponta, como lança. As outras vão girando")]
    public bool thrownAsSpear;

    [Header("Nas costas")]
    [Tooltip("Escudo: fica de chapa no meio das costas, em vez de atravessado como uma lâmina")]
    public bool flatOnBack;
    [Tooltip("De chapa: posição a partir do peito (direita, cima, frente) e giro em relação ao tronco")]
    public Vector3 backOffset = new Vector3(0f, 0.02f, -0.3f);
    public Vector3 backEuler;

    public string DisplayName => moveset != null && !string.IsNullOrEmpty(moveset.displayName) ? moveset.displayName : name;

    public Vector3 BaseWorld => transform.TransformPoint(bladeBase);
    public Vector3 TipWorld => transform.TransformPoint(bladeTip);
    public Vector3 GripAxisWorld => transform.TransformDirection(gripAxis).normalized;
    public Vector3 OffHandGripWorld => transform.TransformPoint(offHandGrip);

    private void Awake()
    {
        SetTrail(false);
    }

    public void SetTrail(bool on, StrikeHand hand = StrikeHand.Both)
    {
        if (offhand != null && offhand != this)
        {
            offhand.SetTrail(on && hand != StrikeHand.Right);
            on &= hand != StrikeHand.Left;
        }
        if (trail == null || trail.emitting == on)
            return;
        trail.emitting = on;
        hasTrailPose = false;
        if (on)
            trail.Clear();
    }

    // Num golpe rápido a lâmina gira dezenas de graus entre dois frames e o rastro vira uma
    // linha quebrada. Completa o arco com pontos intermediários, girando a arma aos poucos.
    private void LateUpdate()
    {
        if (trail == null || !trail.emitting)
            return;
        Vector3 position = transform.position;
        Quaternion rotation = transform.rotation;
        if (hasTrailPose)
        {
            Vector3 tip = Quaternion.Inverse(rotation) * (trail.transform.position - position);
            // Num mergulho a lâmina quase não gira, mas anda muito: a distância também pede pontos
            float parts = Mathf.Max(Quaternion.Angle(trailRotation, rotation) / TrailStepAngle, (position - trailPosition).magnitude / TrailStepLength);
            int steps = Mathf.Min(Mathf.CeilToInt(parts), MaxTrailSteps);
            // Curva que passa pelas três últimas poses. Só com as duas últimas, cada frame era um arco
            // próprio e a emenda entre eles aparecia como quina no rastro
            Quaternion back    = Quaternion.Inverse(trailRotation);
            Vector3 turn       = RotationVector(back * rotation);
            Vector3 before     = hasEarlierPose ? RotationVector(back * earlierRotation) : -turn;
            Vector3 move       = position - trailPosition;
            Vector3 moveBefore = hasEarlierPose ? earlierPosition - trailPosition : -move;
            before     = Vector3.ClampMagnitude(before, turn.magnitude * 1.5f);   // freada ou arranque brusco não vira laço
            moveBefore = Vector3.ClampMagnitude(moveBefore, move.magnitude * 1.5f);
            for (int i = 1; i < steps; i++)
            {
                float t = i / (float)steps, a = (t * t - t) * 0.5f, b = (t * t + t) * 0.5f;
                Vector3 angle = before * a + turn * b;
                Quaternion pose = trailRotation * Quaternion.AngleAxis(angle.magnitude * Mathf.Rad2Deg, angle);
                trail.AddPosition(trailPosition + moveBefore * a + move * b + pose * tip);
            }
            if (steps > 1)
                MoveCurrentPointToEnd(steps - 1);
        }
        earlierPosition = trailPosition;
        earlierRotation = trailRotation;
        hasEarlierPose  = hasTrailPose;
        trailPosition = position;
        trailRotation = rotation;
        hasTrailPose = true;
    }

    // Eixo vezes ângulo (rad), sempre pelo caminho mais curto
    private static Vector3 RotationVector(Quaternion q)
    {
        if (q.w < 0f)
            q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
        q.ToAngleAxis(out float degrees, out Vector3 axis);
        return degrees < 0.01f ? Vector3.zero : axis * (degrees * Mathf.Deg2Rad);
    }

    // O AddPosition grava a posição atual antes dos pontos novos; sem reordenar, o rastro sai serrilhado
    private void MoveCurrentPointToEnd(int added)
    {
        int count = trail.positionCount;
        int current = count - 1 - added;
        if (current < 0 || count > TrailPoints.Length)
            return;
        trail.GetPositions(TrailPoints);
        Vector3 point = TrailPoints[current];
        if ((point - trail.transform.position).sqrMagnitude > 1e-6f)
            return;
        System.Array.Copy(TrailPoints, current + 1, TrailPoints, current, added);
        TrailPoints[count - 1] = point;
        for (int i = current; i < count; i++)
            trail.SetPosition(i, TrailPoints[i]);
    }

    private const float TrailStepAngle = 6f;
    private const float TrailStepLength = 0.08f;
    private const int MaxTrailSteps = 24;
    private Vector3 trailPosition;
    private Quaternion trailRotation;
    private bool hasTrailPose;
    private Vector3 earlierPosition;
    private Quaternion earlierRotation;
    private bool hasEarlierPose;
    private static readonly Vector3[] TrailPoints = new Vector3[512];

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.red;
        Gizmos.DrawLine(BaseWorld, TipWorld);
        Gizmos.DrawWireSphere(BaseWorld, bladeRadius);
        Gizmos.DrawWireSphere(TipWorld, bladeRadius);

        Vector3 main = transform.TransformPoint(mainHandGrip);
        Vector3 off  = OffHandGripWorld;
        Vector3 axis = GripAxisWorld;
        Gizmos.color = Color.yellow;
        Gizmos.DrawLine(off - axis * 0.08f, main + axis * 0.08f);
        Gizmos.DrawWireSphere(main, 0.03f);
        Gizmos.DrawWireSphere(off, 0.03f);
    }
}
