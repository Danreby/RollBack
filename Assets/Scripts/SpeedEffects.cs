using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// Efeitos de "sentir a velocidade", na câmera:
//   - borrão que escorre das bordas da tela na direção da corrida, com o centro nítido (SpeedBlurPass);
//   - linhas de vento passando ao redor da tela na disparada (nunca no centro, onde está o personagem);
//   - ciscos parados no ar e rente ao chão, que a câmera atravessa: é o que dá referência de velocidade
//     num piso liso;
//   - volume de pós-processamento da disparada (motion blur, aberração cromática, vinheta e um leve
//     "túnel" de distorção da lente), com peso proporcional à velocidade;
//   - poeira levantada a cada passada na disparada e uma explosão de poeira na arrancada;
//   - rastros de ar saindo das mãos e dos pés, que crescem com a velocidade;
//   - volume da câmera lenta (esquiva perfeita): dessatura e fecha a vinheta enquanto o tempo está lento.
// A intensidade vem de ThirdPersonCamera.SpeedFactor (0 correndo, 1 na disparada máxima).
[RequireComponent(typeof(ThirdPersonCamera))]
public class SpeedEffects : MonoBehaviour
{
    [Tooltip("Material de partícula aditivo (URP Particles/Unlit) para as linhas de vento")]
    public Material streakMaterial;
    [Tooltip("Material de partícula com transparência normal para a poeira")]
    public Material dustMaterial;
    [Tooltip("Volume global da disparada (perfil com motion blur, aberração, vinheta)")]
    public Volume sprintVolume;
    [Tooltip("Volume global da câmera lenta")]
    public Volume slowMotionVolume;

    [Header("Borrão das bordas")]
    [Tooltip("Shader Hidden/RollBack/SpeedBlur")]
    public Shader blurShader;
    [Tooltip("Quanto a borda da tela escorre na velocidade máxima (fração do caminho até o centro)")]
    [Range(0f, 0.4f)] public float blurStrength = 0.13f;
    [Tooltip("Borrão a mais no instante da arrancada")]
    [Range(0f, 0.4f)] public float burstBlur = 0.12f;
    [Tooltip("Raio (fração da altura da tela) que continua nítido em volta do personagem")]
    public float blurClearRadius = 0.32f;

    [Header("Ciscos")]
    public float motesPerSecond = 70f;
    public Color moteColor = new Color(1f, 0.98f, 0.93f, 0.6f);

    [Header("Linhas de vento")]
    public float streaksPerSecond = 150f;
    [Tooltip("Distância à frente da câmera onde as linhas nascem (m)")]
    public Vector2 streakDistance = new Vector2(5f, 13f);
    [Tooltip("Raio (m) do anel onde as linhas nascem: o centro da tela fica livre")]
    public Vector2 streakRadius = new Vector2(2.6f, 5.5f);
    public Color streakColor = new Color(1f, 1f, 1f, 0.5f);

    [Header("Poeira")]
    public Color dustColor = new Color(0.78f, 0.74f, 0.68f, 0.55f);
    public int dustPerStep = 6;
    [Tooltip("Nuvens de poeira na arrancada da disparada")]
    public int launchDust = 26;

    [Header("Embalo (Momentum)")]
    [Tooltip("Cor dos rastros e das linhas de vento com a barra cheia")]
    public Color momentumColor = new Color(1f, 0.72f, 0.25f, 0.95f);
    [Tooltip("Borrão a mais nas bordas com a barra cheia")]
    [Range(0f, 0.4f)] public float momentumBlur = 0.09f;

    [Header("Rastros do corpo")]
    [Tooltip("Tempo (s) que o rastro das mãos e dos pés fica no ar. 0 desliga")]
    public float trailTime = 0.17f;
    public float trailWidth = 0.1f;
    public Color trailColor = new Color(0.75f, 0.92f, 1f, 0.7f);

    private ThirdPersonCamera cam;
    private ThirdPersonController player;
    private AnimationEventSink steps;
    private ParticleSystem streaks;
    private ParticleSystem motes;
    private ParticleSystem dust;
    private Camera view;
    private Material blurMaterial;
    private SpeedBlurPass blur;
    private float blurAmount;
    private Vector2 blurCenter = new Vector2(0.5f, 0.5f);
    private float moteAccumulator;
    private float skidDust;
    private Texture2D dot;
    private float streakAccumulator;
    private float sprintWeight;
    private TimeRewind rewind;
    private ParkourController parkour;
    private float slideDust;
    private RunMoves moves;
    private Momentum momentum;
    private float flow;                  // embalo na tela, já com a preferência do jogador
    private readonly List<TrailRenderer> trails = new List<TrailRenderer>();
    private Material trailMaterial;
    private bool wasSprinting;

    private void Start()
    {
        cam = GetComponent<ThirdPersonCamera>();
        if (cam.target != null)
        {
            player = cam.target.GetComponent<ThirdPersonController>();
            if (player != null)
            {
                rewind   = player.GetComponent<TimeRewind>();
                parkour  = player.GetComponent<ParkourController>();
                moves    = player.GetComponent<RunMoves>();
                momentum = player.GetComponent<Momentum>();
                if (momentum != null)
                    momentum.Filled += OnMomentumFull;
            }
            if (parkour != null)
            {
                parkour.WallJumped += OnWallJump;
                parkour.Leaped     += OnLeap;
                parkour.Rolled     += OnRoll;
                parkour.BarReleased += OnBarReleased;
            }
            steps  = cam.target.GetComponent<AnimationEventSink>();
            if (steps != null)
                steps.Footstep += OnFootstep;
        }
        dot     = CreateSoftDot(32);
        streaks = CreateSystem("Speed Lines", streakMaterial, dot, true);
        dust    = CreateSystem("Sprint Dust", dustMaterial, dot, false);
        motes   = CreateSystem("Speed Motes", streakMaterial, dot, true);
        if (motes != null)
        {
            // Parados no mundo: quem estica cada cisco é o movimento da câmera, na perspectiva certa
            var r = motes.GetComponent<ParticleSystemRenderer>();
            r.velocityScale       = 0f;
            r.lengthScale         = 1f;
            r.cameraVelocityScale = 0.045f;
        }
        view = GetComponent<Camera>();
        if (blurShader != null)
        {
            blurMaterial = new Material(blurShader);
            blur         = new SpeedBlurPass(blurMaterial);
        }
        CreateTrails();
        if (sprintVolume != null)
            sprintVolume.weight = 0f;
        if (slowMotionVolume != null)
            slowMotionVolume.weight = 0f;
    }

    private void OnEnable()  { RenderPipelineManager.beginCameraRendering += OnBeginCamera; }
    private void OnDisable() { RenderPipelineManager.beginCameraRendering -= OnBeginCamera; }

    private void OnBeginCamera(ScriptableRenderContext context, Camera rendering)
    {
        if (blur == null || blurAmount < 0.004f || rendering != view)
            return;
        blur.Setup(blurCenter, blurAmount, blurClearRadius);
        rendering.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(blur);
    }

    private void OnDestroy()
    {
        if (steps != null)
            steps.Footstep -= OnFootstep;
        if (parkour != null)
        {
            parkour.WallJumped -= OnWallJump;
            parkour.Leaped     -= OnLeap;
            parkour.Rolled     -= OnRoll;
            parkour.BarReleased -= OnBarReleased;
        }
        if (momentum != null)
            momentum.Filled -= OnMomentumFull;
        // Criados em runtime: a Unity não os libera sozinha ao recarregar a cena
        Destroy(dot);
        DestroyMaterial(streaks);
        DestroyMaterial(dust);
        DestroyMaterial(motes);
        Destroy(blurMaterial);
        Destroy(trailMaterial);
        foreach (TrailRenderer trail in trails)
            if (trail != null)
                Destroy(trail.gameObject);
    }

    // Presos ao modelo visível, que é o que o jogador vê
    private void CreateTrails()
    {
        if (player == null || streakMaterial == null || trailTime <= 0f)
            return;
        var retarget = player.GetComponentInChildren<HumanoidRetarget>();
        Animator body = retarget != null ? retarget.GetComponent<Animator>() : player.GetComponent<Animator>();
        if (body == null || !body.isHuman)
            return;
        trailMaterial = new Material(streakMaterial);
        trailMaterial.SetTexture("_BaseMap", dot);
        foreach (HumanBodyBones bone in new[] { HumanBodyBones.LeftHand, HumanBodyBones.RightHand, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot })
        {
            Transform parent = body.GetBoneTransform(bone);
            if (parent == null)
                continue;
            var go = new GameObject("Sprint Trail");
            go.transform.SetParent(parent, false);
            var trail = go.AddComponent<TrailRenderer>();
            trail.sharedMaterial    = trailMaterial;
            trail.time              = trailTime;
            trail.minVertexDistance = 0.08f;
            trail.widthCurve        = AnimationCurve.Linear(0f, 1f, 1f, 0f);
            trail.widthMultiplier   = trailWidth;
            trail.shadowCastingMode = ShadowCastingMode.Off;
            trail.receiveShadows    = false;
            trail.emitting          = false;
            trails.Add(trail);
        }
    }

    private void UpdateTrails(float factor)
    {
        // Com embalo eles não somem no salto, na parede nem na barra, e vão do azul ao dourado
        bool emit = player != null && (factor > 0.35f && player.IsSprinting || flow > 0.2f);
        Color head = Color.Lerp(trailColor, momentumColor, flow * 1.2f), tail = head;
        head.a *= Mathf.Max(Mathf.InverseLerp(0.35f, 1f, factor), flow);
        tail.a  = 0f;
        foreach (TrailRenderer trail in trails)
        {
            if (trail == null)
                continue;
            trail.emitting   = emit;
            trail.time            = trailTime * (1f + 1.3f * flow);
            trail.widthMultiplier = trailWidth * (1f + 0.8f * flow);
            trail.startColor = head;
            trail.endColor   = tail;
        }
    }

    // Arrancada: a poeira explode para trás, em leque, no lugar de onde ela saiu
    private void UpdateLaunch()
    {
        if (player == null)
            return;
        bool sprinting = player.IsSprinting && player.IsGrounded;
        if (sprinting && !wasSprinting && dust != null)
        {
            var emit = new ParticleSystem.EmitParams();
            Vector3 back = -player.transform.forward;
            for (int i = 0; i < launchDust; i++)
            {
                Vector3 way = Quaternion.AngleAxis(Random.Range(-65f, 65f), Vector3.up) * back;
                emit.position      = player.transform.position + way * Random.Range(0.1f, 0.5f) + Vector3.up * 0.1f;
                emit.velocity      = way * Random.Range(2f, 6.5f) + Vector3.up * Random.Range(0.3f, 1.8f);
                emit.startColor    = dustColor;
                emit.startSize     = Random.Range(0.5f, 1.1f);
                emit.startLifetime = Random.Range(0.4f, 0.85f);
                dust.Emit(emit, 1);
            }
        }
        wasSprinting = sprinting || (wasSprinting && player.IsSprinting); // um pulo no meio não arranca de novo
    }

    private static void DestroyMaterial(ParticleSystem system)
    {
        if (system != null)
            Destroy(system.GetComponent<ParticleSystemRenderer>().sharedMaterial);
    }

    private void LateUpdate()
    {
        float dt     = Time.captureDeltaTime > 0f ? Time.captureDeltaTime : Time.unscaledDeltaTime;
        float factor = cam.SpeedFactor;
        flow = momentum != null ? momentum.Shown * GameSettings.SpeedEffect : 0f;

        sprintWeight = Mathf.Lerp(sprintWeight, factor, 1f - Mathf.Exp(-6f * dt));
        if (sprintVolume != null)
            sprintVolume.weight = sprintWeight;
        if (slowMotionVolume != null)
            slowMotionVolume.weight = Mathf.MoveTowards(slowMotionVolume.weight, rewind != null && rewind.IsRewinding ? 1f : HitStop.SlowMotionAmount, dt * 4f);

        UpdateBlur(factor, dt);
        EmitStreaks(factor, Time.deltaTime);
        EmitMotes(factor, Time.deltaTime);
        UpdateTrails(factor);
        UpdateLaunch();
        UpdateSlideDust(Time.deltaTime);
        UpdateSkidDust(Time.deltaTime);
    }

    // Freada e meia-volta: a poeira sai dos pés sem parar e é jogada para a frente, no rumo da derrapagem
    private void UpdateSkidDust(float dt)
    {
        if (moves == null || dust == null || moves.SkidAmount <= 0.05f || dt <= 0f)
            return;
        var emit    = new ParticleSystem.EmitParams();
        Vector3 way = player.PlanarVelocity.normalized;
        Vector3 side = Vector3.Cross(Vector3.up, way);
        for (skidDust += 110f * moves.SkidAmount * dt; skidDust >= 1f; skidDust -= 1f)
        {
            emit.position      = player.transform.position + way * Random.Range(-0.1f, 0.6f) + side * Random.Range(-0.35f, 0.35f) + Vector3.up * 0.08f;
            emit.velocity      = way * Random.Range(1.5f, 5f) + side * Random.Range(-1.6f, 1.6f) + Vector3.up * Random.Range(0.3f, 1.7f);
            emit.startColor    = dustColor;
            emit.startSize     = Random.Range(0.45f, 1.1f);
            emit.startLifetime = Random.Range(0.35f, 0.8f);
            dust.Emit(emit, 1);
        }
    }

    // O borrão sai do ponto para onde o personagem corre. De lado para a câmera esse ponto fica fora da tela
    // e o efeito quase some, senão a imagem escorreria para o lado errado.
    private void UpdateBlur(float factor, float dt)
    {
        if (blur == null || player == null)
            return;
        Vector3 direction = player.PlanarVelocity.normalized;
        float ahead  = Mathf.Abs(Vector3.Dot(direction, transform.forward));
        float wanted = (blurStrength * factor * factor + momentumBlur * flow + burstBlur * cam.Burst * GameSettings.SpeedEffect) * ahead * ahead;
        if (HitStop.SlowMotionAmount > 0.2f)
            wanted *= 0.4f;
        blurAmount = Mathf.Lerp(blurAmount, wanted, 1f - Mathf.Exp(-14f * dt));

        Vector2 center = new Vector2(0.5f, 0.5f);
        if (direction.sqrMagnitude > 0.5f)
        {
            Vector3 far = view.WorldToViewportPoint(transform.position + direction * (100f * Mathf.Sign(Vector3.Dot(direction, transform.forward))));
            if (far.z > 0f)
                center = new Vector2(Mathf.Clamp(far.x, 0.2f, 0.8f), Mathf.Clamp(far.y, 0.3f, 0.7f));
        }
        blurCenter = Vector2.Lerp(blurCenter, center, 1f - Mathf.Exp(-8f * dt));
    }

    private void EmitMotes(float factor, float dt)
    {
        if (motes == null || player == null || factor < 0.1f || dt <= 0f)
            return;
        Vector3 velocity = player.PlanarVelocity;
        float speed = velocity.magnitude;
        if (speed < 3f)
            return;
        Vector3 forward = velocity / speed;
        Vector3 side    = Vector3.Cross(Vector3.up, forward);
        var emit = new ParticleSystem.EmitParams();
        for (moteAccumulator += motesPerSecond * factor * dt; moteAccumulator >= 1f; moteAccumulator -= 1f)
        {
            // Mais perto do chão do que no alto, e fora da linha em que o personagem corre
            float height  = Random.value * Random.value * 3.2f + 0.04f;
            float lateral = Random.Range(0.9f, 8f) * (Random.value < 0.5f ? -1f : 1f);
            emit.position      = player.transform.position + forward * Random.Range(9f, 26f) + side * lateral + Vector3.up * height;
            emit.velocity      = Vector3.up * Random.Range(-0.05f, 0.15f);
            emit.startColor    = moteColor;
            emit.startSize     = Random.Range(0.02f, 0.045f);
            emit.startLifetime = 30f / speed;
            motes.Emit(emit, 1);
        }
    }

    private void EmitStreaks(float factor, float dt)
    {
        if (streaks == null || player == null || factor < 0.05f || dt <= 0f)
            return;

        streakAccumulator += streaksPerSecond * (factor * factor + 1.2f * flow) * dt;
        Vector3 velocity = player.PlanarVelocity;
        var emit = new ParticleSystem.EmitParams();
        Transform t = transform;
        while (streakAccumulator >= 1f)
        {
            streakAccumulator -= 1f;
            float angle  = Random.value * Mathf.PI * 2f;
            float radius = Random.Range(streakRadius.x, streakRadius.y);
            Vector3 position = t.position + t.forward * Random.Range(streakDistance.x, streakDistance.y)
                               + t.right * (Mathf.Cos(angle) * radius) + t.up * (Mathf.Sin(angle) * radius * 0.6f);
            emit.position      = position;
            // Passam pela câmera: velocidade do personagem invertida + um empurrão na direção da câmera
            emit.velocity      = -velocity * 1.3f - t.forward * 10f;
            emit.startColor    = Random.value < flow * 0.7f ? momentumColor : streakColor;
            emit.startSize     = Random.Range(0.025f, 0.05f) * (1f + 0.4f * flow);
            emit.startLifetime = Random.Range(0.25f, 0.45f);
            streaks.Emit(emit, 1);
        }
    }

    // Parkour: poeira que sai de uma superfície (chute na parede, pulo carregado, rolamento, deslize)
    private void Puff(Vector3 point, Vector3 normal, int count, float speed, float size)
    {
        if (dust == null)
            return;
        var emit = new ParticleSystem.EmitParams();
        for (int i = 0; i < count; i++)
        {
            Vector3 way = Vector3.ProjectOnPlane(Random.onUnitSphere, normal).normalized;
            emit.position      = point + way * Random.Range(0f, 0.3f) + normal * 0.08f;
            emit.velocity      = way * Random.Range(0.4f, 1f) * speed + normal * Random.Range(0.2f, 0.6f) * speed;
            emit.startColor    = dustColor;
            emit.startSize     = Random.Range(0.6f, 1.1f) * size;
            emit.startLifetime = Random.Range(0.35f, 0.8f);
            dust.Emit(emit, 1);
        }
    }

    private void OnWallJump() => Puff(parkour.LastWallContact, parkour.LastWallNormal, 14, 3f, 0.8f);
    private void OnLeap(float charge) => Puff(player.transform.position, Vector3.up, Mathf.RoundToInt(Mathf.Lerp(10f, 34f, charge)), Mathf.Lerp(2.5f, 6f, charge), 1f);
    // Barra cheia: o corpo deixa cópias douradas por um instante
    private void OnMomentumFull()
    {
        AfterImage.Play(player.gameObject, 0.7f, new Color(0.75f, 0.45f, 0.1f));
        ThirdPersonCamera.Punch(3f);
    }

    private void OnBarReleased(bool exact)
    {
        if (exact)
            AfterImage.Play(player.gameObject, 0.35f, new Color(0.75f, 0.45f, 0.1f));
    }

    private void OnRoll() => Puff(player.transform.position, Vector3.up, 16, 3f, 0.9f);

    private void UpdateSlideDust(float dt)
    {
        if (parkour == null || !parkour.IsSliding || dt <= 0f)
            return;
        for (slideDust += 45f * dt; slideDust >= 1f; slideDust -= 1f)
            Puff(parkour.ContactPoint, parkour.ContactNormal, 1, 1.1f, 0.65f);
    }

    // Poeira na disparada: uma nuvem baixa atrás do personagem a cada passo
    private void OnFootstep()
    {
        if (dust == null || player == null || cam.SpeedFactor < 0.3f || !player.IsGrounded)
            return;
        var emit = new ParticleSystem.EmitParams();
        Vector3 back = -player.PlanarVelocity.normalized;
        for (int i = 0; i < dustPerStep; i++)
        {
            emit.position      = player.transform.position + back * 0.3f + Random.insideUnitSphere * 0.25f + Vector3.up * 0.1f;
            emit.velocity      = (back * Random.Range(0.5f, 2f) + Vector3.up * Random.Range(0.4f, 1.2f) + Random.insideUnitSphere * 0.6f);
            emit.startColor    = dustColor;
            emit.startSize     = Random.Range(0.5f, 0.9f) * cam.SpeedFactor;
            emit.startLifetime = Random.Range(0.5f, 0.9f);
            dust.Emit(emit, 1);
        }
    }

    private ParticleSystem CreateSystem(string systemName, Material material, Texture2D texture, bool stretched)
    {
        if (material == null)
            return null;
        var go = new GameObject(systemName);
        go.transform.SetParent(transform, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = ps.main;
        main.loop            = false;
        main.playOnAwake     = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles    = 500;
        main.gravityModifier = stretched ? 0f : -0.05f;

        ParticleSystem.EmissionModule emission = ps.emission;
        emission.enabled = false;
        ParticleSystem.ShapeModule shape = ps.shape;
        shape.enabled = false;

        var fade = new Gradient();
        fade.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                     stretched
                         ? new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.2f), new GradientAlphaKey(0f, 1f) }
                         : new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.15f), new GradientAlphaKey(0f, 1f) });
        ParticleSystem.ColorOverLifetimeModule col = ps.colorOverLifetime;
        col.enabled = true;
        col.color   = fade;

        if (!stretched)
        {
            ParticleSystem.SizeOverLifetimeModule size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size    = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.5f, 1f, 1.6f));
            ParticleSystem.VelocityOverLifetimeModule drag = ps.velocityOverLifetime;
            drag.enabled = false;
            ParticleSystem.LimitVelocityOverLifetimeModule limit = ps.limitVelocityOverLifetime;
            limit.enabled = true;
            limit.drag    = 2f;
        }

        var psRenderer = go.GetComponent<ParticleSystemRenderer>();
        psRenderer.renderMode = stretched ? ParticleSystemRenderMode.Stretch : ParticleSystemRenderMode.Billboard;
        if (stretched)
        {
            psRenderer.velocityScale = 0.06f;
            psRenderer.lengthScale   = 2f;
        }
        psRenderer.shadowCastingMode = ShadowCastingMode.Off;
        psRenderer.receiveShadows    = false;
        var instance = new Material(material);
        instance.SetTexture("_BaseMap", texture);
        psRenderer.sharedMaterial = instance;
        ps.Play();
        return ps;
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
