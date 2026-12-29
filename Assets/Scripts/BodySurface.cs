using System.Collections.Generic;
using UnityEngine;

// A pele do personagem para quem precisa encostar nela sem atravessar (o cachecol). Uma amostra da malha a cada
// poucos centímetros, com normal e pesos de osso, acompanha a pose de cada frame: o que se testa é o corpo que
// aparece na tela, com ombro, trapézio e queixo no lugar, e não uma cápsula parecida com ele.
public class BodySurface
{
    public struct Skin
    {
        public int a, b, c, d;
        public float wa, wb, wc, wd;
    }

    private const float Spacing = 0.055f;   // distância (m) entre amostras
    private const float Blur = 0.045f;      // alcance (m) da média que une as amostras numa superfície lisa

    private readonly Transform[] bones;
    private readonly Matrix4x4[] binds, matrices;
    private readonly Vector3[] bindVertices;
    private readonly BoneWeight[] bindWeights;
    private readonly int[] bindTriangles;
    private readonly bool[] used;

    private Vector3[] restPoint, restNormal;
    private Skin[] skins;
    private int[] part;                     // 0 tronco e ombros, 1 pescoço e cabeça, 2 braços
    private Vector3[] point, normal;

    public int Count => point.Length;

    public BodySurface(SkinnedMeshRenderer body)
    {
        Mesh mesh     = body.sharedMesh;
        bones         = body.bones;
        binds         = mesh.bindposes;
        matrices      = new Matrix4x4[bones.Length];
        used          = new bool[bones.Length];
        bindVertices  = mesh.vertices;
        bindWeights   = mesh.boneWeights;
        bindTriangles = mesh.triangles;
        Sample(mesh.normals);
        UpdatePose();
    }

    public Vector3 BindPosition(Transform bone)
    {
        int i = System.Array.IndexOf(bones, bone);
        return i < 0 ? Vector3.zero : binds[i].inverse.GetColumn(3);
    }

    // ---- Amostras ----

    private void Sample(Vector3[] normals)
    {
        // Dedos e pés ficam de fora: multiplicariam as amostras sem segurar o tecido
        var skip = new bool[bones.Length];
        for (int i = 0; i < bones.Length; i++)
        {
            string n = bones[i] != null ? bones[i].name : "";
            skip[i]  = n.Contains("Finger") || n.Contains("Foot") || n.Contains("Toe");
        }
        var cells = new Dictionary<Vector3Int, int>();
        var normalSum = new Dictionary<Vector3Int, Vector3>();
        for (int i = 0; i < bindVertices.Length; i++)
        {
            if (skip[bindWeights[i].boneIndex0])
                continue;
            Vector3 v = bindVertices[i] / Spacing;
            Vector3 n = normals[i];
            // O lado da pele entra na célula: braço e tronco encostados não viram uma amostra só
            var cell = new Vector3Int(Mathf.RoundToInt(v.x + n.x * 0.2f), Mathf.RoundToInt(v.y + n.y * 0.2f), Mathf.RoundToInt(v.z + n.z * 0.2f));
            if (!cells.TryGetValue(cell, out int kept) || (v - cell).sqrMagnitude < (bindVertices[kept] / Spacing - cell).sqrMagnitude)
                cells[cell] = i;
            normalSum.TryGetValue(cell, out Vector3 sum);
            normalSum[cell] = sum + n;
        }

        var picked = new List<int>(cells.Count);
        var pickedNormals = new List<Vector3>(cells.Count);
        foreach (KeyValuePair<Vector3Int, int> cell in cells)
        {
            Vector3 n = normalSum[cell.Key];
            picked.Add(cell.Value);
            pickedNormals.Add(n.sqrMagnitude > 0.04f ? n.normalized : normals[cell.Value]);
        }

        // As juntas do manequim têm peças por dentro das outras: o que tem pele logo por fora não conta
        var points = new List<Vector3>();
        var directions = new List<Vector3>();
        var weights = new List<Skin>();
        for (int i = 0; i < picked.Count; i++)
        {
            Vector3 p = bindVertices[picked[i]], n = pickedNormals[i];
            bool hidden = false;
            for (int k = 0; k < picked.Count && !hidden; k++)
            {
                Vector3 to = bindVertices[picked[k]] - p;
                float out_ = Vector3.Dot(to, n);
                hidden = out_ > 0.012f && out_ < 0.09f && (to - n * out_).sqrMagnitude < 0.032f * 0.032f && Vector3.Dot(pickedNormals[k], n) > 0.4f;
            }
            if (hidden)
                continue;
            points.Add(p);
            directions.Add(n);
            weights.Add(Make(bindWeights[picked[i]]));
        }
        restPoint  = points.ToArray();
        restNormal = directions.ToArray();
        skins      = weights.ToArray();
        part       = new int[skins.Length];
        for (int i = 0; i < part.Length; i++)
        {
            string n = bones[skins[i].a].name;
            part[i]  = n.Contains("Neck") || n.Contains("Head") ? 1 : n.Contains("arm") || n.Contains("Arm") || n.Contains("Hand") ? 2 : 0;
        }
        point      = new Vector3[restPoint.Length];
        normal     = new Vector3[restPoint.Length];
        foreach (Skin s in skins)
            Use(s);
    }

    private static Skin Make(BoneWeight w) => new Skin
    {
        a = w.boneIndex0, b = w.boneIndex1, c = w.boneIndex2, d = w.boneIndex3,
        wa = w.weight0, wb = w.weight1, wc = w.weight2, wd = w.weight3,
    };

    // Os ossos de 's' passam a ser atualizados todo frame
    public void Use(Skin s) => used[s.a] = used[s.b] = used[s.c] = used[s.d] = true;

    // ---- Pose ----

    public void UpdatePose()
    {
        for (int i = 0; i < bones.Length; i++)
            if (used[i] && bones[i] != null)
                matrices[i] = bones[i].localToWorldMatrix * binds[i];
        for (int i = 0; i < point.Length; i++)
        {
            point[i]  = ToWorld(restPoint[i], skins[i]);
            normal[i] = DirectionToWorld(restNormal[i], skins[i]);
        }
    }

    public Vector3 ToWorld(Vector3 p, Skin s)
    {
        Vector3 sum = matrices[s.a].MultiplyPoint3x4(p) * s.wa;
        if (s.wb > 0f) sum += matrices[s.b].MultiplyPoint3x4(p) * s.wb;
        if (s.wc > 0f) sum += matrices[s.c].MultiplyPoint3x4(p) * s.wc;
        if (s.wd > 0f) sum += matrices[s.d].MultiplyPoint3x4(p) * s.wd;
        return sum;
    }

    private Vector3 DirectionToWorld(Vector3 n, Skin s)
    {
        Vector3 sum = matrices[s.a].MultiplyVector(n) * s.wa;
        if (s.wb > 0f) sum += matrices[s.b].MultiplyVector(n) * s.wb;
        if (s.wc > 0f) sum += matrices[s.c].MultiplyVector(n) * s.wc;
        if (s.wd > 0f) sum += matrices[s.d].MultiplyVector(n) * s.wd;
        return sum.normalized;
    }

    // ---- Encosto ----

    // Amostras a até 'radius' de p na pose atual. Devolve quantas
    public int Gather(Vector3 p, float radius, int[] into)
    {
        int count = 0;
        float r2 = radius * radius;
        for (int i = 0; i < point.Length; i++)
        {
            float dx = point[i].x - p.x, dy = point[i].y - p.y, dz = point[i].z - p.z;
            if (dx * dx + dy * dy + dz * dz < r2)
                into[count++] = i;
        }
        return count;
    }

    // Das amostras já juntadas, as que ficam perto de p, guardadas para vários testes seguidos. Se não couberem em
    // 'limit', valem as de mais perto
    public int Near(Vector3 p, float radius, int[] gathered, int gatheredCount, int[] into, int from, int limit)
    {
        while (true)
        {
            int count = 0;
            bool fits = true;
            float r2 = radius * radius;
            for (int k = 0; k < gatheredCount && fits; k++)
            {
                int i = gathered[k];
                float dx = point[i].x - p.x, dy = point[i].y - p.y, dz = point[i].z - p.z;
                if (dx * dx + dy * dy + dz * dz >= r2)
                    continue;
                fits = count < limit;
                if (fits)
                    into[from + count++] = i;
            }
            if (fits)
                return count;
            radius *= 0.85f;
        }
    }

    // Empurra p para fora da pele, deixando 'margin' de folga. Devolve se empurrou mais do que 2 mm.
    // Uma parte do corpo de cada vez: com o ombro encostado no pescoço, a média das duas peles cairia dentro do ombro
    public bool Push(ref Vector3 p, float margin, int[] list, int from, int count)
    {
        bool pushed = Push(ref p, margin, list, from, count, 2);
        pushed |= Push(ref p, margin, list, from, count, 1);
        return Push(ref p, margin, list, from, count, 0) || pushed;
    }

    private bool Push(ref Vector3 p, float margin, int[] list, int from, int count, int which)
    {
        float x = p.x, y = p.y, z = p.z, nearest = 0.17f * 0.17f;
        bool any = false;
        for (int k = from; k < from + count; k++)
        {
            int i = list[k];
            if (part[i] != which)
                continue;
            float dx = point[i].x - x, dy = point[i].y - y, dz = point[i].z - z, d = dx * dx + dy * dy + dz * dz;
            if (d >= nearest)
                continue;
            nearest = d;
            any     = true;
        }
        if (!any)
            return false;
        // Média com peso pela distância a partir da mais próxima: longe da pele a conta continua bem definida
        const float Reach = 5f * Blur * Blur;
        float total = 0f, cx = 0f, cy = 0f, cz = 0f, nx = 0f, ny = 0f, nz = 0f;
        for (int k = from; k < from + count; k++)
        {
            int i = list[k];
            if (part[i] != which)
                continue;
            float dx = point[i].x - x, dy = point[i].y - y, dz = point[i].z - z, d = dx * dx + dy * dy + dz * dz - nearest;
            if (d >= Reach)
                continue;
            float w = 1f - d / Reach;
            w *= w;
            w *= w;
            total += w;
            cx += dx * w; cy += dy * w; cz += dz * w;
            nx += normal[i].x * w; ny += normal[i].y * w; nz += normal[i].z * w;
        }
        float length = Mathf.Sqrt(nx * nx + ny * ny + nz * nz);
        if (length < 1e-3f)
            return false;
        float gap = -(cx * nx + cy * ny + cz * nz) / (total * length);
        if (gap >= margin)
            return false;
        float push = (margin - gap) / length;
        p = new Vector3(x + nx * push, y + ny * push, z + nz * push);
        return margin - gap > 0.002f;
    }

    // ---- Medida em repouso ----

    // Distância do eixo até a pele numa direção, em pose neutra, vista de fora; skin: os pesos da pele naquele ponto.
    // ignore: osso que não conta (a cabeça, para quem passa por baixo do queixo)
    public bool Measure(Vector3 axis, Vector3 direction, float reach, List<int> triangles, out float radius, out Skin skin)
    {
        radius = 0f;
        skin   = default;
        Vector3 origin = axis + direction * reach, ray = -direction;
        float best = reach;
        for (int k = 0; k < triangles.Count; k++)
        {
            int t = triangles[k];
            Vector3 a = bindVertices[bindTriangles[t]], e1 = bindVertices[bindTriangles[t + 1]] - a, e2 = bindVertices[bindTriangles[t + 2]] - a;
            Vector3 h = Vector3.Cross(ray, e2);
            float det = Vector3.Dot(e1, h);
            if (Mathf.Abs(det) < 1e-9f)
                continue;
            Vector3 s = origin - a;
            float u = Vector3.Dot(s, h) / det;
            if (u < 0f || u > 1f)
                continue;
            Vector3 q = Vector3.Cross(s, e1);
            float v = Vector3.Dot(ray, q) / det;
            if (v < 0f || u + v > 1f)
                continue;
            float d = Vector3.Dot(e2, q) / det;
            if (d <= 0f || d >= best)
                continue;
            best = d;
            int corner = u > 0.5f ? 1 : v > 0.5f ? 2 : 0;
            skin = Make(bindWeights[bindTriangles[t + corner]]);
        }
        radius = reach - best;
        return best < reach;
    }

    // Triângulos em volta de um ponto (pose neutra), para as medidas; without: osso que não conta
    public List<int> TrianglesNear(Vector3 center, float radius, Transform without)
    {
        int skip = without != null ? System.Array.IndexOf(bones, without) : -1;
        var found = new List<int>();
        for (int t = 0; t < bindTriangles.Length; t += 3)
            if ((bindVertices[bindTriangles[t]] - center).sqrMagnitude < radius * radius && bindWeights[bindTriangles[t]].boneIndex0 != skip)
                found.Add(t);
        return found;
    }

    // Média de pesos de osso, com os quatro maiores
    public static Skin Mix(IReadOnlyList<Skin> list, IReadOnlyList<float> amounts)
    {
        var sum = new Dictionary<int, float>();
        void Add(int bone, float w)
        {
            if (w <= 0f)
                return;
            sum.TryGetValue(bone, out float had);
            sum[bone] = had + w;
        }
        for (int i = 0; i < list.Count; i++)
        {
            Add(list[i].a, list[i].wa * amounts[i]);
            Add(list[i].b, list[i].wb * amounts[i]);
            Add(list[i].c, list[i].wc * amounts[i]);
            Add(list[i].d, list[i].wd * amounts[i]);
        }
        var order = new List<KeyValuePair<int, float>>(sum);
        order.Sort((x, y) => y.Value.CompareTo(x.Value));
        while (order.Count < 4)
            order.Add(new KeyValuePair<int, float>(order.Count > 0 ? order[0].Key : 0, 0f));
        float total = order[0].Value + order[1].Value + order[2].Value + order[3].Value;
        return new Skin
        {
            a = order[0].Key, b = order[1].Key, c = order[2].Key, d = order[3].Key,
            wa = order[0].Value / total, wb = order[1].Value / total, wc = order[2].Value / total, wd = order[3].Value / total,
        };
    }
}
