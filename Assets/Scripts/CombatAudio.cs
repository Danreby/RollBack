using UnityEngine;

// Sons do player sintetizados por código (o projeto ainda não tem arquivos de áudio):
// "whoosh" quando o golpe sai, impacto quando acerta, um sopro na esquiva e no pulo duplo,
// estrondo do golpe de queda, um "tlim" cristalino ao travar a mira, passos, pouso e o vento da
// disparada, que cresce com a velocidade.
// Para usar sons de verdade, troque os AudioClips gerados em Awake por assets.
[RequireComponent(typeof(AudioSource))]
public class CombatAudio : MonoBehaviour
{
    [Range(0f, 1f)] public float volume = 0.7f;
    [Tooltip("Volume dos passos e do pouso (relativo ao volume geral)")]
    [Range(0f, 1f)] public float footstepVolume = 0.3f;
    [Tooltip("Volume do vento na velocidade máxima (relativo ao volume geral)")]
    [Range(0f, 1f)] public float windVolume = 0.4f;
    public PlayerCombat combat;
    public ThirdPersonController movement;
    public AnimationEventSink animationEvents;
    public TargetLock targetLock;

    private const int SampleRate = 44100;

    // Uma fonte por grupo: o pitch vale para tudo que a fonte está tocando, então o sorteio de um som
    // não pode alterar outro que ainda não terminou (o impacto mudava o tom do golpe no meio).
    private AudioSource source;         // golpes e esquiva
    private AudioSource impactSource;   // acertos, dano recebido e golpe de queda
    private AudioSource interfaceSource; // mira
    private AudioSource movementSource; // passos, pouso e pulo duplo
    private AudioSource windSource;     // vento da disparada, sempre tocando
    private AudioSource rewindSource;   // o mesmo vento, agudo, enquanto o tempo volta
    private AudioSource slideSource;    // atrito: escorregando no chão ou na parede
    private ParkourController parkour;
    private Grapple grapple;
    private WeaponThrow throwing;
    private TimeRewind rewind;
    private ArenaDirector arena;
    private AudioClip swing;
    private AudioClip hit;
    private AudioClip heavyHit;
    private AudioClip dodge;
    private AudioClip step;
    private AudioClip land;
    private AudioClip lockOn;
    private AudioClip unlock;

    private void Awake()
    {
        source = GetComponent<AudioSource>();
        source.playOnAwake  = false;
        source.spatialBlend = 0f;
        impactSource    = CreateSource();
        interfaceSource = CreateSource();
        movementSource  = CreateSource();
        windSource        = CreateSource();
        windSource.clip   = CreateWind("Wind", 2.5f, 7);
        windSource.loop   = true;
        windSource.volume = 0f;
        rewindSource      = CreateSource();
        rewindSource.clip = windSource.clip;
        rewindSource.loop = true;
        rewind            = GetComponent<TimeRewind>();
        slideSource       = CreateSource();
        slideSource.clip  = windSource.clip;
        slideSource.loop  = true;
        parkour           = GetComponent<ParkourController>();
        grapple           = GetComponent<Grapple>();
        throwing          = GetComponent<WeaponThrow>();
        arena             = FindFirstObjectByType<ArenaDirector>();

        swing    = CreateWhoosh("Swing", 0.22f, 700f, 3200f, 1);
        dodge    = CreateWhoosh("Dodge", 0.38f, 350f, 1400f, 2);
        hit      = CreateImpact("Hit", 0.16f, 110f, 3);
        heavyHit = CreateImpact("HeavyHit", 0.3f, 70f, 4);
        step     = CreateThump("Step", 0.1f, 900f, 80f, 5);
        land     = CreateThump("Land", 0.22f, 650f, 55f, 6);
        lockOn   = CreateChime("LockOn", 0.28f, 1320f, 1980f);
        unlock   = CreateChime("Unlock", 0.18f, 990f, 660f);

        if (combat == null)
            combat = GetComponent<PlayerCombat>();
        if (movement == null)
            movement = GetComponent<ThirdPersonController>();
        if (animationEvents == null)
            animationEvents = GetComponent<AnimationEventSink>();
        if (targetLock == null)
            targetLock = GetComponent<TargetLock>();
    }

    private AudioSource CreateSource()
    {
        var created = gameObject.AddComponent<AudioSource>();
        created.playOnAwake  = false;
        created.spatialBlend = 0f;
        return created;
    }

    private void OnEnable()
    {
        if (combat == null)
            combat = GetComponent<PlayerCombat>();
        if (combat != null)
        {
            combat.SwingStarted += OnSwing;
            combat.HitLanded    += OnHit;
            combat.DodgeStarted += OnDodge;
            combat.SlamLanded   += OnSlam;
            combat.Hurt         += OnHurt;
        }
        if (movement != null)
        {
            movement.Landed       += OnLanded;
            movement.DoubleJumped += OnDoubleJump;
        }
        if (parkour != null)
        {
            parkour.WallJumped   += OnWallJump;
            parkour.LedgeGrabbed += OnGrab;
            parkour.Leaped       += OnLeap;
            parkour.Rolled       += OnRoll;
            parkour.Vaulted      += OnRoll;
            parkour.FullyCharged += OnFullyCharged;
            parkour.WallStepped  += OnWallJump;
            parkour.BarReleased  += OnBarReleased;
        }
        if (animationEvents != null)
            animationEvents.Footstep += OnFootstep;
        if (rewind != null)
        {
            rewind.Started += OnRewindStarted;
            rewind.Ended   += OnRewindEnded;
        }
        if (arena != null)
            arena.WaveStarted += OnWave;
        if (grapple != null)
        {
            grapple.Caught += OnCaught;
            grapple.Thrown += OnThrown;
        }
        if (throwing != null)
        {
            throwing.Thrown += OnWeaponThrown;
            throwing.Stuck  += OnWeaponStuck;
            throwing.Caught += OnWeaponCaught;
        }
        if (targetLock != null)
        {
            targetLock.Locked   += OnLock;
            targetLock.Switched += OnLock;
            targetLock.Released += OnUnlock;
        }
    }

    private void OnDisable()
    {
        if (combat != null)
        {
            combat.SwingStarted -= OnSwing;
            combat.HitLanded    -= OnHit;
            combat.DodgeStarted -= OnDodge;
            combat.SlamLanded   -= OnSlam;
            combat.Hurt         -= OnHurt;
        }
        if (movement != null)
        {
            movement.Landed       -= OnLanded;
            movement.DoubleJumped -= OnDoubleJump;
        }
        if (parkour != null)
        {
            parkour.WallJumped   -= OnWallJump;
            parkour.LedgeGrabbed -= OnGrab;
            parkour.Leaped       -= OnLeap;
            parkour.Rolled       -= OnRoll;
            parkour.Vaulted      -= OnRoll;
            parkour.FullyCharged -= OnFullyCharged;
            parkour.WallStepped  -= OnWallJump;
            parkour.BarReleased  -= OnBarReleased;
        }
        if (grapple != null)
        {
            grapple.Caught -= OnCaught;
            grapple.Thrown -= OnThrown;
        }
        if (throwing != null)
        {
            throwing.Thrown -= OnWeaponThrown;
            throwing.Stuck  -= OnWeaponStuck;
            throwing.Caught -= OnWeaponCaught;
        }
        if (animationEvents != null)
            animationEvents.Footstep -= OnFootstep;
        if (rewind != null)
        {
            rewind.Started -= OnRewindStarted;
            rewind.Ended   -= OnRewindEnded;
        }
        if (arena != null)
            arena.WaveStarted -= OnWave;
        if (targetLock != null)
        {
            targetLock.Locked   -= OnLock;
            targetLock.Switched -= OnLock;
            targetLock.Released -= OnUnlock;
        }
    }

    private void Update()
    {
        if (windSource == null || movement == null)
            return;
        // Começa um pouco acima da corrida e sobe até a velocidade máxima da disparada
        float speed  = movement.PlanarVelocity.magnitude;
        float amount = Mathf.InverseLerp(movement.moveSpeed * 1.1f, movement.sprintTopSpeed, speed);
        float rush   = Mathf.InverseLerp(movement.sprintTopSpeed, movement.sprintTopSpeed + 4f, speed); // acima do limite, só com embalo
        float blend  = 1f - Mathf.Exp(-5f * Time.deltaTime);
        windSource.volume = Mathf.Lerp(windSource.volume, amount * amount * (1f + 0.6f * rush) * windVolume * volume, blend);
        windSource.pitch  = Mathf.Lerp(windSource.pitch, 0.75f + 0.5f * amount + 0.25f * rush, blend);
        if (windSource.volume > 0.002f && !windSource.isPlaying)
            windSource.Play();
        else if (windSource.volume <= 0.002f && windSource.isPlaying)
            windSource.Stop();
    }

    private void LateUpdate()
    {
        if (slideSource == null)
            return;
        float wanted = parkour != null && parkour.IsSliding && Time.timeScale > 0f ? 0.5f * volume : 0f;
        slideSource.volume = Mathf.MoveTowards(slideSource.volume, wanted, 4f * Time.unscaledDeltaTime);
        slideSource.pitch  = 0.55f;
        if (slideSource.volume > 0.002f && !slideSource.isPlaying)
            slideSource.Play();
        else if (slideSource.volume <= 0.002f && slideSource.isPlaying)
            slideSource.Stop();
    }

    // Baque grave com um sino baixo por cima: a onda começou
    private void OnWave(int wave)
    {
        Play(impactSource, heavyHit, 0.55f, 0.55f);
        Play(interfaceSource, lockOn, 0.5f, 0.45f);
    }

    private void OnRewindStarted()
    {
        Play(interfaceSource, unlock, 0.5f, 0.6f);
        rewindSource.volume = 0.55f * volume;
        rewindSource.pitch  = 2.2f;
        rewindSource.Play();
    }

    private void OnRewindEnded()
    {
        rewindSource.Stop();
        Play(interfaceSource, lockOn, 0.45f, 0.8f);
    }

    private void OnSwing() => Play(source, swing, 0.45f, Random.Range(0.9f, 1.15f));
    private void OnDodge() => Play(source, dodge, 0.35f, Random.Range(0.95f, 1.05f));
    private void OnHit(DamageInfo info, Health target) => Play(impactSource, info.heavy ? heavyHit : hit, 1f, Random.Range(0.92f, 1.08f));
    private void OnHurt(DamageInfo info) => Play(impactSource, info.heavy ? heavyHit : hit, 0.9f, Random.Range(0.72f, 0.82f));
    private void OnLock(Health target) => Play(interfaceSource, lockOn, 0.35f, 1f);
    private void OnUnlock() => Play(interfaceSource, unlock, 0.25f, 1f);
    private void OnSlam(Vector3 point) => Play(impactSource, heavyHit, 1f, 0.7f);
    private void OnDoubleJump() => Play(movementSource, dodge, 0.3f, Random.Range(1.2f, 1.35f));
    private void OnWallJump()
    {
        Play(movementSource, land, 0.5f, 1.25f);
        Play(source, dodge, 0.3f, 1.25f);
    }

    private void OnLeap(float charge)
    {
        Play(movementSource, land, 0.6f, 0.9f);
        Play(source, dodge, 0.3f + 0.3f * charge, Mathf.Lerp(1.1f, 0.7f, charge));
    }

    private void OnGrab() => Play(movementSource, land, 0.4f, 1.4f);
    private void OnCaught(TrainingDummy target) => Play(impactSource, land, 0.6f, 1.2f);
    private void OnThrown(TrainingDummy target) => Play(source, swing, 0.6f, 0.7f);
    private void OnWeaponThrown(MeleeWeapon weapon) => Play(source, swing, 0.7f, 0.8f);
    private void OnWeaponStuck(Vector3 point) => Play(movementSource, land, 0.6f, 1.6f);
    private void OnWeaponCaught(MeleeWeapon weapon)
    {
        Play(movementSource, land, 0.5f, 1.8f);
        Play(interfaceSource, lockOn, 0.2f, 1.5f);
    }
    private void OnRoll() => Play(source, dodge, 0.25f, 0.85f);
    private void OnBarReleased(bool exact)
    {
        if (exact)
            Play(interfaceSource, lockOn, 0.3f, 1.25f);
    }

    private void OnFullyCharged() => Play(interfaceSource, lockOn, 0.25f, 0.7f);
    private void OnFootstep() => Play(movementSource, step, footstepVolume, Random.Range(0.85f, 1.15f));
    private void OnLanded(float impact) => Play(movementSource, land, footstepVolume * Mathf.Clamp01(impact / 10f) * 2.5f, Random.Range(0.9f, 1.05f));

    private void Play(AudioSource target, AudioClip clip, float clipVolume, float pitch)
    {
        if (target == null || clip == null || volume <= 0f)
            return;
        target.pitch = pitch;
        target.PlayOneShot(clip, clipVolume * volume);
    }

    // Ruído branco filtrado por um passa-baixa cuja frequência sobe e desce: som de lâmina cortando o ar.
    public static AudioClip CreateWhoosh(string clipName, float duration, float lowCutoff, float highCutoff, int seed)
    {
        int count   = Mathf.CeilToInt(duration * SampleRate);
        var data    = new float[count];
        var random  = new System.Random(seed);
        float lp1 = 0f, lp2 = 0f;

        for (int i = 0; i < count; i++)
        {
            float t        = (float)i / count;
            float envelope = Mathf.Sin(Mathf.PI * Mathf.Pow(t, 0.55f));
            envelope      *= envelope;
            float cutoff   = Mathf.Lerp(lowCutoff, highCutoff, Mathf.Sin(Mathf.PI * t));
            float alpha    = 1f - Mathf.Exp(-2f * Mathf.PI * cutoff / SampleRate);
            float noise    = (float)(random.NextDouble() * 2.0 - 1.0);
            lp1 += alpha * (noise - lp1);
            lp2 += alpha * (lp1 - lp2);
            data[i] = lp2 * envelope;
        }
        return CreateClip(clipName, data, 0.8f);
    }

    // Vento contínuo: ruído filtrado com rajadas lentas. O fim é misturado com o começo para o laço não estalar.
    private static AudioClip CreateWind(string clipName, float duration, int seed)
    {
        int count  = Mathf.CeilToInt(duration * SampleRate);
        int fade   = SampleRate / 4;
        var raw    = new float[count + fade];
        var random = new System.Random(seed);
        float lp1 = 0f, lp2 = 0f, low = 0f;
        for (int i = 0; i < raw.Length; i++)
        {
            float gust   = 0.5f + 0.5f * Mathf.Sin(2f * Mathf.PI * 2f * i / count); // duas rajadas por volta
            float alpha  = 1f - Mathf.Exp(-2f * Mathf.PI * Mathf.Lerp(500f, 1100f, gust) / SampleRate);
            float noise  = (float)(random.NextDouble() * 2.0 - 1.0);
            lp1 += alpha * (noise - lp1);
            lp2 += alpha * (lp1 - lp2);
            low += 0.012f * (lp2 - low);           // tira o ronco grave
            raw[i] = (lp2 - low) * Mathf.Lerp(0.75f, 1f, gust);
        }
        var data = new float[count];
        for (int i = 0; i < count; i++)
        {
            float t = i < fade ? (float)i / fade : 1f;
            data[i] = i < fade ? raw[i] * Mathf.Sqrt(t) + raw[count + i] * Mathf.Sqrt(1f - t) : raw[i];
        }
        return CreateClip(clipName, data, 0.8f);
    }

    // Senoide grave com queda de frequência (o "corpo" do impacto) + estalo curto de ruído.
    public static AudioClip CreateImpact(string clipName, float duration, float frequency, int seed)
    {
        int count  = Mathf.CeilToInt(duration * SampleRate);
        var data   = new float[count];
        var random = new System.Random(seed);
        float phase = 0f, lp = 0f;
        float clickAlpha = 1f - Mathf.Exp(-2f * Mathf.PI * 2500f / SampleRate);

        for (int i = 0; i < count; i++)
        {
            float t     = (float)i / SampleRate;
            float freq  = frequency * (1f + 1.5f * Mathf.Exp(-t * 40f));
            phase      += 2f * Mathf.PI * freq / SampleRate;
            float body  = Mathf.Sin(phase) * Mathf.Exp(-t * 16f);
            float noise = (float)(random.NextDouble() * 2.0 - 1.0);
            lp         += clickAlpha * (noise - lp);
            float click = lp * Mathf.Exp(-t * 70f);
            data[i] = body * 0.9f + click * 1.4f;
        }
        return CreateClip(clipName, data, 0.9f);
    }

    // Passo/pouso: baque grave curto (senoide com leve queda de frequência) + ruído abafado do contato com o chão.
    public static AudioClip CreateThump(string clipName, float duration, float cutoff, float frequency, int seed)
    {
        int count  = Mathf.CeilToInt(duration * SampleRate);
        var data   = new float[count];
        var random = new System.Random(seed);
        float phase = 0f, lp1 = 0f, lp2 = 0f;
        float alpha = 1f - Mathf.Exp(-2f * Mathf.PI * cutoff / SampleRate);
        float decay = 5f / duration;

        for (int i = 0; i < count; i++)
        {
            float t        = (float)i / SampleRate;
            float envelope = Mathf.Exp(-t * decay) * Mathf.Clamp01(t * 500f); // ataque de ~2 ms, sem estalo
            phase         += 2f * Mathf.PI * frequency * (1f + Mathf.Exp(-t * 60f)) / SampleRate;
            float noise    = (float)(random.NextDouble() * 2.0 - 1.0);
            lp1 += alpha * (noise - lp1);
            lp2 += alpha * (lp1 - lp2);
            data[i] = (Mathf.Sin(phase) * 0.7f + lp2 * 2.2f) * envelope;
        }
        return CreateClip(clipName, data, 0.8f);
    }

    // Duas notas senoidais curtas com brilho (harmônico) e decaimento rápido: som de mira travando.
    public static AudioClip CreateChime(string clipName, float duration, float first, float second)
    {
        int count = Mathf.CeilToInt(duration * SampleRate);
        var data  = new float[count];
        float phase = 0f;
        for (int i = 0; i < count; i++)
        {
            float t    = (float)i / SampleRate;
            float freq = t < duration * 0.35f ? first : second;
            phase     += 2f * Mathf.PI * freq / SampleRate;
            float local = t < duration * 0.35f ? t : t - duration * 0.35f;
            float envelope = Mathf.Exp(-local * 18f) * Mathf.Clamp01(local * 800f);
            data[i] = (Mathf.Sin(phase) + 0.3f * Mathf.Sin(phase * 2f)) * envelope;
        }
        return CreateClip(clipName, data, 0.6f);
    }

    public static AudioClip CreateClip(string clipName, float[] data, float peak)
    {
        float max = 0.0001f;
        foreach (float sample in data)
            max = Mathf.Max(max, Mathf.Abs(sample));
        float gain = peak / max;
        for (int i = 0; i < data.Length; i++)
            data[i] *= gain;

        AudioClip clip = AudioClip.Create(clipName, data.Length, 1, SampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }
}
