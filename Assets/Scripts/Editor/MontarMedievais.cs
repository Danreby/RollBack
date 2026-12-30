using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Armas medievais dos pacotes "Medieval Weapon Pack" e "Free medieval weapons": materiais URP e malhas prontas para a
// mão. Os pacotes vêm com shaders do pipeline antigo; os materiais daqui usam as mesmas texturas no URP/Lit. As malhas
// saem no espaço da pegada: origem no centro do punho fechado, +Y para a ponta, X ao longo do fio, tamanho do jogo.
// Os arquivos dos pacotes ficam como vieram. Pode rodar de novo.
public static class MontarMedievais
{
    public const string PacoteA = "Assets/Medieval Weapon Pack/", PacoteB = "Assets/Free medieval weapons/";
    public const string Materiais = "Assets/Weapons/Materials/", Malhas = "Assets/Weapons/Meshes/";

    public static void Texturas()
    {
        Material("Medieval-Espadas", PacoteA + "Textures/Swords/", "Albedo_Swords", "Normal_Swords", "MaskMap_Swords", "MaskMap_Swords");
        Material("Medieval-Machados", PacoteA + "Textures/Axes/", "Albedo_Axes", "Normal_Axes", "MaskMap_Axes", "MaskMap_Axes");
        Material("Medieval-Escudos", PacoteA + "Textures/Shields/", "Albedo_Shields", "Normal_Shields", "MaskMap_Shields", "MaskMap_Shields");
        Livre("Medieval-MachadoDuplo", "DoubleSided_Axes_low_Axes_DS_", "Normal");
        Livre("Medieval-MachadoSimples", "OneSided_Axes_low_Axes_OS_", "Normal");
        Livre("Medieval-EspadaDuasMaos", "Swords_DH_low_Sword_DH_", "Normal_001");
        Livre("Medieval-EspadaUmaMao", "Swords_low_Swords_OH_", "Normal");
        AssetDatabase.SaveAssets();
    }

    // ---- Malhas ----

    private class Parte
    {
        public string arquivo, malha;
        public bool deitada;                    // o pacote livre tem a lâmina em +Z
        public float pegada, escala = 1f;       // altura do punho no modelo e tamanho final
        public Vector3 ajuste = Vector3.one;    // alarga sem mexer no comprimento
        public float corte = float.PositiveInfinity, encurta = 1f; // acima do corte (guarda), o comprimento é multiplicado
        public float acimaDe = float.NegativeInfinity;             // aproveita só a ponta do modelo
        public Vector3 lugar;
        public bool vira;                       // meia-volta: troca o lado do fio (ou a face do escudo)
        public string material;
    }

    private static readonly (string nome, Parte[] partes)[] Armas =
    {
        ("Medieval-EspadaLonga", new[] { new Parte { arquivo = PacoteB + "Models/Weapons.fbx", malha = "Sword_dh(1)_low", deitada = true, pegada = 0.07f, escala = 1.85f, material = "EspadaDuasMaos" } }),
        ("Medieval-Espadao", new[] { new Parte { arquivo = PacoteA + "Models/Sword_03.fbx", pegada = 0.21f, escala = 2.4f, ajuste = new Vector3(1.15f, 1f, 1f), material = "Espadas" } }),
        ("Medieval-Adaga", new[] { new Parte { arquivo = PacoteA + "Models/Sword_02.fbx", pegada = 0.19f, escala = 1.05f, corte = 0.32f, encurta = 0.6f, material = "Espadas" } }),
        ("Medieval-Espada", new[] { new Parte { arquivo = PacoteA + "Models/Sword_01.fbx", pegada = 0.17f, escala = 1.4f, material = "Espadas" } }),
        ("Medieval-EspadaCurta", new[] { new Parte { arquivo = PacoteB + "Models/Weapons.fbx", malha = "Sword(1)_low", deitada = true, pegada = -0.01f, escala = 1.25f, material = "EspadaUmaMao" } }),
        ("Medieval-Alabarda", new[]
        {
            new Parte { arquivo = PacoteB + "Models/Weapons.fbx", malha = "Axe_ds(1)_low", deitada = true, pegada = -0.41f, escala = 1.6f, material = "MachadoDuplo" },
            new Parte { arquivo = PacoteB + "Models/Weapons.fbx", malha = "Sword(1)_low", deitada = true, acimaDe = 0.55f, pegada = 0.55f, escala = 0.85f, ajuste = new Vector3(1.1f, 1f, 1f),
                        lugar = new Vector3(0f, 1.97f, 0f), material = "EspadaUmaMao" },
        }),
        ("Medieval-Machado", new[] { new Parte { arquivo = PacoteA + "Models/Axe_03.fbx", pegada = 0.17f, escala = 1.5f, material = "Machados" } }),
        ("Medieval-MachadoEsquerdo", new[] { new Parte { arquivo = PacoteA + "Models/Axe_03.fbx", pegada = 0.17f, escala = 1.5f, vira = true, material = "Machados" } }),
        ("Medieval-MachadoGuerra", new[] { new Parte { arquivo = PacoteA + "Models/Axe_01.fbx", pegada = 0.22f, escala = 2.2f, material = "Machados" } }),
        ("Medieval-Escudo", new[] { new Parte { arquivo = PacoteA + "Models/Shield_01.fbx", escala = 1.1f, vira = true, lugar = new Vector3(0f, 0f, -0.13f), material = "Escudos" } }),
        // Inimigos
        ("Medieval-Broquel", new[] { new Parte { arquivo = PacoteA + "Models/Shield_02.fbx", escala = 1.15f, vira = true, lugar = new Vector3(0f, 0f, -0.13f), material = "Escudos" } }),
        ("Medieval-Sabre", new[] { new Parte { arquivo = PacoteA + "Models/Sword_02.fbx", pegada = 0.19f, escala = 1.3f, material = "Espadas" } }),
        ("Medieval-Cutelo", new[] { new Parte { arquivo = PacoteA + "Models/Axe_02.fbx", pegada = 0.17f, escala = 1.6f, material = "Machados" } }),
    };

    public static Mesh Malha(string nome) => AssetDatabase.LoadAssetAtPath<Mesh>(Malhas + "Medieval-" + nome + ".asset");
    public static Material[] Tintas(string nome) => Armas.First(a => a.nome == "Medieval-" + nome).partes
        .Select(p => AssetDatabase.LoadAssetAtPath<Material>(Materiais + "Medieval-" + p.material + ".mat")).ToArray();

    [MenuItem("Tools/RollBack/Gerar modelos medievais")]
    public static void Assar()
    {
        Texturas();
        foreach (var (nome, partes) in Armas)
        {
            var pontos = new List<Vector3>();
            var normais = new List<Vector3>();
            var uvs = new List<Vector2>();
            var faces = new List<List<int>>();
            foreach (Parte p in partes)
                Juntar(p, pontos, normais, uvs, faces);
            string caminho = Malhas + nome + ".asset";
            var malha = AssetDatabase.LoadAssetAtPath<Mesh>(caminho);
            if (malha == null)
            {
                malha = new Mesh();
                AssetDatabase.CreateAsset(malha, caminho);
            }
            malha.Clear();
            malha.name = nome;
            malha.SetVertices(pontos);
            malha.SetNormals(normais);
            malha.SetUVs(0, uvs);
            malha.subMeshCount = faces.Count;
            for (int i = 0; i < faces.Count; i++)
                malha.SetTriangles(faces[i], i);
            malha.RecalculateBounds();
            malha.RecalculateTangents();
            EditorUtility.SetDirty(malha);
            Debug.Log($"MEDIR malha {nome} {pontos.Count} vértices, min {malha.bounds.min.ToString("F2")} max {malha.bounds.max.ToString("F2")}");
        }
        AssetDatabase.SaveAssets();
    }

    private static void Juntar(Parte p, List<Vector3> pontos, List<Vector3> normais, List<Vector2> uvs, List<List<int>> faces)
    {
        Mesh origem = AssetDatabase.LoadAllAssetsAtPath(p.arquivo).OfType<Mesh>().FirstOrDefault(m => p.malha == null || m.name == p.malha);
        if (origem == null)
        {
            Debug.LogError($"MEDIR sem malha {p.arquivo} {p.malha}: " + string.Join(", ", AssetDatabase.LoadAllAssetsAtPath(p.arquivo).OfType<Mesh>().Select(m => m.name)));
            return;
        }
        // As malhas do pacote não são legíveis pelo jogo; o editor lê assim mesmo por aqui
        using Mesh.MeshDataArray dados = MeshUtility.AcquireReadOnlyMeshData(origem);
        Mesh.MeshData d = dados[0];
        using var v = new Unity.Collections.NativeArray<Vector3>(d.vertexCount, Unity.Collections.Allocator.Temp);
        using var n = new Unity.Collections.NativeArray<Vector3>(d.vertexCount, Unity.Collections.Allocator.Temp);
        using var u = new Unity.Collections.NativeArray<Vector2>(d.vertexCount, Unity.Collections.Allocator.Temp);
        d.GetVertices(v);
        d.GetNormals(n);
        d.GetUVs(0, u);
        int primeiro = pontos.Count;
        Vector3 Eixo(Vector3 x)
        {
            if (p.deitada) x = new Vector3(x.x, x.z, -x.y);
            return p.vira ? new Vector3(-x.x, x.y, -x.z) : x;
        }
        var altura = new float[v.Length];
        for (int i = 0; i < v.Length; i++)
        {
            Vector3 x = Eixo(v[i]);
            altura[i] = x.y;
            if (x.y > p.corte)
                x.y = p.corte + (x.y - p.corte) * p.encurta;
            x.y -= p.pegada;
            pontos.Add(Vector3.Scale(x, p.ajuste) * p.escala + p.lugar);
            normais.Add(Eixo(n[i]).normalized);
            uvs.Add(u[i]);
        }
        var lista = new List<int>();
        for (int s = 0; s < d.subMeshCount; s++)
        {
            using var indices = new Unity.Collections.NativeArray<int>(d.GetSubMesh(s).indexCount, Unity.Collections.Allocator.Temp);
            d.GetIndices(indices, s);
            for (int i = 0; i < indices.Length; i += 3)
                if (altura[indices[i]] >= p.acimaDe && altura[indices[i + 1]] >= p.acimaDe && altura[indices[i + 2]] >= p.acimaDe)
                    for (int k = 0; k < 3; k++)
                        lista.Add(primeiro + indices[i + k]);
        }
        faces.Add(lista);
    }

    // De que lado do X a lâmina vai na frente em cada golpe (para virar o fio dos machados de um lado só)
    public static void Fio()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/prototype.unity");
        var boneco = Object.Instantiate(Object.FindFirstObjectByType<PlayerCombat>().gameObject);
        var animador = boneco.GetComponent<Animator>();
        const string kevin = "Assets/Kevin Iglesias/Human Animations/Animations/Male/Combat/", qt = "Assets/Animations/Quaternius/";
        foreach (var (clipe, esquerda, a, b) in new[] { (kevin + "1H/HumanM@Attack1H01_R.fbx", false, 0.19f, 0.33f), (kevin + "1H/HumanM@Attack1H01_L.fbx", true, 0.2f, 0.33f),
            (qt + "Q-Sword-Heavy-A.fbx", false, 0.59f, 0.75f), (qt + "Q-Sword-Heavy-B.fbx", false, 0.68f, 0.88f), (qt + "Q-Sword-Heavy-C.fbx", false, 0.65f, 0.85f), (qt + "Q-Sword-Heavy-D.fbx", false, 0.21f, 0.29f),
            (qt + "Q-Sword-Regular-C.fbx", false, 0.28f, 0.36f), (qt + "Q-Sword-UpperCut.fbx", false, 0.2f, 0.44f) })
        {
            AnimationClip c = Montagem.Clipe(clipe);
            Transform mao = animador.GetBoneTransform(esquerda ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
            Quaternion encaixe = Quaternion.Euler(esquerda ? new Vector3(274.606f, 180f, 180.223f) : new Vector3(85.394f, 180f, 180.223f));
            (Vector3 ponta, Quaternion giro) Em(float t)
            {
                boneco.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                c.SampleAnimation(boneco, t);
                Quaternion q = mao.rotation * encaixe;
                return (mao.position + q * Vector3.up, q);
            }
            float t0 = (a + b) * 0.5f * c.length;
            var antes = Em(t0 - 0.01f);
            var depois = Em(t0 + 0.01f);
            Vector3 v = Quaternion.Inverse(depois.giro) * (depois.ponta - antes.ponta).normalized;
            Debug.Log($"MEDIR fio {Path.GetFileNameWithoutExtension(clipe)} x {v.x:F2} z {v.z:F2}");
        }
    }

    private static void Livre(string nome, string prefixo, string normal) =>
        Material(nome, PacoteB + "Textures/", prefixo + "AlbedoTransparency", prefixo + normal, prefixo + "MetallicSmoothness", prefixo + "AO");

    private static void Material(string nome, string pasta, string cor, string normal, string metal, string sombra)
    {
        string caminho = Materiais + nome + ".mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(caminho);
        if (material == null)
        {
            material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(material, caminho);
        }
        Texture2D T(string t)
        {
            var textura = AssetDatabase.LoadAssetAtPath<Texture2D>(pasta + t + ".png");
            if (textura == null)
                Debug.LogError("MEDIR sem textura " + pasta + t);
            return textura;
        }
        if (AssetImporter.GetAtPath(pasta + normal + ".png") is TextureImporter { textureType: not TextureImporterType.NormalMap } importador)
            Debug.Log("MEDIR normal importado como " + importador.textureType + ": " + normal);
        material.SetTexture("_BaseMap", T(cor));
        material.SetTexture("_BumpMap", T(normal));
        material.SetTexture("_MetallicGlossMap", T(metal));
        material.SetTexture("_OcclusionMap", T(sombra));
        material.SetColor("_BaseColor", Color.white);
        material.SetFloat("_Smoothness", 0.8f);
        material.EnableKeyword("_NORMALMAP");
        material.EnableKeyword("_METALLICSPECGLOSSMAP");
        material.EnableKeyword("_OCCLUSIONMAP");
        // O cabo da espada larga e as correias dos escudos são folhas de um lado só
        material.SetFloat("_Cull", 0f);
        material.doubleSidedGI = true;
        EditorUtility.SetDirty(material);
    }
}
