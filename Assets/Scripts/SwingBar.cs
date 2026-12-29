using UnityEngine;

// Barra horizontal em que o player se pendura e balança. O eixo é o X deste objeto
public class SwingBar : SwingPoint
{
    [Tooltip("Comprimento (m) da barra ao longo do eixo X")]
    public float length = 3f;

    private const float HandMargin = 0.35f; // as duas mãos precisam caber

    public Vector3 Axis => transform.right;

    // Ponto da barra mais perto de 'position' em que cabem as duas mãos
    public override Vector3 ClosestPoint(Vector3 position)
    {
        float half = Mathf.Max(0f, length * 0.5f - HandMargin);
        return transform.position + Axis * Mathf.Clamp(Vector3.Dot(position - transform.position, Axis), -half, half);
    }

    private void OnDrawGizmos()
    {
        Gizmos.color = Color.yellow;
        Gizmos.DrawLine(transform.position - Axis * length * 0.5f, transform.position + Axis * length * 0.5f);
    }
}
