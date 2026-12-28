using System.Collections.Generic;
using UnityEngine;

// Vez de atacar: poucos inimigos atacam ao mesmo tempo e os outros esperam rodeando. Sem isso um grupo
// bate todo junto e não sobra intervalo para responder.
public static class AttackTokens
{
    public const int DefaultMax = 2;

    public static int Max { get; set; } = DefaultMax;
    private static readonly List<SparringAI> holders = new List<SparringAI>();

    public static int InUse
    {
        get
        {
            // Inimigo destruído ou desligado devolve a vez, mesmo que não tenha avisado
            holders.RemoveAll(ai => ai == null || !ai.isActiveAndEnabled);
            return holders.Count;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    public static void Reset()
    {
        holders.Clear();
        Max = DefaultMax;
    }

    public static bool Has(SparringAI ai) => holders.Contains(ai);

    public static bool TryTake(SparringAI ai)
    {
        if (Has(ai))
            return true;
        if (InUse >= Max)
            return false;
        holders.Add(ai);
        return true;
    }

    public static void Release(SparringAI ai) => holders.Remove(ai);
}
