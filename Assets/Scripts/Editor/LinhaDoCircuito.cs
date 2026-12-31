using System.Collections.Generic;
using System.Linq;
using UnityEngine;

// A linha central do circuito: por onde ele passa, quanto vira e quanto desce. O MontarCircuito pendura as peças nela e
// o jogador simulado dos testes corre por ela. Todo lugar é dado por três números: s, os metros andados desde a
// largada; x, os metros para a direita da linha; e y, os metros acima do chão da linha.
//
// Curva nenhuma começa de uma vez. Em cada uma a curvatura cresce no primeiro terço, fica igual no meio e volta a zero
// no último: quem corre vai virando a câmera aos poucos, e os vãos ficam nos pontos em que a linha está reta. O raio
// mínimo é 0,7 x comprimento / ângulo. A 16 m/s, 20 m de raio pedem 46 graus por segundo da câmera, e a câmera da
// disparada acompanha até 75 sozinha.
public static class LinhaDoCircuito
{
    public class Trecho
    {
        public string nome;
        public (float comprimento, float graus, float queda)[] partes;     // graus: positivo vira à direita; queda: metros por metro
        public (float s, float altura)[] degraus = new (float, float)[0];  // o chão muda de altura de uma vez, em s contado do começo do trecho
        public float inicio, fim;
    }

    public static readonly Trecho[] Trechos =
    {
        new Trecho { nome = "Largada", partes = new[] { (16f, 0f, 0f), (44f, 0f, 0.30f), (56f, 80f, 0.10f), (24f, 0f, 0.04f) } },
        new Trecho { nome = "Ondas", partes = new[] { (40f, -75f, 0.10f), (40f, 75f, 0.10f), (40f, -75f, 0.10f), (40f, 75f, 0.10f) },
                     degraus = new[] { (40f, -1f), (80f, -1f), (120f, -1f), (160f, -1f) } },
        new Trecho { nome = "Paredões", partes = new[] { (26f, 0f, 0f), (28f, -50f, 0.03f), (28f, 50f, 0.03f), (28f, -50f, 0.03f), (30f, 0f, 0f) } },
        new Trecho { nome = "Muros", partes = new[] { (14f, 0f, 0f), (46f, 70f, 0f), (42f, 0f, 0f), (38f, 0f, 0.06f) },
                     degraus = new[] { (14f, 4.4f), (76f, 4.4f), (102f, -6.5f) } },
        new Trecho { nome = "Barras", partes = new[] { (12f, 0f, 0f), (24f, -50f, 0f), (24f, 0f, 0f), (24f, 50f, 0f), (36f, 0f, 0.03f) },
                     degraus = new[] { (31.5f, 1.8f), (75.5f, 2.2f) } },
        new Trecho { nome = "Grande curva", partes = new[] { (150f, -180f, 0.12f), (16f, 0f, 0.04f) }, degraus = new[] { (73f, -1f) } },
        new Trecho { nome = "Cipós", partes = new[] { (12f, 0f, 0f), (28f, 45f, 0f), (44f, 0f, 0.04f) }, degraus = new[] { (40f, 1f) } },
        new Trecho { nome = "Ladeira", partes = new[] { (44f, -65f, 0.32f), (48f, 65f, 0.32f), (48f, -65f, 0.32f), (64f, 0f, 0.05f) },
                     degraus = new[] { (160f, -4f) } },
        // A saída passa por baixo da entrada: a volta desce mais que os 14 m do fallDepth, senão daria para cortar caminho caindo
        new Trecho { nome = "Caracol", partes = new[] { (20f, 0f, 0f), (120f, 270f, 0.135f), (16f, 0f, 0f) } },
        new Trecho { nome = "Tudo junto", partes = new[] { (20f, 0f, 0f), (30f, -50f, 0f), (30f, 50f, 0f), (52f, 0f, 0f), (50f, -60f, 0f), (46f, 0f, 0f) },
                     degraus = new[] { (120f, 1f), (176f, 4.4f), (204f, 4.4f) } },
    };

    private const float Passo = 0.25f;      // metros entre uma amostra e outra
    private const float Suaviza = 4f;       // a queda muda aos poucos, em tantos metros para cada lado

    private static readonly List<Vector3> centro = new List<Vector3>();    // sem os degraus
    private static readonly List<float> rumo = new List<float>(), curva = new List<float>(), queda = new List<float>();
    private static readonly List<(float s, float altura)> degraus = new List<(float, float)>();

    public static float Comprimento { get; private set; }
    // Onde a linha começa no mundo
    public static Vector3 Origem = new Vector3(400f, 175f, -100f);

    static LinhaDoCircuito()
    {
        var bruta = new List<float>();
        float s = 0f;
        foreach (Trecho t in Trechos)
        {
            t.inicio = s;
            degraus.AddRange(t.degraus.Select(d => (t.inicio + d.s, d.altura)));
            foreach (var (comprimento, graus, desce) in t.partes)
            {
                int passos = Mathf.RoundToInt(comprimento / Passo);
                float rampa = 0.3f * comprimento, maxima = graus * Mathf.Deg2Rad / (0.7f * comprimento);
                for (int i = 0; i < passos; i++)
                {
                    float d = (i + 0.5f) * Passo;
                    curva.Add(maxima * Mathf.Min(1f, d / rampa, (comprimento - d) / rampa));
                    bruta.Add(desce);
                }
                s += passos * Passo;
            }
            t.fim = s;
        }
        Comprimento = s;

        int janela = Mathf.RoundToInt(Suaviza / Passo);
        Vector3 p = Vector3.zero;
        float yaw = 0f;
        for (int i = 0; i <= bruta.Count; i++)
        {
            float soma = 0f;
            for (int j = -janela; j <= janela; j++)
                soma += bruta[Mathf.Clamp(i + j, 0, bruta.Count - 1)];
            centro.Add(p);
            rumo.Add(yaw);
            queda.Add(soma / (2 * janela + 1));
            if (i == bruta.Count)
                break;
            float meio = yaw + curva[i] * Passo * 0.5f;
            p   += new Vector3(Mathf.Sin(meio), -queda[i], Mathf.Cos(meio)) * Passo;
            yaw += curva[i] * Passo;
        }
        curva.Add(0f);
    }

    public static Trecho Ache(string nome) => Trechos.First(t => t.nome == nome);

    private static float Amostra(List<float> lista, float s)
    {
        float f = Mathf.Clamp(s / Passo, 0f, lista.Count - 1);
        int i = Mathf.Min((int)f, lista.Count - 2);
        return Mathf.Lerp(lista[i], lista[i + 1], f - i);
    }

    // Radianos, crescendo para a direita
    public static float Rumo(float s) => Amostra(rumo, s);
    // Radianos por metro
    public static float Curvatura(float s) => Amostra(curva, s);
    public static float Queda(float s) => Amostra(queda, s);
    public static Quaternion Giro(float s) => Quaternion.Euler(0f, Rumo(s) * Mathf.Rad2Deg, 0f);
    public static Vector3 Frente(float s) => new Vector3(Mathf.Sin(Rumo(s)), 0f, Mathf.Cos(Rumo(s)));
    public static Vector3 Direita(float s) => new Vector3(Mathf.Cos(Rumo(s)), 0f, -Mathf.Sin(Rumo(s)));

    // Quanto o piso deita para dentro da curva: metros que ele sobe por metro para a direita
    public static float Deita(float s) => -Mathf.Tan(Mathf.Clamp(Curvatura(s) * 190f, -9f, 9f) * Mathf.Deg2Rad);

    // antes: bem em cima de um degrau, vale a altura de quem ainda não passou por ele
    public static Vector3 Ponto(float s, float x = 0f, float y = 0f, bool antes = false)
    {
        float f = Mathf.Clamp(s / Passo, 0f, centro.Count - 1);
        int i = Mathf.Min((int)f, centro.Count - 2);
        Vector3 p = Origem + Vector3.Lerp(centro[i], centro[i + 1], f - i) + Direita(s) * x;
        foreach (var (onde, altura) in degraus)
            if (antes ? onde < s - 1e-3f : onde <= s + 1e-3f)
                p.y += altura;
        p.y += y;
        return p;
    }

    // O contrário de Ponto: s, x e y de um lugar, procurando perto de 'perto' (a linha passa por cima dela mesma no caracol)
    public static Vector3 Local(Vector3 mundo, float perto, float alcance = 45f)
    {
        int de = Mathf.Max(0, (int)((perto - alcance) / Passo)), ate = Mathf.Min(centro.Count - 1, (int)((perto + alcance) / Passo));
        float melhor = float.MaxValue, s = perto;
        for (int i = de; i <= ate; i++)
        {
            Vector3 d = Origem + centro[i] - mundo;
            float longe = d.x * d.x + d.z * d.z;
            if (longe >= melhor)
                continue;
            melhor = longe;
            s = i * Passo;
        }
        Vector3 fora = mundo - Ponto(s);
        return new Vector3(Vector3.Dot(fora, Direita(s)), fora.y, s + Vector3.Dot(fora, Frente(s)));
    }
}
