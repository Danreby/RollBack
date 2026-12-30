using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using Object = UnityEngine.Object;

// Mede todos os clipes de combate no esqueleto do jogo e grava Tools/AnimationImport/medidas.json, de onde
// o movesets.py tira janelas de acerto, deslocamento e a ordem das sequências. Precisa ser aqui dentro
// porque o Python não lê .anim nem FBX de outro esqueleto humanoide (EEJANAI, Kevin Iglesias): quem
// converte é o retarget do Mecanim, o mesmo que toca no jogo.
//
// Menu: Tools > RollBack > Medir golpes
public static class MedirGolpes
{
    private const string Model = "Assets/ExplosiveLLC/RPG Character Mecanim Animation Pack FREE/Models/Characters/RPG-Character.FBX";
    private const string Eejanai = "Assets/EEJANAI_Team/FreeSwordAnimations/Animations/";
    private const string Kevin = "Assets/Kevin Iglesias/Human Animations/Animations/";
    private const string Quaternius = "Assets/Animations/Quaternius/";
    private const string Captured = "Assets/Animations/Combate/";
    private const string DoubleL = "Assets/DoubleL/FBX Unity/";
    private const string Brawler = "Assets/Brawler Animations Sample/Animations/";
    private const string Martial = "Assets/Martial Art Animations Sample/Animations/";
    private const string OutputFile = "Tools/AnimationImport/medidas.json";
    private const int Fps = 60;

    private static readonly HumanBodyBones[] Positions =
    {
        HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.Neck, HumanBodyBones.Head,
        HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
        HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
        HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes,
        HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, HumanBodyBones.RightToes,
    };
    private static readonly HumanBodyBones[] Rotations =
    {
        HumanBodyBones.Hips, HumanBodyBones.Chest, HumanBodyBones.LeftHand, HumanBodyBones.RightHand,
        HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot,
    };

    // Nome curto do clipe -> arquivo
    public static List<(string name, string path)> Clips()
    {
        var list = new List<(string, string)>();
        foreach (string file in Files(Eejanai, "*.anim"))
            list.Add(("E-" + Path.GetFileNameWithoutExtension(file), file));
        string[] wanted = { "Attack", "GetHit", "Knockback", "Knockdown", "Getup", "Sheath", "Unsheath", "Stunned", "Idle", "Land", "Jump-Flip" };
        foreach (string file in Files(Montagem.Rpg + "2Hand-Sword/", "*.FBX").Concat(Files(Montagem.Rpg + "Unarmed/", "*.FBX")))
        {
            string name = Path.GetFileNameWithoutExtension(file).Replace("RPG-Character@", "");
            if (wanted.Any(name.Contains))
                list.Add((name.Replace("2Hand-Sword-", "2H-"), file));
        }
        foreach (string sex in new[] { "Male", "Female" })
            foreach (string file in Files(Kevin + sex + "/Combat/", "*.fbx"))
                list.Add((Path.GetFileNameWithoutExtension(file), file));
        foreach (string file in Files(Quaternius, "*.fbx"))
        {
            string name = Path.GetFileNameWithoutExtension(file);
            if (!name.StartsWith("Q-Walk") && name != "Q-Jog" && name != "Q-Sprint")
                list.Add((name, file));
        }
        if (Directory.Exists(DoubleL))
            foreach (string file in Files(DoubleL, "*.fbx"))
            {
                string name = Path.GetFileNameWithoutExtension(file);
                if (!name.EndsWith("InPlace") && new[] { "Attack", "Hit", "Shield", "Jump" }.Any(name.Contains) && !name.StartsWith("Bow"))
                    list.Add(("L-" + name, file));
            }
        // Os dois pacotes de luta repetem os nomes de arquivo
        foreach ((string folder, string prefix) in new[] { (Brawler, "BR-"), (Martial, "MA-") })
            if (Directory.Exists(folder))
                foreach (string file in Files(folder, "*.fbx"))
                    list.Add((prefix + Path.GetFileNameWithoutExtension(file), file));
        if (Directory.Exists(Captured))
            foreach (string file in Files(Captured, "*.fbx"))
                list.Add((Path.GetFileNameWithoutExtension(file), file));
        // Golpes de lança (MontarLanca) e chutes acrobáticos (MontarChutes)
        foreach (string made in new[] { "LN-*.anim", "PU-*.anim" })
            foreach (string file in Files("Assets/Animations/Golpes/", made))
                list.Add((Path.GetFileNameWithoutExtension(file), file));
        return list;
    }

    private static IEnumerable<string> Files(string folder, string pattern) =>
        Directory.GetFiles(folder, pattern, SearchOption.AllDirectories).Select(f => f.Replace('\\', '/')).OrderBy(f => f, StringComparer.Ordinal);

    [MenuItem("Tools/RollBack/Medir golpes")]
    public static void Medir()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/prototype.unity");
        var text = new StringBuilder("{\n");
        text.Append("\"fps\": ").Append(Fps).Append(",\n");
        text.Append("\"positions\": [").Append(string.Join(", ", Positions.Select(b => $"\"{b}\""))).Append("],\n");
        text.Append("\"rotations\": [").Append(string.Join(", ", Rotations.Select(b => $"\"{b}\""))).Append("],\n");
        Weapons(text);

        var instance = (GameObject)Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(Model));
        var list = Clips();
        try
        {
            Animator animator = instance.GetComponent<Animator>();
            animator.runtimeAnimatorController = null;
            animator.applyRootMotion = true;
            animator.fireEvents = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            text.Append("\"humanScale\": ").Append(Number(animator.humanScale)).Append(",\n\"clips\": {\n");
            for (int i = 0; i < list.Count; i++)
                Sample(text, animator, list[i].name, list[i].path, i == list.Count - 1);
        }
        finally
        {
            Object.DestroyImmediate(instance);
        }
        text.Append("}\n}\n");
        File.WriteAllText(OutputFile, text.ToString());
        Debug.Log($"MEDIR {list.Count} clipes em {OutputFile} ({text.Length / 1024} KB)");
    }

    // Acrescenta só os clipes que ainda não estão em medidas.json e refaz a medida das armas da cena
    [MenuItem("Tools/RollBack/Medir golpes novos")]
    public static void MedirNovos()
    {
        const string start = "\"clips\": {\n";
        EditorSceneManager.OpenScene("Assets/Scenes/prototype.unity");
        string measured = File.ReadAllText(OutputFile).Replace("\r\n", "\n");
        var blades = new StringBuilder();
        Weapons(blades);
        int from = measured.IndexOf("\"weapons\": {", StringComparison.Ordinal);
        int to   = measured.IndexOf("\"humanScale\"", StringComparison.Ordinal);
        measured = measured.Substring(0, from) + blades + measured.Substring(to);
        var missing = Clips().Where(c => !measured.Contains($"\"{c.name}\": {{")).ToList();
        var text = new StringBuilder();
        var instance = (GameObject)Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(Model));
        try
        {
            Animator animator = instance.GetComponent<Animator>();
            animator.runtimeAnimatorController = null;
            animator.applyRootMotion = true;
            animator.fireEvents = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            foreach ((string name, string path) in missing)
                Sample(text, animator, name, path, false);
        }
        finally
        {
            Object.DestroyImmediate(instance);
        }
        int at = measured.IndexOf(start, StringComparison.Ordinal) + start.Length;
        File.WriteAllText(OutputFile, measured.Insert(at, text.ToString()));
        Debug.Log($"MEDIR {missing.Count} clipes novos em {OutputFile}");
    }

    // Lâmina e cabo de cada arma no espaço do osso da mão direita (a arma é presa com o encaixe do WeaponPickup)
    private static void Weapons(StringBuilder text)
    {
        text.Append("\"weapons\": {\n");
        var pickups = Object.FindObjectsByType<WeaponPickup>(FindObjectsSortMode.None);
        for (int i = 0; i < pickups.Length; i++)
        {
            var weapon = pickups[i].GetComponent<MeleeWeapon>();
            Quaternion grip = Quaternion.Euler(pickups[i].handRotationOffset);
            Vector3 Point(Vector3 local) => pickups[i].handPositionOffset + grip * Vector3.Scale(local, weapon.transform.lossyScale);
            // Segunda arma (lâmina ou escudo), no espaço do osso da mão esquerda
            string second = "";
            if (weapon.offhand != null && weapon.offhand != weapon)
            {
                Quaternion left = Quaternion.Euler(pickups[i].offhandRotationOffset);
                Vector3 Left(Vector3 local) => pickups[i].offhandPositionOffset + left * Vector3.Scale(local, weapon.offhand.transform.lossyScale);
                second = ", \"leftBase\": " + Vector(Left(weapon.offhand.bladeBase)) + ", \"leftTip\": " + Vector(Left(weapon.offhand.bladeTip));
            }
            text.Append($"\"{weapon.moveset.name}\": {{\"base\": ").Append(Vector(Point(weapon.bladeBase)))
                .Append(", \"tip\": ").Append(Vector(Point(weapon.bladeTip)))
                .Append(", \"main\": ").Append(Vector(Point(weapon.mainHandGrip)))
                .Append(", \"off\": ").Append(Vector(Point(weapon.offHandGrip)))
                .Append(second)
                .Append(", \"radius\": ").Append(Number(weapon.bladeRadius))
                .Append(", \"twoHands\": ").Append(weapon.allowOffHandGrip ? "true" : "false")
                .Append(i < pickups.Length - 1 ? "},\n" : "}\n");
        }
        text.Append("},\n");
    }

    // Uma linha por quadro: raiz (posição e rotação) e, no espaço da raiz, posições e rotações dos ossos
    private static void Sample(StringBuilder text, Animator animator, string name, string path, bool last)
    {
        AnimationClip clip = Montagem.Clipe(path);
        Transform root = animator.transform;
        root.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        PlayableGraph graph = PlayableGraph.Create("MedirGolpes");
        graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
        AnimationClipPlayable playable = AnimationClipPlayable.Create(graph, clip);
        playable.SetApplyFootIK(false);
        AnimationPlayableOutput.Create(graph, "pose", animator).SetSourcePlayable(playable);
        graph.Play();

        int frames = Mathf.Max(2, Mathf.RoundToInt(clip.length * Fps));
        float step = clip.length / frames;
        var values = new List<float>();
        Vector3 travel = Vector3.zero;
        Quaternion turn = Quaternion.identity;
        graph.Evaluate(0f);
        for (int f = 0; f <= frames; f++)
        {
            if (f > 0)
            {
                // o último passo para um fio antes do fim: um clipe em loop daria a volta
                graph.Evaluate(f < frames ? step : step * 0.999f);
                travel += animator.deltaPosition;
                turn = animator.deltaRotation * turn;
            }
            Add(values, travel);
            Add(values, turn);
            foreach (HumanBodyBones b in Positions)
                Add(values, root.InverseTransformPoint(animator.GetBoneTransform(b).position));
            foreach (HumanBodyBones b in Rotations)
                Add(values, Quaternion.Inverse(root.rotation) * animator.GetBoneTransform(b).rotation);
        }
        graph.Destroy();

        var bytes = new byte[values.Count * 4];
        Buffer.BlockCopy(values.ToArray(), 0, bytes, 0, bytes.Length);
        text.Append($"\"{name}\": {{\"path\": \"{path}\", \"length\": ").Append(Number(clip.length))
            .Append(", \"loop\": ").Append(clip.isLooping ? "true" : "false")
            .Append(", \"frames\": ").Append(frames + 1)
            .Append(", \"data\": \"").Append(Convert.ToBase64String(bytes)).Append(last ? "\"}\n" : "\"},\n");
        Debug.Log($"MEDIR {name}: {clip.length:F2}s, raiz andou {travel} e girou {turn.eulerAngles.y:F0}, transform em {root.position}");
    }

    private static void Add(List<float> values, Vector3 v) { values.Add(v.x); values.Add(v.y); values.Add(v.z); }
    private static void Add(List<float> values, Quaternion q) { values.Add(q.x); values.Add(q.y); values.Add(q.z); values.Add(q.w); }
    private static string Vector(Vector3 v) => $"[{Number(v.x)}, {Number(v.y)}, {Number(v.z)}]";
    private static string Number(float v) => v.ToString("0.#####", CultureInfo.InvariantCulture);
}
