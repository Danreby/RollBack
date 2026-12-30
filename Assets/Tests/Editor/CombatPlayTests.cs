using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

// Testes do combate e do movimento na cena real, em Play Mode, com o input simulado.
// Rodar: Window > General > Test Runner > EditMode.
public class CombatPlayTests
{
    private const string ScenePath = "Assets/Scenes/prototype.unity";

    private PlayerCombat combat;
    private ThirdPersonController movement;
    private PlayerInputReader input;
    private Health health;
    private Animator animator;
    private TrainingDummy dummy;

    [UnitySetUp]
    public IEnumerator EnterScene()
    {
        EditorSceneManager.OpenScene(ScenePath);
        yield return new EnterPlayMode();
        Time.captureDeltaTime = 1f / 60f; // tempo determinístico, independente da máquina
        yield return null;

        combat   = Object.FindFirstObjectByType<PlayerCombat>();
        movement = combat.GetComponent<ThirdPersonController>();
        input    = combat.GetComponent<PlayerInputReader>();
        health   = combat.GetComponent<Health>();
        animator = combat.GetComponent<Animator>();
        input.readHardware = false;
        input.Move = Vector2.zero;
        foreach (SparringAI ai in Object.FindObjectsByType<SparringAI>(FindObjectsSortMode.None))
            ai.enabled = false; // ninguém ataca o player durante os testes
        dummy = GameObject.Find("TrainingDummy 1").GetComponent<TrainingDummy>();
        for (int i = 0; i < 90 && !movement.IsGrounded; i++)
            yield return null;
        Assert.IsTrue(movement.IsGrounded, "o player não chegou ao chão");
    }

    private static readonly string[] Weapons = { "Punhos", "Sword", "Espada Longa", "Espadao", "Adagas", "Espada e Escudo", "Espadas Duplas", "Alabarda", "Machados", "Machado de Guerra" };

    // Jogado como o jogador faz: Q lança o boneco, o player sobe junto (ou pula, com os punhos) e clica no ar
    [UnityTest]
    public IEnumerator LauncherIntoAirComboKeepsHitting([ValueSource(nameof(Weapons))] string weapon)
    {
        foreach (WeaponPickup pickup in Object.FindObjectsByType<WeaponPickup>(FindObjectsSortMode.None))
            if (pickup.name == weapon)
                pickup.Equip(combat);
        movement.Teleport(dummy.transform.position - dummy.transform.forward * 1.7f, Quaternion.LookRotation(dummy.transform.forward));
        yield return Frames(40);
        var names = new List<string>();
        dummy.Health.Damaged += info => names.Add(movement.IsGrounded ? "chao" : "ar");
        combat.RequestLauncher();
        float dummyTop = 0f, playerTop = 0f, ground = movement.transform.position.y;
        // A pausa do impacto corre em tempo real: conta o tempo do jogo, não os frames
        float end = Time.time + 2.2f;
        bool jumped = false, jumps = !combat.CurrentMoveset.launcher.verticalRootMotion;
        for (int i = 0; i < 3000 && Time.time < end; i++)
        {
            // Quem lança do chão pula atrás do boneco
            if (jumps && names.Count > 0 && movement.IsGrounded && !jumped && i % 10 == 0)
                input.JumpPressed = true;
            jumped |= names.Count > 0 && !movement.IsGrounded;
            if (names.Count > 0 && !movement.IsGrounded && i % 4 == 0)
                combat.RequestAttack();
            yield return null;
            dummyTop = Mathf.Max(dummyTop, dummy.transform.position.y - ground);
            playerTop = Mathf.Max(playerTop, movement.transform.position.y - ground);
        }
        string summary = $"{weapon}: {names.Count} acertos ({string.Join(" ", names)}), boneco subiu {dummyTop:F1} m, player {playerTop:F1} m";
        Debug.Log("COMBO " + summary);
        Assert.Greater(dummyTop, 1f, "o lançador não levantou o boneco. " + summary);
        Assert.Less(playerTop, 7f, "a subida disparou. " + summary);
        Assert.GreaterOrEqual(names.FindAll(n => n == "ar").Count, 3, "o combo aéreo não encaixou. " + summary);
    }

    // O primeiro golpe que sai de uma corrida embalada bate mais forte e gasta parte do embalo
    [UnityTest]
    public IEnumerator FirstStrikeSpendsMomentum()
    {
        var momentum = combat.GetComponent<Momentum>();
        var damage   = new float[2];
        float hit    = 0f;
        dummy.Health.Damaged += info => { if (hit <= 0f) hit = info.amount; };
        for (int run = 0; run < 2; run++)
        {
            Vector3 way = dummy.transform.forward;
            movement.Teleport(dummy.transform.position - way * 9f, Quaternion.LookRotation(way));
            yield return Frames(30);
            hit = 0f;
            bool struck = false;
            float end = Time.time + 4f;
            while (Time.time < end && hit <= 0f)
            {
                Vector3 local = Quaternion.Inverse(Quaternion.Euler(0f, Camera.main.transform.eulerAngles.y, 0f)) * (dummy.transform.position - movement.transform.position);
                input.Move       = struck ? Vector2.zero : new Vector2(local.x, local.z).normalized;
                input.SprintHeld = !struck;
                if (!struck && new Vector2(local.x, local.z).magnitude < 3f)
                {
                    struck = true;
                    momentum.Clear();
                    yield return null;
                    if (run == 1)
                        foreach (string move in new[] { "a", "b", "c" })
                            momentum.Gain(move, 0.3f);
                    combat.RequestAttack();
                }
                yield return null;
            }
            Assert.Greater(hit, 0f, "o golpe não acertou o boneco");
            damage[run] = hit;
            input.SprintHeld = false;
            input.Move       = Vector2.zero;
            if (run == 1)
                Assert.Less(momentum.Amount, 0.6f, "o golpe não gastou embalo");
            yield return Frames(120);
        }
        Assert.Greater(damage[1], damage[0] * 1.4f, "chegar embalado não deixa o golpe mais forte");
    }

    // A gravidade fraca do combo aéreo valia também na subida do pulo: atacar logo após pular fazia voar a 9 m
    [UnityTest]
    public IEnumerator AttackWhileRisingDoesNotFly()
    {
        float ground = movement.transform.position.y, top = 0f;
        input.JumpPressed = true;
        yield return Frames(3);
        Assert.IsFalse(movement.IsGrounded, "não pulou");
        for (int i = 0; i < 180; i++)
        {
            if (i % 8 == 0)
                combat.RequestAttack();
            yield return null;
            top = Mathf.Max(top, movement.transform.position.y - ground);
        }
        Assert.Greater(top, movement.jumpHeight * 0.8f); // cada golpe aéreo ainda dá um pequeno impulso, por isso a folga abaixo
        Assert.Less(top, movement.jumpHeight + 2f, "atacar na subida do pulo aumentou demais a altura");
    }

    // O modo aprendido acumulava erro com o player parado: em 45 s um pé subia a 2 m
    [UnityTest]
    public IEnumerator IdlePoseStaysOnTheGround()
    {
        var locomotion = combat.GetComponent<MotionMatchingLocomotion>();
        foreach (var mode in new[] { MotionMatchingLocomotion.Mode.MotionMatching, MotionMatchingLocomotion.Mode.LearnedMotionMatching })
        {
            locomotion.mode = mode;
            for (int f = 0; f < 1800; f++)
            {
                yield return null;
                if (f < 60)
                    continue;
                foreach (var bone in new[] { HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot })
                {
                    float height = animator.GetBoneTransform(bone).position.y - movement.transform.position.y;
                    Assert.Less(height, 0.4f, $"{mode}: {bone} saiu do chão com o player parado (frame {f})");
                }
            }
        }
    }

    // Nenhum membro dá um salto entre dois frames ao arrancar, pular e parar
    [UnityTest]
    public IEnumerator VisibleLimbsDoNotPop()
    {
        Animator model = animator;
        var bones = new[] { HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm,
                            HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg };
        var last = new Quaternion[bones.Length];
        for (int f = 0; f < 240; f++)
        {
            input.Move = f < 160 ? Vector2.up : Vector2.zero;
            input.SprintHeld = f > 60;
            if (f == 100 || f == 118 || f == 200)
                input.JumpPressed = true;
            yield return null;
            for (int i = 0; i < bones.Length; i++)
            {
                Quaternion rotation = model.GetBoneTransform(bones[i]).rotation;
                if (f > 0)
                    Assert.Less(Quaternion.Angle(last[i], rotation), 75f, $"{bones[i]} deu um salto no frame {f}");
                last[i] = rotation;
            }
        }
    }

    // Ângulo de dobra (0 = membro reto) no modelo visível
    private static float Bend(Animator model, HumanBodyBones upper, HumanBodyBones lower, HumanBodyBones end)
    {
        Vector3 joint = model.GetBoneTransform(lower).position;
        return 180f - Vector3.Angle(model.GetBoneTransform(upper).position - joint, model.GetBoneTransform(end).position - joint);
    }

    // Andar e correr como gente: joelho que estica, cotovelo que não trava, ritmo humano, quadril contra
    // os ombros e o peso do corpo subindo e descendo pouco
    [UnityTest]
    public IEnumerator GaitLooksHuman([Values(true, false)] bool walking)
    {
        Animator model = animator;
        MoveAway(60f);
        GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        floor.transform.localScale = new Vector3(400f, 1f, 400f);
        floor.transform.position   = movement.transform.position + Vector3.down * 0.6f;
        input.Move     = Vector2.up;
        input.WalkHeld = walking;
        yield return Frames(120);

        const int Count = 240;
        float kneeMin = 180f, elbowMin = 180f, hipsLow = float.MaxValue, hipsHigh = float.MinValue, twist = 0f;
        int steps = 0;
        float lastGap = 0f;
        for (int f = 0; f < Count; f++)
        {
            yield return null;
            Transform root = movement.transform;
            Vector3 Local(HumanBodyBones bone) => root.InverseTransformPoint(model.GetBoneTransform(bone).position);
            kneeMin  = Mathf.Min(kneeMin, Bend(model, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot));
            elbowMin = Mathf.Min(elbowMin, Bend(model, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand));
            float hips = Local(HumanBodyBones.Hips).y;
            hipsLow  = Mathf.Min(hipsLow, hips);
            hipsHigh = Mathf.Max(hipsHigh, hips);
            twist += (Local(HumanBodyBones.LeftUpperLeg).z - Local(HumanBodyBones.RightUpperLeg).z)
                     * (Local(HumanBodyBones.LeftUpperArm).z - Local(HumanBodyBones.RightUpperArm).z);
            float gap = Local(HumanBodyBones.LeftFoot).z - Local(HumanBodyBones.RightFoot).z;
            if (f > 0 && gap * lastGap < 0f)
                steps++;
            lastGap = gap;
        }
        float cadence = steps * 60f * 60f / Count;
        Debug.Log($"ritmo {cadence:F0} passos/min, joelho {kneeMin:F0}°, cotovelo {elbowMin:F0}°, quadril sobe {(hipsHigh - hipsLow) * 100f:F0} cm");
        Assert.Less(kneeMin, 25f, "o joelho nunca estica");
        Assert.Greater(elbowMin, 15f, "o braço está esticado feito boneco");
        Assert.Less(hipsHigh - hipsLow, 0.2f, "o corpo quica demais");
        Assert.Less(twist, 0f, "o quadril gira junto com os ombros");
        Assert.That(cadence, walking ? Is.InRange(95f, 135f) : Is.InRange(135f, 180f), "ritmo dos passos");
    }

    // A disparada tem uma silhueta só dela: corpo inclinado, joelho alto, passada larga e braços contra as pernas
    [UnityTest]
    public IEnumerator SprintLooksFast([Values("Punhos", "Sword", "Adagas")] string weapon,
        [Values(MotionMatchingLocomotion.Mode.MotionMatching, MotionMatchingLocomotion.Mode.LearnedMotionMatching)] MotionMatchingLocomotion.Mode mode)
    {
        var locomotion = combat.GetComponent<MotionMatchingLocomotion>();
        locomotion.mode = mode;
        foreach (WeaponPickup pickup in Object.FindObjectsByType<WeaponPickup>(FindObjectsSortMode.None))
            if (pickup.name == weapon)
                pickup.Equip(combat);
        Animator body = animator;
        MoveAway(60f);
        GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        floor.transform.localScale = new Vector3(400f, 1f, 400f);
        floor.transform.position   = movement.transform.position + Vector3.down * 0.6f;
        input.Move       = Vector2.up;
        input.SprintHeld = true;
        yield return Frames(200);

        const int Count = 120;
        float lean = 0f, arms = 0f, stride = 0f, knee = -10f;
        for (int f = 0; f < Count; f++)
        {
            yield return new WaitForEndOfFrame();
            Transform root = movement.transform;
            Vector3 Local(HumanBodyBones bone) => root.InverseTransformPoint(body.GetBoneTransform(bone).position);
            Vector3 spine = Local(HumanBodyBones.Neck) - Local(HumanBodyBones.Hips);
            lean  += Mathf.Atan2(spine.z, spine.y) * Mathf.Rad2Deg / Count;
            arms += (Local(HumanBodyBones.LeftHand).z - Local(HumanBodyBones.RightHand).z) * (Local(HumanBodyBones.LeftFoot).z - Local(HumanBodyBones.RightFoot).z) / Count;
            knee  = Mathf.Max(knee, Local(HumanBodyBones.LeftLowerLeg).y - Local(HumanBodyBones.LeftUpperLeg).y);
            stride = Mathf.Max(stride, Mathf.Abs(Local(HumanBodyBones.LeftFoot).z - Local(HumanBodyBones.RightFoot).z));
        }
        float speed = movement.PlanarVelocity.magnitude;
        Assert.AreEqual(mode, locomotion.mode, "o banco está sem as redes treinadas");
        Debug.Log($"DISPARADA {mode} {weapon} {speed:F1} m/s, inclinação {lean:F0}°, braços x pernas {arms:F2}, joelho {knee:F2} m do quadril, pés {stride:F2} m");
        Assert.Greater(speed, 12f);
        Assert.That(lean, Is.InRange(8f, 50f), "inclinação do corpo");
        Assert.Less(arms, 0f, "os braços deveriam ir contra as pernas");
        Assert.Greater(knee, -0.25f, "o joelho não sobe");
        Assert.Greater(stride, 1.1f, "passada curta");
    }

    // O manequim é a pele do próprio esqueleto: é o único corpo desenhado e a arma fica na mão dele
    [UnityTest]
    public IEnumerator MannequinWearsTheSkeleton([Values("Sword", "Adagas")] string weapon)
    {
        var bodies = new List<SkinnedMeshRenderer>();
        foreach (SkinnedMeshRenderer r in combat.GetComponentsInChildren<SkinnedMeshRenderer>())
            if (r.enabled)
                bodies.Add(r);
        Assert.AreEqual(1, bodies.Count, "deveria haver só um corpo visível");
        Assert.AreEqual("Manequim", bodies[0].name);
        foreach (Transform bone in bodies[0].bones)
            Assert.IsTrue(bone != null && bone.IsChildOf(combat.transform), "osso do manequim fora do esqueleto");
        foreach (WeaponPickup pickup in Object.FindObjectsByType<WeaponPickup>(FindObjectsSortMode.None))
            if (pickup.name == weapon)
                pickup.Equip(combat);
        yield return Frames(60);
        for (int f = 0; f < 150; f++)
        {
            input.Move       = f < 100 ? Vector2.up : Vector2.zero;
            input.SprintHeld = f > 50;
            if (f == 120)
                input.JumpPressed = true;
            yield return new WaitForEndOfFrame();
            MeleeWeapon held = combat.Weapon;
            float gap = Vector3.Distance(held.transform.TransformPoint(held.mainHandGrip), animator.GetBoneTransform(HumanBodyBones.RightMiddleProximal).position);
            Assert.Less(gap, 0.2f, $"a arma saiu da mão no frame {f}");
        }
    }

    [UnityTearDown]
    public IEnumerator LeaveScene()
    {
        Time.captureDeltaTime = 0f;
        Time.timeScale = 1f;
        TestSteps.Forget();
        yield return new ExitPlayMode();
    }

    private static IEnumerator Frames(int count)
    {
        for (int i = 0; i < count; i++)
            yield return null;
    }

    // Longe dos bonecos, para nada interferir
    private void MoveAway(float height = 0f)
    {
        Vector3 p = movement.transform.position;
        movement.Teleport(p + Vector3.up * height, movement.transform.rotation);
    }

    private static DamageInfo Damage(float amount, HitReaction reaction = HitReaction.Normal)
    {
        return new DamageInfo { amount = amount, direction = Vector3.forward, knockback = 0.3f, reaction = reaction };
    }

    [UnityTest]
    public IEnumerator InvulnerabilityEndsAfterGetUp()
    {
        health.TakeDamage(Damage(health.maxHealth * 2f));
        Assert.IsTrue(combat.IsStaggered);
        yield return null;
        Assert.IsTrue(health.Invulnerable, "caído deveria ser invencível");
        for (int i = 0; i < 900 && combat.IsStaggered; i++)
            yield return null;
        Assert.IsFalse(combat.IsStaggered, "não levantou");
        yield return Frames(Mathf.CeilToInt(combat.hurtInvulnerability * 60f) + 5);
        Assert.IsTrue(health.CanBeHit, "continuou invencível depois de levantar");
    }

    [UnityTest]
    public IEnumerator HitDuringAirComboRestoresGravity()
    {
        MoveAway(4f);
        yield return Frames(3);
        combat.RequestAttack();
        yield return Frames(3);
        Assert.IsTrue(combat.IsAirAttacking, "o golpe aéreo não saiu");
        Assert.Less(movement.GravityScale, 0.5f);
        health.TakeDamage(Damage(1f));
        Assert.AreEqual(1f, movement.GravityScale, 1e-4f);
        for (int i = 0; i < 90 && !movement.IsGrounded; i++)
            yield return null;
        Assert.IsTrue(movement.IsGrounded, "ficou flutuando depois de apanhar");
    }

    [UnityTest]
    public IEnumerator SlamHitsEachTargetOnce()
    {
        Vector3 beside = dummy.transform.position - dummy.transform.forward * 1.2f;
        movement.Teleport(beside + Vector3.up * 3.5f, Quaternion.LookRotation(dummy.transform.forward));
        yield return Frames(2);
        var hits = new Dictionary<Health, int>();
        combat.HitLanded += (info, target) => hits[target] = hits.TryGetValue(target, out int n) ? n + 1 : 1;
        combat.RequestHeavy();
        for (int i = 0; i < 240 && (i < 5 || combat.IsBusy); i++)
            yield return null;
        Assert.IsTrue(hits.ContainsKey(dummy.Health), "a queda não acertou o boneco");
        foreach (KeyValuePair<Health, int> pair in hits)
            Assert.AreEqual(1, pair.Value, pair.Key.name + " apanhou mais de uma vez");
    }

    [UnityTest]
    public IEnumerator JumpAnimationStartsImmediatelyFromAttackExit()
    {
        combat.RequestAttack();
        yield return Frames(2);
        Assert.IsTrue(combat.IsAttacking);
        input.Move = Vector2.up;
        for (int i = 0; i < 180 && combat.IsBusy; i++)
            yield return null; // sai do golpe andando: Animator em transição para Locomotion
        input.JumpPressed = true;
        yield return Frames(3);
        AnimatorStateInfo next = animator.IsInTransition(0) ? animator.GetNextAnimatorStateInfo(0) : animator.GetCurrentAnimatorStateInfo(0);
        Assert.IsTrue(next.IsName("JumpBegin"), "a animação do pulo não começou junto com o pulo");
    }

    [UnityTest]
    public IEnumerator CeilingStopsAscent()
    {
        GameObject roof = GameObject.CreatePrimitive(PrimitiveType.Cube);
        roof.transform.localScale = new Vector3(6f, 0.5f, 6f);
        roof.transform.position = movement.transform.position + Vector3.up * 3.2f;
        yield return Frames(2);
        input.JumpPressed = true;
        float highest = float.MinValue;
        bool wentUp = false;
        for (int i = 0; i < 20; i++)
        {
            yield return null;
            wentUp |= movement.VerticalVelocity > 1f;
            highest = Mathf.Max(highest, movement.transform.position.y);
        }
        Assert.IsTrue(wentUp, "não pulou");
        Assert.LessOrEqual(movement.VerticalVelocity, 0.01f, "continuou empurrando o teto");
    }

    [UnityTest]
    public IEnumerator FallingOffMapReturnsToSafeGround()
    {
        Vector3 safe = movement.transform.position;
        yield return Frames(40);
        movement.Controller.enabled = false;
        movement.transform.position = safe + new Vector3(4000f, 0f, 4000f);
        movement.Controller.enabled = true;
        for (int i = 0; i < 300; i++)
        {
            yield return null;
            if (Vector3.Distance(movement.transform.position, safe) < 5f)
                yield break;
        }
        Assert.Fail("continuou caindo fora do mapa");
    }

    [UnityTest]
    public IEnumerator KillingDownedDummyKeepsPose()
    {
        dummy.Health.TakeDamage(Damage(1f, HitReaction.Knockback));
        yield return Frames(40);
        Assert.IsTrue(dummy.IsDown);
        Animator a = dummy.GetComponent<Animator>();
        int before = a.GetCurrentAnimatorStateInfo(0).fullPathHash;
        dummy.Health.TakeDamage(Damage(dummy.Health.maxHealth * 2f));
        yield return Frames(3);
        Assert.IsTrue(dummy.Health.IsDead);
        Assert.IsFalse(a.IsInTransition(0), "repetiu a queda");
        Assert.AreEqual(before, a.GetCurrentAnimatorStateInfo(0).fullPathHash);
        for (int i = 0; i < 600 && !dummy.IsStanding; i++)
            yield return null;
        Assert.IsTrue(dummy.IsStanding && dummy.Health.CanBeHit, "o boneco não voltou");
    }

    [UnityTest]
    public IEnumerator PausedGameKeepsPoseFinite()
    {
        Time.timeScale = 0f;
        yield return Frames(5);
        Time.timeScale = 1f;
        yield return Frames(5);
        foreach (Transform t in movement.GetComponentsInChildren<Transform>())
        {
            Vector3 p = t.position;
            Quaternion q = t.rotation;
            Assert.IsFalse(float.IsNaN(p.x + p.y + p.z + q.x + q.y + q.z + q.w), t.name + " virou NaN com o jogo pausado");
        }
    }

    [UnityTest]
    public IEnumerator CameraStaysNearPlayerOnHitches()
    {
        input.Move = Vector2.up;
        input.SprintHeld = true;
        yield return Frames(60);
        Time.captureDeltaTime = 0.25f; // engasgos de 4 FPS
        yield return Frames(12);
        Time.captureDeltaTime = 1f / 60f;
        yield return Frames(5);
        ThirdPersonCamera cam = Object.FindFirstObjectByType<ThirdPersonCamera>();
        Vector3 d = cam.transform.position - movement.transform.position;
        Assert.IsFalse(float.IsNaN(d.x + d.y + d.z));
        Assert.Less(d.magnitude, 25f, "a câmera foi arremessada");
    }
}

// Conteúdo dos movesets e física do cabelo: não precisa abrir a cena.
public class CombatContentTests
{
    private static IEnumerable<WeaponMoveset> Movesets()
    {
        foreach (string guid in AssetDatabase.FindAssets("t:WeaponMoveset"))
            yield return AssetDatabase.LoadAssetAtPath<WeaponMoveset>(AssetDatabase.GUIDToAssetPath(guid));
    }

    private static IEnumerable<AttackData> Attacks(WeaponMoveset set)
    {
        foreach (AttackData a in set.lightCombo) yield return a;
        foreach (AttackData a in set.heavyCombo) yield return a;
        foreach (AttackData a in set.airCombo) yield return a;
        yield return set.launcher;
        yield return set.slam;
        yield return set.dive;
        yield return set.dashAttack;
    }

    [Test]
    public void EveryWeaponHasLauncherAirAndSlam()
    {
        foreach (WeaponMoveset set in Movesets())
        {
            Assert.IsNotEmpty(set.launcher.stateName, set.displayName + " sem lançador");
            Assert.IsNotEmpty(set.airCombo, set.displayName + " sem combo aéreo");
            Assert.IsNotEmpty(set.slam.stateName, set.displayName + " sem golpe de queda");
        }
    }

    [Test]
    public void EveryAttackStateExistsWithItsClip()
    {
        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>("Assets/Animations/PlayerCombo.controller");
        var states = new Dictionary<string, Motion>();
        foreach (ChildAnimatorState child in controller.layers[0].stateMachine.states)
            states[child.state.name] = child.state.motion;
        foreach (WeaponMoveset set in Movesets())
            foreach (AttackData attack in Attacks(set))
            {
                if (string.IsNullOrEmpty(attack.stateName))
                    continue;
                string label = set.displayName + " / " + attack.name;
                Assert.IsTrue(states.ContainsKey(attack.stateName), label + ": estado inexistente");
                Assert.IsNotNull(attack.clip, label + ": sem clipe");
                Assert.AreEqual(states[attack.stateName], attack.clip, label + ": clipe diferente do estado (a duração sairia errada)");
            }
    }

    // Os FBX da Quaternius são gerados por script; um arquivo recusado pela Unity fica sem clipe
    [Test]
    public void EveryQuaterniusFbxHasItsClip()
    {
        string[] files = System.IO.Directory.GetFiles("Assets/Animations/Quaternius", "*.fbx");
        Assert.IsNotEmpty(files);
        foreach (string file in files)
        {
            string path = file.Replace('\\', '/');
            bool hasClip = false;
            foreach (Object asset in AssetDatabase.LoadAllAssetRepresentationsAtPath(path))
                hasClip |= asset is AnimationClip clip && clip.length > 0.1f;
            Assert.IsTrue(hasClip, path + " não foi importado (arquivo corrompido?)");
        }
    }

    // Balança uma mecha a 30, 60 e 144 FPS: o resultado tem de ser parecido
    [Test]
    public void SpringBoneMatchesAcrossFrameRates()
    {
        float reference = Swing(60);
        Assert.AreEqual(reference, Swing(30), 6f);
        Assert.AreEqual(reference, Swing(144), 6f);
    }

    [Test]
    public void SpringBoneSurvivesZeroDeltaTime()
    {
        GameObject root = CreateSpring(out UnityChan.SpringBone bone);
        bone.UpdateSpring(0f);
        bone.UpdateSpring(1f / 60f);
        Quaternion q = bone.transform.rotation;
        Object.DestroyImmediate(root);
        Assert.IsFalse(float.IsNaN(q.x + q.y + q.z + q.w));
    }

    private static GameObject CreateSpring(out UnityChan.SpringBone bone)
    {
        var root = new GameObject("root");
        root.AddComponent<UnityChan.SpringManager>();
        var boneGo = new GameObject("bone");
        boneGo.transform.SetParent(root.transform, false);
        var tip = new GameObject("tip");
        tip.transform.SetParent(boneGo.transform, false);
        tip.transform.localPosition = new Vector3(-0.2f, 0f, 0f);
        bone = boneGo.AddComponent<UnityChan.SpringBone>();
        bone.child = tip.transform;
        bone.colliders = new UnityChan.SpringCollider[0];
        bone.stiffnessForce = 0.0166f;
        bone.springForce = Vector3.zero;
        const System.Reflection.BindingFlags Hidden = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        typeof(UnityChan.SpringBone).GetMethod("Awake", Hidden).Invoke(bone, null);
        typeof(UnityChan.SpringBone).GetMethod("Start", Hidden).Invoke(bone, null);
        return root;
    }

    private static float Swing(int fps)
    {
        GameObject root = CreateSpring(out UnityChan.SpringBone bone);
        // Anda 2 m/s para o lado por meio segundo; mede o ângulo da mecha
        for (int i = 0; i < fps / 2; i++)
        {
            root.transform.position += Vector3.forward * (2f / fps);
            bone.UpdateSpring(1f / fps);
        }
        float angle = Quaternion.Angle(Quaternion.identity, bone.transform.localRotation);
        Object.DestroyImmediate(root);
        return angle;
    }
}
