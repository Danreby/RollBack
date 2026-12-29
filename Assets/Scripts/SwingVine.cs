using UnityEngine;

// Cipó: pende deste ponto e serve para balançar como as barras, com o pivô lá em cima. É uma corda de nós (Verlet): da ponta
// presa até as mãos ela fica esticada por quem se pendura, dali para baixo fica solta, e largada balança sozinha até parar.
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class SwingVine : SwingPoint
{
    [Tooltip("Comprimento (m) do cipó, a partir deste ponto")]
    public float length = 6.5f;
    [Tooltip("Raio (m): as mãos das animações fecham em volta de 4,5 cm")]
    public float radius = 0.045f;
    [Tooltip("Folhas por metro")]
    public float leaves = 4f;
    [Tooltip("Força da brisa com o cipó solto")]
    public float breeze = 0.5f;

    private const float Spacing = 0.3f, Weight = 30f, Drag = 0.45f;
    private const float TopMargin = 0.6f, EndMargin = 0.55f;    // perto do galho e na ponta não cabem as mãos
    private const float Guided = 0.32f;                         // trecho entre as duas mãos, que segue o corpo
    private const int Sides = 7, StrandSides = 5, Detail = 2, Iterations = 14;

    private Vector3[] nodes, before, from;
    private float step, lastPart;
    private int heldFrame = -1;
    private Vector3 hand, along;
    private float grip, hold, seed;

    private Transform view;
    private Mesh mesh;
    private Vector3[] vertices, normals, path;
    private Vector4[] leafData;     // x: posição ao longo do cipó, y: ângulo em volta, z: tamanho, w: caimento

    public float MinGrip => TopMargin;
    public float MaxGrip => length - EndMargin;
    public bool IsHeld => heldFrame == Time.frameCount;
    public Vector3 Tip => nodes[nodes.Length - 1];

    private void Awake()
    {
        int count = Mathf.Max(4, Mathf.RoundToInt(length / Spacing) + 1);
        step   = length / (count - 1);
        nodes  = new Vector3[count];
        before = new Vector3[count];
        from   = new Vector3[count];
        for (int i = 0; i < count; i++)
            nodes[i] = before[i] = transform.position + Vector3.down * (step * i);
        seed = Mathf.Repeat(transform.position.x * 1.7f + transform.position.z * 2.3f, 10f);
        BuildMesh();
    }

    private void OnDestroy()
    {
        if (mesh != null)
            Destroy(mesh);
    }

    public override Vector3 ClosestPoint(Vector3 position)
    {
        return transform.position + Vector3.down * Mathf.Clamp(transform.position.y - position.y, MinGrip, MaxGrip);
    }

    protected override Vector3 ClosestNow(Vector3 position)
    {
        Vector3 closest = ClosestPoint(position);
        float best = float.MaxValue;
        for (int i = 1; i < nodes.Length; i++)
        {
            if (step * i < MinGrip || step * (i - 1) > MaxGrip)
                continue;
            Vector3 segment = nodes[i] - nodes[i - 1];
            float low  = Mathf.Max(0f, MinGrip / step - (i - 1)), high = Mathf.Min(1f, MaxGrip / step - (i - 1));
            Vector3 p  = nodes[i - 1] + segment * Mathf.Clamp(Vector3.Dot(position - nodes[i - 1], segment) / segment.sqrMagnitude, low, high);
            float d    = (p - position).sqrMagnitude;
            if (d >= best)
                continue;
            best    = d;
            closest = p;
        }
        return closest;
    }

    // Chamado a cada quadro por quem está pendurado: a mão de cima, para onde vai o corpo dali para baixo e quanto cipó há até ela
    public void Hold(Vector3 hand, Vector3 along, float grip)
    {
        heldFrame  = Time.frameCount;
        this.hand  = hand;
        this.along = along;
        this.grip  = grip;
    }

    // Distância (m) de um ponto até o cipó
    public float DistanceTo(Vector3 position)
    {
        float best = float.MaxValue;
        for (int i = 1; i < nodes.Length; i++)
        {
            Vector3 segment = nodes[i] - nodes[i - 1];
            float t = Mathf.Clamp01(Vector3.Dot(position - nodes[i - 1], segment) / segment.sqrMagnitude);
            best = Mathf.Min(best, Vector3.Distance(position, nodes[i - 1] + segment * t));
        }
        return best;
    }

    private void LateUpdate()
    {
        float dt = Mathf.Min(Time.deltaTime, 0.05f);
        if (dt <= 0f)
            return;
        hold = IsHeld ? Mathf.MoveTowards(hold, 1f, dt / 0.1f) : 0f;
        Simulate(dt);
        if (view == null && Camera.main != null)
            view = Camera.main.transform;
        UpdateMesh();
    }

    private void Simulate(float dt)
    {
        Vector3 anchor = transform.position;
        int pinned = 0;                 // nós que não são livres
        if (hold > 0f)
            while (pinned + 1 < nodes.Length && step * (pinned + 1) <= grip + Guided)
                pinned++;
        System.Array.Copy(nodes, from, nodes.Length);
        int parts  = Mathf.Max(1, Mathf.CeilToInt(dt * 120f));
        float h    = dt / parts;
        float keep = Mathf.Exp(-Drag * h) * (lastPart > 0f ? h / lastPart : 1f);
        lastPart   = h;
        for (int part = 1; part <= parts; part++)
        {
            float time = Time.time + seed;
            Vector3 force = Vector3.down * Weight + new Vector3(Mathf.Sin(time * 0.9f), 0f, Mathf.Cos(time * 0.63f)) * breeze;
            for (int i = pinned + 1; i < nodes.Length; i++)
            {
                Vector3 moved = (nodes[i] - before[i]) * keep;
                before[i] = nodes[i];
                nodes[i] += moved + force * (h * h);
            }
            keep = Mathf.Exp(-Drag * h);
            for (int i = 0; i <= pinned; i++)
            {
                float s = step * i;
                Vector3 target = i == 0 ? anchor : s <= grip ? Vector3.Lerp(anchor, hand, s / grip) : hand + along * (s - grip);
                target    = i == 0 ? anchor : Vector3.Lerp(from[i], target, hold);
                before[i] = Vector3.Lerp(from[i], target, (part - 1f) / parts);
                nodes[i]  = Vector3.Lerp(from[i], target, (float)part / parts);
            }
            for (int n = 0; n < Iterations; n++)
                for (int i = pinned + 1; i < nodes.Length; i++)
                {
                    Vector3 gap  = nodes[i] - nodes[i - 1];
                    float size   = Mathf.Max(gap.magnitude, 1e-4f);
                    Vector3 fix  = gap * ((size - step) / size);
                    bool fixedUp = i - 1 <= pinned;
                    nodes[i] -= fixedUp ? fix : fix * 0.5f;
                    if (!fixedUp)
                        nodes[i - 1] += fix * 0.5f;
                }
        }
    }

    // ---- Malha: o tronco, um broto enrolado nele e as folhas ----

    private void BuildMesh()
    {
        int rings = (nodes.Length - 1) * Detail + 1;
        path = new Vector3[rings];
        int count = Mathf.RoundToInt(length * leaves);
        leafData = new Vector4[count];
        var random = new System.Random(Mathf.RoundToInt(seed * 1000f));
        float Next(float a, float b) => Mathf.Lerp(a, b, (float)random.NextDouble());
        for (int i = 0; i < count; i++)
        {
            // As da ponta formam um tufo
            float s = i < count / 5 ? length - Next(0f, 0.35f) : length * Mathf.Clamp01((i + Next(-0.4f, 0.4f)) / count);
            leafData[i] = new Vector4(s, Next(0f, 360f), Next(0.13f, 0.24f), Next(-0.2f, 0.9f));
        }

        int tube = rings * (Sides + 1), strand = rings * (StrandSides + 1);
        vertices = new Vector3[tube + strand + count * 8];
        normals  = new Vector3[vertices.Length];
        var uv   = new Vector2[vertices.Length];
        var wood = new int[(rings - 1) * (Sides + StrandSides) * 6];
        var leaf = new int[count * 12];
        int w = 0;
        void Tube(int start, int sides, float repeat)
        {
            for (int r = 0; r < rings; r++)
                for (int k = 0; k <= sides; k++)
                {
                    int v = start + r * (sides + 1) + k;
                    uv[v] = new Vector2((float)k / sides, step / Detail * r * repeat);
                    if (r == rings - 1 || k == sides)
                        continue;
                    int up = v + sides + 1;
                    wood[w++] = v; wood[w++] = v + 1; wood[w++] = up;
                    wood[w++] = v + 1; wood[w++] = up + 1; wood[w++] = up;
                }
        }
        Tube(0, Sides, 1.6f);
        Tube(tube, StrandSides, 3f);
        for (int i = 0; i < count; i++)
        {
            int v = tube + strand + i * 8, t = i * 12;
            for (int face = 0; face < 2; face++, v += 4, t += 6)
            {
                uv[v] = new Vector2(0.5f, 0f); uv[v + 1] = new Vector2(0f, 0.5f); uv[v + 2] = new Vector2(0.5f, 1f); uv[v + 3] = new Vector2(1f, 0.5f);
                leaf[t] = v; leaf[t + 1] = v + (face == 0 ? 1 : 2); leaf[t + 2] = v + (face == 0 ? 2 : 1);
                leaf[t + 3] = v; leaf[t + 4] = v + (face == 0 ? 2 : 3); leaf[t + 5] = v + (face == 0 ? 3 : 2);
            }
        }

        mesh = new Mesh { name = "Cipó", hideFlags = HideFlags.DontSave };
        mesh.MarkDynamic();
        UpdateShape();
        mesh.vertices = vertices;
        mesh.normals  = normals;
        mesh.uv       = uv;
        mesh.subMeshCount = 2;
        mesh.SetTriangles(wood, 0);
        mesh.SetTriangles(leaf, 1);
        mesh.RecalculateTangents();
        mesh.bounds = new Bounds(Vector3.zero, Vector3.one * (length * 2.4f));
        GetComponent<MeshFilter>().sharedMesh = mesh;
    }

    // Rente à câmera ele taparia a tela: ali afina até sumir
    private float Slim(Vector3 eye, Vector3 point) => view == null ? 1f : Mathf.InverseLerp(1.2f, 2.8f, Vector3.Distance(eye, point));

    private void UpdateMesh()
    {
        UpdateShape();
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
    }

    private void UpdateShape()
    {
        Matrix4x4 local = transform.worldToLocalMatrix;
        int rings = path.Length;
        for (int r = 0; r < rings; r++)
        {
            int i   = Mathf.Min(r / Detail, nodes.Length - 2);
            float t = (float)(r - i * Detail) / Detail;
            Vector3 a = nodes[Mathf.Max(0, i - 1)], b = nodes[i], c = nodes[i + 1], d = nodes[Mathf.Min(nodes.Length - 1, i + 2)];
            path[r] = local.MultiplyPoint3x4(0.5f * (2f * b + (c - a) * t + (2f * a - 5f * b + 4f * c - d) * (t * t) + (3f * b - a - 3f * c + d) * (t * t * t)));
        }
        int tube = rings * (Sides + 1), strand = rings * (StrandSides + 1);
        Vector3 side = Vector3.right, eye = view != null ? local.MultiplyPoint3x4(view.position) : Vector3.zero;
        float gap = step / Detail;
        for (int r = 0; r < rings; r++)
        {
            Vector3 down = (path[Mathf.Min(rings - 1, r + 1)] - path[Mathf.Max(0, r - 1)]).normalized;
            side = Vector3.ProjectOnPlane(side, down).normalized;       // sem torção de um anel para o outro
            Vector3 front = Vector3.Cross(down, side);
            float end  = Mathf.Clamp01((length - gap * r) / 0.7f);
            float wide = radius * Mathf.Lerp(0.35f, 1f, end) * (1f + 0.1f * Mathf.Sin(r * 1.9f + seed)) * Slim(eye, path[r]);
            Ring(r * (Sides + 1), Sides, path[r], side, front, wide);
            float turn = gap * r * 6f + seed;
            Vector3 beside = side * Mathf.Cos(turn) + front * Mathf.Sin(turn);
            Ring(tube + r * (StrandSides + 1), StrandSides, path[r] + beside * wide, side, front, wide * 0.38f);
        }
        for (int i = 0; i < leafData.Length; i++)
        {
            Vector4 leaf  = leafData[i];
            int r         = Mathf.Clamp(Mathf.RoundToInt(leaf.x / gap), 0, rings - 1);
            leaf.z       *= Slim(eye, path[r]);
            Vector3 down  = (path[Mathf.Min(rings - 1, r + 1)] - path[Mathf.Max(0, r - 1)]).normalized;
            Vector3 right = Vector3.ProjectOnPlane(Vector3.right, down).normalized;
            Vector3 outward  = Quaternion.AngleAxis(leaf.y, down) * right;
            Vector3 stem  = (outward + down * leaf.w).normalized;
            Vector3 flat  = Vector3.Cross(stem, down).normalized;
            Vector3 top   = Vector3.Cross(flat, stem);
            if (top.y < 0f)
            {
                top  = -top;
                flat = -flat;
            }
            Vector3 root  = path[r] + outward * (radius * 0.6f);
            Vector3 mid   = root + stem * (leaf.z * 0.5f) + top * (leaf.z * 0.1f);
            int next = tube + strand + i * 8;
            for (int face = 0; face < 2; face++)
            {
                vertices[next]     = root;
                vertices[next + 1] = mid - flat * (leaf.z * 0.27f);
                vertices[next + 2] = root + stem * leaf.z - top * (leaf.z * 0.12f);
                vertices[next + 3] = mid + flat * (leaf.z * 0.27f);
                for (int k = 0; k < 4; k++)
                    normals[next + k] = face == 0 ? top : -top;
                next += 4;
            }
        }
    }

    private void Ring(int start, int sides, Vector3 center, Vector3 side, Vector3 front, float size)
    {
        for (int k = 0; k <= sides; k++)
        {
            float a = 2f * Mathf.PI * k / sides;
            Vector3 n = side * Mathf.Cos(a) + front * Mathf.Sin(a);
            vertices[start + k] = center + n * size;
            normals[start + k]  = n;
        }
    }

    private void OnDrawGizmos()
    {
        Gizmos.color = Color.green;
        Gizmos.DrawLine(transform.position, transform.position + Vector3.down * length);
    }
}
