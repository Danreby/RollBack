using System.Collections.Generic;
using UnityEngine;

// Olhos do parkour: acha paredes, beiradas e obstáculos em volta do personagem com raios.
// Serve qualquer cenário com colisor, sem marcar nada na cena: personagens, gatilhos e objetos soltos
// (com física) não contam.
public class ParkourSensor
{
    public struct Ledge
    {
        public Vector3 edge;     // ponto da borda (canto entre a face e o topo)
        public Vector3 normal;   // para fora da parede, na horizontal
        public bool canStand;    // cabe alguém agachado em cima
        public float depth;      // quanto de topo há para dentro (medido até 2 m)
    }

    public struct Obstacle
    {
        public Vector3 face;
        public Vector3 normal;
        public float distance;   // do personagem à face
        public float height;     // do chão do personagem ao topo
        public float depth;
        public bool canStand;
        public bool open;        // do outro lado há espaço, mais baixo que o topo
        public float farGround;  // altura do chão do outro lado (NaN: não há)
    }

    private const float MaxDepth = 2f;
    private const float MinGrip  = 0.18f;   // topo livre (m) que basta para os dedos: serve prateleira rasa
    private const float LedgeStep = 0.2f;   // distância (m) entre os raios que procuram beiradas

    private readonly Transform owner;
    private readonly LayerMask mask;
    private readonly RaycastHit[] hits = new RaycastHit[12];
    private readonly Collider[] overlaps = new Collider[12];
    private readonly List<Ledge> single = new List<Ledge>(1);

    public ParkourSensor(Transform owner, LayerMask mask)
    {
        this.owner = owner;
        this.mask  = mask;
    }

    private bool IsSolid(Collider col)
    {
        if (col.isTrigger || col.transform.IsChildOf(owner))
            return false;
        Rigidbody body = col.attachedRigidbody;
        return (body == null || body.isKinematic) && col.GetComponentInParent<Health>() == null;
    }

    public bool Cast(Vector3 origin, Vector3 direction, float distance, out RaycastHit best)
    {
        best = default;
        int count = Physics.RaycastNonAlloc(origin, direction, hits, distance, mask, QueryTriggerInteraction.Ignore);
        float nearest = float.MaxValue;
        for (int i = 0; i < count; i++)
        {
            if (hits[i].distance >= nearest || !IsSolid(hits[i].collider))
                continue;
            nearest = hits[i].distance;
            best    = hits[i];
        }
        return nearest < float.MaxValue;
    }

    // Cápsula em pé com os pés em 'feet' cabe ali?
    public bool HasRoom(Vector3 feet, float height, float radius)
    {
        int count = Physics.OverlapCapsuleNonAlloc(feet + Vector3.up * (radius + 0.06f), feet + Vector3.up * Mathf.Max(radius + 0.07f, height - radius),
                                                   radius, overlaps, mask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
            if (IsSolid(overlaps[i]))
                return false;
        return true;
    }

    public float GroundDistance(Vector3 feet, float maxDistance)
    {
        return Cast(feet + Vector3.up * 0.3f, Vector3.down, maxDistance + 0.3f, out RaycastHit hit) ? hit.distance - 0.3f : float.PositiveInfinity;
    }

    private static bool IsWall(Vector3 normal) => Mathf.Abs(normal.y) < 0.25f;

    // Parede numa direção, na altura do peito. tall: também precisa existir nos pés e acima da cabeça.
    public bool FindWall(Vector3 feet, Vector3 direction, float distance, bool tall, out Vector3 point, out Vector3 normal)
    {
        point = normal = Vector3.zero;
        if (!Cast(feet + Vector3.up * 1.25f, direction, distance, out RaycastHit hit) || !IsWall(hit.normal))
            return false;
        point  = hit.point;
        normal = Flat(hit.normal);
        if (!tall)
            return true;
        float reach = hit.distance + 0.35f;
        return Cast(feet + Vector3.up * 0.5f, direction, reach, out _) && Cast(feet + Vector3.up * 2.1f, direction, reach, out _);
    }

    // Beirada à frente cujo topo está entre minHeight e maxHeight acima dos pés
    public bool FindLedge(Vector3 feet, Vector3 direction, float reach, float minHeight, float maxHeight, out Ledge ledge)
    {
        ledge = default;
        single.Clear();
        ScanLedges(feet, direction, reach, minHeight, maxHeight, true, single);
        if (single.Count == 0)
            return false;
        ledge = single[0];
        return true;
    }

    // Todas elas, da mais alta para a mais baixa
    public void FindLedges(Vector3 feet, Vector3 direction, float reach, float minHeight, float maxHeight, List<Ledge> found)
    {
        found.Clear();
        ScanLedges(feet, direction, reach, minHeight, maxHeight, false, found);
    }

    private void ScanLedges(Vector3 feet, Vector3 direction, float reach, float minHeight, float maxHeight, bool first, List<Ledge> found)
    {
        // De cima para baixo: há beirada onde algo passa a sobressair do que está acima dele. Assim duas
        // prateleiras na mesma parede contam separado, e a parede atrás delas não esconde nenhuma
        float above = float.PositiveInfinity;
        for (float h = maxHeight; h > minHeight - LedgeStep; h -= LedgeStep)
        {
            bool hit   = Cast(feet + Vector3.up * h, direction, reach, out RaycastHit face);
            float here = hit ? face.distance : float.PositiveInfinity;
            bool juts  = hit && IsWall(face.normal) && here < above - 0.1f;
            above = here;
            if (!juts || !LedgeOnFace(face, out Ledge ledge) || ledge.edge.y - feet.y < minHeight || ledge.edge.y - feet.y > maxHeight)
                continue;
            found.Add(ledge);
            if (first)
                return;
        }
    }

    private bool LedgeOnFace(RaycastHit face, out Ledge ledge)
    {
        ledge = default;
        Vector3 normal = Flat(face.normal);
        // O topo fica entre este raio e o de cima, que passou livre. Um raio que começa dentro da parede não acerta
        // nada: ela continua para cima e não há beirada
        Vector3 above = face.point - normal * 0.12f + Vector3.up * (LedgeStep + 0.03f);
        if (!Cast(above, Vector3.down, LedgeStep + 0.06f, out RaycastHit top) || top.normal.y < 0.75f)
            return false;
        // A face logo abaixo da borda (a parede pode não ser reta). Se há parede acima do topo, não é beirada
        Vector3 back = top.point + normal * 0.6f;
        if (!Cast(new Vector3(back.x, top.point.y - 0.07f, back.z), -normal, 0.9f, out RaycastHit lip) || !IsWall(lip.normal))
            return false;
        if (Cast(new Vector3(back.x, top.point.y + 0.15f, back.z), -normal, 0.48f + MinGrip, out _))
            return false;
        ledge.normal   = Flat(lip.normal);
        ledge.edge     = new Vector3(lip.point.x, top.point.y, lip.point.z);
        ledge.depth    = Depth(ledge.edge, -ledge.normal);
        ledge.canStand = HasRoom(ledge.edge - ledge.normal * Mathf.Min(0.5f, ledge.depth * 0.5f), 1.4f, 0.3f);
        return true;
    }

    // Quanto o topo continua para dentro, na mesma altura
    private float Depth(Vector3 edge, Vector3 inward)
    {
        float depth = 0f;
        for (float d = 0.1f; d <= MaxDepth; d += 0.19f)
        {
            if (!Cast(edge + inward * d + Vector3.up * 0.4f, Vector3.down, 0.65f, out _))
                break;
            depth = d;
        }
        return depth;
    }

    // Obstáculo baixo à frente, para passar por cima ou subir
    public bool FindObstacle(Vector3 feet, Vector3 direction, float reach, float minHeight, float maxHeight, out Obstacle obstacle)
    {
        obstacle = default;
        if (!FindLedge(feet, direction, reach, minHeight, maxHeight, out Ledge ledge) || Vector3.Dot(direction, -ledge.normal) < 0.7f)
            return false;
        obstacle.face     = ledge.edge;
        obstacle.normal   = ledge.normal;
        obstacle.height   = ledge.edge.y - feet.y;
        obstacle.depth    = ledge.depth;
        obstacle.canStand = ledge.canStand;
        obstacle.distance = Vector3.Dot(feet - ledge.edge, ledge.normal);
        obstacle.farGround = float.NaN;
        if (ledge.depth < MaxDepth - 0.3f)
        {
            Vector3 beyond = ledge.edge - ledge.normal * (ledge.depth + 0.8f) + Vector3.up * 0.3f;
            bool ground    = Cast(beyond, Vector3.down, 4f, out RaycastHit far);
            if (ground)
                obstacle.farGround = far.point.y;
            obstacle.open = !ground || far.point.y < ledge.edge.y - 0.4f;
        }
        return true;
    }

    public static Vector3 Flat(Vector3 v)
    {
        v.y = 0f;
        return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.forward;
    }
}
