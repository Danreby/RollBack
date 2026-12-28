using UnityEngine;

// Opções do jogador, guardadas entre partidas (PlayerPrefs). Os multiplicadores valem 1 no padrão,
// então quem lê só multiplica o próprio valor de cena.
public static class GameSettings
{
    private const string Prefix = "opcoes.";

    public static float Sensitivity { get; private set; } = 1f;
    public static float Volume { get; private set; } = 1f;
    public static float Shake { get; private set; } = 1f;
    // Campo de visão, vibração e rastros da disparada: 0 desliga, para quem enjoa
    public static float SpeedEffect { get; private set; } = 1f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Load()
    {
        Sensitivity = Read("sensibilidade", 0.2f, 3f);
        Volume      = Read("volume", 0f, 1f);
        Shake       = Read("tremor", 0f, 1f);
        SpeedEffect = Read("velocidade", 0f, 1f);
        AudioListener.volume = Volume;
    }

    public static void SetSensitivity(float value) { Sensitivity = Write("sensibilidade", value, 0.2f, 3f); }
    public static void SetShake(float value)       { Shake       = Write("tremor", value, 0f, 1f); }
    public static void SetSpeedEffect(float value) { SpeedEffect = Write("velocidade", value, 0f, 1f); }

    public static void SetVolume(float value)
    {
        Volume = Write("volume", value, 0f, 1f);
        AudioListener.volume = Volume;
    }

    private static float Read(string key, float min, float max)
    {
        return Mathf.Clamp(PlayerPrefs.GetFloat(Prefix + key, 1f), min, max);
    }

    private static float Write(string key, float value, float min, float max)
    {
        value = Mathf.Clamp(value, min, max);
        PlayerPrefs.SetFloat(Prefix + key, value);
        return value;
    }
}
