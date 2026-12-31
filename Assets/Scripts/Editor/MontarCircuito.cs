using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Monta o circuito de parkour na cena. Pode rodar de novo: apaga o circuito anterior e refaz. Cada trecho tem o próprio
// eixo, com a origem no centro da plataforma de onde se sai, z para a frente e y = 0 no chão dela.
public static class MontarCircuito
{
    const string Nome = "Circuito de parkour", Malhas = "Assets/Materials/Circuito-Blocos.asset";
    const float Ladrilho = 4f;      // metros por repetição da textura

    static Transform raiz, trecho;
    static Material piso, parede, obstaculo, chegada, apoio, metal, luz, apagado, placa, tronco, casca, folha;
    static Font fonte;
    static readonly Dictionary<Vector3, Mesh> malhas = new Dictionary<Vector3, Mesh>();
    static readonly List<ParkourCourse.Checkpoint> pontos = new List<ParkourCourse.Checkpoint>();

    static Material Mat(string nome) => AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/" + nome + ".mat");

    static Material Quadriculado(string nome, Color cor)
    {
        string caminho = "Assets/Materials/" + nome + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(caminho);
        if (m == null)
        {
            m = new Material(Mat("PrototypeMap/Map_Ground"));
            AssetDatabase.CreateAsset(m, caminho);
        }
        m.SetColor("_BaseColor", cor);
        EditorUtility.SetDirty(m);
        return m;
    }

    // Caixa com a textura em escala do mundo: num cubo esticado o quadriculado deformaria e a velocidade não apareceria
    static Mesh Caixa(Vector3 t)
    {
        t = new Vector3(Mathf.Round(t.x * 1000f), Mathf.Round(t.y * 1000f), Mathf.Round(t.z * 1000f)) / 1000f;
        if (malhas.TryGetValue(t, out Mesh pronta))
            return pronta;
        var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>(); var tri = new List<int>();
        foreach (Vector3 face in new[] { Vector3.up, Vector3.down, Vector3.forward, Vector3.back, Vector3.right, Vector3.left })
        {
            Vector3 cima = Mathf.Abs(face.y) > 0.5f ? Vector3.forward : Vector3.up, lado = Vector3.Cross(face, cima);
            float a = Mathf.Abs(Vector3.Dot(lado, t)) * 0.5f, b = Mathf.Abs(Vector3.Dot(cima, t)) * 0.5f, c = Mathf.Abs(Vector3.Dot(face, t)) * 0.5f;
            int i = v.Count;
            foreach (var (x, y) in new[] { (-a, -b), (-a, b), (a, b), (a, -b) })
            {
                v.Add(face * c + lado * x + cima * y);
                n.Add(face);
                uv.Add(new Vector2(x + a, y + b) / Ladrilho);
            }
            tri.AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
        }
        var malha = new Mesh { name = $"Bloco {t.x}x{t.y}x{t.z}" };
        malha.SetVertices(v); malha.SetNormals(n); malha.SetUVs(0, uv); malha.SetTriangles(tri, 0);
        malha.RecalculateTangents();
        AssetDatabase.AddObjectToAsset(malha, Malhas);
        return malhas[t] = malha;
    }

    static Transform Bloco(string nome, Vector3 centro, Vector3 tamanho, Material m, float inclinado = 0f, bool solido = true)
    {
        var g = new GameObject(nome, typeof(MeshFilter), typeof(MeshRenderer));
        g.transform.SetParent(trecho, false);
        g.transform.localPosition = centro;
        g.transform.localRotation = Quaternion.Euler(inclinado, 0f, 0f);
        g.GetComponent<MeshFilter>().sharedMesh = Caixa(tamanho);
        g.GetComponent<MeshRenderer>().sharedMaterial = m;
        if (solido)
            g.AddComponent<BoxCollider>().size = tamanho;
        g.isStatic = true;
        return g.transform;
    }

    static Transform Bloco(string nome, float x0, float x1, float z0, float z1, float y0, float y1, Material m, bool solido = true) =>
        Bloco(nome, new Vector3(x0 + x1, y0 + y1, z0 + z1) * 0.5f, new Vector3(x1 - x0, y1 - y0, z1 - z0), m, 0f, solido);

    static void Piso(float x0, float x1, float z0, float z1, float y = 0f) => Bloco("Piso", x0, x1, z0, z1, y - 1f, y, piso);

    static void Placa(string texto, float x, float y, float z, float escala = 1.5f, float yaw = 0f)
    {
        var g = new GameObject("Placa");
        g.transform.SetParent(trecho, false);
        g.transform.localPosition = new Vector3(x, y, z);
        g.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
        g.transform.localScale = Vector3.one * escala;
        var t = g.AddComponent<TextMesh>();
        t.text = texto; t.font = fonte; t.fontSize = 64; t.characterSize = 0.085f;
        t.anchor = TextAnchor.LowerCenter; t.alignment = TextAlignment.Center; t.color = Color.white;
        g.GetComponent<MeshRenderer>().sharedMaterial = placa;
    }

    static Transform Cilindro(string nome, Transform pai, Vector3 pos, Quaternion rot, Vector3 escala, Material m, PrimitiveType tipo = PrimitiveType.Cylinder, bool solido = false)
    {
        var g = GameObject.CreatePrimitive(tipo);
        g.name = nome;
        g.transform.SetParent(pai, false);
        g.transform.localPosition = pos; g.transform.localRotation = rot; g.transform.localScale = escala;
        g.GetComponent<Renderer>().sharedMaterial = m;
        if (!solido)
            Object.DestroyImmediate(g.GetComponent<Collider>());
        g.isStatic = true;
        return g.transform;
    }

    static void Barra(float y, float z)
    {
        var b = new GameObject("Barra");
        b.transform.SetParent(trecho, false);
        b.transform.localPosition = new Vector3(0f, y, z);
        b.AddComponent<SwingBar>().length = 3f;
        Cilindro("Tubo", b.transform, Vector3.zero, Quaternion.Euler(0f, 0f, 90f), new Vector3(0.09f, 1.7f, 0.09f), metal);
        foreach (float x in new[] { -1.7f, 1.7f })
            Bloco("Poste", x - 0.1f, x + 0.1f, z - 0.1f, z + 0.1f, y - 12f, y + 0.15f, parede, false);     // sem colisão: daria para correr nele como parede
    }

    // lado: para onde fica o tronco, visto do cipó
    static void Cipo(float x, float y, float z, Vector2 lado, float comprimento = 6f)
    {
        var arvore = new GameObject("Árvore do cipó").transform;
        arvore.SetParent(trecho, false);
        arvore.localPosition = new Vector3(x, y, z);
        arvore.localRotation = Quaternion.LookRotation(new Vector3(lado.x, 0f, lado.y));
        const float fundo = 2.7f;
        Cilindro("Tronco", arvore, new Vector3(0f, -7f, fundo), Quaternion.Euler(0f, x * 31f + z * 17f, 0f), new Vector3(0.7f, 7.6f, 0.7f), tronco, PrimitiveType.Cylinder, true);
        Cilindro("Galho", arvore, new Vector3(0f, 0.1f, fundo * 0.5f - 0.35f), Quaternion.Euler(84f, 0f, 0f), new Vector3(0.28f, fundo * 0.5f + 0.55f, 0.28f), tronco);
        Cilindro("Copa", arvore, new Vector3(0.1f, 1.8f, fundo + 0.5f), Quaternion.identity, new Vector3(3.6f, 2.4f, 3.1f), folha, PrimitiveType.Sphere);
        Cilindro("Copa", arvore, new Vector3(-1.4f, 1.1f, fundo + 0.6f), Quaternion.identity, new Vector3(2.2f, 1.6f, 2.2f), folha, PrimitiveType.Sphere);
        Cilindro("Copa", arvore, new Vector3(1.5f, 1f, fundo + 0.4f), Quaternion.identity, new Vector3(2f, 1.5f, 2f), folha, PrimitiveType.Sphere);
        Cilindro("Torrão", arvore, new Vector3(0f, -14.6f, fundo), Quaternion.identity, new Vector3(3.4f, 1.8f, 3.4f), folha, PrimitiveType.Sphere);
        var c = new GameObject("Cipó", typeof(MeshFilter), typeof(MeshRenderer));
        c.transform.SetParent(arvore, false);
        c.GetComponent<MeshRenderer>().sharedMaterials = new[] { casca, folha };
        c.AddComponent<SwingVine>().length = comprimento;
    }

    static void Apoio(float x, float topo, float z, float largura) => Bloco("Apoio", new Vector3(x, topo - 0.1f, z - 0.175f), new Vector3(largura, 0.2f, 0.35f), apoio);

    // Começa um trecho novo na posição e no rumo dados, no eixo do trecho anterior
    static void Trecho(string nome, Vector3 pos, float yaw, bool plataforma = true)
    {
        var t = new GameObject((pontos.Count + 1) + " " + nome).transform;
        t.SetParent(raiz, false);
        if (trecho != null)
            t.SetPositionAndRotation(trecho.TransformPoint(pos), Quaternion.Euler(0f, yaw, 0f));
        trecho = t;
        if (plataforma)
            Bloco("Ponto de controle", -5f, 5f, -5f, 5f, -1f, 0f, chegada);
        var partes = new[]
        {
            Bloco("Portal", -4.7f, -4.4f, -0.15f, 0.15f, 0f, 6f, apagado, false),
            Bloco("Portal", 4.4f, 4.7f, -0.15f, 0.15f, 0f, 6f, apagado, false),
            Bloco("Portal", -4.7f, 4.7f, -0.15f, 0.15f, 6f, 6.3f, apagado, false),
        };
        foreach (Transform p in partes)
            p.gameObject.isStatic = false;
        pontos.Add(new ParkourCourse.Checkpoint { name = nome, point = t, size = new Vector3(10f, 12f, 10f), lights = partes.Select(p => p.GetComponent<Renderer>()).ToArray() });
    }

    static TravelPad Marco(string nome, Transform pai, Vector3 pos, string texto, Transform destino)
    {
        var g = new GameObject(nome);
        g.transform.SetParent(pai, false);
        g.transform.localPosition = pos;
        Cilindro("Disco", g.transform, Vector3.up * 0.06f, Quaternion.identity, new Vector3(1.6f, 0.06f, 1.6f), Mat("Arena-Base"));
        Cilindro("Disco", g.transform, Vector3.up * 0.125f, Quaternion.identity, new Vector3(1.2f, 0.01f, 1.2f), luz);
        var t = g.AddComponent<TravelPad>();
        t.label = texto;
        t.destination = destino;
        return t;
    }

    static Transform Destino(string nome, Transform pai, Vector3 local)
    {
        var d = new GameObject(nome).transform;
        d.SetParent(pai, false);
        d.localPosition = local;
        return d;
    }

    public static void Montar()
    {
        AssetDatabase.Refresh();
        var cena = EditorSceneManager.OpenScene("Assets/Scenes/prototype.unity");
        foreach (string antigo in new[] { Nome, "Marco do circuito" })
            if (GameObject.Find(antigo) is GameObject g)
                Object.DestroyImmediate(g);
        Physics.SyncTransforms();
        malhas.Clear(); pontos.Clear(); trecho = null;
        // Recria as malhas dentro do mesmo arquivo, para o identificador dele não mudar
        var guarda = AssetDatabase.LoadMainAssetAtPath(Malhas);
        if (guarda == null)
            AssetDatabase.CreateAsset(new Mesh { name = "Circuito-Blocos" }, Malhas);
        else
            foreach (Object velha in AssetDatabase.LoadAllAssetsAtPath(Malhas).Where(o => o != guarda))
                Object.DestroyImmediate(velha, true);

        piso      = Quadriculado("Circuito-Piso", new Color(0.78f, 0.80f, 0.86f));
        parede    = Quadriculado("Circuito-Parede", new Color(0.30f, 0.66f, 0.74f));
        obstaculo = Quadriculado("Circuito-Obstaculo", new Color(1f, 0.62f, 0.26f));
        chegada   = Quadriculado("Circuito-Ponto", new Color(0.56f, 0.86f, 0.50f));
        apoio = Mat("Percurso-Apoio"); metal = Mat("Percurso-Barra"); luz = Mat("Percurso-Marco"); apagado = Mat("Arena-Base"); placa = Mat("Percurso-Placa");
        tronco = Mat("Vine/Vine_Trunk"); casca = Mat("Vine/Vine_Bark"); folha = Mat("Vine/Vine_Leaf");
        fonte = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        raiz = new GameObject(Nome).transform;
        raiz.position = new Vector3(400f, 60f, -100f);

        Trecho("Aquecimento", Vector3.zero, 0f);
        Transform largada = trecho;
        Piso(-3.5f, 3.5f, 5f, 66f);
        Bloco("Mureta", -3.5f, 3.5f, 18f, 18.5f, 0f, 0.8f, obstaculo);
        Bloco("Mureta alta", -3.5f, 3.5f, 30f, 30.7f, 0f, 1.35f, obstaculo);
        Bloco("Viga", -3.5f, 3.5f, 42f, 43f, 1.5f, 5.5f, parede);
        Bloco("Degrau", -3.5f, 3.5f, 55f, 66f, 0f, 1.9f, obstaculo);
        Placa("Shift corre e passa\npor cima sozinho", 0f, 1.6f, 18.2f);
        Placa("Shift + C escorrega", 0f, 3f, 41.9f);
        Placa("Espaço sobe", 0f, 2.1f, 55.2f);

        Trecho("Vãos", new Vector3(0f, 1.9f, 76f), 0f);
        Piso(-2.5f, 2.5f, 11f, 18f);
        Piso(0.5f, 5f, 24.5f, 31f, 0.6f);
        Piso(-4f, -0.5f, 36f, 41f, 1.2f);
        Piso(-1.4f, 1.4f, 44.4f, 47.2f, 1.2f);
        Piso(0.4f, 3.2f, 50.2f, 53f, 1.2f);
        Piso(-2.4f, 0.4f, 56f, 58.8f, 1.2f);
        Piso(-2.5f, 2.5f, 61.8f, 73f, 1.2f);
        Placa("Corra e pule", 0f, 0.2f, 11.2f);
        Placa("Vão largo: Espaço de novo\nno ar, o pulo duplo", 0f, 1.4f, 72f);

        Trecho("De parede em parede", new Vector3(0f, 0f, 90f), 90f);
        Piso(-2.8f, 2.8f, 5f, 14f);
        Bloco("Parede", 2.8f, 3.6f, 14f, 31f, -3f, 9f, parede);
        Bloco("Parede", -3.6f, -2.8f, 29f, 47f, -3f, 9f, parede);
        Bloco("Parede", 2.8f, 3.6f, 46f, 62f, -3f, 9f, parede);
        Placa("Pule rente à parede e siga por ela.\nEspaço salta para a outra", 0f, 4.4f, 14f);

        Trecho("Chaminé", new Vector3(0f, 0f, 68f), 90f);
        Piso(-5f, 5f, 5f, 12.5f);
        Bloco("Torre", -5f, 5f, 12.5f, 22.5f, -1f, 11f, parede);
        Bloco("Parede da chaminé", -5f, 5f, 6f, 7.5f, 2.8f, 17f, parede);
        Placa("Entre as paredes, Espaço\nsalta de uma para a outra", 0f, 3.1f, 5.9f);

        Trecho("Mural", new Vector3(0f, 12f, 17.5f), 90f);
        Bloco("Mural", -5f, 10f, 9f, 19f, -4f, 10.15f, parede);
        Apoio(0f, 3.2f, 9f, 2f);
        Apoio(0.4f, 5.2f, 9f, 1.8f);
        Apoio(3.4f, 5.6f, 9f, 1.8f);
        Apoio(6.4f, 5.3f, 9f, 1.8f);
        Bloco("Apoio", 8.4f, 10.35f, 8.65f, 9f, 5.2f, 5.4f, apoio);
        Bloco("Apoio", 10f, 10.35f, 9f, 12f, 5.2f, 5.4f, apoio);
        Bloco("Apoio", 10f, 10.35f, 10.8f, 12.6f, 7.2f, 7.4f, apoio);
        Bloco("Apoio", 10f, 10.35f, 11.6f, 13.6f, 8.8f, 9f, apoio);
        Bloco("Beiral", 10f, 10.35f, 9f, 19f, 9.95f, 10.15f, chegada);
        Piso(-3f, 3f, 5f, 8f);
        Placa("Pendurado, WASD vai de apoio\nem apoio e contorna a quina.\nC solta", -3f, 1f, 8.95f, 1.2f);

        Trecho("Barras", new Vector3(5f, 10.15f, 14f), 180f, false);
        Bloco("Ponto de controle", -5f, 5f, -5f, 5f, 0f, 0.02f, chegada, false);
        // A primeira barra fica a 3 m da borda: mais perto, quem chega embalado passa por baixo antes de subir
        Barra(4.5f, 8f); Barra(4.9f, 12.1f); Barra(4.9f, 16.2f); Barra(5.2f, 20.3f);
        // Quem solta devagar cai logo depois da barra, quem solta embalado voa uns 16 m. Alta assim, o pouso não vira
        // rolamento e sobra pista para o próximo salto
        Piso(-2.5f, 2.5f, 23.8f, 48f, 1.8f);
        Bloco("Mureta", -2.5f, 2.5f, 30f, 30.5f, 1.8f, 2.6f, obstaculo);
        Barra(6.3f, 51.4f); Barra(6.9f, 55.6f); Barra(7.4f, 59.8f);
        Placa("Salte para a barra. W e S balançam,\nEspaço solta no embalo", 0f, 5.2f, 8f);

        Piso(-3f, 3f, 63.2f, 77f, 4f);

        Trecho("Cipós", new Vector3(0f, 4f, 82f), 180f);
        Cipo(0f, 8.5f, 8f, new Vector2(-1f, 0f));
        Cipo(0f, 8.5f, 15.6f, new Vector2(-1f, 1f));
        Cipo(8f, 8.5f, 15.6f, new Vector2(0f, 1f));
        Cipo(16f, 8.5f, 15.6f, new Vector2(0f, 1f));
        Placa("O balanço vai para onde\na câmera olha", 3.4f, 3f, 9f);

        Piso(20.5f, 33f, 12.6f, 18.6f, 1f);
        Piso(43f, 53f, 12.6f, 18.6f, 1f);       // quem solta com tudo cai depois do portal e ainda rola uns 9 m

        Trecho("Ladeira", new Vector3(38f, 1f, 15.6f), 180f);
        Ladeira(5f, 35f, 0f); Ladeira(41f, 66f, -12.6f);
        Viga(18f, 5f, 0f); Viga(28f, 5f, 0f); Viga(53f, 41f, -12.6f);
        float baixo = -12.6f - 25f * Queda;
        Piso(-3.5f, 3.5f, 66f, 95f, baixo);
        Bloco("Mureta funda", -3.5f, 3.5f, 76f, 77.2f, baixo, baixo + 1.1f, obstaculo);
        Bloco("Viga", -3.5f, 3.5f, 86f, 87f, baixo + 1.5f, baixo + 5.5f, parede);
        Placa("Shift + C na descida ganha velocidade.\nEspaço no fim, o salto longo", 0f, 1.2f, 5.2f);

        Trecho("Torre final", new Vector3(0f, baixo - 1f, 110f), 270f);
        Piso(-4f, 4f, 5f, 12f);
        Bloco("Bloco do salto", -4f, 4f, 12f, 20f, -1f, 4.6f, obstaculo);
        Bloco("Parede", 2.8f, 3.6f, 20f, 36f, 2f, 14f, parede);
        Bloco("Parede", -3.6f, -2.8f, 34f, 51f, 2f, 14f, parede);
        Piso(-4f, 4f, 52f, 84f, 5f);
        Bloco("Mureta", -4f, 4f, 75f, 75.5f, 5f, 5.8f, obstaculo);
        Barra(9.5f, 87.4f); Barra(9.9f, 91.4f);
        Cipo(0f, 13.6f, 97.6f, new Vector2(-1f, 0f));
        Piso(-4f, 4f, 103f, 111f, 6f);
        Bloco("Torre", -4f, 4f, 111f, 121f, 5f, 16f, parede);
        foreach (var (x0, x1, y) in new[] { (-2.5f, -0.5f, 3.4f), (0.7f, 2.5f, 3.9f), (-1.9f, -0.1f, 5.4f), (0.9f, 2.7f, 5.8f), (-2.7f, -1.1f, 7.3f), (-0.3f, 1.5f, 7.6f), (-1.1f, 0.9f, 9f) })
            Apoio((x0 + x1) * 0.5f, 6f + y, 111f, x1 - x0);
        Bloco("Beiral", -4f, 4f, 110.65f, 111f, 15.95f, 16.15f, chegada);
        Placa("Segure C parado e solte:\npulo carregado", 0f, 4.8f, 12.1f);
        Placa("Agora tudo junto", 0f, 4.8f, 19.5f, 1.2f);

        Trecho("Chegada", new Vector3(0f, 16.15f, 116f), 270f, false);
        Bloco("Topo", -4f, 4f, -5f, 5f, -0.15f, 0f, chegada);
        pontos[pontos.Count - 1].size = new Vector3(8f, 12f, 10f);
        Transform fim = trecho;

        // Marcos: do início do mapa para a largada, da largada e da chegada de volta
        var jogador = Object.FindFirstObjectByType<PlayerCombat>().transform;
        Transform percurso = GameObject.Find("Marco do percurso").transform;
        Vector3 chao = LugarLivre(jogador.position, percurso.position);
        Transform saida = Destino("Chegada ao circuito", largada, new Vector3(0f, 0.05f, -2f));
        TravelPad ida = Marco("Marco do circuito", null, chao, "Circuito de parkour", saida);
        Transform inicio = Destino("Chegada ao início", ida.transform, Vector3.zero);
        inicio.SetPositionAndRotation(jogador.position, jogador.rotation);
        Marco("Marco de volta do circuito", largada, new Vector3(-3.4f, 0f, -3.4f), "Voltar ao início", inicio);
        Marco("Marco de volta do circuito", fim, new Vector3(-2.4f, 0f, 3.4f), "Voltar ao início", inicio);
        Marco("Marco da largada", fim, new Vector3(2.4f, 0f, 3.4f), "Correr de novo", saida);

        var circuito = raiz.gameObject.AddComponent<ParkourCourse>();
        circuito.checkpoints = pontos.ToArray();
        circuito.lit   = luz;
        circuito.unlit = apagado;
        raiz.gameObject.AddComponent<CourseHUD>();

        Physics.SyncTransforms();
        foreach (Collider c in raiz.GetComponentsInChildren<Collider>())
            foreach (Collider outro in Physics.OverlapBox(c.bounds.center, c.bounds.extents))
                if (!outro.transform.IsChildOf(raiz))
                    Debug.LogWarning($"MEDIR {c.name} encosta em {outro.name}");
        foreach (ParkourCourse.Checkpoint p in pontos)
            Debug.Log($"MEDIR {p.point.name} em {p.point.position - raiz.position} rumo {p.point.eulerAngles.y:F0}");
        Debug.Log($"MEDIR marco em {chao}, {malhas.Count} malhas, {raiz.GetComponentsInChildren<Transform>().Length} objetos");
        EditorSceneManager.MarkSceneDirty(cena);
        EditorSceneManager.SaveScene(cena);
        AssetDatabase.SaveAssets();
    }

    const float Queda = 0.325f;     // metros de descida por metro

    // Rampa com a superfície passando por (z0, y) e descendo até z1
    static void Ladeira(float z0, float z1, float y)
    {
        float angulo = Mathf.Atan(Queda), meio = (z0 + z1) * 0.5f, comprido = (z1 - z0) / Mathf.Cos(angulo);
        Vector3 topo = new Vector3(0f, y - (meio - z0) * Queda, meio);
        Vector3 normal = new Vector3(0f, Mathf.Cos(angulo), Mathf.Sin(angulo));
        Bloco("Ladeira", topo - normal * 0.5f, new Vector3(7f, 1f, comprido), piso, angulo * Mathf.Rad2Deg);
    }

    // Viga atravessada na ladeira que começa em (inicio, y), com vão para passar escorregando
    static void Viga(float z, float inicio, float y)
    {
        float chao = y - (z - inicio) * Queda;
        Bloco("Viga", -3.5f, 3.5f, z, z + 1f, chao + 2f, chao + 5f, parede);
    }

    static Vector3 LugarLivre(Vector3 jogador, Vector3 marco)
    {
        Physics.SyncTransforms();
        for (float passo = 3f; passo < 12f; passo += 1f)
            foreach (Vector3 lado in new[] { Vector3.right, Vector3.left, Vector3.forward, Vector3.back })
                if (Physics.Raycast(marco + lado * passo + Vector3.up * 6f, Vector3.down, out RaycastHit h, 20f) && h.normal.y > 0.98f
                    && Mathf.Abs(h.point.y - marco.y) < 0.5f && (h.point - jogador).magnitude > 4f
                    && !Physics.CheckCapsule(h.point + Vector3.up * 1.3f, h.point + Vector3.up * 2.4f, 1.1f))
                    return h.point;
        return marco + Vector3.right * 3f;
    }

    // Fotos do circuito inteiro e de cada trecho, em Logs/Capturas/circuito
    public static void Fotos()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/prototype.unity");
        System.IO.Directory.CreateDirectory("Logs/Capturas/circuito");
        var circuito = Object.FindFirstObjectByType<ParkourCourse>();
        var cam = new GameObject("Foto").AddComponent<Camera>();
        cam.farClipPlane = 1000f; cam.fieldOfView = 60f;
        var alvo = new RenderTexture(1100, 720, 24) { antiAliasing = 4 };
        cam.targetTexture = alvo;
        void Tirar(string nome)
        {
            cam.Render();
            RenderTexture.active = alvo;
            var t = new Texture2D(alvo.width, alvo.height, TextureFormat.RGB24, false);
            t.ReadPixels(new Rect(0, 0, alvo.width, alvo.height), 0, 0);
            System.IO.File.WriteAllBytes($"Logs/Capturas/circuito/{nome}.png", t.EncodeToPNG());
        }
        Transform r = circuito.transform;
        cam.transform.position = r.position + new Vector3(-75f, 110f, -70f);
        cam.transform.LookAt(r.position + new Vector3(40f, 5f, 70f));
        Tirar("geral");      // a primeira foto sai antes de os materiais carregarem
        Tirar("geral");
        for (int i = 0; i < circuito.checkpoints.Length; i++)
        {
            Transform p = circuito.checkpoints[i].point;
            cam.transform.position = p.TransformPoint(new Vector3(-7f, 8f, -13f));
            cam.transform.LookAt(p.TransformPoint(new Vector3(0f, 2f, 16f)));
            Tirar($"trecho{i + 1}");
        }
        Debug.Log("MEDIR fotos prontas");
    }
}
