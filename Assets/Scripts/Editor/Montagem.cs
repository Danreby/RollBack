using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

// Peças comuns dos montadores (Montar*.cs) que ligam clipes ao PlayerCombo.controller. Tudo aqui pode
// rodar de novo sem duplicar: um estado que já existe é reaproveitado.
public static class Montagem
{
    public const string Player = "Assets/Animations/PlayerCombo.controller";
    public const string Rpg = "Assets/ExplosiveLLC/RPG Character Mecanim Animation Pack FREE/Animations/";
    public const string Tronco = "UpperBody";

    public static AnimatorController Controle(string caminho = Player) => AssetDatabase.LoadAssetAtPath<AnimatorController>(caminho);

    // Primeiro clipe de um .fbx ou .anim
    public static AnimationClip Clipe(string caminho) =>
        AssetDatabase.LoadAllAssetsAtPath(caminho).OfType<AnimationClip>().FirstOrDefault(c => !c.name.StartsWith("__preview"));

    public static void Parametro(AnimatorController ctrl, string nome, AnimatorControllerParameterType tipo, float inicial = 0f)
    {
        if (ctrl.parameters.All(p => p.name != nome))
            ctrl.AddParameter(new AnimatorControllerParameter { name = nome, type = tipo, defaultFloat = inicial });
    }

    public static AnimatorStateMachine Maquina(AnimatorController ctrl, string camada) =>
        string.IsNullOrEmpty(camada) ? ctrl.layers[0].stateMachine : ctrl.layers.First(l => l.name == camada).stateMachine;

    // Cria ou atualiza um estado. velocidade: parâmetro float que multiplica a velocidade (null = nenhum)
    public static AnimatorState Estado(AnimatorController ctrl, string nome, AnimationClip clipe, string velocidade = "ActionSpeed", string camada = null)
    {
        if (clipe == null) { Debug.LogError($"MEDIR sem clipe para {nome}"); return null; }
        var sm = Maquina(ctrl, camada);
        var st = sm.states.Select(x => x.state).FirstOrDefault(x => x.name == nome);
        if (st == null)
        {
            int k = sm.states.Length;
            st = sm.AddState(nome, new Vector3(1500 + 260 * (k % 6), 60 * (k / 6), 0));
        }
        st.motion = clipe;
        st.writeDefaultValues = ctrl.layers[0].stateMachine.states.Select(x => x.state).First(x => x.name == "DoubleJump").writeDefaultValues;
        st.speedParameterActive = velocidade != null;
        if (velocidade != null) st.speedParameter = velocidade;
        return st;
    }

    // Saída automática: aos "saida" do clipe passa para o outro estado em "duracao" segundos
    public static void Saida(AnimatorController ctrl, string de, string para, float saida, float duracao, string camada = null)
    {
        var sm = Maquina(ctrl, camada);
        AnimatorState S(string n) => sm.states.Select(x => x.state).First(x => x.name == n);
        foreach (var velha in S(de).transitions.Where(x => x.destinationState == S(para)).ToArray()) S(de).RemoveTransition(velha);
        var t = S(de).AddTransition(S(para));
        t.hasExitTime = true; t.exitTime = saida; t.hasFixedDuration = true; t.duration = duracao;
    }

    // Camada só do tronco para cima, usada por MotionMatchingLocomotion.PlayUpperBody
    public static void CamadaDoTronco(AnimatorController ctrl)
    {
        const string mascara = "Assets/Animations/UpperBody.mask";
        var mask = AssetDatabase.LoadAssetAtPath<AvatarMask>(mascara);
        if (mask == null) { mask = new AvatarMask(); AssetDatabase.CreateAsset(mask, mascara); }
        for (var p = AvatarMaskBodyPart.Root; p < AvatarMaskBodyPart.LastBodyPart; p++)
            mask.SetHumanoidBodyPartActive(p, p == AvatarMaskBodyPart.Body || p == AvatarMaskBodyPart.Head || p == AvatarMaskBodyPart.LeftArm
                || p == AvatarMaskBodyPart.RightArm || p == AvatarMaskBodyPart.LeftFingers || p == AvatarMaskBodyPart.RightFingers);
        EditorUtility.SetDirty(mask);
        if (ctrl.layers.Any(l => l.name == Tronco)) return;
        var maquina = new AnimatorStateMachine { name = Tronco, hideFlags = HideFlags.HideInHierarchy };
        AssetDatabase.AddObjectToAsset(maquina, ctrl);
        maquina.defaultState = maquina.AddState("Vazio");
        // Antes da camada da mão fechada, que precisa continuar por cima
        var camadas = ctrl.layers.ToList();
        camadas.Insert(1, new AnimatorControllerLayer { name = Tronco, stateMachine = maquina, avatarMask = mask, defaultWeight = 0f, blendingMode = AnimatorLayerBlendingMode.Override });
        ctrl.layers = camadas.ToArray();
    }

    public static void Salvar(AnimatorController ctrl) { EditorUtility.SetDirty(ctrl); AssetDatabase.SaveAssets(); }

    // Prepara o que é comum a todos
    public static void Base()
    {
        var ctrl = Controle();
        CamadaDoTronco(ctrl);
        Salvar(ctrl);
        Debug.Log("MEDIR camadas " + string.Join(", ", ctrl.layers.Select(l => l.name)));
    }
}
