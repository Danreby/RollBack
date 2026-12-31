using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using static LinhaDoCircuito;

// Monta o circuito de parkour na cena, em volta da linha de LinhaDoCircuito. Pode rodar de novo: apaga o circuito anterior e
// refaz. As medidas são (s, x, y): metros pela linha, para a direita dela e acima do chão dela.
public static class MontarCircuito
{
    const string Nome = "Circuito de parkour", Malhas = "Assets/Materials/Circuito-Blocos.asset";
    const float Ladrilho = 4f;      // metros por repetição da textura
    const float Meia = 4f;          // meia largura do piso

    static Transform raiz, trecho;
    static Material[] paredes;
    static Material piso, borda, parede, viga, obstaculo, chegada, apoio, metal, luz, apagado, placa, tronco, casca, folha;
    static Font fonte;
    static int malhas;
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

    // Uma peça que acompanha a linha de s0 a s1, com a seção de x0 a x1 e de y0 a y1: piso, parede, mureta, viga. É uma malha
    // só, sem emendas em que o pé tropece, dobrando no máximo 2,5 graus por vez. deita: inclina com a curva, como o piso.
    // nivel: em vez de seguir a altura da linha, fica na altura que ela tem naquele s
    static Transform Varrer(string nome, float s0, float s1, float x0, float x1, float y0, float y1, Material m, bool solido = true, bool deita = true, float? nivel = null)
    {
        var aneis = new List<float> { s0 };
        for (float s = s0 + 0.25f; s < s1 - 0.1f; s += 0.25f)
        {
            float ultimo = aneis[aneis.Count - 1];
            if (s - ultimo >= 6f || Mathf.Abs(Rumo(s) - Rumo(ultimo)) > 0.043f || Mathf.Abs(Queda(s) - Queda(ultimo)) > 0.02f || Mathf.Abs(Deita(s) - Deita(ultimo)) > 0.02f)
                aneis.Add(s);
        }
        aneis.Add(s1);

        Vector3 lugar = Ponto((s0 + s1) * 0.5f);
        float altura  = nivel.HasValue ? Ponto(nivel.Value).y : 0f;
        Vector3 Canto(int i, float x, float y)
        {
            float s   = aneis[i];
            Vector3 p = Ponto(s, x, y + (deita ? x * Deita(s) : 0f), i == aneis.Count - 1);
            if (nivel.HasValue)
                p.y = altura + y;
            return p - lugar;
        }
        var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>(); var tri = new List<int>();
        void Triangulo(int a, int b, int c)
        {
            bool virado = Vector3.Dot(Vector3.Cross(v[b] - v[a], v[c] - v[a]), n[a]) < 0f;
            tri.AddRange(virado ? new[] { a, c, b } : new[] { a, b, c });
        }
        // As quatro faces compridas: em cada uma, dois cantos da seção e para onde ela olha
        foreach (var (xa, ya, xb, yb, lado) in new[] { (x0, y1, x1, y1, Vector2.up), (x0, y0, x1, y0, Vector2.down), (x0, y0, x0, y1, Vector2.left), (x1, y0, x1, y1, Vector2.right) })
        {
            int inicio = v.Count;
            for (int i = 0; i < aneis.Count; i++)
            {
                Vector3 pa = Canto(i, xa, ya), pb = Canto(i, xb, yb);
                Vector3 adiante = Canto(Mathf.Min(i + 1, aneis.Count - 1), xa, ya) - Canto(Mathf.Max(i - 1, 0), xa, ya);
                Vector3 normal  = Vector3.Cross(adiante, pb - pa).normalized;
                if (Vector3.Dot(normal, Direita(aneis[i]) * lado.x + Vector3.up * lado.y) < 0f)
                    normal = -normal;
                v.Add(pa); v.Add(pb); n.Add(normal); n.Add(normal);
                uv.Add(new Vector2(0f, aneis[i]) / Ladrilho); uv.Add(new Vector2((pb - pa).magnitude, aneis[i]) / Ladrilho);
            }
            for (int i = inicio; i + 3 < v.Count; i += 2)
            {
                Triangulo(i, i + 2, i + 3);
                Triangulo(i, i + 3, i + 1);
            }
        }
        foreach (int i in new[] { 0, aneis.Count - 1 })
        {
            int k = v.Count;
            Vector3 normal = Frente(aneis[i]) * (i == 0 ? -1f : 1f);
            foreach (var (x, y) in new[] { (x0, y0), (x0, y1), (x1, y1), (x1, y0) })
            {
                v.Add(Canto(i, x, y)); n.Add(normal); uv.Add(new Vector2(x - x0, y - y0) / Ladrilho);
            }
            Triangulo(k, k + 1, k + 2);
            Triangulo(k, k + 2, k + 3);
        }
        return Peca(nome, lugar, v, n, uv, tri, m, solido);
    }

    static Transform Peca(string nome, Vector3 lugar, List<Vector3> v, List<Vector3> n, List<Vector2> uv, List<int> tri, Material m, bool solido)
    {
        var malha = new Mesh { name = $"{nome} {++malhas}" };
        malha.SetVertices(v); malha.SetNormals(n); malha.SetUVs(0, uv); malha.SetTriangles(tri, 0);
        malha.RecalculateTangents();
        AssetDatabase.AddObjectToAsset(malha, Malhas);
        var g = new GameObject(nome, typeof(MeshFilter), typeof(MeshRenderer));
        g.transform.SetParent(trecho, false);
        g.transform.SetPositionAndRotation(lugar, Quaternion.identity);
        g.GetComponent<MeshFilter>().sharedMesh = malha;
        g.GetComponent<MeshRenderer>().sharedMaterial = m;
        if (solido)
            g.AddComponent<MeshCollider>().sharedMesh = malha;
        g.isStatic = true;
        return g.transform;
    }

    // Piso com as bordas marcadas e, nas curvas, setas no chão mostrando para onde ela vai
    static void Piso(float s0, float s1)
    {
        Varrer("Piso", s0, s1, -Meia, Meia, -1f, 0f, piso);
        Varrer("Borda", s0, s1, -Meia, -Meia + 0.3f, 0f, 0.03f, borda, false);
        Varrer("Borda", s0, s1, Meia - 0.3f, Meia, 0f, 0.03f, borda, false);
        for (float s = s0 + 4f; s < s1 - 4f; s += 8f)
            if (Mathf.Abs(Curvatura(s)) > 0.012f)
                Seta(s, 0f, 0.04f, false);
    }

    // A frente alta de um piso que está acima do chão anterior
    static void Face(float s, float fundo) => Varrer("Muro", s, s + 1f, -Meia, Meia, -fundo, -1f, obstaculo);

    // lado: 1 à direita da linha, -1 à esquerda. A face de correr fica a 'x' metros da linha
    static void Parede(float s0, float s1, int lado, float x = 2.8f, float y0 = -4f, float y1 = 8f)
    {
        Varrer("Parede", s0, s1, lado > 0 ? x : -x - 0.8f, lado > 0 ? x + 0.8f : -x, y0, y1, parede, true, false);
        for (float s = s0 + 4f; s < s1 - 3f; s += 6f)
            Seta(s, lado * (x - 0.03f), 2.2f, true);
    }

    static void Mureta(float s, float altura) => Varrer("Mureta", s, s + (altura > 1f ? 0.7f : 0.5f), -Meia, Meia, 0f, altura, obstaculo);
    // O vão de baixo só passa escorregando
    static void Viga(float s)
    {
        Varrer("Viga", s, s + 1f, -Meia, Meia, 1.65f, 4.6f, viga);
        Varrer("Borda da viga", s - 0.03f, s, -Meia, Meia, 1.65f, 1.85f, luz, false);      // acesa: é por ali que se passa
    }

    // Apoio de mão na parede que começa em s; o topo fica em y, contado da altura da linha em 'nivel'
    static void Apoio(float x0, float x1, float y, float s, float nivel) => Varrer("Apoio", s - 0.35f, s, x0, x1, y - 0.2f, y, apoio, true, false, nivel);

    static void Seta(float s, float x, float y, bool naParede)
    {
        const float meia = 0.9f, avanco = 0.9f, grossa = 0.55f;
        Vector3 lugar = Ponto(s, x, y);
        Vector3 normal = naParede ? Direita(s) * -Mathf.Sign(x) : Vector3.up;
        var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>(); var tri = new List<int>();
        foreach (float lado in new[] { -1f, 1f })
        {
            int k = v.Count;
            foreach (var (a, b) in new[] { (0f, 1f), (grossa, 1f), (avanco + grossa, 0f), (avanco, 0f) })
            {
                float fora = lado * b * meia, aqui = s + a;
                v.Add((naParede ? Ponto(aqui, x, y + fora * 0.8f) : Ponto(aqui, x + fora, y + (x + fora) * Deita(aqui))) - lugar);
                n.Add(normal); uv.Add(new Vector2(a, b));
            }
            bool virado = Vector3.Dot(Vector3.Cross(v[k + 1] - v[k], v[k + 2] - v[k]), normal) < 0f;
            tri.AddRange(virado ? new[] { k, k + 2, k + 1, k, k + 3, k + 2 } : new[] { k, k + 1, k + 2, k, k + 2, k + 3 });
        }
        Peca("Seta", lugar, v, n, uv, tri, luz, false);
    }

    static void Placa(string texto, float s, float y, float x = 0f, float escala = 1.7f)
    {
        var g = new GameObject("Placa");
        g.transform.SetParent(trecho, false);
        g.transform.SetPositionAndRotation(Ponto(s, x, y), Giro(s));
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

    static void Barra(float s, float y)
    {
        var b = new GameObject("Barra");
        b.transform.SetParent(trecho, false);
        b.transform.SetPositionAndRotation(Ponto(s, 0f, y), Giro(s));
        b.AddComponent<SwingBar>().length = 3f;
        Cilindro("Tubo", b.transform, Vector3.zero, Quaternion.Euler(0f, 0f, 90f), new Vector3(0.09f, 1.7f, 0.09f), metal);
        foreach (float x in new[] { -1.7f, 1.7f })
            Varrer("Poste", s - 0.1f, s + 0.1f, x - 0.1f, x + 0.1f, y - 9f, y + 0.15f, parede, false, false);     // sem colisão: daria para correr nele como parede
    }

    // lado: para onde fica o tronco, visto do cipó (x para a direita, y para a frente)
    static void Cipo(float s, float y, Vector2 lado, float comprimento = 6f)
    {
        var arvore = new GameObject("Árvore do cipó").transform;
        arvore.SetParent(trecho, false);
        arvore.SetPositionAndRotation(Ponto(s, 0f, y), Quaternion.LookRotation(Direita(s) * lado.x + Frente(s) * lado.y));
        const float fundo = 2.7f;
        Cilindro("Tronco", arvore, new Vector3(0f, -7f, fundo), Quaternion.Euler(0f, s * 31f, 0f), new Vector3(0.7f, 7.6f, 0.7f), tronco, PrimitiveType.Cylinder, true);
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

    // Começa um trecho: o portal com o ponto de controle, a 'onde' metros do começo dele
    static float Comecar(string nome, float onde = 5f) => Portal(nome, Ache(nome).inicio + onde, Ache(nome).inicio);

    static float Portal(string nome, float s, float inicio)
    {
        // Uma cor de parede para cada parte do percurso: dá para saber de longe onde se está
        parede = paredes[pontos.Count < 3 ? 0 : pontos.Count < 6 ? 1 : pontos.Count < 8 ? 2 : 3];
        trecho = new GameObject((pontos.Count + 1) + " " + nome).transform;
        trecho.SetParent(raiz, false);
        trecho.SetPositionAndRotation(Ponto(s), Giro(s));
        Varrer("Ponto de controle", s - 2f, s + 2f, -Meia + 0.3f, Meia - 0.3f, 0f, 0.02f, chegada, false);
        var partes = new[]
        {
            Varrer("Portal", s - 0.15f, s + 0.15f, -Meia - 0.3f, -Meia, -1f, 6f, apagado, false, false),
            Varrer("Portal", s - 0.15f, s + 0.15f, Meia, Meia + 0.3f, -1f, 6f, apagado, false, false),
            Varrer("Portal", s - 0.15f, s + 0.15f, -Meia - 0.3f, Meia + 0.3f, 6f, 6.35f, apagado, false, false),
        };
        foreach (Transform p in partes)
            p.gameObject.isStatic = false;
        pontos.Add(new ParkourCourse.Checkpoint { name = nome, point = trecho, size = new Vector3(14f, 14f, 10f), lights = partes.Select(p => p.GetComponent<Renderer>()).ToArray() });
        return inicio;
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
        malhas = 0; pontos.Clear(); trecho = null;
        // Recria as malhas dentro do mesmo arquivo, para o identificador dele não mudar
        var guarda = AssetDatabase.LoadMainAssetAtPath(Malhas);
        if (guarda == null)
            AssetDatabase.CreateAsset(new Mesh { name = "Circuito-Blocos" }, Malhas);
        else
            foreach (Object velha in AssetDatabase.LoadAllAssetsAtPath(Malhas).Where(o => o != guarda))
                Object.DestroyImmediate(velha, true);

        piso      = Quadriculado("Circuito-Piso", new Color(0.78f, 0.80f, 0.86f));
        paredes   = new[]
        {
            Quadriculado("Circuito-Parede", new Color(0.30f, 0.66f, 0.74f)), Quadriculado("Circuito-Parede-2", new Color(0.38f, 0.50f, 0.95f)),
            Quadriculado("Circuito-Parede-3", new Color(0.36f, 0.72f, 0.46f)), Quadriculado("Circuito-Parede-4", new Color(0.92f, 0.74f, 0.30f)),
        };
        viga      = Quadriculado("Circuito-Viga", new Color(0.72f, 0.42f, 0.90f));
        obstaculo = Quadriculado("Circuito-Obstaculo", new Color(1f, 0.62f, 0.26f));
        chegada   = Quadriculado("Circuito-Ponto", new Color(0.56f, 0.86f, 0.50f));
        borda     = Quadriculado("Circuito-Borda", new Color(1f, 0.36f, 0.42f));
        apoio = Mat("Percurso-Apoio"); metal = Mat("Percurso-Barra"); luz = Mat("Percurso-Marco"); apagado = Mat("Arena-Base"); placa = Mat("Percurso-Placa");
        tronco = Mat("Vine/Vine_Trunk"); casca = Mat("Vine/Vine_Bark"); folha = Mat("Vine/Vine_Leaf");
        fonte = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        raiz = new GameObject(Nome).transform;
        raiz.position = Origem;

        // A regra de ritmo: um movimento a cada 20 a 30 m, nunca o mesmo duas vezes seguidas. Embalado são 2 s, menos do que
        // os 2,2 s em que o embalo se segura. Os vãos têm 6,5 m: quem chega sem embalo pula 9,5 m, e quem chega com tudo
        // tem pista livre até onde o salto dele acaba (uns 15 m).
        float o = Comecar("Largada");
        Transform largada = trecho;
        Piso(o, Ache("Ondas").inicio + 37f);
        Viga(o + 40f); Mureta(o + 74f, 0.8f); Viga(o + 100f); Mureta(o + 126f, 0.8f);
        Placa("Ladeira abaixo o embalo cresce.\nC escorrega por baixo da viga", o + 39.8f, 4.9f);
        Placa("Shift passa por cima sozinho", o + 73.8f, 1.6f, -7.5f);

        o = Comecar("Ondas");
        for (int i = 0; i < 4; i++)
        {
            float vao = o + 40f * (i + 1);
            // Alternadas: a segunda mureta seguida renderia só 40% do embalo. E da viga sai o salto longo
            if (i % 2 == 0)
                Mureta(vao - 18f, 1.2f);
            else
                Viga(vao - 18f);
            if (i < 3)
                Piso(vao + 3.5f, vao + 37f);
            // Quem erra o vão cai num fosso raso e sai dele correndo parede acima ou com o pulo carregado
            Varrer("Fosso", vao - 3f, vao + 3.5f, -5f, 5f, -5.6f, -4.6f, piso, true, false, vao + 3.5f);
            Face(vao + 3.5f, 5.6f);
        }
        Placa("Escorregue e pule da beirada:\no salto longo", o + 74f, 1.6f, -6.5f);
        Placa("No fosso: segure C parado e solte", o + 43.3f, -2.6f, 0f, 1.1f);

        o = Comecar("Paredões", 9f);
        Piso(o + 3.5f, o + 24f);
        // Perto uma da outra: caindo a mais de 9 m/s a mão não pega mais a parede seguinte
        Parede(o + 22f, o + 53f, 1, 2.3f); Parede(o + 45f, o + 81f, -1, 2.3f); Parede(o + 73f, o + 105f, 1, 2.3f);
        Piso(o + 107f, Ache("Muros").inicio + 14f);
        Mureta(o + 128f, 0.8f);
        Placa("Pule rente à parede e siga a curva.\nEspaço salta para a outra", o + 23f, 2.4f, -2.6f, 1.2f);
        // Por baixo, a volta mais lenta: uma chaminé até a plataforma seguinte
        float base1 = o + 107f;
        Varrer("Fundo", o + 20f, base1, -6.5f, 6.5f, -9f, -8f, piso, true, false, base1);
        Face(base1, 9f);
        Varrer("Parede da chaminé", o + 101.2f, o + 102f, -6f, 2.2f, -5.2f, -1f, parede, true, false, base1);
        Placa("Entre as paredes, Espaço\nsalta de uma para a outra", o + 101f, -10.4f + 6f, -1.8f, 1.1f);

        o = Comecar("Muros");
        Piso(o + 14f, o + 76f); Face(o + 14f, 5.4f);
        Viga(o + 32f); Mureta(o + 54f, 1.2f);
        Parede(o + 38f, o + 62f, -1, Meia, -1f, 7f);        // por fora, por cima da mureta
        Piso(o + 76f, o + 101f); Face(o + 76f, 5.4f);
        Viga(o + 90f);
        Piso(o + 104f, Ache("Barras").inicio + 14f);
        Placa("Pule contra o muro\ne segure W", o + 13.9f, 1.4f, 0f, 1.3f);
        Placa("Caia correndo: vira rolamento", o + 100.8f, 2.6f);

        o = Comecar("Barras");
        Barra(o + 17f, 4.5f); Barra(o + 21.2f, 4.9f); Barra(o + 25.4f, 4.9f); Barra(o + 29.6f, 5.2f);
        Piso(o + 33f, o + 62f);
        Mureta(o + 53f, 0.8f);
        Barra(o + 65.4f, 4.5f); Barra(o + 69.6f, 5.1f); Barra(o + 73.8f, 5.6f);
        float mural = o + 77.2f;
        Piso(mural, Ache("Grande curva").inicio + 70f);
        Mureta(o + 104f, 1.2f);
        Placa("Salte para a barra.\nEspaço solta no alto do balanço", o + 13.8f, 1.6f, -2.4f, 1.2f);
        // Por baixo das barras, o mural de apoios leva de volta
        Varrer("Fundo", o + 14f, mural, -6.5f, 6.5f, -7f, -6f, piso, true, false, o);
        Face(mural, 11f);
        foreach (var (x0, x1, y) in new[] { (-2.5f, -0.5f, 3.4f), (0.7f, 2.5f, 3.9f), (-1.9f, -0.1f, 5.4f), (0.9f, 2.7f, 5.8f), (-2.7f, -1.1f, 7.3f), (-0.3f, 1.5f, 7.6f), (-1.1f, 0.9f, 9f) })
            Apoio(x0, x1, y - 6f, mural, o);
        Varrer("Beiral", mural - 0.35f, mural, -Meia, Meia, -0.2f, 0f, chegada, true, false, mural);

        o = Comecar("Grande curva");
        Viga(o + 22f); Mureta(o + 48f, 1.2f);
        Piso(o + 76f, Ache("Cipós").inicio + 12f);
        Parede(o + 84f, o + 118f, 1, Meia, -1f, 7f);        // por fora, a linha de quem prefere a parede
        Mureta(o + 102f, 0.8f); Viga(o + 126f); Mureta(o + 148f, 1.2f);
        Placa("Por dentro, a mureta.\nPor fora, a parede", o + 83f, 3.4f);

        o = Comecar("Cipós");
        Cipo(o + 15f, 8.5f, new Vector2(-1f, 0f)); Cipo(o + 22.6f, 8.5f, new Vector2(-1f, 0f));
        Cipo(o + 30.2f, 8.5f, new Vector2(-1f, 0f)); Cipo(o + 37.8f, 8.5f, new Vector2(-1f, 0f));
        Piso(o + 42.5f, Ache("Ladeira").inicio + 156f);
        Mureta(o + 77f, 0.8f);                              // longe do pouso: quem solta o último cipó embalado voa até uns 60 m
        Placa("O balanço vai para onde\na câmera olha", o + 11.8f, 1.6f, 2.6f, 1.2f);

        o = Comecar("Ladeira");
        Viga(o + 22f); Viga(o + 68f); Viga(o + 112f); Mureta(o + 144f, 0.8f);
        Piso(o + 164f, Ache("Caracol").inicio + 32f);
        Mureta(o + 196f, 1.2f);
        Placa("Segure C e desça escorregando", o + 21.8f, 4.9f);

        o = Comecar("Caracol");
        Viga(o + 16f);
        Parede(o + 28f, o + 104f, -1);                      // por fora: no ar o corpo segue reto e já vai para ela
        Piso(o + 52f, o + 84f); Mureta(o + 66f, 0.8f);
        Piso(o + 100f, Ache("Tudo junto").inicio + 18f);
        Viga(o + 122f); Mureta(o + 146f, 0.8f);
        Placa("Dê a volta pela\nparede de fora", o + 31f, 2.4f, 2f, 1.3f);

        o = Comecar("Tudo junto");
        Parede(o + 16f, o + 47f, 1, 2.3f); Parede(o + 39f, o + 74f, -1, 2.3f);
        Piso(o + 76f, o + 104f); Mureta(o + 91f, 0.8f);
        Barra(o + 107.4f, 4.5f); Barra(o + 111.4f, 4.9f);
        Cipo(o + 117.6f, 8.6f, new Vector2(-1f, 0f));
        Piso(o + 123f, o + 176f);
        Viga(o + 148f);
        Piso(o + 176f, o + 204f); Face(o + 176f, 5.4f);
        Mureta(o + 190f, 0.8f);
        Piso(o + 204f, Comprimento); Face(o + 204f, 5.4f);

        float fimS = o + 214f;
        Portal("Chegada", fimS, o);
        Transform fim = trecho;

        // Marcos: do início do mapa para a largada, da largada e da chegada de volta
        var jogador = Object.FindFirstObjectByType<PlayerCombat>().transform;
        Transform percurso = GameObject.Find("Marco do percurso").transform;
        Vector3 chao = LugarLivre(jogador.position, percurso.position);
        Transform saida = Destino("Chegada ao circuito", largada, new Vector3(0f, 0.05f, -1f));
        TravelPad ida = Marco("Marco do circuito", null, chao, "Circuito de parkour", saida);
        Transform inicio = Destino("Chegada ao início", ida.transform, Vector3.zero);
        inicio.SetPositionAndRotation(jogador.position, jogador.rotation);
        Marco("Marco de volta do circuito", largada, new Vector3(-3f, 0f, -3.6f), "Voltar ao início", inicio);
        Marco("Marco de volta do circuito", fim, new Vector3(-2.4f, 0f, 9f), "Voltar ao início", inicio);
        Marco("Marco da largada", fim, new Vector3(2.4f, 0f, 9f), "Correr de novo", saida);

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
        // A linha pode passar por cima dela mesma, mas com folga
        for (float a = 0f; a < Comprimento; a += 4f)
            for (float b = a + 60f; b < Comprimento; b += 4f)
            {
                Vector3 d = Ponto(a) - Ponto(b);
                if (new Vector2(d.x, d.z).magnitude < 14f && Mathf.Abs(d.y) < 14.3f)     // menos que isso não passa do fallDepth: daria para cortar caminho
                    Debug.LogWarning($"MEDIR a linha se aperta em {a:F0} e {b:F0}: {d.y:F0} m de altura");
            }
        foreach (ParkourCourse.Checkpoint p in pontos)
            Debug.Log($"MEDIR {p.point.name} em {p.point.position - raiz.position} rumo {p.point.eulerAngles.y:F0}");
        Debug.Log($"MEDIR marco em {chao}, {malhas} malhas, {Comprimento:F0} m, {raiz.GetComponentsInChildren<Transform>().Length} objetos");
        EditorSceneManager.MarkSceneDirty(cena);
        EditorSceneManager.SaveScene(cena);
        AssetDatabase.SaveAssets();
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
        cam.transform.position = Origem + new Vector3(20f, 190f, 20f);
        cam.transform.LookAt(Origem + new Vector3(270f, -60f, 300f));
        Tirar("geral");      // a primeira foto sai antes de os materiais carregarem
        Tirar("geral");
        // De trás e de cima de quem corre, a cada 24 m
        for (float s = 4f; s < Comprimento - 10f; s += 24f)
        {
            cam.transform.position = Ponto(Mathf.Max(0f, s - 9f), 0f, 5.5f) - Frente(s) * (s < 9f ? 6f : 0f);
            cam.transform.LookAt(Ponto(Mathf.Min(Comprimento, s + 14f), 0f, 1.5f));
            Tirar($"s{s:0000}");
        }
        Debug.Log("MEDIR fotos prontas");
    }
}
