using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Rastro de silhuetas para movimentos rápidos (estocada, esquiva no ar, salto da parede): de tempos em tempos
// congela a pose do corpo e da arma numa malha solta no mundo, que some em seguida.
// Quem quiser usar: AfterImage.Play(personagem, segundos).
public class AfterImage : MonoBehaviour
{
    [Tooltip("Uma silhueta a cada tantos metros")]
    public float spacing = 0.9f;
    [Tooltip("Quanto cada silhueta dura (s)")]
    public float lifetime = 0.28f;
    [ColorUsage(false, true)] public Color color = new Color(0.16f, 0.38f, 0.62f);

    private const int MaxGhosts = 8, MaxParts = 4;

    private class Ghost
    {
        public readonly MeshFilter[] filters = new MeshFilter[MaxParts];
        public readonly MeshRenderer[] renderers = new MeshRenderer[MaxParts];
        public Mesh body;
        public float age = 999f;
        public Color color;
        public bool visible;
    }

    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

    private readonly List<Ghost> ghosts = new List<Ghost>();
    private readonly List<MeshFilter> weaponParts = new List<MeshFilter>();
    private Transform root;
    private SkinnedMeshRenderer skin;
    private PlayerCombat combat;
    private Material material;
    private MaterialPropertyBlock block;
    private float until;
    private Color current;
    private Vector3 lastPosition;
    private int next;

    public int VisibleCount
    {
        get
        {
            int count = 0;
            foreach (Ghost ghost in ghosts)
                if (ghost.visible) count++;
            return count;
        }
    }

    public static void Play(GameObject owner, float seconds, Color? color = null)
    {
        if (owner != null && owner.TryGetComponent(out AfterImage trail) && trail.isActiveAndEnabled)
            trail.Begin(seconds, color ?? trail.color);
    }

    private void Awake()
    {
        combat = GetComponent<PlayerCombat>();
        block  = new MaterialPropertyBlock();
    }

    private void Begin(float seconds, Color tint)
    {
        until        = Time.time + seconds;
        current      = tint;
        lastPosition = Vector3.positiveInfinity; // a primeira sai já
        if (skin == null)
            foreach (SkinnedMeshRenderer candidate in GetComponentsInChildren<SkinnedMeshRenderer>())
                if (candidate.enabled)
                {
                    skin = candidate;
                    break;
                }
        weaponParts.Clear();
        if (combat != null && combat.Weapon != null)
        {
            combat.Weapon.GetComponentsInChildren(weaponParts);
            if (combat.Weapon.offhand != null && !combat.Weapon.offhand.transform.IsChildOf(combat.Weapon.transform))
                weaponParts.AddRange(combat.Weapon.offhand.GetComponentsInChildren<MeshFilter>());
        }
    }

    private void LateUpdate()
    {
        float dt = Time.deltaTime;
        if (Time.time < until && skin != null && (transform.position - lastPosition).sqrMagnitude >= spacing * spacing)
        {
            lastPosition = transform.position;
            Capture();
        }
        foreach (Ghost ghost in ghosts)
        {
            if (!ghost.visible)
                continue;
            ghost.age += dt;
            float left = 1f - ghost.age / Mathf.Max(0.01f, lifetime);
            if (left <= 0f)
            {
                Show(ghost, false);
                continue;
            }
            // Material aditivo: escurecer é o mesmo que ficar transparente
            block.SetColor(BaseColorId, ghost.color * (left * left));
            foreach (MeshRenderer part in ghost.renderers)
                part.SetPropertyBlock(block);
        }
    }

    private void Capture()
    {
        if (ghosts.Count == 0 && !Build())
            return;
        Ghost ghost = ghosts[next];
        next = (next + 1) % ghosts.Count;
        ghost.age   = 0f;
        ghost.color = current;
        skin.BakeMesh(ghost.body, true);
        ghost.filters[0].sharedMesh = ghost.body;
        Match(ghost.filters[0].transform, skin.transform);
        ghost.renderers[0].enabled = true;
        for (int i = 1; i < MaxParts; i++)
        {
            MeshFilter part = i - 1 < weaponParts.Count ? weaponParts[i - 1] : null;
            bool shown = part != null && part.gameObject.activeInHierarchy && part.TryGetComponent(out MeshRenderer source) && source.enabled;
            ghost.renderers[i].enabled = shown;
            if (!shown)
                continue;
            ghost.filters[i].sharedMesh = part.sharedMesh;
            Match(ghost.filters[i].transform, part.transform);
        }
        ghost.visible = true;
    }

    private static void Match(Transform to, Transform from)
    {
        to.SetPositionAndRotation(from.position, from.rotation);
        to.localScale = from.lossyScale;
    }

    private static void Show(Ghost ghost, bool on)
    {
        ghost.visible = on;
        foreach (MeshRenderer part in ghost.renderers)
            part.enabled = on;
    }

    // Fora da hierarquia do personagem: as silhuetas ficam para trás, e nada que procura as malhas dele as encontra
    private bool Build()
    {
        material = HitEffects.NewMaterial(Texture2D.whiteTexture);
        if (material == null)
            return false;
        root = new GameObject("After Images").transform;
        for (int g = 0; g < MaxGhosts; g++)
        {
            var ghost = new Ghost { body = new Mesh { name = "After Image" } };
            ghost.body.MarkDynamic();
            for (int i = 0; i < MaxParts; i++)
            {
                var go = new GameObject(i == 0 ? "Body" : "Weapon", typeof(MeshFilter), typeof(MeshRenderer));
                go.transform.SetParent(root, false);
                ghost.filters[i]   = go.GetComponent<MeshFilter>();
                ghost.renderers[i] = go.GetComponent<MeshRenderer>();
                ghost.renderers[i].shadowCastingMode = ShadowCastingMode.Off;
                ghost.renderers[i].receiveShadows    = false;
                ghost.renderers[i].enabled           = false;
                // O corpo pode ter mais de um material: todos viram a mesma silhueta
                int slots = i == 0 && skin.sharedMesh != null ? skin.sharedMesh.subMeshCount : 1;
                var materials = new Material[slots];
                for (int m = 0; m < slots; m++)
                    materials[m] = material;
                ghost.renderers[i].sharedMaterials = materials;
            }
            ghosts.Add(ghost);
        }
        return true;
    }

    private void OnDisable()
    {
        until = 0f;
        foreach (Ghost ghost in ghosts)
            if (ghost.renderers[0] != null)
                Show(ghost, false);
    }

    private void OnDestroy()
    {
        foreach (Ghost ghost in ghosts)
            Destroy(ghost.body);
        if (material != null)
            Destroy(material);
        if (root != null)
            Destroy(root.gameObject);
    }
}
