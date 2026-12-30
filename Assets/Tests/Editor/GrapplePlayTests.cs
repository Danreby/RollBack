using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

// Luta desarmada na cena real: agarrão (golpes, arremesso, empurrão, fuga), esquivas e levantada dos punhos.
// E as armas: a espada simples de sempre, as outras com os modelos medievais.
public class GrapplePlayTests
{
    private static readonly Vector3 Origin = new Vector3(0f, 80f, 400f);

    private PlayerCombat combat;
    private ThirdPersonController movement;
    private PlayerInputReader input;
    private Grapple grapple;
    private TimeRewind rewind;
    private Health health;
    private Animator animator;
    private TrainingDummy dummy, other;
    private Transform cam;
    private Vector3 wish;
    private readonly List<DamageInfo> hits = new List<DamageInfo>();
    private readonly List<string> labels = new List<string>();

    [UnitySetUp]
    public IEnumerator EnterScene()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/prototype.unity");
        yield return new EnterPlayMode();
        Time.captureDeltaTime = 1f / 60f;
        yield return null;
        combat   = Object.FindFirstObjectByType<PlayerCombat>();
        movement = combat.GetComponent<ThirdPersonController>();
        input    = combat.GetComponent<PlayerInputReader>();
        grapple  = combat.GetComponent<Grapple>();
        health   = combat.GetComponent<Health>();
        animator = combat.GetComponent<Animator>();
        rewind   = Object.FindFirstObjectByType<TimeRewind>();
        cam      = Object.FindFirstObjectByType<ThirdPersonCamera>().transform;
        input.readHardware = false;
        Object.FindFirstObjectByType<ArenaDirector>().saveRecord = false;
        foreach (SparringAI ai in Object.FindObjectsByType<SparringAI>(FindObjectsSortMode.None))
            ai.enabled = false;
        TrainingDummy[] dummies = TrainingDummy.All.OrderBy(d => d.name).ToArray();
        dummy = dummies.First(d => d.name == "TrainingDummy 1");
        other = dummies.First(d => d != dummy && !d.armored);
        Box(new Vector3(0f, -0.5f, 0f), new Vector3(300f, 1f, 300f));
        Put(dummy, new Vector3(0f, 0f, 1.6f));
        dummy.Health.maxHealth = 500f;
        dummy.Health.ResetHealth();
        hits.Clear();
        labels.Clear();
        combat.HitLanded += (info, target) => { hits.Add(info); labels.Add(combat.MoveLabel); };
        combat.SwitchWeapon(null);
        movement.Teleport(Origin + Vector3.up * 0.05f, Quaternion.identity);
        wish = Vector3.zero;
        yield return Seconds(0.8f);
    }

    [UnityTearDown]
    public IEnumerator LeaveScene()
    {
        Time.captureDeltaTime = 0f;
        Time.timeScale = 1f;
        TestSteps.Forget();
        yield return new ExitPlayMode();
    }

    // ---- Agarrão ----

    [UnityTest]
    public IEnumerator GrabStrikesThreeTimesAndDropsTheVictim()
    {
        yield return Grab();
        Vector3 spot = movement.transform.position;
        for (int i = 0; i < 3; i++)
        {
            int before = hits.Count;
            input.AttackPressed = true;
            yield return Until(() => hits.Count > before, 1.2f);
            Assert.Greater(hits.Count, before, $"o golpe {i + 1} não acertou");
            if (i < 2)
                Assert.IsTrue(dummy.Held, "soltou antes do último golpe");
        }
        Assert.AreEqual(HitReaction.Knockback, hits[2].reaction, "o último golpe deveria derrubar");
        Assert.IsFalse(dummy.Held);
        yield return Until(() => !grapple.IsActive && !combat.IsBusy, 1.5f);
        Assert.IsFalse(combat.IsBusy, "o combate ficou preso");
        Assert.AreEqual(3, hits.Count, "sobrou golpe depois do agarrão");
        Assert.Greater(Gap(dummy), 2.5f, "o inimigo não foi jogado");
        Assert.Less(Flat(movement.transform.position - spot).magnitude, 0.8f, "o player escorregou");
    }

    [UnityTest]
    public IEnumerator ThrowSendsForwardAndBowlsOthersOver()
    {
        Put(other, new Vector3(0f, 0f, 4.5f));
        yield return Grab();
        input.HeavyPressed = true;
        yield return Until(() => hits.Count > 0, 1.5f);
        Assert.AreEqual("Arremesso", labels[0]);
        yield return Until(() => hits.Count > 1, 1f);
        Assert.AreEqual(2, hits.Count, "o arremessado não levou o outro junto");
        Assert.AreEqual("Boliche", labels[1]);
        yield return Until(() => !grapple.IsActive, 1.5f);
        Assert.IsFalse(grapple.IsActive, "não soltou");
        Vector3 to = dummy.transform.position - movement.transform.position;
        Assert.Greater(to.z, 3f, "não foi para a frente");
        Assert.Less(Mathf.Abs(to.x), 1.2f, "foi para o lado");
        // O giro da animação vale para o personagem: nada de voltar de costas num estalo
        float yaw = movement.transform.eulerAngles.y, turned = 0f;
        for (int i = 0; i < 12; i++)
        {
            yield return Step();
            turned = Mathf.Max(turned, Mathf.Abs(Mathf.DeltaAngle(yaw, movement.transform.eulerAngles.y)));
            yaw = movement.transform.eulerAngles.y;
        }
        Assert.Less(turned, 25f, "virou de estalo no fim do arremesso");
    }

    [UnityTest]
    public IEnumerator PushingWalksThePair()
    {
        yield return Grab();
        Vector3 from = movement.transform.position;
        wish = Vector3.forward;
        for (int i = 0; i < 60; i++)
        {
            yield return Step();
            Assert.That(Gap(dummy), Is.InRange(0.85f, 1.15f), "o par se afastou");
        }
        Assert.Greater(movement.transform.position.z - from.z, 1f, "não empurrou");
        Assert.IsTrue(dummy.Held);
    }

    [UnityTest]
    public IEnumerator WallHoldsTheVictimBack()
    {
        yield return Grab();
        Box(new Vector3(0f, 1.5f, 2.6f), new Vector3(6f, 3f, 1f));
        wish = Vector3.forward;
        yield return Seconds(1f);
        Assert.Less(dummy.transform.position.z - Origin.z, 2.1f, "o inimigo entrou na parede");
        Assert.Greater(Gap(dummy), 0.7f, "o player entrou no inimigo");
    }

    [UnityTest]
    public IEnumerator VictimBreaksFreeInTime()
    {
        yield return Grab();
        float from = Time.time;
        yield return Until(() => !grapple.IsActive, 5f);
        Assert.That(Time.time - from, Is.InRange(grapple.holdTime, grapple.holdTime + 1.2f));
        Assert.IsFalse(dummy.Held);
        Assert.IsEmpty(hits, "soltar não é golpe");
        Assert.IsFalse(combat.IsBusy);
    }

    [UnityTest]
    public IEnumerator ArmoredVictimBreaksAtOnce()
    {
        dummy.armored = true;
        input.InteractPressed = true;
        yield return Until(() => grapple.Current == Grapple.Phase.Escape, 1f);
        Assert.AreEqual(Grapple.Phase.Escape, grapple.Current, "o Bruto deveria se soltar");
        input.AttackPressed = true;
        yield return Until(() => !grapple.IsActive, 2f);
        Assert.IsFalse(grapple.IsActive);
        Assert.IsFalse(dummy.Held);
    }

    [UnityTest]
    public IEnumerator DodgeLetsGo()
    {
        yield return Grab();
        input.DodgePressed = true;
        yield return Step();
        yield return Step();
        Assert.IsFalse(grapple.IsActive);
        Assert.IsFalse(dummy.Held);
    }

    [UnityTest]
    public IEnumerator GrabNeedsEmptyHandsReachAndAStandingEnemy([Values("armado", "longe", "de costas", "no ar", "caído", "morto")] string why)
    {
        Assert.AreEqual(dummy, grapple.Target, "o alvo do teste não é agarrável");
        switch (why)
        {
            case "armado":
                Equip("Sword");
                break;
            case "longe":
                Put(dummy, new Vector3(0f, 0f, 4f));
                break;
            case "de costas":
                movement.Teleport(movement.transform.position, Quaternion.Euler(0f, 180f, 0f));
                break;
            case "no ar":
                movement.Teleport(movement.transform.position + Vector3.up * 0.4f, Quaternion.identity);
                movement.Launch(Vector3.up * 4f);
                break;
            case "caído":
                dummy.Health.TakeDamage(new DamageInfo { amount = 1f, direction = Vector3.forward, reaction = HitReaction.Knockback, heavy = true });
                break;
            case "morto":
                dummy.Health.TakeDamage(new DamageInfo { amount = 9999f, direction = Vector3.forward });
                break;
        }
        yield return Step();
        yield return Step();
        Assert.IsNull(grapple.Target, why);
        input.InteractPressed = true;
        yield return Step();
        yield return Step();
        Assert.IsFalse(grapple.IsActive, why);
    }

    // Some, o tempo volta ou a vida acaba no meio: ninguém fica preso
    [UnityTest]
    public IEnumerator BrokenPairFreesBoth([Values("some", "retrocesso", "morre")] string how)
    {
        rewind.AddCharge(100f);
        yield return Grab();
        if (how == "some")
            Object.Destroy(dummy.gameObject);
        else if (how == "morre")
        {
            dummy.Health.TakeDamage(new DamageInfo { amount = 9999f, direction = Vector3.forward });
            input.HeavyPressed = true;
        }
        else
        {
            input.RewindHeld = true;
            yield return Seconds(0.1f);
            input.RewindHeld = false;
            for (int i = 0; i < 3000 && rewind.IsRewinding; i++)
                yield return null;
        }
        yield return Until(() => !grapple.IsActive && !combat.IsBusy, 4f);
        Assert.IsFalse(grapple.IsActive, "o agarrão ficou preso");
        Assert.IsFalse(combat.IsBusy, "o combate ficou preso");
        if (how != "some")
            Assert.IsFalse(dummy.Held, "o inimigo ficou preso");
        Vector3 from = movement.transform.position;
        wish = Vector3.back;
        yield return Seconds(0.6f);
        Assert.Greater(Flat(movement.transform.position - from).magnitude, 1f, "o player não anda");
    }

    // ---- Esquiva e queda dos punhos ----

    [UnityTest]
    public IEnumerator FistsHaveTheirOwnDodges([Values(false, true)] bool back)
    {
        Put(dummy, new Vector3(0f, 0f, 3f));
        yield return Seconds(0.1f);
        if (back)
            combat.GetComponent<TargetLock>().Acquire();
        wish = back ? Vector3.back : Vector3.forward;
        yield return Step();
        Vector3 from = movement.transform.position;
        input.DodgePressed = true;
        yield return Until(() => combat.IsDodging, 0.3f);
        MoveClip move = back ? combat.CurrentMoveset.dodgeBack : combat.CurrentMoveset.dodge;
        wish = Vector3.zero;
        yield return Step();
        Assert.IsTrue(Playing(move.state), "esquiva errada");
        yield return Seconds(move.Duration * (move.invulnerability.x + move.invulnerability.y) * 0.5f);
        Assert.IsTrue(health.Invulnerable, "a esquiva não protege");
        yield return Until(() => !combat.IsDodging, 2f);
        float moved = movement.transform.position.z - from.z;
        Debug.Log($"ESQUIVA punhos {(back ? "trás" : "frente")}: {moved:F2} m em {move.Duration:F2} s");
        Assert.That(back ? -moved : moved, Is.InRange(1.4f, 3.6f), "distância da esquiva");
        yield return Seconds(0.4f);
        Assert.IsFalse(health.Invulnerable, "ficou invencível");
    }

    [UnityTest]
    public IEnumerator KnockedOutFistsKipUp()
    {
        WeaponMoveset set = combat.CurrentMoveset;
        health.TakeDamage(new DamageInfo { amount = 9999f, direction = Vector3.back, heavy = true });
        yield return Step();
        yield return Step();
        Assert.IsTrue(Playing(set.knockdown.state), "queda errada");
        yield return Until(() => Playing(set.getUp.state), 5f);
        Assert.IsTrue(Playing(set.getUp.state), "não levantou");
        yield return Until(() => !combat.IsBusy, 3f);
        Assert.IsFalse(combat.IsBusy);
        Assert.IsFalse(health.IsDead);
    }

    // ---- Modelos ----

    [UnityTest]
    public IEnumerator OnlyTheSimpleSwordKeepsTheOldModel()
    {
        WeaponPickup[] all = Object.FindObjectsByType<WeaponPickup>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        Assert.AreEqual(9, all.Length);
        foreach (WeaponPickup pickup in all)
        {
            MeshFilter[] meshes = pickup.GetComponentsInChildren<MeshFilter>(true).Where(m => m.sharedMesh != null).ToArray();
            Assert.IsNotEmpty(meshes, pickup.name);
            foreach (MeshFilter mesh in meshes)
            {
                Assert.AreEqual(pickup.name != "Sword", mesh.sharedMesh.name.StartsWith("Medieval-"), $"{pickup.name}: {mesh.sharedMesh.name}");
                if (pickup.name != "Sword")
                    foreach (Material material in mesh.GetComponent<MeshRenderer>().sharedMaterials)
                        Assert.IsTrue(material != null && material.shader.name.StartsWith("Universal Render Pipeline") && material.GetTexture("_BaseMap") != null, $"{pickup.name}: material sem textura");
            }
        }
        Assert.AreEqual(9, all.Select(p => p.GetComponent<MeleeWeapon>().slot).Distinct().Count(), "duas armas na mesma tecla");
        yield break;
    }

    [UnityTest]
    public IEnumerator EnemiesCarryMedievalWeapons([Values("Comum", "Ágil", "Bruto")] string profile)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Inimigo.prefab");
        GameObject enemy = Object.Instantiate(prefab, Origin + new Vector3(8f, 0.05f, 0f), Quaternion.identity);
        enemy.name = profile;
        yield return Step();
        yield return Step();
        Assert.AreEqual(profile, enemy.GetComponent<EnemyStyle>().Current.profile);
        MeshFilter sword = enemy.GetComponentsInChildren<MeshFilter>(true).First(m => m.name == "Human_Sword");
        string expected = profile == "Bruto" ? "Medieval-Cutelo" : profile == "Ágil" ? "Medieval-Sabre" : "Medieval-Espada";
        Assert.AreEqual(expected, sword.sharedMesh.name);
        Bounds size = sword.GetComponent<MeshRenderer>().bounds;
        Assert.That(size.size.magnitude, Is.InRange(0.8f, 3f), "tamanho da arma");
    }

    [Test]
    public void EveryMovesetPointsToExistingStates()
    {
        var ctrl = AssetDatabase.LoadAssetAtPath<UnityEditor.Animations.AnimatorController>("Assets/Animations/PlayerCombo.controller");
        var body = new HashSet<string>(ctrl.layers[0].stateMachine.states.Select(s => s.state.name));
        var upper = new HashSet<string>(ctrl.layers[1].stateMachine.states.Select(s => s.state.name));
        WeaponMoveset[] sets = AssetDatabase.FindAssets("t:WeaponMoveset").Select(g => AssetDatabase.LoadAssetAtPath<WeaponMoveset>(AssetDatabase.GUIDToAssetPath(g))).ToArray();
        Assert.AreEqual(10, sets.Length);
        foreach (WeaponMoveset set in sets)
        {
            foreach (string pose in new[] { set.guardState, set.blockState, set.parryState })
                Assert.IsTrue(string.IsNullOrEmpty(pose) || upper.Contains(pose), $"{set.name}: {pose}");
            foreach (MoveClip move in new[] { set.dodge, set.dodgeBack, set.knockdown, set.getUp })
                Assert.IsTrue(!move.IsUsable || body.Contains(move.state), $"{set.name}: {move.state}");
        }
    }

    // ---- Utilitários ----

    private IEnumerator Grab()
    {
        input.InteractPressed = true;
        yield return Until(() => grapple.Current == Grapple.Phase.Hold, 1f);
        Assert.AreEqual(Grapple.Phase.Hold, grapple.Current, "não agarrou");
        Assert.IsTrue(dummy.Held);
        yield return Seconds(0.25f);
        Assert.That(Gap(dummy), Is.InRange(0.85f, 1.15f), "distância do par");
        Assert.Less(Vector3.Angle(dummy.transform.forward, -movement.transform.forward), 10f, "o par não se encara");
    }

    private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);
    private float Gap(TrainingDummy d) => Flat(d.transform.position - movement.transform.position).magnitude;
    private bool Playing(string state) => animator.GetCurrentAnimatorStateInfo(0).IsName(state) || animator.GetNextAnimatorStateInfo(0).IsName(state);

    private void Equip(string weapon) =>
        Object.FindObjectsByType<WeaponPickup>(FindObjectsSortMode.None).First(p => p.name == weapon).Equip(combat);

    private static void Box(Vector3 center, Vector3 size)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.transform.position   = Origin + center;
        go.transform.localScale = size;
        Physics.SyncTransforms();
    }

    private static void Put(TrainingDummy who, Vector3 position)
    {
        var body = who.GetComponent<CharacterController>();
        if (body != null)
            body.enabled = false;
        who.transform.SetPositionAndRotation(Origin + position + Vector3.up * 0.03f, Quaternion.LookRotation(Vector3.back));
        if (body != null)
            body.enabled = true;
        Physics.SyncTransforms();
    }

    private IEnumerator Step()
    {
        Vector3 local = Quaternion.Inverse(Quaternion.Euler(0f, cam.eulerAngles.y, 0f)) * wish;
        input.Move = Vector2.ClampMagnitude(new Vector2(local.x, local.z), 1f);
        yield return null;
    }

    private IEnumerator Seconds(float seconds)
    {
        float end = Time.time + seconds;
        for (int i = 0; i < 6000 && Time.time < end; i++)
            yield return Step();
    }

    private IEnumerator Until(Func<bool> done, float limit)
    {
        float end = Time.time + limit;
        for (int i = 0; i < 6000 && Time.time < end && !done(); i++)
            yield return Step();
    }
}
