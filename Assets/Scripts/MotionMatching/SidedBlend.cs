using UnityEngine;

// Mistura duas poses sempre pelo mesmo lado. Um Slerp comum segue o caminho mais curto: quando a diferença entre as
// poses passa de meia volta, ele troca de lado e o membro salta de um quadro para o outro.
public sealed class SidedBlend
{
    private readonly Quaternion[] turns;    // por osso, o giro no quadro anterior
    private readonly bool[] turned;
    private int lastFrame = -2;

    public SidedBlend(int bones)
    {
        turns  = new Quaternion[bones];
        turned = new bool[bones];
    }

    // Uma vez por quadro, antes de misturar. Devolve se o quadro anterior também misturou
    public bool Begin()
    {
        bool going = Time.frameCount == lastFrame + 1;
        lastFrame  = Time.frameCount;
        if (!going)
            System.Array.Clear(turned, 0, turned.Length);
        return going;
    }

    public Quaternion Mix(int bone, Quaternion from, Quaternion to, float weight)
    {
        Quaternion turn = to * Quaternion.Inverse(from);
        if (turned[bone] ? Quaternion.Dot(turn, turns[bone]) < 0f : turn.w < 0f)
            turn = new Quaternion(-turn.x, -turn.y, -turn.z, -turn.w);
        turns[bone]  = turn;
        turned[bone] = true;
        var axis = new Vector3(turn.x, turn.y, turn.z);
        if (weight >= 1f || axis.sqrMagnitude < 1e-10f)
            return to;
        return Quaternion.AngleAxis(2f * Mathf.Atan2(axis.magnitude, turn.w) * Mathf.Rad2Deg * weight, axis.normalized) * from;
    }
}
