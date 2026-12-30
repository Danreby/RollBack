using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

// Arremesso de armas na cena real: jogar, cravar, mirar, chamar de volta, e o mapa de teclas
public class ThrowPlayTests
{
    private static readonly Vector3 Origin = new Vector3(0f, 80f, 400f);

    private PlayerCombat combat;
    private ThirdPersonController movement;
    private PlayerInputReader input;
    private WeaponThrow throwing;
    private Health health;
    private Animator animator;
    private TrainingDummy dummy, other;
    private ThirdPersonCamera view;
    private Vector3 wish;
    private readonly List<DamageInfo> hits = new List<DamageInfo>();
    private readonly List<Health> targets = new List<Health>();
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
        throwing = combat.GetComponent<WeaponThrow>();
        health   = combat.GetComponent<Health>();
        animator = combat.GetComponent<Animator>();
        view     = Object.FindFirstObjectByType<ThirdPersonCamera>();
        input.readHardware = false;
        Object.FindFirstObjectByType<ArenaDirector>().saveRecord = false;
        foreach (SparringAI ai in Object.FindObjectsByType<SparringAI>(FindObjectsSortMode.None))
            ai.enabled = false;
        TrainingDummy[] dummies = TrainingDummy.All.OrderBy(d => d.name).ToArray();
        dummy = dummies.First(d => d.name == "TrainingDummy 1");
        other = dummies.First(d => d != dummy && !d.armored);
        Box(new Vector3(0f, -0.5f, 0f), new Vector3(300f, 1f, 300f));
        Put(dummy, new Vector3(0f, 0f, 9f));
        dummy.Health.maxHealth = other.Health.maxHealth = 500f;
        dummy.Health.ResetHealth();
        other.Health.ResetHealth();
        hits.Clear();
        labels.Clear();
        targets.Clear();
        combat.HitLanded += (info, target) => { hits.Add(info); labels.Add(combat.MoveLabel); targets.Add(target); };
        combat.SwitchWeapon(null);
        wish = Vector3.zero;
        movement.Teleport(Origin + Vector3.up * 0.05f, Quaternion.identity);
        view.SnapBehindTarget();
        yield return Seconds(0.6f);
    }

    [UnityTearDown]
    public IEnumerator LeaveScene()
    {
        Time.captureDeltaTime = 0f;
        Time.timeScale = 1f;
        TestSteps.Forget();
        yield return new ExitPlayMode();
    }

    // Toda arma: F joga, crava no inimigo, F de novo traz para a mão, inteira e do mesmo tamanho
    [UnityTest]
    public IEnumerator EveryWeaponFliesSticksAndComesBack(
        [Values("Sword", "Espada Longa", "Espadao", "Adagas", "Espada e Escudo", "Espadas Duplas", "Alabarda", "Machados", "Machado de Guerra")] string weapon)
    {
        WeaponPickup pickup = Find(weapon);
        pickup.Equip(combat);
        yield return Seconds(0.8f);
        Vector3 size = pickup.transform.lossyScale;
        Transform hand = animator.GetBoneTransform(HumanBodyBones.RightHand), head = animator.GetBoneTransform(HumanBodyBones.Head);
        float highest = -9f;
        Tap();
        for (int i = 0; i < 60 && combat.IsArmed; i++)
        {
            yield return Step();
            highest = Mathf.Max(highest, hand.position.y - head.position.y);
        }
        Assert.IsFalse(combat.IsArmed, "a arma não saiu da mão");
        Assert.Greater(highest, 0f, "o braço não subiu para jogar");
        ThrownWeapon flight = pickup.GetComponent<ThrownWeapon>();
        Assert.IsTrue(flight.IsFlying);
        yield return Until(() => flight.IsStuck, 1f);
        Assert.AreEqual(1, hits.Count, "acertos na ida");
        Assert.AreEqual("Arremesso", labels[0]);
        Assert.IsTrue(hits[0].heavy);
        Assert.AreSame(dummy.Health, flight.Host, "não cravou no inimigo");
        yield return Seconds(0.5f);
        Assert.Less(Flat(pickup.Weapon.TipWorld - dummy.transform.position).magnitude, 0.6f, "a ponta não está no corpo");
        Assert.AreEqual(0, combat.Arsenal.Count(w => w == pickup.Weapon), "continua no arsenal");

        Tap();
        yield return Until(() => combat.Weapon == pickup.Weapon, 2f);
        Assert.AreSame(pickup.Weapon, combat.Weapon, "não voltou à mão");
        Assert.AreEqual(2, hits.Count, "arrancar a arma do corpo também corta");
        yield return Seconds(0.8f);
        Assert.Less(Vector3.Distance(pickup.transform.TransformPoint(pickup.Weapon.mainHandGrip), hand.position), 0.35f, "a arma não está na mão");
        Assert.Less((pickup.transform.lossyScale - size).magnitude, 0.01f, "mudou de tamanho");
        if (pickup.Weapon.offhand != null)
            Assert.Less(Vector3.Distance(pickup.Weapon.offhand.transform.position, animator.GetBoneTransform(HumanBodyBones.LeftHand).position), 0.35f, "a outra mão ficou sem a dela");
        Assert.AreEqual(0, throwing.Away.Count);
        AssertFree();
        input.AttackPressed = true;
        yield return Seconds(0.1f);
        Assert.IsTrue(combat.IsAttacking, "não consegue bater com ela depois");
    }

    [UnityTest]
    public IEnumerator PolearmFliesPointFirstAndBladesSpin()
    {
        foreach (string weapon in new[] { "Alabarda", "Sword" })
        {
            WeaponPickup pickup = Find(weapon);
            pickup.Equip(combat);
            Put(dummy, new Vector3(0f, 0f, 18f));
            yield return Seconds(0.8f);
            Tap();
            yield return Until(() => !combat.IsArmed, 1.2f);
            float turned = 0f;
            Vector3 before = pickup.Weapon.GripAxisWorld, from = pickup.transform.position;
            for (int i = 0; i < 12; i++)
            {
                yield return Step();
                turned += Vector3.Angle(before, pickup.Weapon.GripAxisWorld);
                before  = pickup.Weapon.GripAxisWorld;
            }
            if (weapon == "Alabarda")
                Assert.Less(Vector3.Angle(before, pickup.transform.position - from), 12f, "a lança não vai de ponta");
            else
                Assert.Greater(turned, 180f, "a espada não gira");
            Tap();
            yield return Until(() => combat.IsArmed, 2.5f);
            combat.SwitchWeapon(null);
            combat.DropWeapon(pickup.Weapon);
            yield return Seconds(0.3f);
        }
    }

    // O avanço do corpo é do personagem: ao terminar, ele não volta deslizando para onde estava
    [UnityTest]
    public IEnumerator BodyDoesNotSlideBackAfterTheThrow([Values("Alabarda", "Sword")] string weapon)
    {
        Find(weapon).Equip(combat);
        yield return Seconds(0.8f);
        Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
        float far = -9f;
        Tap();
        yield return Step();
        for (int i = 0; i < 120; i++)
        {
            yield return Step();
            far = Mathf.Max(far, (hips.position - Origin).z);
        }
        Assert.Less(far - (hips.position - Origin).z, 0.35f, "o quadril recuou depois do arremesso");
    }

    [UnityTest]
    public IEnumerator SticksInWallAndCanBePickedUp()
    {
        Put(dummy, new Vector3(60f, 0f, 60f));
        Box(new Vector3(0f, 2f, 7f), new Vector3(8f, 4f, 1f));      // face em z = 6,5
        WeaponPickup pickup = Find("Sword");
        pickup.Equip(combat);
        yield return Seconds(0.6f);
        Tap();
        yield return Until(() => pickup.TryGetComponent(out ThrownWeapon t) && t.IsStuck, 2f);
        Assert.AreEqual(0, hits.Count);
        Vector3 tip = pickup.Weapon.TipWorld - Origin;
        Assert.That(tip.z, Is.InRange(6.5f, 7f), "a ponta não entrou na parede");
        Vector3 where = pickup.transform.position;
        yield return Seconds(0.5f);
        Assert.Less(Vector3.Distance(where, pickup.transform.position), 0.01f, "escorregou da parede");
        wish = Vector3.forward;
        yield return Until(() => (movement.transform.position - Origin).z > 5.2f, 3f);
        wish = Vector3.zero;
        yield return Seconds(0.3f);
        input.InteractPressed = true;
        yield return Seconds(0.3f);
        Assert.AreSame(pickup.Weapon, combat.Weapon, "não deu para pegar com E");
        Assert.AreEqual(0, throwing.Away.Count, "continua contada como arremessada");
    }

    [UnityTest]
    public IEnumerator HoldingAimsAndReleasesWhereTheCameraLooks()
    {
        Put(dummy, new Vector3(5f, 0f, 9f));
        WeaponPickup pickup = Find("Espada Longa");
        pickup.Equip(combat);
        yield return Seconds(0.6f);
        input.ThrowPressed = input.ThrowHeld = true;
        yield return Until(() => throwing.IsAiming, 1f);
        Assert.IsTrue(throwing.IsAiming);
        wish = Vector3.right;
        yield return Seconds(0.7f);
        Assert.IsTrue(throwing.IsAiming, "andar tirou a mira");
        Assert.That(Flat(movement.PlanarVelocity).magnitude, Is.InRange(1f, 3f), "velocidade mirando");
        Assert.Less(Vector3.Angle(movement.transform.forward, Flat(view.transform.forward)), 15f, "não encara a mira");
        Assert.Greater(animator.GetBoneTransform(HumanBodyBones.RightHand).position.y, animator.GetBoneTransform(HumanBodyBones.RightShoulder).position.y, "braço não está armado");
        Assert.Less(Vector3.Distance(view.transform.position, movement.transform.position), 5f, "a câmera não chegou perto");
        wish = Vector3.zero;
        Aim(TargetLock.AimPoint(dummy.Health));
        yield return Seconds(0.5f);
        Aim(TargetLock.AimPoint(dummy.Health));
        yield return Seconds(0.2f);
        Assert.AreSame(dummy.Health, throwing.Target, "a mira não pegou o inimigo");
        input.ThrowHeld = false;
        yield return Until(() => hits.Count > 0, 1.5f);
        Assert.AreSame(dummy.Health, targets[0]);
        yield return Seconds(0.6f);
        AssertFree();
    }

    [UnityTest]
    public IEnumerator AimCanBeCancelled()
    {
        Find("Sword").Equip(combat);
        yield return Seconds(0.6f);
        input.ThrowPressed = input.ThrowHeld = true;
        yield return Until(() => throwing.IsAiming, 1f);
        input.HeavyPressed = true;
        yield return Seconds(0.4f);
        Assert.IsFalse(throwing.IsAiming);
        Assert.IsTrue(combat.IsArmed, "jogou a arma mesmo desistindo");
        Assert.IsFalse(combat.IsAttacking, "o clique da desistência virou golpe");
        yield return Seconds(0.4f);
        AssertFree();
        // Abrindo o menu no meio da mira
        input.ThrowHeld = false;
        yield return Step();
        input.ThrowPressed = input.ThrowHeld = true;
        yield return Until(() => throwing.IsAiming, 1f);
        input.Blocked = true;
        yield return Seconds(0.1f);
        input.Blocked = false;
        yield return Seconds(0.4f);
        Assert.IsTrue(combat.IsArmed, "o menu soltou a arma");
        AssertFree();
    }

    [UnityTest]
    public IEnumerator ThrowsWithoutStoppingWhileRunning()
    {
        Put(dummy, new Vector3(0f, 0f, 26f));
        Find("Sword").Equip(combat);
        wish = Vector3.forward;
        yield return Seconds(1.2f);
        float slowest = 9f;
        Tap();
        for (int i = 0; i < 50; i++)
        {
            yield return Step();
            slowest = Mathf.Min(slowest, movement.PlanarVelocity.magnitude);
        }
        Assert.IsFalse(combat.IsArmed, "não jogou");
        Assert.Greater(slowest, 4f, "parou para jogar");
        yield return Until(() => hits.Count > 0, 1f);
        Assert.AreEqual(1, hits.Count);
    }

    [UnityTest]
    public IEnumerator ThrowsInTheAir()
    {
        Find("Machados").Equip(combat);
        yield return Seconds(0.6f);
        input.JumpPressed = true;
        input.JumpHeld = true;
        yield return Seconds(0.2f);
        Tap();
        yield return Until(() => !combat.IsArmed, 0.6f);
        Assert.IsFalse(movement.IsGrounded, "só jogou depois de pousar");
        input.JumpHeld = false;
        yield return Until(() => hits.Count > 0, 1f);
        Assert.AreEqual(1, hits.Count);
        yield return Until(() => movement.IsGrounded, 2f);
        yield return Seconds(0.4f);
        AssertFree();
    }

    [UnityTest]
    public IEnumerator BlowDuringTheThrowKeepsTheWeapon()
    {
        Find("Sword").Equip(combat);
        yield return Seconds(0.6f);
        Tap();
        yield return Seconds(0.1f);
        Assert.IsTrue(health.TakeDamage(new DamageInfo { amount = 5f, direction = Vector3.back, knockback = 0.5f, source = dummy.gameObject }), "arremessar não pode deixar invencível");
        yield return Seconds(1.2f);
        Assert.IsTrue(combat.IsArmed, "a arma saiu mesmo com o tranco");
        AssertFree();
    }

    [UnityTest]
    public IEnumerator PointBlankAndArmoredTargetsAreHit()
    {
        Put(dummy, new Vector3(0f, 0f, 1.1f));
        WeaponPickup pickup = Find("Espadao");
        pickup.Equip(combat);
        yield return Seconds(0.6f);
        Tap();
        yield return Until(() => hits.Count > 0, 1.2f);
        Assert.AreEqual(1, hits.Count, "colado no inimigo, passou direto");
        yield return Seconds(0.5f);
        // Aparada por quem se defende: não crava, cai no chão, e ainda pode ser chamada
        Tap();
        yield return Until(() => combat.IsArmed, 2f);
        yield return Seconds(0.8f);
        hits.Clear();
        Put(dummy, new Vector3(0f, 0f, 6f));
        dummy.Health.Filter = (ref DamageInfo info) => false;
        Tap();
        yield return Seconds(2f);
        dummy.Health.Filter = null;
        Assert.AreEqual(0, hits.Count);
        Assert.IsNull(pickup.GetComponent<ThrownWeapon>().Host);
        Assert.Less(pickup.transform.position.y - Origin.y, 1f, "ficou parada no ar");
        Tap();
        yield return Until(() => combat.IsArmed, 2f);
        Assert.IsTrue(combat.IsArmed, "não voltou do chão");
    }

    [UnityTest]
    public IEnumerator WeaponFallsWhenItsHostDisappears()
    {
        WeaponPickup pickup = Find("Sword");
        pickup.Equip(combat);
        yield return Seconds(0.6f);
        Tap();
        yield return Until(() => hits.Count > 0, 2f);
        yield return Seconds(0.2f);
        dummy.gameObject.SetActive(false);
        yield return Seconds(1f);
        Assert.IsTrue(pickup.gameObject.activeInHierarchy, "a arma sumiu com o inimigo");
        Assert.Less(pickup.transform.position.y - Origin.y, 0.6f, "ficou no ar");
        Tap();
        yield return Until(() => combat.IsArmed, 2f);
        Assert.AreSame(pickup.Weapon, combat.Weapon);
    }

    [UnityTest]
    public IEnumerator ReturnCutsWhoeverIsInTheWay()
    {
        WeaponPickup pickup = Find("Sword");
        pickup.Equip(combat);
        yield return Seconds(0.6f);
        Tap();
        yield return Until(() => hits.Count > 0, 2f);
        hits.Clear();
        targets.Clear();
        // A curva da volta passa pela esquerda de quem vem: no meio do caminho
        Vector3 from = pickup.transform.position - Origin;
        Put(other, new Vector3(from.x * 0.5f - 1f, 0f, from.z * 0.5f));
        Tap();
        yield return Until(() => combat.IsArmed, 2f);
        CollectionAssert.Contains(targets, dummy.Health);
        CollectionAssert.Contains(targets, other.Health, "a volta não cortou quem estava no caminho");
        Assert.AreEqual(1, targets.Count(t => t == other.Health), "cortou mais de uma vez");
    }

    // Várias no campo: uma chamada só traz todas; batendo no meio, ela entra guardada e é sacada depois do golpe
    [UnityTest]
    public IEnumerator SeveralWeaponsReturnTogetherEvenMidCombo()
    {
        WeaponPickup first = Find("Adagas"), second = Find("Machado de Guerra");
        first.Equip(combat);
        second.Equip(combat);
        yield return Seconds(0.6f);
        Tap();
        yield return Seconds(1f);
        Assert.IsFalse(combat.IsArmed);
        combat.SwitchWeapon(first.Weapon);
        yield return Seconds(1.2f);
        Tap();
        yield return Seconds(1.2f);
        Assert.AreEqual(2, throwing.Away.Count);
        input.AttackPressed = true;
        yield return Seconds(0.15f);
        Assert.IsTrue(combat.IsAttacking);
        Tap();
        yield return Seconds(0.12f);
        Assert.IsTrue(combat.IsAttacking, "chamar a arma cortou o golpe");
        yield return Until(() => throwing.Away.Count == 0, 2f);
        Assert.AreEqual(2, combat.Arsenal.Count);
        yield return Until(() => combat.IsArmed, 2f);
        Assert.IsTrue(combat.IsArmed, "nenhuma ficou na mão");
        yield return Seconds(1f);
        AssertFree();
    }

    [UnityTest]
    public IEnumerator ShieldWaitsOnTheBack()
    {
        WeaponPickup pickup = Find("Espada e Escudo");
        pickup.Equip(combat);
        yield return Seconds(0.6f);
        Tap();
        yield return Seconds(1.2f);
        Transform shield = pickup.Weapon.offhand.transform, chest = animator.GetBoneTransform(HumanBodyBones.Chest);
        // Na postura de luta o tronco fica de lado e tombado: a frente sai dos ombros e da coluna
        Vector3 across = animator.GetBoneTransform(HumanBodyBones.RightUpperArm).position - animator.GetBoneTransform(HumanBodyBones.LeftUpperArm).position;
        Vector3 spine  = animator.GetBoneTransform(HumanBodyBones.Neck).position - animator.GetBoneTransform(HumanBodyBones.Hips).position;
        Vector3 local  = shield.position - chest.position;
        Assert.Less(Vector3.Dot(local, Vector3.Cross(across, spine).normalized), -0.05f, "o escudo não está nas costas");
        Assert.Less(local.magnitude, 0.7f, "o escudo ficou para trás");
        Assert.IsTrue(shield.GetComponent<Renderer>().enabled);
    }

    // Cada tecla tem um dono só, na cena que vai para o jogo
    [UnityTest]
    public IEnumerator EveryKeyHasOneJob()
    {
        KeyCode[] keys = { input.jumpKey, input.sprintKey, input.walkToggleKey, input.dodgeKey, input.dodgeAltKey, input.interactKey, input.dropKey, input.throwKey,
                           input.lockOnKey, input.switchTargetKey, input.launcherKey, input.rewindKey, input.crouchKey, input.guardKey };
        CollectionAssert.AllItemsAreUnique(keys);
        CollectionAssert.DoesNotContain(keys, KeyCode.None);
        CollectionAssert.IsEmpty(keys.Intersect(new[] { KeyCode.W, KeyCode.A, KeyCode.S, KeyCode.D, KeyCode.Escape, KeyCode.F2 }));
        CollectionAssert.AllItemsAreUnique(new[] { input.attackMouseButton, input.heavyMouseButton, input.lockOnMouseButton, input.guardMouseButton, input.dodgeMouseButton });
        Assert.AreEqual(KeyCode.Q, input.guardKey, "a barra da guarda diz Q");
        Assert.AreEqual(KeyCode.E, input.interactKey, "os avisos na tela dizem [E]");
        Assert.AreEqual(KeyCode.F, input.throwKey, "o aviso da arma diz [F]");
        yield return null;
    }

    // ---- Utilitários ----

    private static WeaponPickup Find(string weapon) => Object.FindObjectsByType<WeaponPickup>(FindObjectsSortMode.None).First(p => p.name == weapon);
    private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

    private void Tap()
    {
        input.ThrowPressed = true;
        input.ThrowHeld    = false;
    }

    private void Aim(Vector3 at)
    {
        Vector3 to = at - view.transform.position;
        Vector3 angles = Quaternion.LookRotation(to).eulerAngles;
        Set("yaw", angles.y);
        Set("pitch", Mathf.DeltaAngle(0f, angles.x));
        void Set(string field, float value) =>
            typeof(ThirdPersonCamera).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(view, value);
    }

    private void AssertFree()
    {
        Assert.AreEqual(WeaponThrow.Phase.None, throwing.Current, "o arremesso não terminou");
        Assert.IsFalse(movement.IsGuarding, "o corpo ficou preso de frente");
        Assert.IsFalse(movement.IsActionLocked, "o personagem ficou travado");
    }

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
        Vector3 local = Quaternion.Inverse(Quaternion.Euler(0f, view.transform.eulerAngles.y, 0f)) * wish;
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
