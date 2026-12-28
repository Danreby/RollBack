using UnityEngine;

// Efeitos de combate gerados por código (sem prefab), com ParticleSystems reaproveitados: faíscas e clarão
// no ponto do acerto, o risco de luz na direção real da lâmina, brilho na arma e anel no chão.
public class HitEffects : MonoBehaviour
{
    [Tooltip("Material de partícula aditivo (URP Particles/Unlit)")]
    public Material particleMaterial;
    public Color sparkColor = new Color(1f, 0.85f, 0.45f);
    public Color heavySparkColor = new Color(1f, 0.55f, 0.25f);
    public int sparkCount = 14;

    private static HitEffects instance;
    private ParticleSystem sparks;
    private ParticleSystem flash;
    private Texture2D dot;
    private ParticleSystem cuts, glints, rings;
    private Texture2D streak, star, circle;

    public static void Spawn(Vector3 point, Vector3 direction, bool heavy)
    {
        if (instance != null)
            instance.Emit(point, direction, heavy);
    }

    // Acerto de golpe: faíscas que saem no rumo do corte e o risco de luz por cima do alvo
    // (punhos não cortam: no lugar do risco, uma estrela curta no ponto do soco)
    public static void Impact(Vector3 point, Vector3 direction, Vector3 cut, bool heavy, bool blunt)
    {
        if (instance == null)
            return;
        instance.Emit(point, (direction * 0.6f + cut).normalized, heavy);
        if (blunt)
            instance.EmitBurst(point, heavy ? 2.4f : 1.5f);
        else
            instance.EmitCut(point, cut, heavy ? 4.2f : 2.7f, heavy ? 0.34f : 0.2f, heavy ? new Color(1f, 0.82f, 0.6f) : new Color(0.85f, 0.95f, 1f), heavy ? 0.2f : 0.14f);
    }

    private void EmitBurst(Vector3 point, float size)
    {
        Camera cam = Camera.main;
        if (cam == null)
            return;
        var emit = new ParticleSystem.EmitParams
        {
            position      = point - cam.transform.forward * 0.6f, // à frente do corpo do alvo
            velocity      = Vector3.zero,
            startColor    = new Color(1f, 0.92f, 0.75f),
            startSize     = size,
            startLifetime = 0.16f,
            rotation      = Random.Range(20f, 70f)
        };
        glints.Emit(emit, 1);
        emit.startSize = size * 0.7f; // segunda estrela cruzada: oito pontas
        emit.rotation += 45f;
        glints.Emit(emit, 1);
    }

    // Risco de luz solto (troca de arma)
    public static void Cut(Vector3 point, Vector3 direction, float length, Color color)
    {
        if (instance != null)
            instance.EmitCut(point, direction, length, 0.18f, color, 0.22f);
    }

    // Estrela curta num ponto da arma: carga cheia, janela da pausa, troca de arma
    public static void Glint(Vector3 point, float size, Color color)
    {
        if (instance == null)
            return;
        var emit = new ParticleSystem.EmitParams { position = point, velocity = Vector3.zero, startColor = color, startSize = size, startLifetime = 0.26f, rotation = Random.Range(-12f, 12f) };
        instance.glints.Emit(emit, 1);
    }

    // Anel deitado que abre: pisão no inimigo e carga cheia
    public static void Ring(Vector3 point, float size, Color color)
    {
        if (instance == null)
            return;
        var emit = new ParticleSystem.EmitParams { position = point, velocity = Vector3.zero, startColor = color, startSize = size, startLifetime = 0.32f };
        instance.rings.Emit(emit, 1);
    }

    // Cópia do material aditivo, para outros efeitos de combate (quem pede destrói)
    public static Material NewMaterial(Texture texture)
    {
        if (instance == null || instance.particleMaterial == null)
            return null;
        var material = new Material(instance.particleMaterial);
        material.SetTexture("_BaseMap", texture);
        return material;
    }

    private void EmitCut(Vector3 point, Vector3 direction, float length, float width, Color color, float life)
    {
        Camera cam = Camera.main;
        if (cam == null)
            return;
        // O risco é um plano virado para a câmera, girado para a direção do corte como ela aparece na tela
        Vector3 view = cam.transform.InverseTransformDirection(direction);
        float angle  = Mathf.Atan2(view.y, view.x) * Mathf.Rad2Deg;
        float flat   = Mathf.Clamp01(new Vector2(view.x, view.y).magnitude / Mathf.Max(0.001f, view.magnitude));
        var emit = new ParticleSystem.EmitParams
        {
            position      = point - cam.transform.forward * 0.6f, // à frente do corpo do alvo
            velocity      = Vector3.zero,
            startColor    = color,
            startSize3D   = new Vector3(length * Mathf.Lerp(0.45f, 1f, flat), width, 1f),
            startLifetime = life,
            rotation      = -angle
        };
        cuts.Emit(emit, 1);
        emit.startSize3D   = new Vector3(emit.startSize3D.x * 0.8f, width * 0.35f, 1f); // miolo branco
        emit.startColor    = new Color(1f, 1f, 1f, color.a);
        cuts.Emit(emit, 1);
    }

    private void Awake()
    {
        instance = this;
        dot    = CreateSoftDot(64);
        sparks = CreateSystem("Sparks", dot, true);
        flash  = CreateSystem("Flash", dot, false);

        // Lente fina: larga no meio, some nas pontas
        streak = CreateTexture(128, (u, v) => Mathf.Pow(Mathf.Clamp01(1f - Mathf.Abs(v) / Mathf.Max(0.02f, 1f - u * u)), 1.5f) * (1f - u * u));
        // Estrela de quatro pontas
        star   = CreateTexture(128, (u, v) => Mathf.Clamp01(0.012f / (Mathf.Abs(u) * Mathf.Abs(v) + 0.012f)) * Mathf.Pow(Mathf.Clamp01(1f - Mathf.Sqrt(u * u + v * v)), 1.5f));
        circle = CreateTexture(128, (u, v) => Mathf.Pow(Mathf.Clamp01(1f - Mathf.Abs(Mathf.Sqrt(u * u + v * v) - 0.82f) / 0.16f), 2f));
        cuts   = CreateSystem("Cuts", streak, false);
        glints = CreateSystem("Glints", star, false);
        rings  = CreateSystem("Rings", circle, false);

        ParticleSystem.MainModule main = cuts.main;
        main.startSize3D = true;
        ParticleSystem.SizeOverLifetimeModule size = cuts.sizeOverLifetime;
        size.separateAxes = true;
        size.x = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.55f), new Keyframe(0.3f, 1f), new Keyframe(1f, 1.12f)));
        size.y = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0.05f));
        size.z = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Constant(0f, 1f, 1f));
        size = glints.sizeOverLifetime;
        size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.2f), new Keyframe(0.25f, 1f), new Keyframe(1f, 0.1f)));
        size = rings.sizeOverLifetime;
        size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.15f, 0f, 3f), new Keyframe(1f, 1f, 0f, 0f)));
        rings.GetComponent<ParticleSystemRenderer>().renderMode = ParticleSystemRenderMode.HorizontalBillboard;
    }

    private void OnDestroy()
    {
        if (instance == this)
            instance = null;
        // Criados em runtime: a Unity não os libera sozinha ao recarregar a cena
        Destroy(dot);
        DestroyMaterial(sparks);
        DestroyMaterial(flash);
        Destroy(streak);
        Destroy(star);
        Destroy(circle);
        DestroyMaterial(cuts);
        DestroyMaterial(glints);
        DestroyMaterial(rings);
    }

    private static void DestroyMaterial(ParticleSystem system)
    {
        if (system != null)
            Destroy(system.GetComponent<ParticleSystemRenderer>().sharedMaterial);
    }

    private void Emit(Vector3 point, Vector3 direction, bool heavy)
    {
        var emit  = new ParticleSystem.EmitParams();
        int count = heavy ? sparkCount * 2 : sparkCount;
        Color color = heavy ? heavySparkColor : sparkColor;

        for (int i = 0; i < count; i++)
        {
            // Espalha para frente (direção do golpe) e um pouco para cima.
            Vector3 spread = (direction + Random.insideUnitSphere * 0.9f + Vector3.up * 0.35f).normalized;
            emit.position      = point;
            emit.velocity      = spread * Random.Range(4f, heavy ? 12f : 9f);
            emit.startColor    = color;
            emit.startSize     = Random.Range(0.04f, 0.09f);
            emit.startLifetime = Random.Range(0.12f, 0.3f);
            sparks.Emit(emit, 1);
        }

        var flashEmit = new ParticleSystem.EmitParams
        {
            position      = point,
            velocity      = Vector3.zero,
            startColor    = new Color(1f, 0.95f, 0.8f, 0.9f),
            startSize     = heavy ? 1.8f : 1.1f,
            startLifetime = 0.09f
        };
        flash.Emit(flashEmit, 1);
    }

    private ParticleSystem CreateSystem(string systemName, Texture2D texture, bool stretched)
    {
        var go = new GameObject(systemName);
        go.transform.SetParent(transform, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = ps.main;
        main.loop            = false;
        main.playOnAwake     = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.gravityModifier = stretched ? 1.5f : 0f;
        main.maxParticles    = 400;
        main.useUnscaledTime = true; // as faíscas voam durante o hit stop: o impacto "congela" mas o efeito não

        ParticleSystem.EmissionModule emission = ps.emission;
        emission.enabled = false;
        ParticleSystem.ShapeModule shape = ps.shape;
        shape.enabled = false;

        var fade = new Gradient();
        fade.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                     new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
        ParticleSystem.ColorOverLifetimeModule colorOverLifetime = ps.colorOverLifetime;
        colorOverLifetime.enabled = true;
        colorOverLifetime.color   = fade;

        ParticleSystem.SizeOverLifetimeModule sizeOverLifetime = ps.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        sizeOverLifetime.size    = new ParticleSystem.MinMaxCurve(1f, stretched
            ? AnimationCurve.Linear(0f, 1f, 1f, 0.3f)
            : AnimationCurve.EaseInOut(0f, 0.4f, 1f, 1.2f));

        var psRenderer = go.GetComponent<ParticleSystemRenderer>();
        psRenderer.renderMode = stretched ? ParticleSystemRenderMode.Stretch : ParticleSystemRenderMode.Billboard;
        if (stretched)
        {
            psRenderer.velocityScale = 0.035f;
            psRenderer.lengthScale   = 1.5f;
        }
        psRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        psRenderer.receiveShadows    = false;
        if (particleMaterial != null)
        {
            var material = new Material(particleMaterial);
            material.SetTexture("_BaseMap", texture);
            psRenderer.sharedMaterial = material;
        }

        ps.Play();
        return ps;
    }

    // Textura branca com a transparência dada por alpha(u, v), u e v de -1 a 1
    private static Texture2D CreateTexture(int size, System.Func<float, float, float> alpha)
    {
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        float half = (size - 1) * 0.5f;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                texture.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(alpha((x - half) / half, (y - half) / half))));
        texture.Apply();
        return texture;
    }

    private static Texture2D CreateSoftDot(int size)
    {
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        float half = (size - 1) * 0.5f;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = Mathf.Sqrt((x - half) * (x - half) + (y - half) * (y - half)) / half;
                float a = Mathf.Clamp01(1f - d);
                texture.SetPixel(x, y, new Color(1f, 1f, 1f, a * a));
            }
        texture.Apply();
        return texture;
    }
}
