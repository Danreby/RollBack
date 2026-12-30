using UnityEngine;

// Golpe não atravessa parede: precisa haver caminho livre entre quem bate e quem apanha, na altura do peito
// ou na da cabeça (caixas baixas e beiradas não protegem). Personagens e objetos soltos não contam.
public static class HitPath
{
    private const float Chest = 1.25f, Head = 1.85f;

    private static readonly RaycastHit[] hits = new RaycastHit[16];

    public static bool IsClear(Transform attacker, Transform target)
    {
        return Free(attacker.position, target.position, Chest) || Free(attacker.position, target.position, Head);
    }

    private static bool Free(Vector3 from, Vector3 to, float height)
    {
        from.y += height;
        to.y   += height;
        Vector3 path = to - from;
        float length = path.magnitude;
        if (length < 0.01f)
            return true;
        int count = Physics.RaycastNonAlloc(from, path / length, hits, length, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            Collider wall = hits[i].collider;
            if (wall is CharacterController || wall.attachedRigidbody != null || wall.GetComponentInParent<Health>() != null)
                continue;
            return false;
        }
        return true;
    }
}
