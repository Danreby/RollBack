using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Cachecol: uma volta no pescoço e duas pontas soltas nas costas. É a parte do personagem que mais mostra a
// velocidade para quem olha de trás: parado cai pelas costas, correndo sobe, na disparada estica quase na
// horizontal e treme, e nas viradas, nos golpes e nas quedas chega sempre um pouco depois do corpo.
//
// A volta é moldada na pele do personagem: a distância até o pescoço é medida em cada ângulo e altura, e cada ponto
// dela herda os pesos de osso da pele que cobre. Por isso dobra junto com o pescoço e não entra nele.
// As pontas são um tecido de pontos (integração de Verlet) presos por baixo da volta, com peso, arrasto do ar e
// colisão com a pele (BodySurface). O arrasto usa a velocidade de cada ponto em relação ao ar, então ninguém precisa
// dizer que o personagem está correndo: basta ele se mover.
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

    [Header("Volta no pescoço")]
    [Tooltip("Altura (m) do meio da volta em relação ao osso do pescoço: na frente, nos lados e na nuca")]
    public Vector3 wrapHeight = new Vector3(-0.035f, 0.03f, 0.055f);
    [Tooltip("Metade da altura (m) e grossura (m) do tecido enrolado")]
    public Vector2 wrapSize = new Vector2(0.058f, 0.05f);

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
    private const int Columns = 5;              // pontos na largura de cada ponta
    private const int Around = 40, Tube = 10;   // volta: ângulos e pontos da seção
    private const int NearLimit = 72;           // amostras de pele guardadas por ponto

    private class Tail
    {
        public Vector3[] point, last;           // linha * Columns + coluna
        public Vector3[] shown;
        public Vector3[] root, rootBefore;      // onde a primeira linha se prende, neste frame e no anterior
        public Vector3[] restRoot;
        public BodySurface.Skin[] rootSkin;
        public int[] rootWrap;                  // ponto da volta que cobre cada raiz
        public int[] near, nearCount;
        public float segment, phase, margin;
    }

    private Tail[] tails;
    private BodySurface body;
    private ThirdPersonController movement;
    private float pending;

    private Mesh mesh, wrapMesh;
    private GameObject cloth, wrap;
    private Vector3[] vertices, normals;
    private Vector3[] wrapRest, wrapVertices;
    private BodySurface.Skin[] wrapSkin;
    private float[] wrapMargin;                 // o lado de fora guarda a grossura do tecido: o ombro o empurra inteiro
    private int[] gathered, around;

    // Da nuca até o fim da ponta mais comprida, para testes
    public Vector3 Stream => tails == null ? Vector3.zero : tails[0].point[segments * Columns + Columns / 2] - tails[0].point[Columns / 2];
    // Tudo o que aparece do cachecol, no mundo, para testes
    public IEnumerable<Vector3> Surface
    {
        get
        {
            foreach (Vector3 v in wrapVertices)
                yield return v;
            foreach (Tail tail in tails)
                foreach (Vector3 v in tail.shown)
                    yield return v;
        }
    }

    private void Start()
    {
        var animator = GetComponent<Animator>();
        movement = GetComponent<ThirdPersonController>();
        SkinnedMeshRenderer skin = Body();
        if (animator == null || !animator.isHuman || material == null || skin == null)
        {
            enabled = false;
            return;
        }
        Transform neck = animator.GetBoneTransform(HumanBodyBones.Neck), head = animator.GetBoneTransform(HumanBodyBones.Head);
        if (neck == null || head == null)
        {
            enabled = false;
            return;
        }

        body = new BodySurface(skin);
        FitWrap(neck, head);
        foreach (BodySurface.Skin s in wrapSkin)
            body.Use(s);
        foreach (Tail tail in tails)
            foreach (BodySurface.Skin s in tail.rootSkin)
                body.Use(s);
        body.UpdatePose();
        wrap  = NewRenderer("Scarf Wrap", wrapMesh);
        cloth = NewRenderer("Scarf Tails", mesh = BuildCloth());
        gathered = new int[body.Count];
        around   = new int[body.Count];
        ResetCloth();
        if (movement != null)
            movement.Teleported += ResetCloth;
    }

    // A malha que aparece (as do pacote original continuam no personagem, desligadas)
    private SkinnedMeshRenderer Body()
    {
        SkinnedMeshRenderer best = null;
        foreach (SkinnedMeshRenderer r in GetComponentsInChildren<SkinnedMeshRenderer>())
            if (r.enabled && r.sharedMesh != null && r.sharedMesh.isReadable && (best == null || r.sharedMesh.vertexCount > best.sharedMesh.vertexCount))
                best = r;
        return best;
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

    // ---- A volta ----

    private float WrapHeight(float angle)
    {
        float front = Mathf.Cos(angle);     // 1 na frente, -1 na nuca
        return front > 0f ? Mathf.Lerp(wrapHeight.y, wrapHeight.x, front * front * (3f - 2f * front)) : Mathf.Lerp(wrapHeight.y, wrapHeight.z, -front);
    }

    private void FitWrap(Transform neck, Transform head)
    {
        // O pescoço não fica em volta do osso: na nuca há mais corpo do que na garganta
        Vector3 center = body.BindPosition(neck) + Vector3.back * 0.035f;
        List<int> near = body.TrianglesNear(center, 0.6f, head);

        var radius = new float[Around, Tube];
        var skins  = new BodySurface.Skin[Around * Tube];
        for (int a = 0; a < Around; a++)
        {
            float angle = a * Mathf.PI * 2f / Around;
            var outward = new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle));
            for (int b = 0; b < Tube; b++)
            {
                // Acima do que o corpo tem naquele ângulo (atrás da cabeça), vale a pele logo abaixo
                float height = WrapHeight(angle) + Mathf.Sin(b * Mathf.PI * 2f / Tube) * wrapSize.x;
                for (int down = 0; down < 12; down++, height -= 0.01f)
                    if (body.Measure(center + Vector3.up * height, outward, 0.3f, near, out radius[a, b], out skins[a * Tube + b]) && radius[a, b] > 0.05f)
                        break;
                radius[a, b] = Mathf.Clamp(radius[a, b], 0.085f, 0.2f);
            }
        }
        // O tecido não acompanha cada dobra da pele: passa por cima delas
        for (int pass = 0; pass < 8; pass++)
        {
            var before = (float[,])radius.Clone();
            for (int a = 0; a < Around; a++)
                for (int b = 0; b < Tube; b++)
                {
                    float side = (before[(a + 1) % Around, b] + before[(a + Around - 1) % Around, b]) * 0.5f;
                    float over = (before[a, (b + 1) % Tube] + before[a, (b + Tube - 1) % Tube]) * 0.5f;
                    // As primeiras passadas só enchem os vãos; as últimas também arredondam as pontas
                    float even = (before[a, b] + side * 2f + over) / 4f;
                    radius[a, b] = pass < 4 ? Mathf.Max(before[a, b], even) : even;
                }
        }

        wrapRest = new Vector3[Around * Tube];
        wrapSkin = new BodySurface.Skin[wrapRest.Length];
        wrapMargin = new float[wrapRest.Length];
        var mixed = new List<BodySurface.Skin>();
        var amounts = new List<float>();
        for (int a = 0; a < Around; a++)
        {
            float angle = a * Mathf.PI * 2f / Around;
            var outward = new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle));
            for (int b = 0; b < Tube; b++)
            {
                float r = b * Mathf.PI * 2f / Tube;
                // Duas passadas de tecido, uma por cima da outra, com dobras que correm em volta do pescoço
                float fold  = 0.10f * Mathf.Sin(r * 2f + angle + 0.6f) + 0.07f * Mathf.Sin(r * 3f - angle * 2f) + 0.05f * Mathf.Sin(angle * 5f + r);
                float thick = wrapSize.y * (0.5f + 0.5f * Mathf.Cos(r)) * (1f + 0.15f * Mathf.Cos(angle) + fold);
                wrapMargin[a * Tube + b] = 0.008f + thick * 0.7f;
                wrapRest[a * Tube + b] = center + outward * (radius[a, b] + 0.006f + thick) + Vector3.up * (WrapHeight(angle) + Mathf.Sin(r) * wrapSize.x * (1f + fold));

                mixed.Clear();
                amounts.Clear();
                for (int da = -2; da <= 2; da++)
                    for (int db = -1; db <= 1; db++)
                    {
                        mixed.Add(skins[(a + da + Around) % Around * Tube + (b + db + Tube) % Tube]);
                        amounts.Add(1f / (1f + da * da + db * db));
                    }
                wrapSkin[a * Tube + b] = BodySurface.Mix(mixed, amounts);
            }
        }
        BuildWrap();

        // As pontas saem de dentro da volta, na nuca, uma ao lado da outra
        tails = new Tail[2];
        for (int t = 0; t < 2; t++)
        {
            var tail = new Tail
            {
                point = new Vector3[(segments + 1) * Columns], last = new Vector3[(segments + 1) * Columns], shown = new Vector3[(segments + 1) * Columns],
                root  = new Vector3[Columns], rootBefore = new Vector3[Columns], restRoot = new Vector3[Columns], rootSkin = new BodySurface.Skin[Columns], rootWrap = new int[Columns],
                near  = new int[(segments + 1) * Columns * NearLimit], nearCount = new int[(segments + 1) * Columns],
                segment = lengths[t] / segments, phase = t * 2.1f, margin = 0.022f + 0.012f * t,
            };
            for (int c = 0; c < Columns; c++)
            {
                float at    = 180f + (t == 0 ? 17f : -17f) + ((float)c / (Columns - 1) - 0.5f) * -46f;    // da esquerda para a direita de quem usa
                float angle = at * Mathf.Deg2Rad;
                int a = Mathf.RoundToInt(at / 360f * Around) % Around, low = Tube * 3 / 4;
                var outward = new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle));
                tail.restRoot[c] = center + outward * (radius[a, low] + 0.012f + 0.010f * t) + Vector3.up * (WrapHeight(angle) - wrapSize.x * 0.35f);
                tail.rootSkin[c] = wrapSkin[a * Tube + low];
                tail.rootWrap[c] = a * Tube + low;
            }
            tails[t] = tail;
        }
    }

    private void BuildWrap()
    {
        var triangles = new int[Around * Tube * 6];
        int k = 0;
        for (int a = 0; a < Around; a++)
            for (int b = 0; b < Tube; b++)
            {
                int a2 = (a + 1) % Around, b2 = (b + 1) % Tube;
                triangles[k++] = a * Tube + b;  triangles[k++] = a2 * Tube + b; triangles[k++] = a * Tube + b2;
                triangles[k++] = a2 * Tube + b; triangles[k++] = a2 * Tube + b2; triangles[k++] = a * Tube + b2;
            }
        wrapVertices  = (Vector3[])wrapRest.Clone();
        wrapMesh = new Mesh { name = "Scarf Wrap" };
        wrapMesh.MarkDynamic();
        wrapMesh.vertices  = wrapVertices;
        wrapMesh.triangles = triangles;
    }

    // Segue a pele; o queixo e o ombro que chegam perto empurram o tecido
    private void DrawWrap()
    {
        // As vizinhas mudam a cada frame: num golpe o ombro sobe até um pedaço da volta que em repouso está longe dele
        for (int i = 0; i < wrapRest.Length; i++)
            wrapVertices[i] = body.ToWorld(wrapRest[i], wrapSkin[i]);
        int half = Around / 2 * Tube;
        int all = body.Gather((wrapVertices[0] + wrapVertices[half]) * 0.5f, 0.42f, gathered);
        for (int a = 0; a < Around; a++)
        {
            int row = a * Tube;
            int close = body.Near((wrapVertices[row] + wrapVertices[row + Tube / 2]) * 0.5f, 0.18f, gathered, all, around, 0, NearLimit);
            for (int i = row; i < row + Tube; i++)
            {
                Vector3 p = wrapVertices[i];
                for (int pass = 0; pass < 10; pass++)
                    if (!body.Push(ref p, wrapMargin[i], around, 0, close))
                        break;
                wrapVertices[i] = p;
            }
        }
        wrapMesh.vertices = wrapVertices;
        wrapMesh.RecalculateNormals();
        wrapMesh.bounds = new Bounds(wrapVertices[0], Vector3.one * 2f);
    }

    // ---- As pontas ----

    private void PlaceRoots()
    {
        foreach (Tail tail in tails)
            for (int c = 0; c < Columns; c++)
            {
                tail.rootBefore[c] = tail.root[c];
                // O ombro que levanta a volta leva junto a ponta presa nela
                int w = tail.rootWrap[c];
                tail.root[c] = body.ToWorld(tail.restRoot[c], tail.rootSkin[c]) + wrapVertices[w] - body.ToWorld(wrapRest[w], wrapSkin[w]);
            }
    }

    private float Width(int row) => Mathf.Lerp(width.x, width.y, (float)row / segments);

    // Pendurado reto pelas costas (início e teleporte)
    public void ResetCloth()
    {
        if (tails == null)
            return;
        body.UpdatePose();
        DrawWrap();
        PlaceRoots();
        foreach (Tail tail in tails)
        {
            Vector3 middle = tail.root[Columns / 2];
            for (int i = 0; i <= segments; i++)
                for (int c = 0; c < Columns; c++)
                {
                    float across = ((float)c / (Columns - 1) - 0.5f) * Width(i);
                    Vector3 p = i == 0 ? tail.root[c]
                        : middle + transform.right * across + (Vector3.down * 0.92f - transform.forward * 0.38f) * (tail.segment * i);
                    int k = i * Columns + c;
                    tail.point[k] = tail.last[k] = tail.shown[k] = p;
                }
            System.Array.Copy(tail.root, tail.rootBefore, Columns);
        }
        pending = 0f;
    }

    private void LateUpdate()
    {
        float dt = Time.deltaTime;
        body.UpdatePose();
        DrawWrap();
        PlaceRoots();
        // Voltou no tempo ou mudou de lugar de uma vez: sem isto o tecido atravessaria o mapa esticado
        if ((tails[0].root[0] - tails[0].rootBefore[0]).sqrMagnitude > 2.5f * 2.5f)
            ResetCloth();

        pending = Mathf.Min(pending + dt, Step * MaxSteps);
        int steps = Mathf.FloorToInt(pending / Step);
        pending -= steps * Step;
        foreach (Tail tail in tails)
        {
            Vector3 moved = tail.root[Columns / 2] - tail.rootBefore[Columns / 2];
            float reach = 0.18f + moved.magnitude * 0.5f;
            for (int i = 1; i <= segments; i++)
            {
                int row = i * Columns;
                Vector3 middle = (tail.point[row] + tail.point[row + Columns - 1]) * 0.5f + moved * 0.5f;
                int count = body.Gather(middle, reach + Width(i) * 0.55f, gathered);
                for (int k = row; k < row + Columns; k++)
                    tail.nearCount[k] = body.Near(tail.point[k] + moved * 0.5f, reach, gathered, count, tail.near, k * NearLimit, NearLimit);
            }
            for (int s = 1; s <= steps; s++)
                Simulate(tail, (float)s / steps, moved * ((float)s / steps - 1f));
        }
        DrawTails();
    }

    // t: parte do frame já andada; back: onde o corpo estava neste passo, em relação à pose final do frame
    private void Simulate(Tail tail, float t, Vector3 back)
    {
        Vector3[] point = tail.point, last = tail.last;
        for (int c = 0; c < Columns; c++)
            point[c] = last[c] = Vector3.Lerp(tail.rootBefore[c], tail.root[c], t);

        float time = Time.time;
        Vector3 wind = breeze * (0.6f + 0.4f * Mathf.Sin(time * 0.7f + tail.phase));
        for (int i = 1; i <= segments; i++)
        {
            float free = (float)i / segments;
            Vector3 side = (point[i * Columns + Columns - 1] - point[i * Columns]).normalized;
            for (int c = 0; c < Columns; c++)
            {
                int k = i * Columns + c;
                Vector3 velocity = (point[k] - last[k]) / Step;
                Vector3 air      = wind - velocity;
                float speed      = air.magnitude;
                Vector3 along    = (point[k] - point[k - Columns]).normalized;
                // O tecido treme de lado e para cima numa onda que corre da nuca para a ponta
                float wave  = time * (2f + speed * flutterRate) * 6.283f - i * 0.75f + c * 0.22f + tail.phase;
                Vector3 lift = Vector3.Cross(along, side);
                Vector3 shake = (lift * Mathf.Sin(wave) + side * (0.55f * Mathf.Sin(wave * 0.63f + 1.3f))) * (flutter * speed * free);

                Vector3 acceleration = Vector3.down * gravity + air * (drag * (0.7f + 0.3f * free)) + shake;
                last[k]   = point[k];
                point[k] += velocity * (Step * 0.992f) + acceleration * (Step * Step);
            }
        }

        float length = tail.segment;
        for (int n = 0; n < Iterations; n++)
        {
            for (int i = 1; i <= segments; i++)
            {
                float across = Width(i) / (Columns - 1), slant = Mathf.Sqrt(across * across + length * length);
                bool held = i == 1;
                int row = i * Columns;
                for (int c = 0; c < Columns; c++)
                {
                    Hold(point, row + c - Columns, row + c, length, held, 1f, false);
                    if (c > 0)
                    {
                        Hold(point, row + c - 1, row + c, across, false, 0.8f, false);
                        Hold(point, row - Columns + c - 1, row + c, slant, held, 0.35f, false);
                        Hold(point, row - Columns + c, row + c - 1, slant, held, 0.35f, false);
                    }
                }
                // Resiste a dobrar ao meio, na largura e no comprimento
                Hold(point, row, row + Columns - 1, across * (Columns - 1) * 0.93f, false, 0.6f, true);
                if (i > 1)
                    for (int c = 0; c < Columns; c += 2)
                    {
                        Hold(point, row - 2 * Columns + c, row + c, length * 1.8f, i == 2, 0.5f, true);
                        if (i > 2)
                            Hold(point, row - 3 * Columns + c, row + c, length * 2.2f, i == 3, 0.3f, true);
                    }
            }
            if (n % 3 == 2)
                Collide(tail, back);
        }
    }

    // Dois pontos à distância 'rest'. held: o primeiro está preso; stretch: só afasta, nunca puxa
    private static void Hold(Vector3[] point, int a, int b, float rest, bool held, float strength, bool stretch)
    {
        Vector3 link = point[b] - point[a];
        float d = link.magnitude;
        if (d < 1e-5f || stretch && d > rest)
            return;
        Vector3 fix = link * ((d - rest) / d * strength);
        if (held)
            point[b] -= fix;
        else
        {
            point[b] -= fix * 0.5f;
            point[a] += fix * 0.5f;
        }
    }

    // A pele empurra o tecido para fora; o chão segura as pontas
    private void Collide(Tail tail, Vector3 back)
    {
        float floor = transform.position.y + 0.04f + back.y;
        for (int k = Columns; k < tail.point.Length; k++)
        {
            Vector3 p = tail.point[k] - back;
            body.Push(ref p, tail.margin, tail.near, k * NearLimit, tail.nearCount[k]);
            p += back;
            if (p.y < floor)
                p.y = floor;
            tail.point[k] = p;
        }
    }

    // Uma fita por ponta, com frente e verso (as normais de cada lado iluminam certo)
    private Mesh BuildCloth()
    {
        int rows = segments + 1, sheet = rows * Columns;
        vertices = new Vector3[tails.Length * sheet * 2];
        normals  = new Vector3[vertices.Length];
        var uv = new Vector2[vertices.Length];
        var triangles = new List<int>();
        for (int t = 0; t < tails.Length; t++)
            for (int i = 0; i < rows; i++)
                for (int c = 0; c < Columns; c++)
                {
                    int v = t * sheet * 2 + i * Columns + c, w = v + sheet;
                    uv[v] = uv[w] = new Vector2((float)c / (Columns - 1), (float)i / segments);
                    if (i == segments || c == Columns - 1)
                        continue;
                    triangles.AddRange(new[] { v, v + Columns, v + 1, v + 1, v + Columns, v + Columns + 1 });
                    triangles.AddRange(new[] { w, w + 1, w + Columns, w + 1, w + Columns + 1, w + Columns });
                }
        var built = new Mesh { name = "Scarf" };
        built.MarkDynamic();
        built.vertices  = vertices;
        built.normals   = normals;
        built.uv        = uv;
        built.triangles = triangles.ToArray();
        return built;
    }

    private void DrawTails()
    {
        int sheet = (segments + 1) * Columns;
        for (int t = 0; t < tails.Length; t++)
        {
            Tail tail = tails[t];
            Vector3 shift = tail.root[Columns / 2] - tail.point[Columns / 2];
            for (int k = 0; k < sheet; k++)
            {
                // A nuca sempre no lugar exato deste frame, mesmo sem passo de simulação
                Vector3 p = k < Columns ? tail.root[k] : k < 2 * Columns ? tail.point[k] + shift * 0.5f : tail.point[k];
                for (int pass = 0; pass < 5 && k >= Columns; pass++)
                    if (!body.Push(ref p, tail.margin * 0.7f, tail.near, k * NearLimit, tail.nearCount[k]))
                        break;
                tail.shown[k] = p;
            }
            for (int i = 0; i <= segments; i++)
                for (int c = 0; c < Columns; c++)
                {
                    int k = i * Columns + c, v = t * sheet * 2 + k;
                    Vector3 along = tail.shown[Mathf.Min(i + 1, segments) * Columns + c] - tail.shown[Mathf.Max(i - 1, 0) * Columns + c];
                    Vector3 side  = tail.shown[i * Columns + Mathf.Min(c + 1, Columns - 1)] - tail.shown[i * Columns + Mathf.Max(c - 1, 0)];
                    Vector3 up    = Vector3.Cross(along, side).normalized;
                    vertices[v]      = vertices[v + sheet] = tail.shown[k];
                    normals[v]       = up;
                    normals[v + sheet] = -up;
                }
        }
        mesh.vertices = vertices;
        mesh.normals  = normals;
        mesh.bounds   = new Bounds(tails[0].point[0], Vector3.one * 5f);
    }

    private GameObject NewRenderer(string objectName, Mesh shared)
    {
        var go = new GameObject(objectName) { layer = gameObject.layer };
        go.AddComponent<MeshFilter>().sharedMesh = shared;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial    = material;
        r.shadowCastingMode = ShadowCastingMode.On;
        return go;
    }
}
