using UnityEngine;

// Quando o personagem se pendura e olha para fora, a câmera fica atrás dele, dentro da parede, e de lá ela é
// invisível: a mão e o pé apoiavam no nada. Aqui a parede aparece como um vidro fosco em volta do corpo, mais
// escuro onde ele encosta. Quem liga e desliga é a ThirdPersonCamera.
public class WallGlass
{
    private const float Radius = 2.6f;

    private static readonly int Center = Shader.PropertyToID("_Center"), Contact0 = Shader.PropertyToID("_Contact0"),
                                Contact1 = Shader.PropertyToID("_Contact1"), Top = Shader.PropertyToID("_Top"), Fade = Shader.PropertyToID("_Fade");

    private readonly GameObject plate;
    private readonly Material material;
    private readonly Transform leftHand, rightHand, leftFoot, rightFoot;

    public bool Shown => plate != null && plate.activeSelf;

    public WallGlass(Animator body)
    {
        var shader = Resources.Load<Shader>("WallGlass");
        if (shader == null || body == null || !body.isHuman)
            return;
        leftHand  = body.GetBoneTransform(HumanBodyBones.LeftHand);
        rightHand = body.GetBoneTransform(HumanBodyBones.RightHand);
        leftFoot  = body.GetBoneTransform(HumanBodyBones.LeftToes);
        rightFoot = body.GetBoneTransform(HumanBodyBones.RightToes);
        material  = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        plate     = GameObject.CreatePrimitive(PrimitiveType.Quad);
        plate.name = "WallGlass";
        var collider = plate.GetComponent<Collider>();
        collider.enabled = false;
        Object.Destroy(collider);
        var renderer = plate.GetComponent<Renderer>();
        renderer.sharedMaterial    = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows    = false;
        plate.SetActive(false);
    }

    // amount: quanto a câmera já virou para fora (0 a 1)
    public void Show(ParkourController parkour, Vector3 lens, float amount)
    {
        if (plate == null)
            return;
        Vector3 normal = parkour.SurfaceNormal, point = parkour.SurfacePoint;
        // Só faz falta com a lente do lado de dentro
        float inside = Mathf.InverseLerp(0f, 0.4f, Vector3.Dot(point - lens, normal));
        float fade   = parkour.HasSurface ? amount * inside : 0f;
        plate.SetActive(fade > 0.01f);
        if (fade <= 0.01f)
            return;
        bool right      = parkour.LookSide > 0f;
        Vector3 chest   = parkour.transform.position + Vector3.up * 1.4f;
        Vector3 center  = chest - normal * Vector3.Dot(chest - point, normal);
        plate.transform.SetPositionAndRotation(center + normal * 0.01f, Quaternion.LookRotation(normal));
        plate.transform.localScale = Vector3.one * (Radius * 2f);
        material.SetVector(Center, new Vector4(center.x, center.y, center.z, Radius));
        material.SetVector(Contact0, Touch((right ? leftHand : rightHand).position, point, normal));
        material.SetVector(Contact1, Touch((right ? leftFoot : rightFoot).position, point, normal));
        material.SetFloat(Top, parkour.Current == ParkourController.State.LedgeHang ? point.y : 1e5f);
        material.SetFloat(Fade, fade);
    }

    public void Hide()
    {
        if (plate != null)
            plate.SetActive(false);
    }

    public void Release()
    {
        if (plate != null)
            Object.Destroy(plate);
        if (material != null)
            Object.Destroy(material);
    }

    private static Vector4 Touch(Vector3 bone, Vector3 point, Vector3 normal)
    {
        float gap = Vector3.Dot(bone - point, normal);
        Vector3 p = bone - normal * gap;
        return new Vector4(p.x, p.y, p.z, Mathf.InverseLerp(0.35f, 0.12f, gap));
    }
}
