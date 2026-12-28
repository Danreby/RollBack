using UnityEngine;

public static class TwoBoneIK
{
    // IK analítico de dois ossos: ajusta o cotovelo para a distância ombro-alvo e gira o braço até o alvo.
    public static void Solve(Transform upper, Transform lower, Transform end, Vector3 target)
    {
        Vector3 a = upper.position, b = lower.position, c = end.position;
        float lab = Vector3.Distance(a, b);
        float lbc = Vector3.Distance(b, c);
        if (lab < 1e-4f || lbc < 1e-4f)
            return;
        float lat = Mathf.Clamp(Vector3.Distance(a, target), Mathf.Abs(lab - lbc) + 1e-4f, lab + lbc - 1e-4f);

        // Cotovelo: abre/fecha no plano atual do braço
        Vector3 ba = a - b, bc = c - b;
        Vector3 bendAxis = Vector3.Cross(ba, bc);
        if (bendAxis.sqrMagnitude > 1e-10f)
        {
            float current = Vector3.Angle(ba, bc);
            float desired = Mathf.Acos(Mathf.Clamp((lab * lab + lbc * lbc - lat * lat) / (2f * lab * lbc), -1f, 1f)) * Mathf.Rad2Deg;
            lower.rotation = Quaternion.AngleAxis(desired - current, bendAxis.normalized) * lower.rotation;
        }

        // Ombro: aponta o braço (já com o cotovelo no ângulo certo) para o alvo
        upper.rotation = Quaternion.FromToRotation(end.position - a, target - a) * upper.rotation;
    }
}
