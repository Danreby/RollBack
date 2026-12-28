using UnityEngine;

// Sons da defesa gerados por código, como os do CombatAudio. O aviso de cada cor de golpe tem o seu:
// branco é um tinido curto e baixo, azul são duas notas claras que sobem, vermelho é um ronco que raspa.
public class DefenseAudio : MonoBehaviour
{
    [Range(0f, 1f)] public float volume = 0.7f;

    private const int SampleRate = 44100;

    private AudioSource warning;  // avisos dos golpes
    private AudioSource contact;  // bloqueio, aparo, quebras
    private AudioClip glint, blueGlint, redGlint, block, parry, guardBreak, postureBreak, step, execution;

    private void Awake()
    {
        warning = CreateSource();
        contact = CreateSource();
        glint        = CreateMetal("Aviso", 0.16f, new[] { 3100f, 4700f }, 26f, 0f, 0f, 11);
        blueGlint    = CreateNotes("AvisoAzul", 0.42f, 1320f, 1980f);
        redGlint     = CreateGrowl("AvisoVermelho", 0.48f);
        block        = CreateMetal("Bloqueio", 0.22f, new[] { 420f, 1130f, 1790f }, 20f, 130f, 0.35f, 12);
        // Parciais fora da série harmônica: é o que faz soar como lâmina
        parry        = CreateMetal("Aparo", 0.85f, new[] { 1240f, 2210f, 3380f, 4870f, 6630f }, 5.5f, 95f, 0.25f, 13);
        guardBreak   = CreateMetal("GuardaQuebrada", 0.6f, new[] { 310f, 540f, 905f, 1410f }, 9f, 70f, 0.7f, 14);
        postureBreak = CreateMetal("PosturaQuebrada", 1f, new[] { 196f, 523f, 831f, 1760f }, 4.5f, 55f, 0.6f, 15);
        step         = CreateWhoosh("PassoFantasma", 0.24f, 16);
        execution    = CreateMetal("Finalizacao", 1.1f, new[] { 147f, 392f, 1109f }, 5f, 45f, 0.8f, 17);
    }

    private void OnDestroy()
    {
        foreach (AudioClip clip in new[] { glint, blueGlint, redGlint, block, parry, guardBreak, postureBreak, step, execution })
            Destroy(clip);
    }

    public void Glint(SparringAI.AttackKind kind)
    {
        if (kind == SparringAI.AttackKind.Red)
            Play(warning, redGlint, 0.9f, 1f);
        else if (kind == SparringAI.AttackKind.Blue)
            Play(warning, blueGlint, 0.6f, 1f);
        else
            Play(warning, glint, 0.22f, 1f);
    }

    public void Block(bool strong) => Play(contact, block, strong ? 1f : 0.75f, Random.Range(0.94f, 1.06f) * (strong ? 0.85f : 1f));
    public void Parry(bool strong) => Play(contact, parry, 1f, Random.Range(0.97f, 1.04f) * (strong ? 1.12f : 1f));
    public void Break(bool enemy) => Play(contact, enemy ? postureBreak : guardBreak, 1f, 1f);
    public void Step() => Play(contact, step, 0.6f, Random.Range(0.95f, 1.05f));
    public void Execution() => Play(contact, execution, 1f, 1f);

    private AudioSource CreateSource()
    {
        var source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake  = false;
        source.spatialBlend = 0f;
        return source;
    }

    private void Play(AudioSource target, AudioClip clip, float clipVolume, float pitch)
    {
        target.pitch = pitch;
        target.PlayOneShot(clip, clipVolume * volume);
    }

    // Lâmina: parciais que somem cada uma no seu tempo, um estalo no começo e um baque grave opcional
    private static AudioClip CreateMetal(string clipName, float duration, float[] partials, float decay, float thump, float thumpLevel, int seed)
    {
        var data   = new float[(int)(duration * SampleRate)];
        var random = new System.Random(seed);
        for (int i = 0; i < data.Length; i++)
        {
            float t = i / (float)SampleRate;
            float sum = 0f;
            for (int p = 0; p < partials.Length; p++)
                sum += Mathf.Sin(2f * Mathf.PI * partials[p] * t + p) * Mathf.Exp(-t * decay * (1f + p * 0.45f)) / (1f + p * 0.35f);
            float click = (float)(random.NextDouble() * 2.0 - 1.0) * Mathf.Exp(-t * 170f) * 1.4f;
            float body  = thump > 0f ? Mathf.Sin(2f * Mathf.PI * thump * t * (1f + 0.6f * Mathf.Exp(-t * 30f))) * Mathf.Exp(-t * 13f) * thumpLevel * partials.Length : 0f;
            data[i] = (sum + click + body) * Mathf.Clamp01(t * 1500f);
        }
        return CreateClip(clipName, data, 0.85f);
    }

    private static AudioClip CreateNotes(string clipName, float duration, float first, float second)
    {
        var data = new float[(int)(duration * SampleRate)];
        for (int i = 0; i < data.Length; i++)
        {
            float t = i / (float)SampleRate, late = t - 0.09f;
            float a = Mathf.Sin(2f * Mathf.PI * first * t) * Mathf.Exp(-t * 12f);
            float b = late > 0f ? (Mathf.Sin(2f * Mathf.PI * second * late) + 0.3f * Mathf.Sin(4.02f * Mathf.PI * second * late)) * Mathf.Exp(-late * 9f) : 0f;
            data[i] = (a + b) * Mathf.Clamp01(t * 600f);
        }
        return CreateClip(clipName, data, 0.7f);
    }

    // Dois tons graves desafinados e saturados, subindo até o golpe
    private static AudioClip CreateGrowl(string clipName, float duration)
    {
        var data = new float[(int)(duration * SampleRate)];
        float phaseA = 0f, phaseB = 0f;
        for (int i = 0; i < data.Length; i++)
        {
            float t = i / (float)data.Length;
            float frequency = Mathf.Lerp(170f, 330f, t * t);
            phaseA += 2f * Mathf.PI * frequency / SampleRate;
            phaseB += 2f * Mathf.PI * frequency * 1.414f / SampleRate; // trítono: soa a perigo
            float wave = Mathf.Sin(phaseA) + Mathf.Sin(phaseB) + 0.4f * Mathf.Sin(phaseA * 5f);
            data[i] = (float)System.Math.Tanh(wave * 2.2f) * Mathf.Clamp01(t * 25f) * Mathf.Clamp01((1f - t) * 6f);
        }
        return CreateClip(clipName, data, 0.6f);
    }

    private static AudioClip CreateWhoosh(string clipName, float duration, int seed)
    {
        var data   = new float[(int)(duration * SampleRate)];
        var random = new System.Random(seed);
        float low = 0f, high = 0f;
        for (int i = 0; i < data.Length; i++)
        {
            float t = i / (float)data.Length;
            float noise = (float)(random.NextDouble() * 2.0 - 1.0);
            low  += Mathf.Lerp(0.05f, 0.5f, t) * (noise - low);
            high += 0.04f * (low - high);
            data[i] = (low - high) * Mathf.Sin(Mathf.PI * Mathf.Sqrt(t));
        }
        return CreateClip(clipName, data, 0.8f);
    }

    private static AudioClip CreateClip(string clipName, float[] data, float peak)
    {
        float max = 0.0001f;
        foreach (float sample in data)
            max = Mathf.Max(max, Mathf.Abs(sample));
        for (int i = 0; i < data.Length; i++)
            data[i] *= peak / max;
        AudioClip clip = AudioClip.Create(clipName, data.Length, 1, SampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }
}
