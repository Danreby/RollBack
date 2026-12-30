using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;

// Arremesso de armas: liga os clipes do pacote Human Throwing Animations ao Animator do player (corpo inteiro e só
// tronco), monta o WeaponThrow na cena e grava o mapa de teclas.
public static class MontarArremesso
{
    private const string Pasta = "Assets/Kevin Iglesias/Human Animations/Animations/Male/Combat/Thrown/";

    [MenuItem("Tools/RollBack/Montar arremesso")]
    public static void Montar()
    {
        AvancoNaRaiz(Pasta + "Weapon/Spear/HumanM@ThrowSpear01_R.fbx");
        AnimatorController player = Montagem.Controle();
        Montagem.CamadaDoTronco(player);

        WeaponThrow.Motion Movimento(string nome, string arquivo, float velocidade, float entrada, float pronto, float solta, float fim)
        {
            var m = new WeaponThrow.Motion { throwState = "TH-" + nome, holdState = "TH-" + nome + "Hold", clip = Montagem.Clipe(Pasta + arquivo + ".fbx"),
                                             speed = velocidade, entry = entrada, ready = pronto, release = solta, end = fim };
            Montagem.Estado(player, m.throwState, m.clip);
            Montagem.Estado(player, m.throwState, m.clip, null, Montagem.Tronco).speed = velocidade;
            Montagem.Estado(player, m.holdState, Montagem.Clipe(Pasta + arquivo + " - Hold.fbx"), null, Montagem.Tronco);
            return m;
        }

        // A mão abre no pico de velocidade para a frente (medidas.json)
        WeaponThrow.Motion giro  = Movimento("Weapon", "Weapon/HumanM@ThrowWeapon01_R", 1.5f, 0.1f, 0.277f, 0.41f, 0.64f);
        WeaponThrow.Motion lanca = Movimento("Spear", "Weapon/Spear/HumanM@ThrowSpear01_R", 1.9f, 0.07f, 0.29f, 0.44f, 0.66f);
        lanca.rootMotionScale = 1f;
        Montagem.Estado(player, "TH-Wait", Montagem.Clipe(Pasta + "Boomerang/HumanM@ThrowBoomerang01_R - Wait.fbx"), null, Montagem.Tronco);
        Montagem.Estado(player, "TH-Catch", Montagem.Clipe(Pasta + "Boomerang/HumanM@ThrowBoomerang01_R - Catch.fbx"), null, Montagem.Tronco).speed = 1.3f;
        Montagem.Salvar(player);

        var cena = EditorSceneManager.OpenScene("Assets/Scenes/prototype.unity");
        var combate = Object.FindFirstObjectByType<PlayerCombat>();
        if (!combate.TryGetComponent(out WeaponThrow arremesso))
            arremesso = combate.gameObject.AddComponent<WeaponThrow>();
        arremesso.spin = giro;
        arremesso.spear = lanca;
        arremesso.waitState = "TH-Wait";
        arremesso.catchState = "TH-Catch";
        foreach (MeleeWeapon arma in Object.FindObjectsByType<MeleeWeapon>(FindObjectsSortMode.None))
        {
            arma.thrownAsSpear = arma.name == "Alabarda";
            EditorUtility.SetDirty(arma);
        }
        Teclas(combate.GetComponent<PlayerInputReader>());
        EditorUtility.SetDirty(arremesso);
        EditorSceneManager.MarkSceneDirty(cena);
        EditorSceneManager.SaveScene(cena);
        AssetDatabase.SaveAssets();
        Debug.Log("MEDIR arremesso montado");
    }

    // O pacote traz o avanço da lança preso na pose: o corpo ia 1 m para a frente e voltava deslizando
    private static void AvancoNaRaiz(string caminho)
    {
        var importador = (ModelImporter)AssetImporter.GetAtPath(caminho);
        ModelImporterClipAnimation[] clipes = importador.clipAnimations.Length > 0 ? importador.clipAnimations : importador.defaultClipAnimations;
        if (!clipes[0].lockRootPositionXZ)
            return;
        clipes[0].lockRootPositionXZ = false;
        importador.clipAnimations = clipes;
        importador.SaveAndReimport();
    }

    private static void Teclas(PlayerInputReader teclas)
    {
        teclas.walkKey = KeyCode.None;
        teclas.dodgeKey = KeyCode.LeftAlt;
        teclas.dodgeAltKey = KeyCode.LeftControl;
        teclas.dodgeMouseButton = 4;
        teclas.guardKey = KeyCode.Q;
        teclas.guardMouseButton = 3;
        teclas.launcherKey = KeyCode.V;
        teclas.interactKey = KeyCode.E;
        teclas.throwKey = KeyCode.F;
        teclas.dropKey = KeyCode.G;
        teclas.lockOnKey = KeyCode.T;
        teclas.lockOnMouseButton = 2;
        EditorUtility.SetDirty(teclas);
    }
}
