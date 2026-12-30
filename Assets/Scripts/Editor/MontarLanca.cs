using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

// Golpes de lança (LN-*). O pacote de haste só traz uma estocada; os outros saem daqui: pernas e quadril vêm de clipes
// prontos, e os braços levam a haste por um trajeto próprio, com a mão direita atrás e a esquerda correndo na frente.
// O resultado é um clipe humanoide comum em Assets/Animations/Golpes. Rodar de novo refaz os mesmos arquivos.
//
// Menu: Tools > RollBack > Gerar golpes de lança. Depois: Medir golpes novos, movesets.py e Montar golpes.
public static class MontarLanca
{
    private const string Pasta  = "Assets/Animations/Golpes/";
    private const string Modelo = "Assets/ExplosiveLLC/RPG Character Mecanim Animation Pack FREE/Models/Characters/RPG-Character.FBX";
    private const string Kevin  = "Assets/Kevin Iglesias/Human Animations/Animations/Male/Combat/";
    private const string Q      = "Assets/Animations/Quaternius/";
    private const string Haste  = Kevin + "Polearm/HumanM@AttackPolearm01.fbx";
    private const string Corte  = Kevin + "2H/HumanM@Attack2H01.fbx";
    private const int Fps = 60;

    // Onde a haste passa pela mão direita e para onde ela corre, no espaço do osso (o encaixe do WeaponPickup)
    private static readonly Vector3 Punho = new Vector3(-0.172f, 0.018f, -0.007f), Eixo = new Vector3(-0.004f, -0.08f, 0.997f).normalized;

    // Instante t do golpe: que clipe (e que segundo dele) dá o corpo
    internal struct Corpo { public float t; public string clipe; public float em; }

    // Instante t do golpe: mão direita em relação ao meio dos ombros, na direção do peito (x direita, y cima, z frente); rumo
    // da ponta no espaço do personagem (yaw 0 = frente, + = direita; pitch 90 = para cima, mais que isso = para trás por cima);
    // distância entre as mãos; para onde o peito olha; quanto se inclina; e quanto o corpo inteiro já girou
    private struct Chave
    {
        public float t, yaw, pitch, maos, peito, inclina, giro;
        public Vector3 mao;
        public float[] Valores => new[] { mao.x, mao.y, mao.z, yaw, pitch, maos, peito, inclina, giro };
    }

    private class Golpe { public string nome; public Corpo[] corpo; public Chave[] chaves; }

    internal static Corpo C(float t, string clipe, float em) => new Corpo { t = t, clipe = clipe, em = em };
    private static Chave K(float t, float x, float y, float z, float yaw, float pitch, float maos, float peito, float inclina = 0f, float giro = 0f) =>
        new Chave { t = t, mao = new Vector3(x, y, z), yaw = yaw, pitch = pitch, maos = maos, peito = peito, inclina = inclina, giro = giro };
    // A postura de combate com a haste, onde quase todo golpe começa e acaba
    private static Chave Posto(float t, float giro = 0f) => K(t, 0.23f, -0.5f, 0.59f, -66f, 34f, 0.69f, 30f, 0f, giro);

    private static string Rpg(string nome) => Montagem.Rpg + "2Hand-Sword/RPG-Character@2Hand-Sword-" + nome + ".FBX";

    private static IEnumerable<Golpe> Golpes()
    {
        // Estocada na altura do ombro, com a mão de trás alta
        yield return new Golpe { nome = "LN-Alta",
            corpo = new[] { C(0f, Haste, 0f), C(0.2f, Haste, 0.17f), C(0.3f, Haste, 0.3f), C(0.44f, Haste, 0.47f), C(0.62f, Haste, 0.64f), C(1.2f, Haste, 1.37f) },
            chaves = new[] { Posto(0f), K(0.2f, 0.42f, 0.05f, 0.35f, -4f, -3f, 0.62f, 88f), K(0.3f, 0.44f, 0.12f, 0.2f, 0f, -5f, 0.62f, 98f),
                K(0.44f, -0.12f, 0.02f, 0.62f, 0f, -7f, 0.24f, 34f), K(0.62f, -0.06f, -0.02f, 0.6f, 0f, -6f, 0.24f, 32f), K(0.86f, 0.24f, -0.34f, 0.42f, -14f, 12f, 0.45f, 34f), Posto(1.2f) } };
        // Três estocadas sem recolher o corpo todo: no peito, nas pernas e a funda
        yield return new Golpe { nome = "LN-Rajada",
            corpo = new[] { C(0f, Haste, 0f), C(0.18f, Haste, 0.25f), C(0.31f, Haste, 0.44f), C(0.42f, Haste, 0.37f), C(0.53f, Haste, 0.46f), C(0.64f, Haste, 0.34f), C(0.77f, Haste, 0.5f), C(0.93f, Haste, 0.66f), C(1.45f, Haste, 1.37f) },
            chaves = new[] { Posto(0f), K(0.18f, 0.46f, -0.25f, 0.4f, -2f, 4f, 0.62f, 88f), K(0.31f, -0.1f, -0.2f, 0.58f, 1f, 4f, 0.28f, 40f), K(0.42f, 0.38f, -0.3f, 0.35f, -3f, 0f, 0.55f, 72f),
                K(0.53f, -0.06f, -0.38f, 0.56f, -1f, -11f, 0.28f, 38f), K(0.64f, 0.46f, -0.2f, 0.3f, 1f, 2f, 0.62f, 92f), K(0.77f, -0.16f, -0.2f, 0.62f, 0f, 1f, 0.22f, 26f),
                K(0.93f, -0.1f, -0.24f, 0.6f, 0f, 1f, 0.22f, 28f), K(1.15f, 0.24f, -0.42f, 0.4f, -14f, 12f, 0.45f, 34f), Posto(1.45f) } };
        // Varredura da esquerda para a direita, na altura do peito
        yield return new Golpe { nome = "LN-Varredura",
            corpo = new[] { C(0f, Haste, 0f), C(0.22f, Haste, 0.15f), C(0.3f, Haste, 0.27f), C(0.46f, Haste, 0.42f), C(0.6f, Haste, 0.52f), C(0.8f, Haste, 0.66f), C(1.25f, Haste, 1.37f) },
            chaves = new[] { Posto(0f), K(0.22f, 0.08f, -0.34f, 0.52f, -118f, 16f, 0.6f, -8f), K(0.3f, 0.06f, -0.3f, 0.52f, -128f, 14f, 0.6f, -16f), K(0.45f, 0.14f, -0.28f, 0.52f, -8f, 1f, 0.5f, 28f),
                K(0.56f, 0.3f, -0.32f, 0.42f, 72f, -3f, 0.36f, 74f), K(0.74f, 0.36f, -0.34f, 0.36f, 98f, -2f, 0.34f, 86f), K(0.95f, 0.3f, -0.42f, 0.42f, 20f, 18f, 0.45f, 58f), Posto(1.25f) } };
        // A volta: da direita para a esquerda. Começa onde a varredura acaba
        yield return new Golpe { nome = "LN-Reves",
            corpo = new[] { C(0f, Corte, 0.24f), C(0.18f, Corte, 0.42f), C(0.26f, Corte, 0.48f), C(0.4f, Corte, 0.57f), C(0.52f, Corte, 0.64f), C(0.72f, Corte, 0.8f), C(1.25f, Corte, 1.6f) },
            chaves = new[] { K(0f, 0.36f, -0.34f, 0.36f, 98f, 4f, 0.36f, 86f), K(0.18f, 0.42f, -0.24f, 0.32f, 128f, 14f, 0.34f, 104f), K(0.26f, 0.42f, -0.22f, 0.32f, 132f, 14f, 0.34f, 106f),
                K(0.4f, 0.2f, -0.3f, 0.52f, 10f, -2f, 0.5f, 26f), K(0.51f, 0.04f, -0.34f, 0.54f, -78f, -4f, 0.6f, -30f), K(0.7f, 0f, -0.36f, 0.52f, -104f, -2f, 0.6f, -42f), Posto(1.25f) } };
        // Ceifa: o mesmo caminho rente ao chão, com o peso todo nas pernas
        yield return new Golpe { nome = "LN-Ceifa",
            corpo = new[] { C(0f, Haste, 0f), C(0.24f, Corte, 0.36f), C(0.38f, Corte, 0.47f), C(0.52f, Corte, 0.58f), C(0.64f, Corte, 0.66f), C(0.86f, Corte, 0.88f), C(1.4f, Corte, 1.6f) },
            chaves = new[] { Posto(0f), K(0.24f, 0.44f, -0.3f, 0.3f, 118f, 4f, 0.36f, 104f), K(0.38f, 0.44f, -0.3f, 0.3f, 136f, 2f, 0.34f, 112f, 6f), K(0.52f, 0.22f, -0.44f, 0.5f, 6f, -21f, 0.5f, 20f, 16f),
                K(0.64f, 0.04f, -0.46f, 0.52f, -92f, -19f, 0.6f, -44f, 14f), K(0.86f, 0f, -0.44f, 0.52f, -116f, -12f, 0.6f, -52f, 8f), Posto(1.4f) } };
        // Giro: uma volta inteira para a esquerda sobre o pé direito, com a haste estendida
        yield return new Golpe { nome = "LN-Giro",
            corpo = new[] { C(0f, Haste, 0f), C(0.2f, Haste, 0.12f), C(0.62f, Haste, 0.27f), C(0.76f, Haste, 0.44f), C(0.95f, Haste, 0.62f), C(1.45f, Haste, 1.37f) },
            chaves = new[] { Posto(0f), K(0.16f, 0.34f, -0.3f, 0.38f, 40f, 4f, 0.42f, 70f, 0f, 24f), K(0.26f, 0.34f, -0.28f, 0.38f, 44f, 2f, 0.42f, 72f, 0f, 24f), K(0.42f, 0.2f, -0.28f, 0.5f, 10f, -1f, 0.52f, 40f, 0f, -90f),
                K(0.7f, 0.12f, -0.3f, 0.54f, -30f, -4f, 0.58f, 0f, 4f, -348f), K(0.86f, 0.06f, -0.36f, 0.54f, -72f, -2f, 0.6f, -18f, 2f, -360f), Posto(1.45f, -360f) } };
        // Machadada: a cabeça da alabarda sobe por trás e desce na frente
        yield return new Golpe { nome = "LN-Queda",
            corpo = new[] { C(0f, Haste, 0f), C(0.22f, Rpg("Attack5"), 0.26f), C(0.36f, Rpg("Attack5"), 0.36f), C(0.48f, Rpg("Attack5"), 0.46f), C(0.7f, Rpg("Attack5"), 0.62f), C(0.95f, Rpg("Attack5"), 0.86f), C(1.4f, Haste, 1.37f) },
            chaves = new[] { Posto(0f), K(0.22f, 0.2f, 0.1f, 0.4f, -8f, 108f, 0.5f, 74f), K(0.36f, 0.16f, 0.34f, 0.36f, 0f, 138f, 0.5f, 84f), K(0.48f, 0.12f, -0.36f, 0.6f, 0f, -16f, 0.42f, 18f),
                K(0.7f, 0.12f, -0.38f, 0.6f, 0f, -15f, 0.42f, 18f), K(0.98f, 0.24f, -0.46f, 0.5f, -26f, 12f, 0.55f, 26f), Posto(1.4f) } };
        // Lançador: a ponta raspa o chão e sobe
        yield return new Golpe { nome = "LN-Gancho",
            corpo = new[] { C(0f, Haste, 0f), C(0.2f, Rpg("Attack3"), 0.29f), C(0.32f, Rpg("Attack3"), 0.36f), C(0.46f, Rpg("Attack3"), 0.47f), C(0.58f, Rpg("Attack3"), 0.58f), C(0.8f, Rpg("Attack3"), 0.76f), C(1.25f, Haste, 1.37f) },
            chaves = new[] { Posto(0f), K(0.2f, 0.4f, -0.34f, 0.3f, 26f, -24f, 0.44f, 86f, 8f), K(0.32f, 0.42f, -0.36f, 0.26f, 24f, -30f, 0.42f, 92f, 12f), K(0.44f, 0.18f, -0.34f, 0.56f, 0f, 20f, 0.5f, 34f),
                K(0.56f, 0.12f, -0.08f, 0.56f, -4f, 82f, 0.55f, 4f, -6f), K(0.8f, 0.12f, -0.1f, 0.54f, -10f, 98f, 0.56f, 4f, -4f), Posto(1.25f) } };
        // Empalar: sobe com a haste e crava para baixo
        yield return new Golpe { nome = "LN-Empalar",
            corpo = new[] { C(0f, Haste, 0f), C(0.28f, Rpg("Attack11"), 0.3f), C(0.46f, Rpg("Attack11"), 0.47f), C(0.62f, Rpg("Attack11"), 0.7f), C(0.9f, Rpg("Attack11"), 0.86f), C(1.1f, Rpg("Attack11"), 1.02f), C(1.5f, Haste, 1.37f) },
            chaves = new[] { Posto(0f), K(0.28f, 0.34f, 0.2f, 0.3f, -4f, -12f, 0.55f, 72f), K(0.46f, 0.36f, 0.38f, 0.16f, 0f, -20f, 0.55f, 84f, -6f), K(0.61f, -0.02f, -0.12f, 0.66f, 0f, -22f, 0.3f, 22f, 6f),
                K(0.9f, 0f, -0.16f, 0.64f, 0f, -21f, 0.3f, 22f, 6f), K(1.12f, 0.26f, -0.42f, 0.42f, -18f, 8f, 0.5f, 34f), Posto(1.5f) } };
        // Investida: correndo com a haste nivelada
        string corrida = Rpg("Run-Forward-Attack1");
        yield return new Golpe { nome = "LN-Investida",
            corpo = new[] { C(0f, corrida, 0f), C(0.8f, corrida, 0.8f) },
            chaves = new[] { K(0f, 0.4f, -0.36f, 0.22f, -4f, 10f, 0.55f, 62f), K(0.14f, 0.46f, -0.28f, 0.1f, 0f, 3f, 0.58f, 82f), K(0.26f, -0.04f, -0.26f, 0.62f, 0f, -1f, 0.26f, 26f, 6f),
                K(0.46f, 0f, -0.28f, 0.6f, 0f, -1f, 0.26f, 28f, 6f), K(0.64f, 0.3f, -0.4f, 0.36f, -6f, 8f, 0.48f, 48f), K(0.8f, 0.4f, -0.36f, 0.22f, -4f, 10f, 0.55f, 62f) } };
        // No ar: estocada para baixo, volta larga e giro
        string arA = Q + "Q-Sword-Aerial-A.fbx", arB = Q + "Q-Sword-Aerial-B.fbx";
        yield return new Golpe { nome = "LN-Ar-Estocada",
            corpo = new[] { C(0f, arA, 0f), C(0.12f, arA, 0.05f), C(0.28f, arA, 0.26f), C(0.55f, arA, 0.4f) },
            chaves = new[] { K(0f, 0.36f, -0.2f, 0.36f, -10f, 4f, 0.6f, 70f), K(0.12f, 0.44f, 0.06f, 0.2f, 0f, -8f, 0.6f, 92f), K(0.24f, -0.1f, -0.06f, 0.62f, 0f, -20f, 0.26f, 30f, 6f),
                K(0.38f, -0.06f, -0.1f, 0.6f, 0f, -19f, 0.26f, 30f, 6f), K(0.55f, 0.3f, -0.3f, 0.4f, 30f, 0f, 0.45f, 62f) } };
        yield return new Golpe { nome = "LN-Ar-Volta",
            corpo = new[] { C(0f, arA, 0.4f), C(0.6f, arB, 0.2f) },
            chaves = new[] { K(0f, 0.3f, -0.3f, 0.4f, 40f, 2f, 0.45f, 66f), K(0.12f, 0.42f, -0.2f, 0.32f, 122f, 12f, 0.34f, 102f), K(0.26f, 0.2f, -0.3f, 0.52f, 8f, -8f, 0.5f, 26f),
                K(0.37f, 0.04f, -0.34f, 0.54f, -84f, -10f, 0.6f, -30f), K(0.6f, 0.06f, -0.34f, 0.54f, -96f, 0f, 0.6f, -32f) } };
        yield return new Golpe { nome = "LN-Ar-Giro",
            corpo = new[] { C(0f, arB, 0.2f), C(0.2f, arB, 0.4f), C(0.8f, arB, 0.5f) },
            chaves = new[] { K(0f, 0.1f, -0.32f, 0.54f, -80f, 0f, 0.6f, -20f), K(0.12f, 0.24f, -0.26f, 0.46f, 20f, 6f, 0.46f, 56f, 0f, 20f), K(0.3f, 0.18f, -0.28f, 0.5f, 6f, -2f, 0.52f, 36f, 0f, -120f),
                K(0.56f, 0.12f, -0.32f, 0.54f, -40f, -10f, 0.58f, 0f, 6f, -352f), K(0.8f, 0.14f, -0.4f, 0.54f, -66f, 8f, 0.62f, 6f, 0f, -360f) } };
        // Queda: a machadada vinda do ar
        string cai = Q + "Q-Sword-GroundPound.fbx";
        yield return new Golpe { nome = "LN-Ar-Queda",
            corpo = new[] { C(0f, cai, 0f), C(0.16f, cai, 0.16f), C(0.23f, Rpg("Attack5"), 0.42f), C(0.32f, Rpg("Attack5"), 0.48f), C(0.65f, Rpg("Attack5"), 0.64f), C(0.85f, Rpg("Attack5"), 0.86f), C(1.2f, Haste, 1.37f) },
            chaves = new[] { K(0f, 0.22f, -0.05f, 0.42f, -6f, 86f, 0.5f, 60f), K(0.12f, 0.16f, 0.34f, 0.36f, 0f, 136f, 0.5f, 76f), K(0.19f, 0.16f, 0.36f, 0.36f, 0f, 134f, 0.5f, 72f), K(0.3f, 0.12f, -0.36f, 0.6f, 0f, -17f, 0.42f, 16f),
                K(0.65f, 0.12f, -0.38f, 0.6f, 0f, -15f, 0.42f, 18f), K(0.88f, 0.24f, -0.46f, 0.5f, -26f, 12f, 0.55f, 26f), Posto(1.2f) } };
    }

    // ---- Corpo ----

    internal class Boneco
    {
        public Animator animator;
        public HumanPoseHandler pose;
        public PlayableGraph graph;
        public AnimationPlayableOutput saida;
        public readonly Dictionary<string, AnimationClipPlayable> clipes = new Dictionary<string, AnimationClipPlayable>();
        public Transform Osso(HumanBodyBones b) => animator.GetBoneTransform(b);
    }

    internal static HumanPose Ler(Boneco b, string caminho, float em)
    {
        if (!b.clipes.TryGetValue(caminho, out AnimationClipPlayable p))
        {
            p = AnimationClipPlayable.Create(b.graph, Montagem.Clipe(caminho));
            p.SetApplyFootIK(false);
            b.clipes[caminho] = p;
        }
        b.saida.SetSourcePlayable(p);
        // Dois tempos iguais: a raiz não anda entre eles
        float t = Mathf.Min(em, p.GetAnimationClip().length - 1e-3f);
        p.SetTime(t);
        p.SetTime(t);
        b.graph.Evaluate(0f);
        b.animator.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        var pose = new HumanPose();
        b.pose.GetHumanPose(ref pose);
        return pose;
    }

    private static HumanPose Misturar(HumanPose a, HumanPose b, float peso)
    {
        for (int i = 0; i < a.muscles.Length; i++)
            a.muscles[i] = Mathf.Lerp(a.muscles[i], b.muscles[i], peso);
        a.bodyPosition = Vector3.Lerp(a.bodyPosition, b.bodyPosition, peso);
        a.bodyRotation = Quaternion.Slerp(a.bodyRotation, b.bodyRotation, peso);
        return a;
    }

    internal static HumanPose NoInstante(Boneco b, Corpo[] corpo, float t)
    {
        int i = 0;
        while (i < corpo.Length - 2 && t > corpo[i + 1].t)
            i++;
        Corpo a = corpo[i], z = corpo[i + 1];
        float n = Mathf.Clamp01(Mathf.InverseLerp(a.t, z.t, t));
        if (a.clipe == z.clipe)
            return Ler(b, a.clipe, Curva(corpo.Where(c => c.clipe == a.clipe).Select(c => (c.t, c.em)).ToArray(), t));
        return Misturar(Ler(b, a.clipe, a.em), Ler(b, z.clipe, z.em), n * n * (3f - 2f * n));
    }

    // Interpolação que passa pelas chaves sem passar do ponto (Fritsch-Carlson): a haste não balança nas pausas
    internal static float Curva((float t, float v)[] k, float t)
    {
        if (t <= k[0].t) return k[0].v;
        if (t >= k[k.Length - 1].t) return k[k.Length - 1].v;
        int i = 0;
        while (t > k[i + 1].t) i++;
        float Passo(int j) => (k[j + 1].v - k[j].v) / (k[j + 1].t - k[j].t);
        float Tangente(int j)
        {
            if (j == 0 || j == k.Length - 1) return 0f;
            float a = Passo(j - 1), b = Passo(j);
            return a * b <= 0f ? 0f : 2f * a * b / (a + b);
        }
        float d = k[i + 1].t - k[i].t, n = (t - k[i].t) / d, n2 = n * n, n3 = n2 * n;
        return (2f * n3 - 3f * n2 + 1f) * k[i].v + (n3 - 2f * n2 + n) * d * Tangente(i) + (3f * n2 - 2f * n3) * k[i + 1].v + (n3 - n2) * d * Tangente(i + 1);
    }

    private static Vector3 Rumo(float yaw, float pitch) =>
        Quaternion.Euler(0f, yaw, 0f) * new Vector3(0f, Mathf.Sin(pitch * Mathf.Deg2Rad), Mathf.Cos(pitch * Mathf.Deg2Rad));

    private static float Peito(Boneco b)
    {
        Vector3 lado = b.Osso(HumanBodyBones.RightUpperArm).position - b.Osso(HumanBodyBones.LeftUpperArm).position;
        Vector3 frente = Vector3.Cross(lado, Vector3.up);
        return Mathf.Atan2(frente.x, frente.z) * Mathf.Rad2Deg;
    }

    // Gira e inclina o tronco aos poucos, da coluna para cima; a cabeça continua olhando para a frente
    private static void Tronco(Boneco b, float peito, float inclina)
    {
        Transform cabeca = b.Osso(HumanBodyBones.Head);
        Quaternion olhar = cabeca.rotation;
        float falta = Mathf.DeltaAngle(Peito(b), peito);
        var partes = new[] { HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest }.Select(b.Osso).Where(o => o != null).ToArray();
        Vector3 lado = Quaternion.Euler(0f, peito * 0.4f, 0f) * Vector3.right;
        for (int volta = 0; volta < 3; volta++)
        {
            foreach (Transform o in partes)
                o.rotation = Quaternion.AngleAxis(falta / partes.Length, Vector3.up) * (volta == 0 ? Quaternion.AngleAxis(inclina / partes.Length, lado) : Quaternion.identity) * o.rotation;
            falta = Mathf.DeltaAngle(Peito(b), peito);
        }
        cabeca.rotation = Quaternion.Slerp(cabeca.rotation, Quaternion.Euler(0f, 0f, 0f) * olhar, 0.6f);
    }

    // ---- Braços ----

    // Põe o punho no ponto da haste, com os dedos em volta dela. 'eixo' é para onde a haste corre no espaço do osso
    private static void Mao(Boneco b, bool direita, Vector3 ponto, Vector3 rumo, Quaternion peito)
    {
        Transform ombro = b.Osso(direita ? HumanBodyBones.RightUpperArm : HumanBodyBones.LeftUpperArm);
        Transform cotovelo = b.Osso(direita ? HumanBodyBones.RightLowerArm : HumanBodyBones.LeftLowerArm);
        Transform mao = b.Osso(direita ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand);
        Vector3 punho = direita ? Punho : new Vector3(Punho.x, Punho.y, -Punho.z), eixo = direita ? Eixo : new Vector3(Eixo.x, Eixo.y, -Eixo.z);
        Vector3 dedos = Vector3.ProjectOnPlane(Vector3.left, eixo).normalized;
        Quaternion pega = Quaternion.Inverse(Quaternion.LookRotation(eixo, dedos));
        float lado = direita ? 1f : -1f;
        Vector3 abre = peito * new Vector3(0.55f * lado, -1f, -0.25f).normalized;
        Vector3 preferido = peito * new Vector3(-0.25f * lado, direita ? 0.1f : 0.35f, 1f).normalized;
        float braco = Vector3.Distance(ombro.position, cotovelo.position), ante = Vector3.Distance(cotovelo.position, mao.position);
        Vector3 antebraco = (ponto - ombro.position).normalized;
        for (int i = 0; i < 6; i++)
        {
            // Punho reto até onde a haste deixa: os dedos saem na direção do antebraço, fora do rumo dela
            Vector3 sai = Vector3.ProjectOnPlane(antebraco + preferido * 0.45f, rumo).normalized;
            Quaternion giro = Quaternion.LookRotation(rumo, sai) * pega;
            Vector3 alvo = ponto - giro * punho, ate = alvo - ombro.position;
            float d = Mathf.Clamp(ate.magnitude, Mathf.Abs(braco - ante) + 0.02f, (braco + ante) * 0.995f);
            Vector3 n = ate.normalized;
            float ao = (braco * braco - ante * ante + d * d) / (2f * d);
            Vector3 fora = Vector3.ProjectOnPlane(abre, n).normalized * Mathf.Sqrt(Mathf.Max(0f, braco * braco - ao * ao));
            Vector3 c = ombro.position + n * ao + fora, m = ombro.position + n * d;
            ombro.rotation    = Quaternion.FromToRotation(cotovelo.position - ombro.position, c - ombro.position) * ombro.rotation;
            cotovelo.rotation = Quaternion.FromToRotation(mao.position - cotovelo.position, m - cotovelo.position) * cotovelo.rotation;
            antebraco = (m - c).normalized;
            mao.rotation = giro;
        }
    }

    // A mão da frente fica onde o braço alcança: mais perto da outra quando a haste se afasta
    private static float Alcance(Boneco b, Vector3 ponto, Vector3 rumo, float quer)
    {
        Vector3 ombro = b.Osso(HumanBodyBones.LeftUpperArm).position;
        float melhor = 0.2f, limite = 0.8f, menor = float.MaxValue;
        for (float s = quer; s >= 0.18f; s -= 0.02f)
        {
            float d = Vector3.Distance(ponto + rumo * s, ombro);
            if (d <= limite) return s;
            if (d < menor) { menor = d; melhor = s; }
        }
        return melhor;
    }

    // ---- Clipe ----

    private static void Compor(Boneco b, Golpe g, HumanPose posto)
    {
        float dura = g.chaves[g.chaves.Length - 1].t;
        int quadros = Mathf.RoundToInt(dura * Fps);
        var tempos = g.chaves.Select(k => k.t).ToArray();
        var linhas = g.chaves.Select(k => k.Valores).ToArray();
        float Valor(int coluna, float t) => Curva(tempos.Select((x, i) => (x, linhas[i][coluna])).ToArray(), t);
        // Cada braço nos quatro quadros em volta: a mão da frente corre sem saltos
        var maos = new float[quadros + 1];
        var poses = new HumanPose[quadros + 1];
        for (int passada = 0; passada < 2; passada++)
        {
            for (int f = 0; f <= quadros; f++)
            {
                float t = dura * f / quadros;
                HumanPose pose = NoInstante(b, g.corpo, t);
                for (int i = 0; i < pose.muscles.Length; i++)
                    if (HumanTrait.MuscleName[i].Contains("Stretched") && !HumanTrait.MuscleName[i].Contains("arm") || HumanTrait.MuscleName[i].Contains("Spread"))
                        pose.muscles[i] = posto.muscles[i];
                b.pose.SetHumanPose(ref pose);
                Tronco(b, Valor(6, t), Valor(7, t));
                Vector3 ombros = (b.Osso(HumanBodyBones.RightUpperArm).position + b.Osso(HumanBodyBones.LeftUpperArm).position) * 0.5f;
                Quaternion peito = Quaternion.Euler(0f, Peito(b), 0f);
                Vector3 ponto = ombros + peito * new Vector3(Valor(0, t), Valor(1, t), Valor(2, t)), rumo = Rumo(Valor(3, t), Valor(4, t));
                if (passada == 0) { maos[f] = Alcance(b, ponto, rumo, Valor(5, t)); continue; }
                float media = 0f, soma = 0f;
                for (int v = -5; v <= 5; v++) { int j = Mathf.Clamp(f + v, 0, quadros); float p = 6 - Mathf.Abs(v); media += maos[j] * p; soma += p; }
                Mao(b, true, ponto, rumo, peito);
                Mao(b, false, ponto + rumo * (media / soma), rumo, peito);
                poses[f] = new HumanPose();
                b.pose.GetHumanPose(ref poses[f]);
                // A volta inteira do corpo, em torno do quadril
                float giro = Valor(8, t);
                if (giro != 0f)
                {
                    Quaternion roda = Quaternion.Euler(0f, giro, 0f);
                    poses[f].bodyRotation = roda * poses[f].bodyRotation;
                    Vector3 p = poses[f].bodyPosition, r = roda * new Vector3(p.x, 0f, p.z);
                    float mantem = Mathf.Sin(Mathf.PI * Mathf.Clamp01(-giro / 360f));
                    poses[f].bodyPosition = Vector3.Lerp(p, new Vector3(r.x, p.y, r.z), mantem * 0.5f);
                }
            }
        }
        Gravar(g.nome, dura, poses);
    }

    internal static void Gravar(string nome, float dura, HumanPose[] poses)
    {
        string caminho = Pasta + nome + ".anim";
        var clipe = AssetDatabase.LoadAssetAtPath<AnimationClip>(caminho);
        if (clipe == null)
        {
            clipe = new AnimationClip();
            AssetDatabase.CreateAsset(clipe, caminho);
        }
        clipe.ClearCurves();
        clipe.frameRate = Fps;
        int n = poses.Length - 1;
        void Linha(string propriedade, System.Func<int, float> valor) =>
            AnimationUtility.SetEditorCurve(clipe, EditorCurveBinding.FloatCurve("", typeof(Animator), propriedade),
                                            Enxuta(Enumerable.Range(0, n + 1).Select(valor).ToArray(), dura / n, propriedade.StartsWith("Root") ? 0.0006f : 0.004f));
        for (int f = 1; f <= n; f++)
            if (Quaternion.Dot(poses[f].bodyRotation, poses[f - 1].bodyRotation) < 0f)
            {
                Quaternion q = poses[f].bodyRotation;
                poses[f].bodyRotation = new Quaternion(-q.x, -q.y, -q.z, -q.w);
            }
        for (int i = 0; i < 3; i++) { int e = i; Linha("RootT." + "xyz"[e], f => poses[f].bodyPosition[e]); }
        for (int i = 0; i < 4; i++) { int e = i; Linha("RootQ." + "xyzw"[e], f => poses[f].bodyRotation[e]); }
        for (int i = 0; i < HumanTrait.MuscleCount; i++) { int m = i; Linha(Propriedade(HumanTrait.MuscleName[m]), f => poses[f].muscles[m]); }
        AnimationClipSettings ajustes = AnimationUtility.GetAnimationClipSettings(clipe);
        ajustes.loopTime = false;
        ajustes.keepOriginalOrientation = ajustes.keepOriginalPositionXZ = ajustes.keepOriginalPositionY = true;
        ajustes.loopBlendOrientation = ajustes.loopBlendPositionXZ = ajustes.loopBlendPositionY = true;
        AnimationUtility.SetAnimationClipSettings(clipe, ajustes);
        EditorUtility.SetDirty(clipe);
    }

    // Só as chaves que a curva precisa para passar a menos de 'folga' de cada quadro
    private static AnimationCurve Enxuta(float[] v, float passo, float folga)
    {
        float Inclinacao(int f)
        {
            int a = Mathf.Max(0, f - 1), b = Mathf.Min(v.Length - 1, f + 1);
            return (v[b] - v[a]) / ((b - a) * passo);
        }
        var usa = new SortedSet<int> { 0, v.Length - 1 };
        void Dividir(int a, int b)
        {
            float pior = folga, d = (b - a) * passo;
            int onde = -1;
            for (int f = a + 1; f < b; f++)
            {
                float t = (float)(f - a) / (b - a), t2 = t * t, t3 = t2 * t;
                float y = (2f * t3 - 3f * t2 + 1f) * v[a] + (t3 - 2f * t2 + t) * d * Inclinacao(a) + (3f * t2 - 2f * t3) * v[b] + (t3 - t2) * d * Inclinacao(b);
                if (Mathf.Abs(y - v[f]) <= pior)
                    continue;
                pior = Mathf.Abs(y - v[f]);
                onde = f;
            }
            if (onde < 0)
                return;
            usa.Add(onde);
            Dividir(a, onde);
            Dividir(onde, b);
        }
        Dividir(0, v.Length - 1);
        return new AnimationCurve(usa.Select(f => new Keyframe(f * passo, v[f], Inclinacao(f), Inclinacao(f))).ToArray());
    }

    // "Left Index 1 Stretched" vira "LeftHand.Index.1 Stretched": nos clipes os dedos têm outro nome
    private static string Propriedade(string musculo)
    {
        foreach (string lado in new[] { "Left", "Right" })
            foreach (string dedo in new[] { "Thumb", "Index", "Middle", "Ring", "Little" })
                if (musculo.StartsWith(lado + " " + dedo + " "))
                    return $"{lado}Hand.{dedo}.{musculo.Substring(lado.Length + dedo.Length + 2)}";
        return musculo;
    }

    [MenuItem("Tools/RollBack/Gerar golpes de lança")]
    public static void Gerar() => ComBoneco(b =>
    {
        HumanPose posto = Ler(b, Haste, 0f);
        int feitos = 0;
        foreach (Golpe g in Golpes())
        {
            Compor(b, g, posto);
            feitos++;
        }
        Debug.Log($"MEDIR {feitos} golpes de lança em {Pasta}");
    });

    // Um esqueleto solto para ler poses de clipes e gravar outras (MontarChutes também usa)
    internal static void ComBoneco(System.Action<Boneco> trabalho)
    {
        Directory.CreateDirectory(Pasta);
        var modelo = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(Modelo));
        var b = new Boneco { animator = modelo.GetComponent<Animator>() };
        try
        {
            b.animator.runtimeAnimatorController = null;
            b.animator.applyRootMotion = true;
            b.animator.fireEvents = false;
            b.animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            b.graph = PlayableGraph.Create("MontarLanca");
            b.graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            b.saida = AnimationPlayableOutput.Create(b.graph, "pose", b.animator);
            b.pose  = new HumanPoseHandler(b.animator.avatar, modelo.transform);
            b.graph.Play();
            trabalho(b);
            AssetDatabase.SaveAssets();
        }
        finally
        {
            if (b.graph.IsValid()) b.graph.Destroy();
            b.pose?.Dispose();
            Object.DestroyImmediate(modelo);
        }
    }
}
