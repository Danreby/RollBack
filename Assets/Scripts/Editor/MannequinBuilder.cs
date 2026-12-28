using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Monta o manequim (corpo visível do jogador) sobre os ossos do RPG-Character.
//
// Manequim.bytes é gerado por Tools/AnimationImport/mannequin.py: a malha do Mannequin da Quaternius (CC0)
// já ajustada às proporções deste esqueleto e com os pesos nos ossos B_*. Como a pele fica direto nos
// ossos que a animação move, não há cópia de pose em jogo: o que se vê é exatamente o que os golpes,
// as armas e o parkour usam.
//
// Menu RollBack > Montar manequim: recria a malha e os materiais e veste o jogador da cena aberta.
public static class MannequinBuilder
{
    private const string Folder = "Assets/Characters/Manequim/";
    private const string BodyName = "Manequim";

    [MenuItem("RollBack/Montar manequim")]
    public static void Build()
    {
        var player = Object.FindFirstObjectByType<PlayerCombat>();
        if (player == null)
        {
            Debug.LogError("Montar manequim: não há jogador (PlayerCombat) na cena aberta.");
            return;
        }
        Dress(player.transform);
        EditorSceneManager.MarkSceneDirty(player.gameObject.scene);
        AssetDatabase.SaveAssets();
    }

    public static SkinnedMeshRenderer Dress(Transform root)
    {
        using var reader = new BinaryReader(new MemoryStream(File.ReadAllBytes(Folder + "Manequim.bytes")));
        if (new string(reader.ReadChars(4)) != "SKIN" || reader.ReadInt32() != 1)
            throw new InvalidDataException("Manequim.bytes não é um arquivo de pele válido");
        int vertexCount = reader.ReadInt32(), boneCount = reader.ReadInt32(), subMeshCount = reader.ReadInt32();

        Vector3[] vertices = ReadVectors(reader, vertexCount), normals = ReadVectors(reader, vertexCount);
        var weights = new BoneWeight[vertexCount];
        for (int i = 0; i < vertexCount; i++)
        {
            weights[i].boneIndex0 = reader.ReadInt32();
            weights[i].boneIndex1 = reader.ReadInt32();
            weights[i].boneIndex2 = reader.ReadInt32();
            weights[i].boneIndex3 = reader.ReadInt32();
        }
        for (int i = 0; i < vertexCount; i++)
        {
            weights[i].weight0 = reader.ReadSingle();
            weights[i].weight1 = reader.ReadSingle();
            weights[i].weight2 = reader.ReadSingle();
            weights[i].weight3 = reader.ReadSingle();
        }

        var bones     = new Transform[boneCount];
        var bindPoses = new Matrix4x4[boneCount];
        for (int i = 0; i < boneCount; i++)
        {
            string name = System.Text.Encoding.UTF8.GetString(reader.ReadBytes(reader.ReadInt32()));
            Vector3 position = ReadVector(reader);
            var rotation     = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            bones[i] = Find(root, name);
            if (bones[i] == null)
                throw new InvalidDataException($"O esqueleto do jogador não tem o osso {name}");
            Vector3 scale = Divide(bones[i].lossyScale, root.lossyScale);
            bindPoses[i]  = Matrix4x4.TRS(position, rotation, scale).inverse;
        }

        string meshPath = Folder + "Manequim.asset";
        var mesh   = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
        bool isNew = mesh == null;
        if (isNew)
            mesh = new Mesh { name = BodyName };
        mesh.Clear();
        mesh.vertices     = vertices;
        mesh.normals      = normals;
        mesh.boneWeights  = weights;
        mesh.bindposes    = bindPoses;
        mesh.subMeshCount = subMeshCount;
        for (int s = 0; s < subMeshCount; s++)
        {
            var triangles = new int[reader.ReadInt32()];
            for (int i = 0; i < triangles.Length; i++)
                triangles[i] = reader.ReadInt32();
            mesh.SetTriangles(triangles, s);
        }
        mesh.RecalculateBounds();
        if (isNew)
            AssetDatabase.CreateAsset(mesh, meshPath);
        EditorUtility.SetDirty(mesh);

        // Tira o corpo anterior: a Unity-chan (HumanoidRetarget) e as malhas do próprio RPG-Character
        foreach (HumanoidRetarget old in root.GetComponentsInChildren<HumanoidRetarget>(true))
            Object.DestroyImmediate(old.gameObject);
        Transform body = root.Find(BodyName);
        if (body == null)
        {
            body = new GameObject(BodyName).transform;
            body.SetParent(root, false);
        }
        foreach (SkinnedMeshRenderer other in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            if (other.transform != body)
                other.enabled = false;

        if (!body.TryGetComponent(out SkinnedMeshRenderer renderer))
            renderer = body.gameObject.AddComponent<SkinnedMeshRenderer>();
        Transform hips = root.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Hips);
        renderer.sharedMesh      = mesh;
        renderer.bones           = bones;
        renderer.rootBone        = hips;
        renderer.quality         = SkinQuality.Bone4;
        renderer.localBounds     = new Bounds(Vector3.zero, Divide(Vector3.one * 3.4f, hips.lossyScale)); // cobre braços abertos e giros
        renderer.sharedMaterials = new[]
        {
            MakeMaterial("Manequim-Corpo", new Color(0.79f, 0.81f, 0.83f), 0.42f),
            MakeMaterial("Manequim-Juntas", new Color(0.13f, 0.15f, 0.18f), 0.3f),
        };
        return renderer;
    }

    private static Material MakeMaterial(string name, Color color, float smoothness)
    {
        string path  = Folder + name + ".mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material != null)
            return material; // cores ajustadas à mão continuam
        material = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = color };
        material.SetFloat("_Smoothness", smoothness);
        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    private static Vector3 ReadVector(BinaryReader reader) => new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

    private static Vector3[] ReadVectors(BinaryReader reader, int count)
    {
        var result = new Vector3[count];
        for (int i = 0; i < count; i++)
            result[i] = ReadVector(reader);
        return result;
    }

    private static Vector3 Divide(Vector3 a, Vector3 b) => new Vector3(a.x / b.x, a.y / b.y, a.z / b.z);

    private static Transform Find(Transform parent, string name)
    {
        if (parent.name == name)
            return parent;
        foreach (Transform child in parent)
        {
            Transform found = Find(child, name);
            if (found != null)
                return found;
        }
        return null;
    }
}
