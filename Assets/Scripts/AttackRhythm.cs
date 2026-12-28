using UnityEngine;

// Ritmo dentro de um golpe. Um clipe tocado em velocidade constante fica duro: o corpo sobe a arma e corta
// com a mesma pressa. Aqui a velocidade muda ao longo do golpe, como numa cena de luta: o começo responde
// na hora, a arma segura um instante no alto (rhythm.x), o corte estala (rhythm.y), o fim assenta com o
// peso (rhythm.z) e o resto volta ao normal.
//
// A curva é a lentidão s(n) (o inverso da velocidade) em cada ponto n do clipe, feita de trechos suaves
// entre nós tirados das janelas de acerto. A velocidade devolvida é média(s) / s(n): como a média é medida
// até o ponto em que o golpe seguinte pode emendar, a cadência da sequência continua a mesma de um golpe
// tocado em velocidade constante, só que com o tempo distribuído de outro jeito.
//
// O PlayerCombat multiplica por isto a velocidade do Animator (ActionSpeed) e a do próprio relógio. Serve
// igual para os inimigos: use as versões que recebem o ritmo e as janelas, e Seconds para saber quantos
// segundos faltam para o acerto (o clarão de aviso, por exemplo).
public static class AttackRhythm
{
    private const float MinRate = 0.2f, MaxRate = 4f;
    // Onde a preparação segura, em fração do trecho antes do primeiro acerto
    private const float HoldStart = 0.45f, HoldEnd = 0.8f;
    // Intervalo entre dois acertos (fração do clipe): colados seguem na mesma velocidade; afastados respiram
    private const float JoinedGap = 0.05f, ApartGap = 0.25f;
    // Tempo que o corpo leva para assentar depois do último acerto (fração do clipe)
    private const float SettleTime = 0.12f;

    // Nós da curva: ponto do clipe e lentidão ali. Reaproveitados a cada chamada (só a thread principal usa)
    private static readonly float[] at = new float[64];
    private static readonly float[] slowness = new float[64];
    private static int count;

    // Velocidade relativa do golpe no ponto n (0 a 1) do clipe
    public static float Rate(AttackData attack, float n)
    {
        return attack != null ? Rate(attack.rhythm, attack.hitWindows, attack.comboTime, n) : 1f;
    }

    // chainTime: ponto do clipe até o qual a duração total é preservada (AttackData.comboTime)
    public static float Rate(Vector3 rhythm, Vector2[] windows, float chainTime, float n)
    {
        if (!Build(rhythm, windows))
            return 1f;
        chainTime = Mathf.Clamp(chainTime, 0.05f, 1f);
        return Mathf.Clamp(Area(chainTime) / chainTime / SlownessAt(Mathf.Clamp01(n)), MinRate, MaxRate);
    }

    // Segundos que o golpe leva para ir de "from" a "to" (0 a 1), com o clipe durando "duration" sem ritmo
    public static float Seconds(Vector3 rhythm, Vector2[] windows, float chainTime, float duration, float from, float to)
    {
        if (to <= from)
            return 0f;
        if (!Build(rhythm, windows))
            return (to - from) * duration;
        chainTime = Mathf.Clamp(chainTime, 0.05f, 1f);
        return duration * (Area(Mathf.Clamp01(to)) - Area(Mathf.Clamp01(from))) * chainTime / Area(chainTime);
    }

    private static bool Build(Vector3 rhythm, Vector2[] windows)
    {
        if (windows == null || windows.Length == 0 || rhythm == Vector3.one)
            return false;
        float hold = Slowness(rhythm.x), cut = Slowness(rhythm.y), settle = Slowness(rhythm.z);
        count = 0;
        float start = Mathf.Clamp01(windows[0].x);
        Knot(0f, 1f);
        Knot(start * HoldStart, hold);
        Knot(start * HoldEnd, hold);
        Knot(start, cut);
        for (int i = 0; i < windows.Length; i++)
        {
            float end = Mathf.Clamp01(windows[i].y);
            Knot(end, cut);
            if (i == windows.Length - 1 || count > at.Length - 12)
                break;
            // Entre dois cortes o corpo toma fôlego, tanto mais quanto mais longe eles estiverem
            float gap = Mathf.Clamp01(windows[i + 1].x) - end;
            float breath = Mathf.Lerp(cut, (1f + hold) * 0.5f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(JoinedGap, ApartGap, gap)));
            Knot(end + gap * 0.45f, breath);
            Knot(end + gap * 0.6f, breath);
            Knot(end + gap, cut);
        }
        float last = at[count - 1], room = Mathf.Min(SettleTime, (1f - last) / 3f);
        Knot(last + room, settle);
        Knot(last + room * 1.5f, settle);
        Knot(last + room * 3f, 1f);
        Knot(1f, 1f);
        return true;
    }

    private static float Slowness(float rate) => 1f / Mathf.Clamp(rate, MinRate, MaxRate);

    private static void Knot(float n, float value)
    {
        at[count] = count > 0 ? Mathf.Max(n, at[count - 1]) : n;
        slowness[count++] = value;
    }

    private static float SlownessAt(float n)
    {
        for (int i = 1; i < count; i++)
            if (n < at[i])
                return Mathf.SmoothStep(slowness[i - 1], slowness[i], (n - at[i - 1]) / (at[i] - at[i - 1]));
        return slowness[count - 1];
    }

    // Integral da lentidão de 0 a n: tempo gasto até ali. Exata, porque cada trecho é um smoothstep
    private static float Area(float n)
    {
        float area = 0f;
        for (int i = 1; i < count; i++)
        {
            float width = at[i] - at[i - 1];
            if (width <= 0f)
                continue;
            float u = Mathf.Clamp01((n - at[i - 1]) / width);
            area += width * (slowness[i - 1] * u + (slowness[i] - slowness[i - 1]) * (u * u * u - 0.5f * u * u * u * u));
            if (n <= at[i])
                break;
        }
        return area;
    }
}
