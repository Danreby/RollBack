using System;
using System.Reflection;
using UnityEngine.TestTools;

// Ao sair do Play Mode o Test Framework guarda em que passo o teste parou. Se ele falhou dentro de um passo
// aninhado (Until, Frames), esse número sobra e o teste seguinte começa do meio, falhando sem motivo.
// Chame no UnityTearDown, antes do ExitPlayMode.
public static class TestSteps
{
    public static void Forget()
    {
        Type enumerator = typeof(UnityTestAttribute).Assembly.GetType("UnityEngine.TestTools.TestEnumerator");
        enumerator?.GetMethod("Reset", BindingFlags.Static | BindingFlags.Public)?.Invoke(null, null);
    }
}
