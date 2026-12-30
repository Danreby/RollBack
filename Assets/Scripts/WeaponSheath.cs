using UnityEngine;

// Guarda a arma nas costas enquanto o parkour precisa das mãos (pendurado, subindo, na parede) e a devolve
// à mão depois. A arma continua presa à mão (WeaponPickup refaz a pegada todo frame): aqui só a posição
// exibida muda, então largar, trocar ou atacar não precisa saber que ela estava guardada.
[DefaultExecutionOrder(88)] // depois da pose final do corpo e do retrocesso (85), antes do rastro da arma (90)
public class WeaponSheath : MonoBehaviour
{
    [Tooltip("Tempo (s) para guardar ou puxar a arma")]
    public float moveTime = 0.16f;
    [Tooltip("Tempo (s) no ar em que a arma ainda fica guardada: soltar uma beirada e agarrar outra não a tira das costas")]
    public float keepTime = 0.45f;
    [Tooltip("Onde fica o cabo, a partir do peito: direita, cima, frente (m)")]
    public Vector3 gripOffset = new Vector3(0.17f, 0.3f, -0.24f);
    [Tooltip("Para onde aponta a lâmina: direita, cima, frente")]
    public Vector3 bladeDirection = new Vector3(-0.5f, -0.87f, -0.04f);

    private PlayerCombat combat;
    private ParkourController parkour;
    private ThirdPersonController movement;
    private Transform chest;
    private Quaternion chestToTorso;
    private float progress;
    private float neededAt = -10f;

    // 0 na mão, 1 nas costas
    public float Weight { get; private set; }
    // Escudo sozinho nas costas enquanto a espada dele está longe (WeaponThrow)
    public MeleeWeapon Parked { get; set; }
    private MeleeWeapon parkedNow;
    private float parkedWeight;

    private void Awake()
    {
        combat  = GetComponent<PlayerCombat>();
        parkour = GetComponent<ParkourController>();
        movement = GetComponent<ThirdPersonController>();
        var animator = GetComponent<Animator>();
        chest = animator.GetBoneTransform(HumanBodyBones.UpperChest);
        if (chest == null)
            chest = animator.GetBoneTransform(HumanBodyBones.Chest);
        if (chest == null)
        {
            enabled = false;
            return;
        }
        chestToTorso = Quaternion.Inverse(chest.rotation) * transform.rotation;
    }

    private void LateUpdate()
    {
        ParkShield();
        MeleeWeapon weapon = combat != null ? combat.Weapon : null;
        bool needed = weapon != null && parkour != null && parkour.NeedsHands;
        if (needed)
            neededAt = Time.time;
        // Atacar ou tocar o chão traz a arma na hora
        bool wanted = needed || weapon != null && progress > 0f && !combat.IsBusy && movement != null && !movement.IsGrounded && Time.time - neededAt < keepTime;
        progress = Mathf.MoveTowards(progress, wanted ? 1f : 0f, Time.deltaTime / Mathf.Max(0.01f, moveTime));
        Weight   = weapon != null ? Mathf.SmoothStep(0f, 1f, progress) : 0f;
        if (Weight <= 0f)
            return;
        Quaternion torso = chest.rotation * chestToTorso;
        Place(weapon, torso, 1f);
        if (weapon.offhand != null && weapon.offhand != weapon)
            Place(weapon.offhand, torso, -1f);
    }

    private void ParkShield()
    {
        if (Parked != parkedNow)
        {
            parkedNow    = Parked;
            parkedWeight = 0f;
        }
        if (parkedNow == null)
            return;
        parkedWeight = Mathf.MoveTowards(parkedWeight, 1f, Time.deltaTime / 0.3f);
        BackPose(parkedNow, chest.rotation * chestToTorso, -1f, out Vector3 position, out Quaternion rotation);
        Transform t = parkedNow.transform;
        // Sem dona, ninguém refaz a pegada: a mistura parte de onde ele está agora
        float k = parkedWeight >= 1f ? 1f : 1f - Mathf.Pow(1f - parkedWeight, 2f);
        t.SetPositionAndRotation(Vector3.Lerp(t.position, position, k), Quaternion.Slerp(t.rotation, rotation, k));
    }

    // Lugar da arma nas costas. Também usado pelo WeaponDraw
    public void BackPose(MeleeWeapon weapon, Quaternion torso, float side, out Vector3 position, out Quaternion rotation)
    {
        if (weapon.flatOnBack)
        {
            rotation = torso * Quaternion.Euler(weapon.backEuler);
            position = chest.position + torso * weapon.backOffset;
            return;
        }
        Vector3 blade = bladeDirection;
        Vector3 grip  = gripOffset;
        blade.x *= side;
        grip.x  *= side;
        // O eixo do cabo na direção da lâmina e o lado chato encostado nas costas
        Quaternion local = Quaternion.LookRotation(weapon.gripAxis, Vector3.right);
        rotation = Quaternion.LookRotation(torso * blade, torso * Vector3.back) * Quaternion.Inverse(local);
        position = chest.position + torso * grip - rotation * Vector3.Scale(weapon.mainHandGrip, weapon.transform.lossyScale);
    }

    private void Place(MeleeWeapon weapon, Quaternion torso, float side)
    {
        BackPose(weapon, torso, side, out Vector3 position, out Quaternion rotation);
        Transform t = weapon.transform;
        Vector3 handPosition = t.position;
        Quaternion handRotation = t.rotation;
        t.SetPositionAndRotation(Vector3.Lerp(handPosition, position, Weight), Quaternion.Slerp(handRotation, rotation, Weight));
    }
}
