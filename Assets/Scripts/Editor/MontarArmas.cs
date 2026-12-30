using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Armas da cena, com as malhas medievais do MontarMedievais. As cinco novas são cópias do pedestal das Adagas (física,
// área de pegar, rastro); a Espada Longa, o Espadão e as Adagas trocam só o modelo. A espada simples não muda.
public static class MontarArmas
{
    private const string Cena    = "Assets/Scenes/prototype.unity";

    private class Peca
    {
        public string nome, moveset, malha, segunda;
        public int atalho;
        public float baseDaLamina, ponta, raio = 0.22f, apoio = 0.17f;
        public bool duasMaos, escudo, nova = true;
        public CarryStyle corrida = CarryStyle.OneHand;
    }

    private static readonly Peca[] Pecas =
    {
        new Peca { nome = "Espada Longa", moveset = "EspadaLonga", malha = "EspadaLonga", atalho = 3, nova = false, duasMaos = true, apoio = 0.3f, baseDaLamina = 0.2f, ponta = 2.12f, raio = 0.24f,
                   corrida = CarryStyle.Shoulder },
        new Peca { nome = "Espadao", moveset = "Espadao", malha = "Espadao", atalho = 4, nova = false, duasMaos = true, apoio = 0.3f, baseDaLamina = 0.22f, ponta = 1.97f, raio = 0.3f,
                   corrida = CarryStyle.Shoulder },
        new Peca { nome = "Adagas", moveset = "Adagas", malha = "Adaga", segunda = "Adaga", atalho = 5, nova = false, baseDaLamina = 0.15f, ponta = 0.7f, corrida = CarryStyle.Free },
        new Peca { nome = "Espada e Escudo", moveset = "EspadaEscudo", malha = "Espada", segunda = "Escudo", atalho = 6, escudo = true, baseDaLamina = 0.17f, ponta = 1.28f },
        new Peca { nome = "Espadas Duplas", moveset = "EspadasDuplas", malha = "EspadaCurta", segunda = "EspadaCurta", atalho = 7, baseDaLamina = 0.14f, ponta = 1.37f, corrida = CarryStyle.Pair },
        new Peca { nome = "Alabarda", moveset = "Alabarda", malha = "Alabarda", atalho = 8, baseDaLamina = 1.4f, ponta = 2.4f, raio = 0.28f, corrida = CarryStyle.Shoulder },
        new Peca { nome = "Machados", moveset = "Machados", malha = "Machado", segunda = "MachadoEsquerdo", atalho = 9, baseDaLamina = 0.65f, ponta = 1.0f, raio = 0.28f, corrida = CarryStyle.Pair },
        new Peca { nome = "Machado de Guerra", moveset = "MachadoGuerra", malha = "MachadoGuerra", atalho = 10, duasMaos = true, apoio = 0.28f, baseDaLamina = 0.95f, ponta = 1.52f, raio = 0.4f,
                   corrida = CarryStyle.Shoulder },
    };

    [MenuItem("Tools/RollBack/Montar armas")]
    public static void Montar()
    {
        var cena = EditorSceneManager.OpenScene(Cena);
        // Nomes de antes dos modelos medievais
        foreach (WeaponPickup velha in Object.FindObjectsByType<WeaponPickup>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (velha.name is "Lança" or "Martelos" or "Montante")
                Object.DestroyImmediate(velha.gameObject);
        WeaponPickup[] prontas = Object.FindObjectsByType<WeaponPickup>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        WeaponPickup modelo = prontas.First(p => p.name == "Adagas");
        int novas = Pecas.Count(p => p.nova), i = 0;
        foreach (Peca p in Pecas)
        {
            WeaponPickup arma = prontas.FirstOrDefault(x => x.name == p.nome);
            if (arma == null)
            {
                arma = Object.Instantiate(modelo);
                arma.name = p.nome;
            }
            Vestir(arma, p);
            EditorUtility.SetDirty(arma.gameObject);
            if (!p.nova)
                continue;
            // Segunda fila, atrás do arco das armas que já existiam
            float angulo = Mathf.Lerp(-52f, 52f, i++ / (novas - 1f));
            Vector3 lugar = Centro + Quaternion.Euler(0f, angulo, 0f) * Vector3.forward * RaioDaFila;
            lugar.y = Altura;
            arma.transform.SetPositionAndRotation(lugar, Quaternion.Euler(p.segunda != null ? 0f : 12f, 0f, 0f));
        }
        EditorSceneManager.MarkSceneDirty(cena);
        EditorSceneManager.SaveScene(cena);
        Debug.Log($"MEDIR armas na cena: {Object.FindObjectsByType<WeaponPickup>(FindObjectsSortMode.None).Length}");
    }

    private static readonly Vector3 Centro = new Vector3(-14f, 0f, 53f);
    private const float RaioDaFila = 11f, Altura = -0.1f;

    private static void Vestir(WeaponPickup arma, Peca p)
    {
        MeleeWeapon principal = arma.GetComponent<MeleeWeapon>(), segunda = principal.offhand;
        arma.transform.localScale = Vector3.one;
        Lamina(principal, p, p.malha);
        // Vazio até o MontarGolpes rodar: a medição das lâminas precisa do nome do conjunto antes dos golpes
        string caminho = $"Assets/Weapons/Movesets/{p.moveset}.asset";
        principal.moveset = AssetDatabase.LoadAssetAtPath<WeaponMoveset>(caminho);
        if (principal.moveset == null)
        {
            principal.moveset = ScriptableObject.CreateInstance<WeaponMoveset>();
            AssetDatabase.CreateAsset(principal.moveset, caminho);
        }
        principal.slot = p.atalho;
        principal.allowOffHandGrip = p.duasMaos;
        principal.carryStyle = p.corrida;
        principal.thrownAsSpear = p.malha == "Alabarda";
        var area = arma.GetComponent<SphereCollider>();
        area.radius = 1.6f;

        if (p.segunda == null)
        {
            if (segunda != null)
                Object.DestroyImmediate(segunda.gameObject);
            principal.offhand = null;
            if (p.malha == "Alabarda")
            {
                // Comprida demais para pender do ombro: atravessada nas costas com a ponta para cima
                principal.flatOnBack = true;
                Vector3 ponta = new Vector3(0.42f, 0.9f, 0f).normalized;
                principal.backEuler  = Quaternion.LookRotation(Vector3.back, ponta).eulerAngles;
                principal.backOffset = new Vector3(0f, 0.05f, -0.27f) - ponta * 0.95f;
            }
            return;
        }
        segunda.name = p.escudo ? "Escudo (mão esquerda)" : p.nome + " (mão esquerda)";
        segunda.transform.localScale = Vector3.one;
        segunda.transform.SetLocalPositionAndRotation(new Vector3(p.escudo ? 0.42f : 0.3f, 0f, 0f), Quaternion.identity);
        Lamina(segunda, p, p.segunda);
        if (!p.escudo)
            return;
        // A face do disco: de borda a borda, com o raio cobrindo o resto
        segunda.bladeBase   = new Vector3(0f, -0.35f, -0.17f);
        segunda.bladeTip    = new Vector3(0f, 0.35f, -0.17f);
        segunda.bladeRadius = 0.34f;
        segunda.flatOnBack  = true;
        segunda.backOffset  = new Vector3(0f, -0.02f, -0.12f);
        segunda.backEuler   = Vector3.zero;
        if (segunda.trail != null)
            segunda.trail.transform.localPosition = segunda.bladeTip;
        // Pegada do escudo medida no boneco do pacote (SondaArmas): face para fora do antebraço
        arma.offhandPositionOffset = new Vector3(-0.164f, 0.021f, 0.012f);
        arma.offhandRotationOffset = new Vector3(277.5f, 293f, 74f);
    }

    private static void Lamina(MeleeWeapon arma, Peca p, string modelo)
    {
        if (arma.TryGetComponent(out WeaponMesh gerada))
            Object.DestroyImmediate(gerada);
        Mesh malha = MontarMedievais.Malha(modelo);
        arma.GetComponent<MeshFilter>().sharedMesh = malha;
        arma.GetComponent<MeshRenderer>().sharedMaterials = MontarMedievais.Tintas(modelo);
        arma.gripAxis     = Vector3.up;
        arma.mainHandGrip = Vector3.zero;
        arma.offHandGrip  = new Vector3(0f, -p.apoio, 0f);
        arma.bladeBase    = new Vector3(0f, p.baseDaLamina, 0f);
        arma.bladeTip     = new Vector3(0f, p.ponta, 0f);
        arma.bladeRadius  = p.raio;
        if (arma.trail != null)
            arma.trail.transform.localPosition = arma.bladeTip;
        if (arma.TryGetComponent(out CapsuleCollider corpo))
        {
            corpo.direction = 1;
            corpo.radius = 0.06f;
            corpo.center = malha.bounds.center;
            corpo.height = malha.bounds.size.y;
        }
    }

    // Vista de cima e de frente dos pedestais
    public static void Foto()
    {
        EditorSceneManager.OpenScene(Cena);
        System.IO.Directory.CreateDirectory("Logs/Capturas/armas");
        int i = 0;
        foreach (var (de, para) in new[] { (new Vector3(-14f, 14f, 48f), new Vector3(-14f, 0f, 60f)), (new Vector3(-14f, 2.2f, 52f), new Vector3(-14f, 0.4f, 62f)) })
        {
            var camera = new GameObject("Foto").AddComponent<Camera>();
            camera.transform.position = de;
            camera.transform.LookAt(para);
            camera.fieldOfView = 75f;
            var alvo = new RenderTexture(1280, 720, 24);
            camera.targetTexture = alvo;
            camera.Render();
            RenderTexture.active = alvo;
            var foto = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            foto.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
            System.IO.File.WriteAllBytes($"Logs/Capturas/armas/{i++}.png", foto.EncodeToPNG());
        }
        foreach (WeaponPickup arma in Object.FindObjectsByType<WeaponPickup>(FindObjectsSortMode.None))
        {
            Vector3 p = arma.transform.position;
            bool chao = Physics.Raycast(p + Vector3.up, Vector3.down, out RaycastHit hit, 10f, ~0, QueryTriggerInteraction.Ignore);
            string perto = string.Join(",", Physics.OverlapSphere(p, 1.1f, ~0, QueryTriggerInteraction.Ignore).Where(c => !c.transform.IsChildOf(arma.transform)).Select(c => c.name));
            Debug.Log($"MEDIR pedestal {arma.name} {p} chao {(chao ? hit.point.y : -99f):F2} {hit.collider?.name} perto [{perto}]");
        }
    }
}
