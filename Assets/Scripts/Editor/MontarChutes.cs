using System.Linq;
using UnityEditor;
using UnityEngine;

// Chutes acrobáticos dos punhos (PU-*), que nenhum pacote traz prontos. A pose vem de chutes gravados; daqui saem o giro do
// corpo inteiro, a altura do salto, a perna de apoio recolhida e o corpo deitado no ar. Rodar de novo refaz os mesmos arquivos.
//
// Menu: Tools > RollBack > Gerar chutes. Depois: Medir golpes novos, movesets.py e Montar golpes.
public static class MontarChutes
{
    private const string Giro    = "Assets/Animations/Combate/C-Chute-Giratorio.fbx";
    private const string Costas  = "Assets/Animations/Combate/C-Chute-Costas.fbx";
    private const string Combo   = "Assets/Animations/Quaternius/Q-Melee-Combo.fbx";
    private const string Lateral = "Assets/Martial Art Animations Sample/Animations/Atk_K_1.fbx";
    private const string Guarda  = "Assets/Martial Art Animations Sample/Animations/Fight_Idle.fbx";
    private const int Fps = 60;

    // Instante t: quanto o corpo já girou (graus, + = direita), quanto subiu (m), quanto a perna de apoio está recolhida (0 a 1),
    // quanto o corpo deita (graus, + = para a frente) e quanto o quadril fica no centro do personagem (0 a 1)
    private struct Chave { public float t, giro, sobe, recolhe, deita, centra; public float[] Valores => new[] { giro, sobe, recolhe, deita, centra }; }

    private class Chute { public string nome; public bool apoioDireito; public MontarLanca.Corpo[] corpo; public Chave[] chaves; }

    private static MontarLanca.Corpo C(float t, string clipe, float em) => MontarLanca.C(t, clipe, em);
    private static Chave K(float t, float giro, float sobe = 0f, float recolhe = 0f, float deita = 0f, float centra = 1f) =>
        new Chave { t = t, giro = giro, sobe = sobe, recolhe = recolhe, deita = deita, centra = centra };

    private static readonly Chute[] Chutes =
    {
        // Furacão: o chute giratório continua por mais duas voltas no ar, com a perna esticada
        new Chute { nome = "PU-Furacao", apoioDireito = true,
            corpo = new[] { C(0f, Giro, 0.3f), C(0.2f, Giro, 0.68f), C(0.32f, Giro, 0.88f), C(0.95f, Giro, 0.93f), C(1.12f, Giro, 1.1f), C(1.4f, Giro, 1.4f) },
            chaves = new[] { K(0f, 0f), K(0.16f, 0f, 0.02f), K(0.3f, -30f, 0.36f, 0.6f), K(0.45f, -210f, 0.52f, 0.85f), K(0.8f, -600f, 0.46f, 0.85f), K(0.97f, -715f, 0.2f, 0.5f), K(1.1f, -720f), K(1.4f, -720f) } },
        // Rasteira: agachado, a perna de trás varre o chão numa volta inteira
        new Chute { nome = "PU-Rasteira", apoioDireito = false,
            corpo = new[] { C(0f, Guarda, 0f), C(0.16f, Combo, 1.06f), C(0.24f, Combo, 1.13f), C(0.56f, Combo, 1.17f), C(0.74f, Combo, 1.4f), C(1.1f, Guarda, 0f) },
            chaves = new[] { K(0f, 0f), K(0.1f, 12f), K(0.2f, -40f), K(0.48f, -330f), K(0.6f, -360f), K(1.1f, -360f) } },
        // Voadora: o chute lateral com os dois pés fora do chão e o corpo deitado
        new Chute { nome = "PU-Voadora", apoioDireito = false,
            corpo = new[] { C(0f, Lateral, 0.08f), C(0.12f, Lateral, 0.22f), C(0.22f, Lateral, 0.35f), C(0.5f, Lateral, 0.41f), C(0.66f, Lateral, 0.54f), C(0.98f, Lateral, 0.9f) },
            chaves = new[] { K(0f, 0f), K(0.06f, 0f, -0.04f), K(0.22f, 0f, 0.4f, 0.85f, -16f), K(0.36f, 0f, 0.46f, 0.95f, -20f), K(0.5f, 0f, 0.3f, 0.8f, -14f), K(0.66f, 0f), K(0.98f, 0f) } },
        // Parafuso: o chute de costas saltado, com mais uma volta antes de pousar
        new Chute { nome = "PU-Parafuso", apoioDireito = true,
            corpo = new[] { C(0f, Costas, 0.28f), C(0.2f, Costas, 0.58f), C(0.32f, Costas, 0.8f), C(0.42f, Costas, 0.88f), C(0.6f, Costas, 1.02f), C(0.95f, Costas, 1.33f) },
            chaves = new[] { K(0f, 0f), K(0.12f, 0f, -0.03f), K(0.32f, -60f, 0.42f, 0.8f, -10f), K(0.44f, -200f, 0.46f, 0.9f, -10f), K(0.62f, -345f, 0.18f, 0.5f), K(0.74f, -360f), K(0.95f, -360f) } },
    };

    private static readonly string[] Perna = { "Upper Leg Front-Back", "Upper Leg In-Out", "Upper Leg Twist In-Out", "Lower Leg Stretch", "Lower Leg Twist In-Out", "Foot Up-Down", "Foot Twist In-Out", "Toes Up-Down" };

    private static int Musculo(bool direita, string nome) => System.Array.IndexOf(HumanTrait.MuscleName, (direita ? "Right " : "Left ") + nome);

    [MenuItem("Tools/RollBack/Gerar chutes")]
    public static void Gerar() => MontarLanca.ComBoneco(b =>
    {
        HumanPose posto = MontarLanca.Ler(b, Guarda, 0f);
        HumanPose joelho = MontarLanca.Ler(b, Combo, 0.32f);        // a perna direita dobrada no alto
        foreach (Chute c in Chutes)
        {
            float dura = c.chaves[c.chaves.Length - 1].t;
            int quadros = Mathf.RoundToInt(dura * Fps);
            var tempos = c.chaves.Select(k => k.t).ToArray();
            var linhas = c.chaves.Select(k => k.Valores).ToArray();
            float Valor(int coluna, float t) => MontarLanca.Curva(tempos.Select((x, i) => (x, linhas[i][coluna])).ToArray(), t);
            var poses = new HumanPose[quadros + 1];
            for (int f = 0; f <= quadros; f++)
            {
                float t = dura * f / quadros;
                HumanPose pose = MontarLanca.NoInstante(b, c.corpo, t);
                // Os punhos ficam fechados como na guarda, qualquer que seja o clipe
                for (int i = 0; i < pose.muscles.Length; i++)
                    if (HumanTrait.MuscleName[i].Contains("Stretched") || HumanTrait.MuscleName[i].Contains("Spread"))
                        pose.muscles[i] = posto.muscles[i];
                foreach (string m in Perna)
                    pose.muscles[Musculo(c.apoioDireito, m)] = Mathf.Lerp(pose.muscles[Musculo(c.apoioDireito, m)], joelho.muscles[Musculo(true, m)], Valor(2, t));
                Vector3 p = pose.bodyPosition;
                float fica = 1f - Valor(4, t);
                pose.bodyPosition = new Vector3(p.x * fica, p.y + Valor(1, t) / b.animator.humanScale, p.z * fica);
                pose.bodyRotation = Quaternion.Euler(0f, Valor(0, t), 0f) * Quaternion.Euler(Valor(3, t), 0f, 0f) * pose.bodyRotation;
                poses[f] = pose;
            }
            MontarLanca.Gravar(c.nome, dura, poses);
        }
        Debug.Log($"MEDIR {Chutes.Length} chutes gerados");
    });

}
