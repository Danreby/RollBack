using System.Collections.Generic;
using UnityEngine;

// Barra horizontal em que o player se pendura e balança (ParkourController). O eixo é o X deste objeto.
// Não precisa de colisor: quem pula perto dela agarra.
public class SwingBar : MonoBehaviour
{
    [Tooltip("Comprimento (m) da barra ao longo do eixo X")]
    public float length = 3f;

    private const float HandMargin = 0.35f; // as duas mãos precisam caber

    private static readonly List<SwingBar> active = new List<SwingBar>();

    private void OnEnable()  { active.Add(this); }
    private void OnDisable() { active.Remove(this); }

    public Vector3 Axis => transform.right;

    // Ponto da barra mais perto de 'position' em que cabem as duas mãos
    public Vector3 ClosestPoint(Vector3 position)
    {
        float half = Mathf.Max(0f, length * 0.5f - HandMargin);
        return transform.position + Axis * Mathf.Clamp(Vector3.Dot(position - transform.position, Axis), -half, half);
    }

    // A barra mais próxima das mãos, dentro do alcance: na horizontal, para baixo e para cima
    public static bool Find(Vector3 hands, float reach, float below, float above, out SwingBar bar, out Vector3 point)
    {
        bar   = null;
        point = Vector3.zero;
        float best = float.MaxValue;
        foreach (SwingBar candidate in active)
        {
            Vector3 p      = candidate.ClosestPoint(hands);
            Vector3 offset = p - hands;
            if (offset.y < -below || offset.y > above)
                continue;
            offset.y = 0f;
            if (offset.magnitude > reach || offset.magnitude >= best)
                continue;
            best  = offset.magnitude;
            bar   = candidate;
            point = p;
        }
        return bar != null;
    }

    // A próxima barra no rumo do balanço
    public static bool FindAhead(SwingBar from, Vector3 point, Vector3 forward, float maxDistance, out SwingBar bar, out Vector3 next)
    {
        bar  = null;
        next = Vector3.zero;
        float best = maxDistance;
        foreach (SwingBar candidate in active)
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
            best = distance;
            bar  = candidate;
            next = p;
        }
        return bar != null;
    }

    private void OnDrawGizmos()
    {
        Gizmos.color = Color.yellow;
        Gizmos.DrawLine(transform.position - Axis * length * 0.5f, transform.position + Axis * length * 0.5f);
    }
}
