using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;

// Luta desarmada além dos golpes (que são do golpes.json): agarrão em par e reações dos pacotes Brawler e Martial
// Art. Liga os clipes aos Animators do player e dos inimigos e monta o Grapple no player da cena.
public static class MontarPunhos
{
    private const string Br = "Assets/Brawler Animations Sample/Animations/";
    private const string Ma = "Assets/Martial Art Animations Sample/Animations/";
    private const string Pasta = "Assets/Animations/Golpes/";
    private static readonly string[] Inimigos = { "Assets/Animations/SparringDummy.controller", "Assets/Animations/TrainingDummy.controller" };

    [MenuItem("Tools/RollBack/Montar punhos")]
    public static void Montar()
    {
        AnimatorController player = Montagem.Controle();
        AnimatorController[] inimigos = Inimigos.Select(Montagem.Controle).ToArray();

        Grapple.Pair Par(string nome, string a, string b, float velocidade, float distancia, params float[] golpes)
        {
            var par = new Grapple.Pair { playerState = "GR-" + nome, clip = a.EndsWith(".anim") ? Montagem.Clipe(a) : Montagem.Clipe(a + ".fbx"),
                                         speed = velocidade, gap = AnimationCurve.Constant(0f, 1f, distancia), hits = golpes };
            Montagem.Estado(player, par.playerState, par.clip);
            if (b == null)
                return par;
            par.enemyState = "GR-" + nome;
            foreach (AnimatorController inimigo in inimigos)
                EstadoDoInimigo(inimigo, par.enemyState, b.EndsWith(".anim") ? Montagem.Clipe(b) : Montagem.Clipe(b + ".fbx"), velocidade);
            return par;
        }

        Grapple.Pair reach = Par("Reach", Br + "Grab_Start", null, 1.15f, 1f, 0.45f);
        Grapple.Pair hold  = Par("Hold", EmLaco(Br + "Grab_Idle_A"), EmLaco(Br + "Grab_Idle_B"), 1f, 1f);
        Grapple.Pair walk  = Par("Walk", Br + "Grab_Walk_F_A", Br + "Grab_Walk_F_B", 1f, 1f);
        Grapple.Pair soco  = Par("Punch", Br + "Grab_Atk_1_A", Br + "Grab_Atk_1_B", 1.2f, 1f, 0.42f);
        Grapple.Pair chute = Par("Kick", Ma + "Grab_Hit_A", Ma + "Grab_Hit_B", 1.1f, 1f, 0.42f);
        Grapple.Pair toss  = Par("Throw", Br + "Grab_Throw_A", Br + "Grab_Throw_B", 1.15f, 1f, 0.37f);
        Grapple.Pair solta = Par("Break", Br + "Grab_Break_A", Br + "Grab_Break_B", 1.2f, 1f, 0.3f);
        walk.rootMotionScale = hold.rootMotionScale = soco.rootMotionScale = chute.rootMotionScale = toss.rootMotionScale = 0f;
        // Este golpe segura a perna do inimigo: o par abre e fica aberto
        chute.gap = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.18f, 1.5f), new Keyframe(1f, 1.5f));
        reach.rootMotionScale = 0.6f;
        soco.damage = 7f; chute.damage = 14f; toss.damage = 20f;
        PlayerDefense.HurtReaction Reacao(string estado, string caminho, float velocidade, float corte, bool encara)
        {
            AnimationClip clipe = Montagem.Clipe(caminho + ".fbx");
            Montagem.Estado(player, estado, clipe);
            return new PlayerDefense.HurtReaction { state = estado, clip = clipe, speed = velocidade, cancelTime = corte, faceAttacker = encara };
        }
        PlayerDefense.HurtReaction frente = Reacao("BR-Hit-F", Br + "Hit_F", 0.75f, 0.6f, true), alta = Reacao("MA-Hit-A", Ma + "Hit_A", 0.75f, 0.6f, true),
                                   costas = Reacao("BR-Hit-B", Br + "Hit_B", 0.75f, 0.6f, false);
        Montagem.Salvar(player);
        foreach (AnimatorController inimigo in inimigos)
            Montagem.Salvar(inimigo);

        var cena = EditorSceneManager.OpenScene("Assets/Scenes/prototype.unity");
        var combate = Object.FindFirstObjectByType<PlayerCombat>();
        if (!combate.TryGetComponent(out Grapple agarrao))
            agarrao = combate.gameObject.AddComponent<Grapple>();
        agarrao.reach = reach; agarrao.hold = hold; agarrao.walk = walk; agarrao.toss = toss; agarrao.escape = solta;
        agarrao.strikes = new[] { soco, soco, chute };
        PlayerDefense defesa = combate.GetComponent<PlayerDefense>();
        defesa.unarmed.light = alta; defesa.unarmed.front = frente; defesa.unarmed.frontAlt = alta; defesa.unarmed.back = costas;
        EditorUtility.SetDirty(agarrao);
        EditorUtility.SetDirty(defesa);
        EditorSceneManager.MarkSceneDirty(cena);
        EditorSceneManager.SaveScene(cena);
        AssetDatabase.SaveAssets();
        Debug.Log("MEDIR punhos montados");
    }

    private static void EstadoDoInimigo(AnimatorController ctrl, string nome, AnimationClip clipe, float velocidade)
    {
        AnimatorStateMachine maquina = ctrl.layers[0].stateMachine;
        AnimatorState estado = maquina.states.Select(x => x.state).FirstOrDefault(x => x.name == nome);
        if (estado == null)
            estado = maquina.AddState(nome);
        estado.motion = clipe;
        estado.speed  = velocidade;
        estado.writeDefaultValues = maquina.defaultState.writeDefaultValues;
    }

    // Cópia do clipe em laço: os arquivos do pacote ficam como vieram
    private static string EmLaco(string origem)
    {
        string caminho = $"{Pasta}{(origem.StartsWith(Br) ? "BR" : "MA")}-{System.IO.Path.GetFileName(origem)}.anim";
        AnimationClip clipe = Object.Instantiate(Montagem.Clipe(origem + ".fbx"));
        clipe.name = System.IO.Path.GetFileNameWithoutExtension(caminho);
        AnimationClipSettings ajuste = AnimationUtility.GetAnimationClipSettings(clipe);
        ajuste.loopTime = true;
        AnimationUtility.SetAnimationClipSettings(clipe, ajuste);
        var antigo = AssetDatabase.LoadAssetAtPath<AnimationClip>(caminho);
        if (antigo == null)
            AssetDatabase.CreateAsset(clipe, caminho);
        else
        {
            EditorUtility.CopySerialized(clipe, antigo);
            EditorUtility.SetDirty(antigo);
        }
        return caminho;
    }
}
