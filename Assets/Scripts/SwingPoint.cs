using System.Collections.Generic;
using UnityEngine;

// O que serve para se pendurar e balançar (ParkourController): barras (SwingBar) e cipós (SwingVine).
// Não precisa de colisor: quem pula perto agarra.
public abstract class SwingPoint : MonoBehaviour
{
    private static readonly List<SwingPoint> active = new List<SwingPoint>();

    protected virtual void OnEnable()  { active.Add(this); }
    protected virtual void OnDisable() { active.Remove(this); }

    // Onde as mãos agarrariam, com ele parado, partindo de 'position'
    public abstract Vector3 ClosestPoint(Vector3 position);
    // O mesmo, como ele está agora
    protected virtual Vector3 ClosestNow(Vector3 position) => ClosestPoint(position);

    // O mais próximo das mãos, dentro do alcance: na horizontal, para baixo e para cima
    public static bool Find(Vector3 hands, float reach, float below, float above, SwingPoint except, out SwingPoint found, out Vector3 point)
    {
        found = null;
        point = Vector3.zero;
        float best = float.MaxValue;
        foreach (SwingPoint candidate in active)
        {
            if (candidate == except)
                continue;
            Vector3 p      = candidate.ClosestNow(hands);
            Vector3 offset = p - hands;
            if (offset.y < -below || offset.y > above)
                continue;
            offset.y = 0f;
            if (offset.magnitude > reach || offset.magnitude >= best)
                continue;
            best  = offset.magnitude;
            found = candidate;
            point = p;
        }
        return found != null;
    }

    // O próximo no rumo do balanço
    public static bool FindAhead(SwingPoint from, Vector3 point, Vector3 forward, float maxDistance, out SwingPoint found, out Vector3 next)
    {
        found = null;
        next  = Vector3.zero;
        float best = maxDistance;
        foreach (SwingPoint candidate in active)
        {
            if (candidate == from)
                continue;
            Vector3 p    = candidate.ClosestPoint(point);
            Vector3 path = p - point;
            float rise   = path.y;
            path.y = 0f;
            float distance = path.magnitude;
            if (distance < 1.5f || distance >= best || Mathf.Abs(rise) > 1.5f || Vector3.Dot(path / distance, forward) < 0.85f)
                continue;
            best  = distance;
            found = candidate;
            next  = p;
        }
        return found != null;
    }
}
