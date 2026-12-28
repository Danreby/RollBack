using UnityEngine;

// Efeitos da defesa, gerados por código (sem prefab), no mesmo material aditivo das faíscas:
//   - clarão em estrela no ponto do golpe do inimigo (branco, azul ou vermelho), seguindo a arma;
//   - faísca do bloqueio, estrela e anel do aparo, estilhaços da guarda e da postura quebradas.
// O clarão vermelho tem outra forma (mais pontas e um anel), para não depender só da cor.
// Cada efeito já toca o som dele (DefenseAudio).
public class DefenseEffects : MonoBehaviour
{
    [Tooltip("Material de partícula aditivo (o mesmo do HitEffects)")]
    public Material particleMaterial;
    [Tooltip("Tamanho do clarão do golpe (m)")]
    public float glintSize = 1.9f;
    [Tooltip("Quanto o clarão vem para a frente (m), na direção da câmera, para o corpo não o esconder")]
    public float glintForward = 0.9f;

    public static readonly Color CommonColor = new Color(1f, 0.95f, 0.85f);
    public static readonly Color BlueColor   = new Color(0.22f, 0.55f, 1f);
    public static readonly Color RedColor    = new Color(1f, 0.13f, 0.06f);
    public static readonly Color ParryColor  = new Color(1f, 0.86f, 0.45f);

    // Uma estrela que acompanha um osso até o golpe sair
    private class Glow
    {
        public Transform transform;
        public MeshRenderer renderer;
        public Material material;
        public Transform follow;
        public Color color;
        public float age, life, size, spin;
    }

    private static DefenseEffects instance;
    private readonly Glow[] glows = new Glow[6];
    private int nextGlow;
    private ParticleSystem sparks;
    private Texture2D star, burst, ring, dot;
    private Mesh quad;
    private DefenseAudio sound;
    private Transform view;

    // Clarões mostrados desde o começo e o último deles (testes)
    public static int GlintCount { get; private set; }
    public static float LastGlintTime { get; private set; }

    private void Awake()
    {
        instance = this;
        sound = GetComponent<DefenseAudio>();
        star  = CreateStar(128, 4, 0.07f, 0f);
        burst = CreateStar(128, 8, 0.05f, 0.62f);
        ring  = CreateRing(128);
        dot   = CreateStar(32, 0, 0f, 0f);
        quad  = CreateQuad();
        for (int i = 0; i < glows.Length; i++)
        {
            var go = new GameObject("Clarao");
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = quad;
            var glow = new Glow { transform = go.transform, renderer = go.AddComponent<MeshRenderer>() };
            glow.renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            glow.renderer.receiveShadows    = false;
            if (particleMaterial != null)
                glow.renderer.sharedMaterial = glow.material = new Material(particleMaterial);
            go.SetActive(false);
            glows[i] = glow;
        }
        sparks = CreateSparks();
    }

    private void OnDestroy()
    {
        if (instance == this)
            instance = null;
        foreach (Glow glow in glows)
            if (glow != null && glow.material != null)
                Destroy(glow.material);
        if (sparks != null)
            Destroy(sparks.GetComponent<ParticleSystemRenderer>().sharedMaterial);
        Destroy(star);
        Destroy(burst);
        Destroy(ring);
        Destroy(dot);
        Destroy(quad);
    }

    // ---- Chamadas ----

    public static void Glint(Transform follow, SparringAI.AttackKind kind)
    {
        GlintCount++;
        LastGlintTime = Time.time;
        if (instance == null)
            return;
        bool red = kind == SparringAI.AttackKind.Red, blue = kind == SparringAI.AttackKind.Blue;
        Color color = red ? RedColor : blue ? BlueColor : CommonColor;
        float size  = instance.glintSize * (red ? 1.7f : blue ? 1.35f : 0.75f);
        float life  = SparringAI.GlintLead * (red ? 1f : 0.85f);
        instance.Show(red ? instance.burst : instance.star, follow, follow.position, color * (red || blue ? 2.6f : 1.1f), size, life, red ? 60f : 35f);
        if (instance.sound != null)
            instance.sound.Glint(kind);
    }

    public static void Block(Vector3 point, Vector3 direction, bool strong)
    {
        if (instance == null)
            return;
        instance.Burst(point, direction, strong ? 22 : 12, strong ? 9f : 6f, strong ? BlueColor * 1.6f : new Color(1f, 0.8f, 0.5f));
        instance.Show(instance.star, null, point, new Color(1f, 0.85f, 0.6f) * 0.9f, strong ? 1.1f : 0.75f, 0.12f, 0f);
        if (instance.sound != null)
            instance.sound.Block(strong);
    }

    public static void Parry(Vector3 point, Vector3 direction, bool strong)
    {
        if (instance == null)
            return;
        Color color = strong ? Color.Lerp(ParryColor, BlueColor, 0.5f) : ParryColor;
        instance.Show(instance.star, null, point, color * 3f, 3.1f, 0.22f, 90f);
        instance.Show(instance.ring, null, point, color * 1.4f, 2.6f, 0.26f, 0f);
        instance.Burst(point, Vector3.Cross(Vector3.up, direction) + Vector3.up * 0.4f, 34, 13f, color * 1.6f);
        instance.Burst(point, -Vector3.Cross(Vector3.up, direction) + Vector3.up * 0.4f, 16, 9f, color * 1.6f);
        if (instance.sound != null)
            instance.sound.Parry(strong);
    }

    public static void GuardBreak(Vector3 point)
    {
        if (instance == null)
            return;
        instance.Show(instance.ring, null, point, RedColor * 1.6f, 2.8f, 0.3f, 0f);
        instance.Burst(point, Vector3.up * 0.5f, 40, 9f, new Color(1f, 0.45f, 0.25f));
        if (instance.sound != null)
            instance.sound.Break(false);
    }

    public static void PostureBreak(Vector3 point)
    {
        if (instance == null)
            return;
        instance.Show(instance.ring, null, point, ParryColor * 1.8f, 2.7f, 0.32f, 0f);
        instance.Show(instance.burst, null, point, ParryColor * 1.6f, 2.4f, 0.25f, 40f);
        instance.Burst(point, Vector3.up * 0.6f, 44, 10f, ParryColor);
        if (instance.sound != null)
            instance.sound.Break(true);
    }

    public static void Execution(Vector3 point, Vector3 direction)
    {
        if (instance == null)
            return;
        instance.Show(instance.burst, null, point, ParryColor * 3f, 3.4f, 0.28f, 50f);
        instance.Show(instance.ring, null, point, RedColor * 1.5f, 2.9f, 0.38f, 0f);
        instance.Burst(point, direction, 60, 15f, new Color(1f, 0.5f, 0.25f) * 1.5f);
        if (instance.sound != null)
            instance.sound.Execution();
    }

    public static void Step()
    {
        if (instance != null && instance.sound != null)
            instance.sound.Step();
    }

    // ---- Estrelas ----

    private void Show(Texture2D texture, Transform follow, Vector3 point, Color color, float size, float life, float spin)
    {
        Glow glow = glows[nextGlow];
        nextGlow = (nextGlow + 1) % glows.Length;
        if (glow.material == null)
            return;
        glow.material.SetTexture("_BaseMap", texture);
        glow.follow = follow;
        glow.color  = color;
        glow.age    = 0f;
        glow.life   = life;
        glow.size   = size;
        glow.spin   = spin;
        glow.transform.position = point;
        glow.transform.gameObject.SetActive(true);
        Pose(glow);
    }

    private void LateUpdate()
    {
        // O clarão preso ao inimigo anda no tempo do jogo (é o relógio do golpe); os outros, em tempo real
        foreach (Glow glow in glows)
        {
            if (!glow.transform.gameObject.activeSelf)
                continue;
            glow.age += glow.follow != null ? Time.deltaTime : Time.unscaledDeltaTime;
            if (glow.age >= glow.life)
                glow.transform.gameObject.SetActive(false);
            else
                Pose(glow);
        }
    }

    private void Pose(Glow glow)
    {
        if (view == null)
        {
            Camera main = Camera.main;
            if (main == null)
                return;
            view = main.transform;
        }
        Vector3 point = glow.follow != null ? glow.follow.position : glow.transform.position;
        float t = glow.age / glow.life;
        // Estoura rápido, encolhe devagar
        float grow = t < 0.18f ? Mathf.Lerp(0.3f, 1.15f, t / 0.18f) : Mathf.Lerp(1.15f, 0.25f, (t - 0.18f) / 0.82f);
        Vector3 toView   = view.position - point;
        float   distance = toView.magnitude;
        if (glow.follow != null && distance > 0.1f)
            point += toView / distance * Mathf.Min(glintForward, distance * 0.3f);
        // De longe a estrela cresce um pouco, para continuar legível
        float size = glow.size * grow * Mathf.Clamp(distance / 7f, 0.8f, 1.8f);
        glow.transform.SetPositionAndRotation(point, view.rotation * Quaternion.Euler(0f, 0f, glow.spin * t));
        glow.transform.localScale = Vector3.one * size;
        float fade = 1f - t * t;
        glow.material.SetColor("_BaseColor", new Color(glow.color.r * fade, glow.color.g * fade, glow.color.b * fade, fade));
    }

    // ---- Faíscas ----

    private void Burst(Vector3 point, Vector3 direction, int count, float speed, Color color)
    {
        if (sparks == null)
            return;
        var emit = new ParticleSystem.EmitParams();
        for (int i = 0; i < count; i++)
        {
            Vector3 spread = (direction + Random.insideUnitSphere * 0.8f).normalized;
            emit.position      = point;
            emit.velocity      = spread * Random.Range(speed * 0.35f, speed);
            emit.startColor    = color;
            emit.startSize     = Random.Range(0.04f, 0.1f);
            emit.startLifetime = Random.Range(0.15f, 0.4f);
            sparks.Emit(emit, 1);
        }
    }

    private ParticleSystem CreateSparks()
    {
        var go = new GameObject("FaiscasDaDefesa");
        go.transform.SetParent(transform, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystem.MainModule main = ps.main;
        main.loop            = false;
        main.playOnAwake     = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.gravityModifier = 1.6f;
        main.maxParticles    = 300;
        main.useUnscaledTime = true;
        ParticleSystem.EmissionModule emission = ps.emission;
        emission.enabled = false;
        ParticleSystem.ShapeModule shape = ps.shape;
        shape.enabled = false;
        ParticleSystem.SizeOverLifetimeModule size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size    = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.1f));
        var psRenderer = go.GetComponent<ParticleSystemRenderer>();
        psRenderer.renderMode        = ParticleSystemRenderMode.Stretch;
        psRenderer.velocityScale     = 0.04f;
        psRenderer.lengthScale       = 1.6f;
        psRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        psRenderer.receiveShadows    = false;
        if (particleMaterial != null)
        {
            var material = new Material(particleMaterial);
            material.SetTexture("_BaseMap", dot);
            psRenderer.sharedMaterial = material;
        }
        ps.Play();
        return ps;
    }

    // ---- Texturas ----

    // Pontas finas que se afinam para fora, com um miolo brilhante; circle > 0 soma um anel nesse raio
    private static Texture2D CreateStar(int size, int points, float width, float circle)
    {
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        var pixels  = new Color[size * size];
        float half  = (size - 1) * 0.5f;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = (x - half) / half, v = (y - half) / half;
                float r = Mathf.Sqrt(u * u + v * v);
                float core = Mathf.Clamp01(1f - r / (points > 0 ? 0.3f : 1f));
                float a = core * core;
                if (points > 0 && r < 1f)
                {
                    float sector = 2f * Mathf.PI / points;
                    float angle  = Mathf.Atan2(v, u) - Mathf.PI * 0.5f;
                    int   ray    = Mathf.RoundToInt(angle / sector);
                    float away   = Mathf.Abs(Mathf.Sin(angle - ray * sector)) * r;
                    // Numa estrela de 8 pontas, metade delas é mais curta
                    float length = points > 4 && (ray & 1) != 0 ? 0.6f : 1f;
                    float taper  = Mathf.Clamp01(1f - r / length);
                    a += Mathf.Clamp01(1f - away / (width * taper + 0.004f)) * Mathf.Sqrt(taper);
                }
                if (circle > 0f)
                    a += Mathf.Clamp01(1f - Mathf.Abs(r - circle) / 0.035f) * 0.7f;
                a = Mathf.Clamp01(a);
                pixels[y * size + x] = new Color(a, a, a, a);
            }
        texture.SetPixels(pixels);
        texture.Apply();
        return texture;
    }

    private static Texture2D CreateRing(int size)
    {
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        var pixels  = new Color[size * size];
        float half  = (size - 1) * 0.5f;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float r = Mathf.Sqrt((x - half) * (x - half) + (y - half) * (y - half)) / half;
                float a = Mathf.Clamp01(1f - Mathf.Abs(r - 0.82f) / (r < 0.82f ? 0.3f : 0.08f));
                a *= a;
                pixels[y * size + x] = new Color(a, a, a, a);
            }
        texture.SetPixels(pixels);
        texture.Apply();
        return texture;
    }

    private static Mesh CreateQuad()
    {
        var mesh = new Mesh { name = "Clarao" };
        mesh.vertices  = new[] { new Vector3(-0.5f, -0.5f), new Vector3(0.5f, -0.5f), new Vector3(-0.5f, 0.5f), new Vector3(0.5f, 0.5f) };
        mesh.uv        = new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.one };
        mesh.colors    = new[] { Color.white, Color.white, Color.white, Color.white };
        mesh.triangles = new[] { 0, 2, 1, 2, 3, 1 };
        mesh.RecalculateBounds();
        return mesh;
    }
}
