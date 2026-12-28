using UnityEngine;

// Sons das variações de golpe, sintetizados como os do CombatAudio: carga subindo e cheia, estocada, esquiva no ar,
// pisão no inimigo, brilho da pausa, troca de arma e mudança de nota do estilo.
[RequireComponent(typeof(PlayerCombat))]
public class OffenseAudio : MonoBehaviour
{
    [Range(0f, 1f)] public float volume = 0.7f;

    private PlayerCombat combat;
    private StyleMeter style;
    private AudioSource strikes, interfaceSource, chargeSource;
    private AudioClip rush, stomp, glint, full, blade, riser;
    private bool ready;

    private void Awake()
    {
        combat = GetComponent<PlayerCombat>();
        style  = GetComponent<StyleMeter>();
        strikes         = CreateSource();
        interfaceSource = CreateSource();
        chargeSource    = CreateSource();

        rush  = CombatAudio.CreateWhoosh("Rush", 0.34f, 260f, 2600f, 21);
        stomp = CombatAudio.CreateThump("Stomp", 0.2f, 1200f, 95f, 22);
        glint = CombatAudio.CreateChime("Glint", 0.22f, 2350f, 3130f);
        full  = CombatAudio.CreateChime("Charge Full", 0.4f, 880f, 1760f);
        blade = CombatAudio.CreateChime("Blade", 0.2f, 1870f, 2490f);
        riser = CreateRiser();
        chargeSource.clip = riser;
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
        combat.ChargeFilled   += OnChargeFilled;
        combat.ChargeReleased += OnChargeReleased;
        combat.StingerStarted += OnRush;
        combat.AirDashed      += OnRush;
        combat.EnemyStepped   += OnStep;
        combat.PauseOpened    += OnPause;
        combat.WeaponChanged  += OnWeapon;
        if (style != null)
            style.RankChanged += OnRank;
    }

    private void OnDisable()
    {
        combat.ChargeFilled   -= OnChargeFilled;
        combat.ChargeReleased -= OnChargeReleased;
        combat.StingerStarted -= OnRush;
        combat.AirDashed      -= OnRush;
        combat.EnemyStepped   -= OnStep;
        combat.PauseOpened    -= OnPause;
        combat.WeaponChanged  -= OnWeapon;
        if (style != null)
            style.RankChanged -= OnRank;
    }

    private void Start()
    {
        ready = true; // a arma inicial não faz som
    }

    private void Update()
    {
        // O tom sobe com a carga e some quando ela enche, solta ou é cortada (dano, esquiva, menu)
        bool rising = combat.IsCharging && combat.ChargeLevel < 1f && Time.timeScale > 0f;
        if (rising && !chargeSource.isPlaying)
            chargeSource.Play();
        else if (!rising && chargeSource.isPlaying)
            chargeSource.Stop();
        chargeSource.volume = 0.3f * volume;
    }

    private void OnChargeFilled() => Play(interfaceSource, full, 0.4f, 1f);
    private void OnChargeReleased(float level) => Play(strikes, rush, 0.3f + 0.35f * level, Mathf.Lerp(1.1f, 0.75f, level));
    private void OnRush() => Play(strikes, rush, 0.5f, Random.Range(0.95f, 1.08f));
    private void OnStep(Health foe) => Play(strikes, stomp, 0.8f, Random.Range(0.95f, 1.1f));
    private void OnPause() => Play(interfaceSource, glint, 0.14f, 1f);

    private void OnWeapon(MeleeWeapon weapon)
    {
        if (ready && weapon != null)
            Play(interfaceSource, blade, 0.2f, Random.Range(0.92f, 1.05f));
    }

    private void OnRank(int rank, bool up)
    {
        if (up && rank >= 1)
            Play(interfaceSource, full, 0.16f + 0.02f * rank, 0.8f + 0.09f * rank);
    }

    private void Play(AudioSource target, AudioClip clip, float clipVolume, float pitch)
    {
        if (volume <= 0f)
            return;
        target.pitch = pitch;
        target.PlayOneShot(clip, clipVolume * volume);
    }

    // Nota que sobe duas oitavas enquanto a carga enche
    private static AudioClip CreateRiser()
    {
        const int rate = 44100;
        var data = new float[(int)(rate * 0.8f)];
        float phase = 0f;
        for (int i = 0; i < data.Length; i++)
        {
            float t = (float)i / data.Length;
            phase  += 2f * Mathf.PI * Mathf.Lerp(130f, 520f, t * t) / rate;
            data[i] = (Mathf.Sin(phase) + 0.35f * Mathf.Sin(phase * 2.01f)) * Mathf.Clamp01(t * 12f) * Mathf.Lerp(0.35f, 1f, t) * Mathf.Clamp01((1f - t) * 30f);
        }
        return CombatAudio.CreateClip("Charge", data, 0.5f);
    }
}
