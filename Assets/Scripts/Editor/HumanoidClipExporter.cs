using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

// Converte clipes humanoides de qualquer esqueleto para o do RPG-Character, usando o retarget do
// Mecanim, e grava a pose em Tools/MotionMatching/clips/*.json. O build_database.py lê esses
// arquivos com H('nome'), então dá para usar no banco de movimento animações de outros pacotes.
//
// Menu: Tools > RollBack > Exportar clipes humanoides
public static class HumanoidClipExporter
{
    private const string Model = "Assets/ExplosiveLLC/RPG Character Mecanim Animation Pack FREE/Models/Characters/RPG-Character.FBX";
    private const string KevinIglesias = "Assets/Kevin Iglesias/Human Animations/Animations/Female/";
    private const string OutputFolder = "Tools/MotionMatching/clips";
    private const int Fps = 60;

    private static readonly (string name, string path)[] Clips =
    {
        ("KI-Idle", KevinIglesias + "Idles/HumanF@Idle01.fbx"),
        ("KI-Run", KevinIglesias + "Movement/Run/HumanF@Run01_Forward.fbx"),
    };

    [MenuItem("Tools/RollBack/Exportar clipes humanoides")]
    public static void Export()
    {
        Directory.CreateDirectory(OutputFolder);
        var instance = (GameObject)Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(Model));
        try
        {
            Animator animator = instance.GetComponent<Animator>();
            animator.runtimeAnimatorController = null;
            animator.applyRootMotion = false;
            animator.fireEvents = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            Transform[] bones = hips.GetComponentsInChildren<Transform>();
            foreach (var (name, path) in Clips)
                File.WriteAllText(Path.Combine(OutputFolder, name + ".json"), Sample(animator, bones, path));
            Debug.Log($"HumanoidClipExporter: {Clips.Length} clipes gravados em {OutputFolder}");
        }
        finally
        {
            Object.DestroyImmediate(instance);
        }
    }

    // Uma linha por frame: posição do quadril e rotação de cada osso (a do quadril é a do mundo, as demais locais)
    private static string Sample(Animator animator, Transform[] bones, string path)
    {
        AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().First(c => !c.name.StartsWith("__preview"));
        PlayableGraph graph = PlayableGraph.Create("HumanoidClipExporter");
        graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
        AnimationClipPlayable playable = AnimationClipPlayable.Create(graph, clip);
        playable.SetApplyFootIK(false);
        AnimationPlayableOutput.Create(graph, "pose", animator).SetSourcePlayable(playable);
        graph.Play();

        int frames = Mathf.RoundToInt(clip.length * Fps);
        var text = new StringBuilder();
        text.Append("{\"source\": \"").Append(path).Append("\", \"fps\": ").Append(Fps);
        text.Append(", \"bones\": [").Append(string.Join(", ", bones.Select(b => $"\"{b.name}\""))).Append("],\n\"frames\": [\n");
        for (int f = 0; f <= frames; f++)
        {
            animator.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            playable.SetTime(clip.length * f / frames);
            graph.Evaluate(0f);
            Vector3 p = bones[0].position;
            text.Append('[').Append(Number(p.x)).Append(", ").Append(Number(p.y)).Append(", ").Append(Number(p.z));
            for (int b = 0; b < bones.Length; b++)
            {
                Quaternion q = b == 0 ? bones[b].rotation : bones[b].localRotation;
                text.Append(", ").Append(Number(q.x)).Append(", ").Append(Number(q.y)).Append(", ").Append(Number(q.z)).Append(", ").Append(Number(q.w));
            }
            text.Append(f < frames ? "],\n" : "]\n");
        }
        graph.Destroy();
        return text.Append("]}\n").ToString();
    }

    private static string Number(float v) => v.ToString("0.#####", CultureInfo.InvariantCulture);
}
