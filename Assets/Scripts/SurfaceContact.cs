using UnityEngine;

// Mãos e pés na parede, durante o parkour. As animações foram feitas para uma parede plana à distância exata;
// no jogo o corpo ainda está chegando, a parede entorta e a troca de um movimento para outro mistura poses.
// Aqui, o que entrou na parede sai dela, e o que está quase encostado encosta. Nada mais é mexido.
[DefaultExecutionOrder(12)] // depois do balanço do corpo (10), antes da pegada da arma (50)
[RequireComponent(typeof(ParkourController))]
public class SurfaceContact : MonoBehaviour
{
    [Tooltip("Distância (m) a partir da qual a mão ou o pé é puxado até a parede")]
    public float magnet = 0.09f;
    [Tooltip("Tempo (s) em que, depois de saltar, a parede ainda segura o que está dentro dela")]
    public float leaveTime = 0.15f;

    private struct Limb
    {
        public Transform upper, lower, end, tip;
        public float endSkin, tipSkin;  // do osso à pele
        public float offset;            // correção atual (m), suavizada para não estalar
    }

    private readonly Limb[] limbs = new Limb[4];
    private ParkourController parkour;
    private Vector3 point, normal;
    private float leftAt = -1f;
    private bool ready, touching;

    private void Awake()
    {
        parkour = GetComponent<ParkourController>();
        var animator = GetComponent<Animator>();
        if (animator == null || !animator.isHuman)
            return;
        limbs[0] = Make(animator, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, HumanBodyBones.LeftMiddleProximal, 0.045f, 0.03f);
        limbs[1] = Make(animator, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand, HumanBodyBones.RightMiddleProximal, 0.045f, 0.03f);
        limbs[2] = Make(animator, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes, 0.09f, 0.035f);
        limbs[3] = Make(animator, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, HumanBodyBones.RightToes, 0.09f, 0.035f);
        ready = true;
        foreach (Limb limb in limbs)
            ready &= limb.upper != null && limb.lower != null && limb.end != null;
    }

    private static Limb Make(Animator animator, HumanBodyBones upper, HumanBodyBones lower, HumanBodyBones end, HumanBodyBones tip, float endSkin, float tipSkin)
    {
        return new Limb
        {
            upper = animator.GetBoneTransform(upper), lower = animator.GetBoneTransform(lower),
            end = animator.GetBoneTransform(end), tip = animator.GetBoneTransform(tip), endSkin = endSkin, tipSkin = tipSkin,
        };
    }

    private void LateUpdate()
    {
        float dt = Time.deltaTime;
        if (!ready || dt <= 0f)
            return;
        bool on = parkour.HasSurface;
        if (on)
        {
            point  = parkour.SurfacePoint;
            normal = parkour.SurfaceNormal;
        }
        else if (touching)
            leftAt = Time.time;
        touching = on;
        bool leaving = !on && leftAt >= 0f && Time.time - leftAt < leaveTime;
        bool hanging = parkour.Current == ParkourController.State.LedgeHang;
        for (int i = 0; i < limbs.Length; i++)
        {
            bool hand = i < 2;
            // Pendurado, as mãos estão por cima da borda, fora do plano da parede
            bool use  = (on || leaving) && !(hanging && hand);
            float wanted = use ? Correction(limbs[i], on) : 0f;
            limbs[i].offset = Mathf.Lerp(limbs[i].offset, wanted, 1f - Mathf.Exp(-30f * dt));
            if (Mathf.Abs(limbs[i].offset) < 0.002f)
                continue;
            Transform end = limbs[i].end;
            Quaternion keep = end.rotation;
            TwoBoneIK.Solve(limbs[i].upper, limbs[i].lower, end, end.position + normal * limbs[i].offset);
            end.rotation = keep;
        }
    }

    // Quanto a ponta tem de andar para fora da parede (+) ou até ela (-)
    private float Correction(in Limb limb, bool pull)
    {
        float gap = Vector3.Dot(limb.end.position - point, normal) - limb.endSkin;
        if (limb.tip != null)
            gap = Mathf.Min(gap, Vector3.Dot(limb.tip.position - point, normal) - limb.tipSkin);
        if (gap < 0f)
            return Mathf.Min(-gap, 0.4f);
        return pull ? -gap * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(magnet * 0.4f, magnet, gap))) : 0f;
    }
}
