using UnityEngine;
using UnityEngine.Rendering;

// Cachecol: uma volta no pescoço e duas pontas soltas nas costas. É a parte do personagem que mais mostra a
// velocidade para quem olha de trás: parado cai pelas costas, correndo sobe, na disparada estica quase na
// horizontal e treme, e nas viradas, nos golpes e nas quedas chega sempre um pouco depois do corpo.
//
// Cada ponta é uma corrente de pontos (integração de Verlet) puxada pelo pescoço, com peso, arrasto do ar e
// colisão com o corpo. O arrasto usa a velocidade de cada ponto em relação ao ar, então ninguém precisa dizer
// que o personagem está correndo: basta ele se mover.
[DefaultExecutionOrder(95)] // depois da pose final do frame
public class Scarf : MonoBehaviour
{
    [Tooltip("Tecido (URP/Lit)")]
    public Material material;
    [Tooltip("Comprimento (m) de cada ponta")]
    public Vector2 lengths = new Vector2(1.35f, 1.1f);
    [Tooltip("Largura (m) no pescoço e na ponta")]
    public Vector2 width = new Vector2(0.17f, 0.25f);
    [Range(4, 20)] public int segments = 13;

    [Header("Movimento")]
    public float gravity = 11f;
    [Tooltip("Arrasto do ar: maior = estica antes")]
    public float drag = 2.6f;
    [Tooltip("Tremor do tecido: aceleração por m/s de vento")]
    public float flutter = 2.4f;
    [Tooltip("Ondas por segundo a cada m/s de vento")]
    public float flutterRate = 0.42f;
    [Tooltip("Brisa quando parado (m/s)")]
    public Vector3 breeze = new Vector3(0.5f, 0f, 0.25f);

    private const float Step = 1f / 90f;
    private const int MaxSteps = 6;
    private const int Iterations = 6;

    private class Tail
    {
        public Vector3[] point, last;
        public Vector3 side;      // eixo da largura no pescoço, levado ao longo da corrente
        public float segment, offset, phase;
    }

    private Tail[] tails;
    private Transform neck, chest, hips, head;
    private Vector3 anchorLocal;  // ponto da nuca no espaço do tronco
    private Vector3 rightLocal;
    private Mesh mesh;
    private Vector3[] vertices, normals;
    private GameObject cloth, wrap;
    private Mesh wrapMesh;
    private Vector3 lastAnchor;
    private float pending;
    private ThirdPersonController movement;

    // Direção média das pontas (nuca até o fim), para testes
    public Vector3 Stream => tails == null ? Vector3.zero : tails[0].point[segments] - tails[0].point[0];

    private void Start()
    {
        var animator = GetComponent<Animator>();
        movement = GetComponent<ThirdPersonController>();
        if (animator == null || !animator.isHuman || material == null)
        {
            enabled = false;
            return;
        }
        neck  = animator.GetBoneTransform(HumanBodyBones.Neck);
        head  = animator.GetBoneTransform(HumanBodyBones.Head);
        hips  = animator.GetBoneTransform(HumanBodyBones.Hips);
        chest = animator.GetBoneTransform(HumanBodyBones.UpperChest);
        if (chest == null)
            chest = animator.GetBoneTransform(HumanBodyBones.Chest);
        if (neck == null || head == null || hips == null || chest == null)
        {
            enabled = false;
            return;
        }

        // A nuca vista do tronco, medida na pose de agora: o rosto e o peito apontam para a frente da raiz
        Vector3 nape = neck.position + (head.position - neck.position) * 0.12f - transform.forward * 0.12f;
        anchorLocal  = chest.InverseTransformPoint(nape);
        rightLocal   = chest.InverseTransformDirection(transform.right);

        tails = new Tail[2];
        for (int t = 0; t < 2; t++)
        {
            tails[t] = new Tail
            {
                point   = new Vector3[segments + 1],
                last    = new Vector3[segments + 1],
                segment = lengths[t] / segments,
                offset  = t == 0 ? -0.05f : 0.06f,
                phase   = t * 2.1f,
            };
        }
        BuildCloth();
        BuildWrap();
        ResetCloth();
        if (movement != null)
            movement.Teleported += ResetCloth;
    }

    private void OnEnable()
    {
        SetVisible(true);
        if (tails != null)
            ResetCloth();
    }

    private void OnDisable() => SetVisible(false);

    private void SetVisible(bool visible)
    {
        if (cloth != null) cloth.SetActive(visible);
        if (wrap != null)  wrap.SetActive(visible);
    }

    private void OnDestroy()
    {
        if (movement != null)
            movement.Teleported -= ResetCloth;
        if (cloth != null) Destroy(cloth);
        if (wrap != null)  Destroy(wrap);
        Destroy(mesh);
        Destroy(wrapMesh);
    }

    private Vector3 Anchor(Tail tail) => chest.TransformPoint(anchorLocal) + chest.TransformDirection(rightLocal) * tail.offset;

    // Pendurado reto pelas costas (início e teleporte)
    public void ResetCloth()
    {
        if (tails == null)
            return;
        foreach (Tail tail in tails)
        {
            Vector3 start = Anchor(tail);
            for (int i = 0; i <= segments; i++)
                tail.point[i] = tail.last[i] = start + (Vector3.down * 0.92f - transform.forward * 0.38f) * (tail.segment * i);
        }
        lastAnchor = Anchor(tails[0]);
        pending    = 0f;
    }

    private void LateUpdate()
    {
        float dt = Time.deltaTime;
        Vector3 anchor = Anchor(tails[0]);
        // Voltou no tempo ou mudou de lugar de uma vez: sem isto o tecido atravessaria o mapa esticado
        if ((anchor - lastAnchor).sqrMagnitude > 2.5f * 2.5f)
            ResetCloth();

        pending = Mathf.Min(pending + dt, Step * MaxSteps);
        int steps = Mathf.FloorToInt(pending / Step);
        pending -= steps * Step;
        for (int s = 1; s <= steps; s++)
            foreach (Tail tail in tails)
                Simulate(tail, Vector3.Lerp(lastAnchor, anchor, (float)s / steps) - anchor);
        if (steps > 0)
            lastAnchor = anchor;

        // A nuca sempre no lugar exato deste frame, mesmo sem passo de simulação
        foreach (Tail tail in tails)
        {
            Vector3 shift = Anchor(tail) - tail.point[0];
            tail.point[0] += shift;
            tail.point[1] += shift * 0.5f;
        }
        Draw();
    }

    // back: onde a nuca estava neste passo, em relação à posição final do frame
    private void Simulate(Tail tail, Vector3 back)
    {
        Vector3[] point = tail.point, last = tail.last;
        point[0] = last[0] = Anchor(tail) + back;

        float time = Time.time;
        Vector3 wind = breeze * (0.6f + 0.4f * Mathf.Sin(time * 0.7f + tail.phase));
        for (int i = 1; i <= segments; i++)
        {
            Vector3 velocity = (point[i] - last[i]) / Step;
            Vector3 air      = wind - velocity;
            float speed      = air.magnitude;
            Vector3 along    = (point[i] - point[i - 1]).normalized;
            // O tecido treme de lado e para cima numa onda que corre da nuca para a ponta
            float free  = (float)i / segments;
            float wave  = time * (2f + speed * flutterRate) * 6.283f - i * 0.75f + tail.phase;
            Vector3 lift = Vector3.Cross(along, tail.side);
            Vector3 shake = (lift * Mathf.Sin(wave) + tail.side * (0.55f * Mathf.Sin(wave * 0.63f + 1.3f))) * (flutter * speed * free);

            Vector3 acceleration = Vector3.down * gravity + air * (drag * (0.7f + 0.3f * free)) + shake;
            last[i]   = point[i];
            point[i] += velocity * (Step * 0.992f) + acceleration * (Step * Step);
        }

        for (int k = 0; k < Iterations; k++)
        {
            for (int i = 1; i <= segments; i++)
            {
                Vector3 link   = point[i] - point[i - 1];
                float distance = link.magnitude;
                if (distance < 1e-5f)
                    continue;
                Vector3 fix = link * ((distance - tail.segment) / distance);
                if (i == 1)
                    point[i] -= fix;
                else
                {
                    point[i]     -= fix * 0.5f;
                    point[i - 1] += fix * 0.5f;
                }
            }
            Collide(point);
        }
    }

    // Tronco e cabeça empurram o tecido para fora; o chão segura as pontas
    private void Collide(Vector3[] point)
    {
        Vector3 low = hips.position, high = neck.position;
        Vector3 axis = high - low;
        float squared = Mathf.Max(1e-4f, axis.sqrMagnitude);
        float floor = transform.position.y + 0.04f;
        for (int i = 1; i <= segments; i++)
        {
            Vector3 p = point[i];
            float t   = Mathf.Clamp(Vector3.Dot(p - low, axis) / squared, -0.35f, 0.92f);
            Push(ref p, low + axis * t, 0.2f);
            Push(ref p, head.position + axis.normalized * 0.12f, 0.17f);
            if (p.y < floor)
                p.y = floor;
            point[i] = p;
        }
    }

    private static void Push(ref Vector3 point, Vector3 center, float radius)
    {
        Vector3 away = point - center;
        float d2 = away.sqrMagnitude;
        if (d2 < radius * radius && d2 > 1e-6f)
            point = center + away * (radius / Mathf.Sqrt(d2));
    }

    // Uma fita por ponta, com frente e verso (as normais de cada lado iluminam certo)
    private void BuildCloth()
    {
        int rows = segments + 1;
        vertices = new Vector3[tails.Length * rows * 4];
        normals  = new Vector3[vertices.Length];
        var uv = new Vector2[vertices.Length];
        var triangles = new int[tails.Length * segments * 12];
        int k = 0;
        for (int t = 0; t < tails.Length; t++)
            for (int i = 0; i < rows; i++)
            {
                int v = (t * rows + i) * 4;
                for (int c = 0; c < 4; c++)
                    uv[v + c] = new Vector2(c % 2, (float)i / segments);
                if (i == segments)
                    continue;
                int n = v + 4;
                triangles[k++] = v;     triangles[k++] = n;     triangles[k++] = v + 1;
                triangles[k++] = v + 1; triangles[k++] = n;     triangles[k++] = n + 1;
                triangles[k++] = v + 2; triangles[k++] = v + 3; triangles[k++] = n + 2;
                triangles[k++] = v + 3; triangles[k++] = n + 3; triangles[k++] = n + 2;
            }
        mesh = new Mesh { name = "Scarf" };
        mesh.MarkDynamic();
        mesh.vertices  = vertices;
        mesh.normals   = normals;
        mesh.uv        = uv;
        mesh.triangles = triangles;
        cloth = NewRenderer("Scarf Tails", null, mesh);
    }

    private void Draw()
    {
        int rows = segments + 1;
        for (int t = 0; t < tails.Length; t++)
        {
            Tail tail  = tails[t];
            tail.side  = chest.TransformDirection(rightLocal).normalized;
            Vector3 side = tail.side;
            for (int i = 0; i < rows; i++)
            {
                Vector3 along = (tail.point[Mathf.Min(i + 1, segments)] - tail.point[Mathf.Max(i - 1, 0)]).normalized;
                Vector3 flat  = side - along * Vector3.Dot(side, along);
                if (flat.sqrMagnitude > 1e-4f)
                    side = flat.normalized;
                float f      = (float)i / segments;
                float half   = 0.5f * Mathf.Lerp(width.x, width.y, f) * (1f - 0.12f * Mathf.Sin(f * 9f + tail.phase));
                Vector3 up   = Vector3.Cross(along, side);
                int v        = (t * rows + i) * 4;
                vertices[v]     = vertices[v + 2] = tail.point[i] - side * half;
                vertices[v + 1] = vertices[v + 3] = tail.point[i] + side * half;
                normals[v]      = normals[v + 1]  = up;
                normals[v + 2]  = normals[v + 3]  = -up;
            }
        }
        mesh.vertices = vertices;
        mesh.normals  = normals;
        mesh.bounds   = new Bounds(tails[0].point[0], Vector3.one * 5f);
    }

    // A volta do pescoço: um anel de tecido irregular, preso ao tronco
    private void BuildWrap()
    {
        const int around = 26, tube = 9;
        var v   = new Vector3[around * tube];
        var tri = new int[around * tube * 6];
        int k = 0;
        for (int a = 0; a < around; a++)
        {
            float angle  = a * Mathf.PI * 2f / around;
            var outward  = new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle));
            float fold   = Mathf.Sin(angle * 3f + 0.6f) * 0.5f + Mathf.Sin(angle * 5f) * 0.3f;
            float radius = 0.115f + 0.012f * outward.z;
            float height = -0.035f * outward.z + 0.01f * fold; // cai na frente, sobe na nuca
            for (int b = 0; b < tube; b++)
            {
                float r = b * Mathf.PI * 2f / tube;
                float thick = 0.052f + 0.009f * Mathf.Sin(r * 2f + angle * 4f) + 0.006f * fold;
                v[a * tube + b] = outward * (radius + Mathf.Cos(r) * thick * 0.8f) + Vector3.up * (height + Mathf.Sin(r) * thick * 1.15f);
                int a2 = (a + 1) % around, b2 = (b + 1) % tube;
                tri[k++] = a * tube + b;  tri[k++] = a * tube + b2;  tri[k++] = a2 * tube + b;
                tri[k++] = a2 * tube + b; tri[k++] = a * tube + b2;  tri[k++] = a2 * tube + b2;
            }
        }
        wrapMesh = new Mesh { name = "Scarf Wrap", vertices = v, triangles = tri };
        wrapMesh.RecalculateNormals();
        wrapMesh.RecalculateBounds();
        wrap = NewRenderer("Scarf Wrap", chest, wrapMesh);
        Vector3 up = (head.position - neck.position).normalized;
        wrap.transform.SetPositionAndRotation(neck.position + up * 0.035f, Quaternion.LookRotation(Vector3.ProjectOnPlane(transform.forward, up), up));
        Vector3 scale = chest.lossyScale;
        wrap.transform.localScale = new Vector3(1f / scale.x, 1f / scale.y, 1f / scale.z);
    }

    private GameObject NewRenderer(string objectName, Transform parent, Mesh shared)
    {
        var go = new GameObject(objectName);
        go.layer = gameObject.layer;
        if (parent != null)
            go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = shared;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial    = material;
        r.shadowCastingMode = ShadowCastingMode.On;
        return go;
    }
}
