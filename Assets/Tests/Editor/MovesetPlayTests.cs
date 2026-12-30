using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

// Conjuntos de golpes jogados na cena real: cada golpe acerta na distância normal e dentro da janela, as
// sequências emendam, a arma vai e volta das costas mesmo interrompida, a postura de luta entra e sai, e os
// golpes dos inimigos conectam.
public class MovesetPlayTests
{
    private const string ScenePath = "Assets/Scenes/prototype.unity";
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    private static readonly string[] Weapons = { "Punhos", "Sword", "Espada Longa", "Espadao", "Adagas", "Espada e Escudo", "Espadas Duplas", "Alabarda", "Machados", "Machado de Guerra" };

    private PlayerCombat combat;
    private ThirdPersonController movement;
    private PlayerInputReader input;
    private Health health;
    private Animator animator;
    private WeaponDraw draw;
    private MotionMatchingLocomotion locomotion;
    private TrainingDummy dummy;
    private Vector3 dummyHome;
    private Quaternion dummyTurn;

    [UnitySetUp]
    public IEnumerator EnterScene()
    {
        EditorSceneManager.OpenScene(ScenePath);
        yield return new EnterPlayMode();
        Time.captureDeltaTime = 1f / 60f;
        yield return null;
        combat     = Object.FindFirstObjectByType<PlayerCombat>();
        movement   = combat.GetComponent<ThirdPersonController>();
        input      = combat.GetComponent<PlayerInputReader>();
        health     = combat.GetComponent<Health>();
        animator   = combat.GetComponent<Animator>();
        draw       = combat.GetComponent<WeaponDraw>();
        locomotion = combat.GetComponent<MotionMatchingLocomotion>();
        input.readHardware = false;
        input.Move = Vector2.zero;
        foreach (SparringAI ai in Object.FindObjectsByType<SparringAI>(FindObjectsSortMode.None))
            ai.enabled = false;
        dummy = GameObject.Find("TrainingDummy 1").GetComponent<TrainingDummy>();
        dummyHome = dummy.transform.position;
        dummyTurn = dummy.transform.rotation;
        dummy.Health.maxHealth = 1e6f;
        dummy.Health.ResetHealth();
        for (int i = 0; i < 90 && !movement.IsGrounded; i++)
            yield return null;
        Assert.IsTrue(movement.IsGrounded, "o player não chegou ao chão");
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

    private void Equip(string weapon)
    {
        foreach (WeaponPickup pickup in Object.FindObjectsByType<WeaponPickup>(FindObjectsSortMode.None))
            if (pickup.name == weapon)
                pickup.Equip(combat);
    }

    private static IEnumerable<(string slot, AttackData attack)> Attacks(WeaponMoveset set)
    {
        for (int i = 0; i < set.lightCombo.Length; i++) yield return ("leve " + (i + 1), set.lightCombo[i]);
        for (int i = 0; i < set.heavyCombo.Length; i++) yield return ("pesado " + (i + 1), set.heavyCombo[i]);
        for (int i = 0; i < set.delayedCombo.Length; i++) yield return ("pausa " + (i + 1), set.delayedCombo[i]);
        for (int i = 0; i < set.airCombo.Length; i++) yield return ("ar " + (i + 1), set.airCombo[i]);
        foreach (var item in new[] { ("lançador", set.launcher), ("queda", set.slam), ("mergulho", set.dive), ("investida", set.dashAttack), ("investida 2", set.dashAttackAlternate),
                                     ("estocada", set.stinger), ("carregado", set.charged), ("contra", set.counter), ("finalização", set.finisher),
                                     ("escorregando", set.slideAttack), ("parede", set.wallAttack) })
            if (item.Item2 != null && !string.IsNullOrEmpty(item.Item2.stateName))
                yield return item;
    }

    private void StartAttack(AttackData attack, string chain)
    {
        MethodInfo method = typeof(PlayerCombat).GetMethod("StartAttack", Private);
        Type chains = method.GetParameters()[1].ParameterType;
        method.Invoke(combat, new[] { attack, Enum.Parse(chains, chain), (object)0 });
    }

    // O boneco volta para o lugar, de pé, e o player para a frente dele
    private IEnumerator Ready(float distance, float height)
    {
        combat.ResetAction();
        for (int i = 0; i < 600 && !dummy.IsStanding; i++)
            yield return null;
        dummy.Health.ResetHealth();
        dummy.facePlayer = false;
        var body = dummy.GetComponent<CharacterController>();
        body.enabled = false;
        dummy.transform.SetPositionAndRotation(dummyHome, dummyTurn);
        body.enabled = true;
        movement.Teleport(dummyHome - dummyTurn * Vector3.forward * distance + Vector3.up * height, dummyTurn);
        yield return Frames(height > 0f ? 2 : 25);
    }

    // Cada golpe, do mais simples à finalização, na distância em que o jogo o usa: acerta, e só dentro da janela.
    // A pose do Animator tem de estar no mesmo ponto do relógio do golpe (senão a janela não vale nada).
    [UnityTest]
    public IEnumerator EveryAttackConnectsInsideItsWindow([ValueSource(nameof(Weapons))] string weapon)
    {
        Equip(weapon);
        yield return Frames(30);
        WeaponMoveset set = combat.CurrentMoveset;
        var problems = new List<string>();
        var hits = new List<float>();
        AttackData current = null;
        combat.HitLanded += (info, target) =>
        {
            if (target == dummy.Health && combat.CurrentAttack == current)
                hits.Add(combat.NormalizedTime);
        };
        int count = 0;
        foreach ((string slot, AttackData attack) in Attacks(set))
        {
            bool inAir = slot.StartsWith("ar") || slot == "parede";
            bool slam  = attack.IsSlam;
            bool runs  = attack.carrySpeed > 0f;
            float distance = slam ? 1.2f : inAir ? 1.3f : runs ? set.idealDistance + 1.5f : set.idealDistance + 0.4f;
            yield return Ready(distance, slam ? 3.5f : inAir ? 0.6f : 0f);
            hits.Clear();
            current = attack;
            StartAttack(attack, inAir ? "Air" : "Special");
            float drift = 0f;
            for (int i = 0; i < 2000 && combat.CurrentAttack == attack; i++)
            {
                yield return null;
                if (combat.CurrentAttack != attack || slam || animator.IsInTransition(0))
                    continue;
                AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(0);
                if (state.IsName(attack.stateName))
                    drift = Mathf.Max(drift, Mathf.Abs(state.normalizedTime - combat.NormalizedTime));
            }
            count++;
            bool outside = !slam && hits.Any(t => !attack.hitWindows.Any(w => t >= w.x - 0.001f && t <= w.y + 0.08f));
            string line = $"{weapon} {slot} ({attack.name}): {hits.Count}/{attack.hitWindows.Length} acertos em {string.Join(" ", hits.Select(t => t.ToString("F2")))}, desvio {drift:F3}";
            Debug.Log("GOLPE " + line);
            if (hits.Count * 2 < attack.hitWindows.Length || hits.Count == 0) problems.Add("não acertou: " + line);
            if (outside) problems.Add("fora da janela: " + line);
            // até um quadro e meio: o Animator é lido depois do relógio do golpe
            if (drift * attack.Duration > 1.5f / 60f * Mathf.Max(1f, attack.rhythm.y)) problems.Add("Animator fora de compasso: " + line);
        }
        Assert.Greater(count, 14);
        Assert.IsEmpty(problems, string.Join("\n", problems));
    }

    // Golpes de vários pacotes, um só chão: a sola não entra no piso em nenhum passo fundo
    [UnityTest]
    public IEnumerator FeetStayOutOfTheFloor([ValueSource(nameof(Weapons))] string weapon)
    {
        Equip(weapon);
        yield return Frames(30);
        var feet = new[] { (HumanBodyBones.LeftFoot, 0.09f), (HumanBodyBones.RightFoot, 0.09f), (HumanBodyBones.LeftToes, 0.025f), (HumanBodyBones.RightToes, 0.025f) };
        var problems = new List<string>();
        foreach ((string slot, AttackData attack) in Attacks(combat.CurrentMoveset))
        {
            if (slot.StartsWith("ar") || slot == "parede" || attack.IsSlam)
                continue;
            yield return Ready(combat.CurrentMoveset.idealDistance + 0.4f, 0f);
            // O lançador tira o corpo do chão: mede contra o piso, não contra o personagem
            float floor = movement.transform.position.y;
            StartAttack(attack, "Special");
            float deepest = 0f, at = 0f;
            for (int i = 0; i < 400 && combat.CurrentAttack == attack; i++)
            {
                yield return null;
                if (!movement.IsGrounded)
                    continue;
                foreach ((HumanBodyBones bone, float skin) in feet)
                {
                    float sunk = floor - (animator.GetBoneTransform(bone).position.y - skin);
                    if (sunk > deepest) (deepest, at) = (sunk, combat.NormalizedTime);
                }
            }
            Debug.Log($"PE {weapon} {slot} ({attack.name}): {deepest * 100f:F1} cm em {at:F2}");
            if (deepest > 0.035f)
                problems.Add($"{slot} {attack.name}: {deepest * 100f:F1} cm no chão em {at:F2}");
        }
        Assert.IsEmpty(problems, string.Join("\n", problems));
    }

    private static readonly HumanBodyBones[] Joints =
    {
        HumanBodyBones.Hips, HumanBodyBones.Chest, HumanBodyBones.Head, HumanBodyBones.LeftHand, HumanBodyBones.RightHand,
        HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot, HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg,
    };

    // As sequências saem inteiras com cliques repetidos, e a troca de golpe não é um salto: no quadro da
    // emenda nenhuma junta anda mais do que anda no meio dos próprios golpes
    [UnityTest]
    public IEnumerator SequencesFlowWithoutPoseJumps([ValueSource(nameof(Weapons))] string weapon)
    {
        Equip(weapon);
        yield return Frames(30);
        WeaponMoveset set = combat.CurrentMoveset;
        yield return Flow(weapon + " leve", new string('L', set.lightCombo.Length), set.lightCombo);
        yield return Flow(weapon + " pesada", new string('P', set.heavyCombo.Length), set.heavyCombo);
    }

    // Trocar de botão no meio segue o golpe cuja pose continua a do anterior, sem salto
    [UnityTest]
    public IEnumerator SwitchingButtonsFollowsTheBlade()
    {
        Equip("Sword");
        yield return Frames(30);
        AttackData[] l = combat.CurrentMoveset.lightCombo, p = combat.CurrentMoveset.heavyCombo;
        yield return Flow("espada trocando", "LLLPLP", new[] { l[0], l[1], l[2], p[1], l[2], p[1] });
        yield return Flow("espada do giro", "PLLLLP", new[] { p[0], l[0], l[1], l[2], l[3], p[1] });
        yield return Flow("espada do ciclone", "PPPL", new[] { p[0], p[1], p[2], l[1] });
    }

    // Uma letra por golpe: L = leve, P = pesado
    private IEnumerator Flow(string label, string buttons, AttackData[] attacks)
    {
        combat.ResetAction();
        movement.Teleport(movement.transform.position + Vector3.up * 0.05f, Quaternion.identity);
        yield return Frames(30);
        var played = new List<string>();
        int sinceStart = 99;
        Action<AttackData, int> started = (a, i) => { played.Add(a.stateName); sinceStart = 0; };
        combat.AttackStarted += started;
        var last = new Vector3[Joints.Length];
        var fastest = new float[Joints.Length];
        float atJunction = 0f;
        HumanBodyBones worst = HumanBodyBones.Hips;
        for (int f = 0; f < 900 && played.Count <= attacks.Length; f++)
        {
            if (played.Count < attacks.Length)
            {
                if (buttons[played.Count] == 'L') combat.RequestAttack(); else combat.RequestHeavy();
            }
            else if (!combat.IsAttacking)
                break;
            yield return null;
            sinceStart++;
            for (int j = 0; j < Joints.Length; j++)
            {
                Vector3 p = movement.transform.InverseTransformPoint(animator.GetBoneTransform(Joints[j]).position);
                float step = f == 0 ? 0f : (p - last[j]).magnitude;
                last[j] = p;
                if (played.Count < 2 || Time.timeScale < 0.99f)
                    continue;
                if (sinceStart > 3)
                    fastest[j] = Mathf.Max(fastest[j], step);
                else if (step > atJunction)
                {
                    atJunction = step;
                    worst = Joints[j];
                }
            }
        }
        combat.AttackStarted -= started;
        float inside = fastest[Array.IndexOf(Joints, worst)];
        Debug.Log($"EMENDA {label}: {string.Join(" > ", played)} | na emenda {atJunction:F2} m/quadro ({worst}), no meio {inside:F2}");
        Assert.AreEqual(attacks.Select(a => a.stateName), played.Take(attacks.Length), label + ": sequência errada");
        Assert.Less(atJunction, Mathf.Max(0.36f, inside), label + ": salto de pose na emenda");
    }

    // ---- Sacar e guardar ----

    private float HandDistance(MeleeWeapon weapon) =>
        Vector3.Distance(weapon.transform.TransformPoint(weapon.mainHandGrip), HandGrip(weapon));

    // Onde o cabo fica com a arma na mão: a pegada do WeaponPickup
    private Vector3 HandGrip(MeleeWeapon weapon)
    {
        Transform hand = animator.GetBoneTransform(HumanBodyBones.RightHand);
        var pickup = weapon.GetComponent<WeaponPickup>();
        var grip = Matrix4x4.TRS(pickup.handPositionOffset, Quaternion.Euler(pickup.handRotationOffset), weapon.transform.localScale);
        return (hand.localToWorldMatrix * grip).MultiplyPoint3x4(weapon.mainHandGrip);
    }

    private bool Visible(MeleeWeapon weapon) => weapon.GetComponentsInChildren<MeshRenderer>().Any(r => r.enabled);

    private void AssertPlaces(string when)
    {
        MeleeWeapon held = combat.Weapon;
        if (held != null)
        {
            Assert.IsTrue(Visible(held), when + ": a arma da mão está invisível");
            Assert.Less(HandDistance(held), 0.02f, when + ": a arma não está na mão");
        }
        foreach (MeleeWeapon w in combat.Arsenal)
        {
            if (w == held)
                continue;
            Assert.AreEqual(w == draw.Stowed, Visible(w), when + ": " + w.name + " devia aparecer só se estiver nas costas");
            if (w == draw.Stowed)
                Assert.Greater(HandDistance(w), 0.25f, when + ": a arma guardada ficou na mão");
        }
        Assert.IsFalse(draw.IsMoving, when + ": a troca não terminou");
        Assert.AreEqual(1f, draw.HandWeight, 1e-3f, when);
    }

    [UnityTest]
    public IEnumerator DrawingAndSheathingMovesTheWeapon([Values(false, true)] bool running)
    {
        Equip("Sword");
        yield return Frames(40);
        Equip("Adagas");
        yield return Frames(40);
        AssertPlaces("depois de pegar as duas");
        input.Move = running ? Vector2.up : Vector2.zero;
        yield return Frames(40);
        foreach (int slot in new[] { 2, 1, 2, 3, 4, 5, 2, 1 })
        {
            MeleeWeapon before = combat.Weapon;
            combat.SwitchToSlot(slot);
            if (combat.Weapon == before)
                continue; // arma que não está no arsenal
            float maxUpper = 0f;
            for (int i = 0; i < 70; i++)
            {
                yield return null;
                maxUpper = Mathf.Max(maxUpper, locomotion.UpperBodyWeight);
                Assert.IsTrue(movement.InFreeLocomotion, "a troca prendeu o player");
            }
            Assert.Greater(maxUpper, 0.9f, "a animação de sacar não tocou");
            AssertPlaces($"atalho {slot}, correndo {running}");
        }
    }

    [UnityTest]
    public IEnumerator InterruptedDrawKeepsTheWeaponInHand([Values("golpe", "esquiva", "dano", "pulo", "retrocesso", "outra troca")] string interruption)
    {
        Equip("Sword");
        yield return Frames(30);
        Equip("Adagas");
        yield return Frames(90);
        int sword = combat.Arsenal.First(w => w.name == "Sword").slot, daggers = combat.Arsenal.First(w => w.name == "Adagas").slot;
        var rewind = combat.GetComponent<TimeRewind>();
        // Em vários pontos da troca: guardando, no meio, sacando
        foreach (int wait in new[] { 3, 12, 18, 26 })
        {
            combat.SwitchToSlot(combat.Weapon.name == "Sword" ? daggers : sword);
            yield return Frames(wait);
            Assert.IsTrue(draw.IsMoving, "a troca acabou antes da hora: " + wait);
            switch (interruption)
            {
                case "golpe": combat.RequestAttack(); break;
                case "esquiva": combat.RequestDodge(); break;
                case "dano":
                    health.TakeDamage(new DamageInfo { amount = 1f, direction = Vector3.forward, knockback = 0.3f });
                    break;
                case "pulo": input.JumpPressed = true; break;
                case "outra troca": combat.SwitchToSlot(1); yield return Frames(4); combat.SwitchToSlot(sword); break;
                case "retrocesso":
                    rewind.AddCharge(100f);
                    input.RewindHeld = true;
                    yield return Frames(6);
                    Assert.IsTrue(rewind.IsRewinding, "o retrocesso não começou");
                    input.RewindHeld = false;
                    break;
            }
            yield return Frames(interruption == "outra troca" ? 80 : 8);
            if (interruption != "outra troca")
            {
                Assert.IsFalse(draw.IsMoving, $"{interruption} não cortou a troca ({wait})");
                Assert.Less(HandDistance(combat.Weapon), 0.03f, $"{interruption} ({wait}): a arma não voltou para a mão");
            }
            yield return Frames(150);
            for (int i = 0; i < 300 && !movement.InFreeLocomotion; i++)
                yield return null;
            AssertPlaces($"{interruption} no quadro {wait}");
        }
    }

    // ---- Postura parada ----

    [UnityTest]
    public IEnumerator FightingStanceEntersAndLeaves([ValueSource(nameof(Weapons))] string weapon)
    {
        Equip(weapon);
        yield return Frames(30);
        WeaponMoveset set = combat.CurrentMoveset;
        FieldInfo until = typeof(PlayerCombat).GetField("combatUntil", Private);
        until.SetValue(combat, -1f);
        yield return Frames(60);
        Assert.IsNull(draw.Stance, "postura de luta fora de luta");
        until.SetValue(combat, Time.time + 60f);
        yield return Frames(60);
        Assert.AreEqual(set.combatIdleState, draw.Stance);
        Assert.AreEqual(draw.stanceWeight, locomotion.UpperBodyWeight, 0.02f);
        Assert.IsTrue(animator.GetCurrentAnimatorStateInfo(animator.GetLayerIndex("UpperBody")).IsName(set.combatIdleState), "o estado não tocou");
        health.TakeDamage(new DamageInfo { amount = health.maxHealth * 0.8f, direction = Vector3.forward });
        yield return Frames(150);
        Assert.AreEqual(set.tiredState, draw.Stance, "vida baixa");
        input.Move = Vector2.up;
        yield return Frames(20);
        Assert.IsNull(draw.Stance, "andando, a postura continuou");
        Assert.Less(locomotion.UpperBodyWeight, 0.01f);
        input.Move = Vector2.zero;
        yield return Frames(70);
        Assert.IsNotNull(draw.Stance);
        combat.RequestAttack();
        yield return Frames(10);
        Assert.IsTrue(combat.IsAttacking);
        Assert.Less(locomotion.UpperBodyWeight, 0.01f, "a postura ficou por cima do golpe");
        combat.ResetAction();
        movement.Teleport(movement.transform.position + Vector3.up * 6f, movement.transform.rotation);
        yield return Frames(30);
        Assert.IsFalse(movement.IsGrounded);
        Assert.AreEqual(weapon == "Punhos" ? null : draw.airState, draw.Stance, "no ar");
        // golpe no ar: a volta à pose tem clipe próprio, e só depois vem a pose
        if (weapon != "Punhos")
        {
            StartAttack(set.airCombo[0], "Air");
            for (int i = 0; i < 200 && combat.IsAttacking; i++)
                yield return null;
            movement.Teleport(movement.transform.position + Vector3.up * 8f, movement.transform.rotation);
            yield return Frames(12);
            Assert.AreEqual(draw.airRecoverState, draw.Stance, "depois do golpe no ar");
        }
        yield return Frames(150);
        Assert.AreNotEqual(draw.airState, draw.Stance, "no chão, a pose do ar continuou");
    }

    // ---- Inimigos ----

    [UnityTest]
    public IEnumerator EnemyStrikesConnect([Values("Comum", "Ágil", "Bruto")] string profile)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Inimigo.prefab");
        movement.Teleport(dummyHome + Vector3.up * 0.05f, Quaternion.identity);
        dummy.gameObject.SetActive(false);
        yield return Frames(20);
        GameObject enemy = Object.Instantiate(prefab, movement.transform.position + Vector3.forward * 2.3f, Quaternion.Euler(0f, 180f, 0f));
        enemy.name = profile;
        var ai = enemy.GetComponent<SparringAI>();
        ai.aggressive = false;
        ai.damage = 1f;
        ai.cooldown = Vector2.zero;
        ai.telegraphTime = 0.1f;
        yield return Frames(10);
        EnemyMoveset set = enemy.GetComponent<EnemyStyle>().Current;
        Assert.AreEqual(profile, set.profile);
        Assert.AreEqual(set.attacks.Length, ai.attacks.Length);
        var anim = enemy.GetComponent<Animator>();
        Assert.IsTrue(set.guards.Any(g => anim.GetCurrentAnimatorStateInfo(0).IsName(g.state) || anim.GetNextAnimatorStateInfo(0).IsName(g.state)), "sem guarda própria");

        var problems = new List<string>();
        foreach (EnemyMoveset.Strike strike in set.attacks)
        {
            SparringAI.AttackOption single = EnemyStyle.Convert(strike);
            single.chained = false;
            ai.SetAttacks(new[] { single });
            health.ResetHealth();
            for (int i = 0; i < 300 && !(movement.InFreeLocomotion && health.CanBeHit); i++)
                yield return null;
            movement.Teleport(enemy.transform.position + enemy.transform.forward * 2.3f, Quaternion.LookRotation(-enemy.transform.forward));
            yield return Frames(10);
            bool hurt = false;
            Action<DamageInfo> onHurt = _ => hurt = true;
            combat.Hurt += onHurt;
            ai.aggressive = true;
            Transform hand = anim.GetBoneTransform(HumanBodyBones.RightHand), left = anim.GetBoneTransform(HumanBodyBones.LeftHand);
            Vector3 lastHand = hand.position, lastLeft = left.position;
            float inWindow = 0f, peak = 0f, start = -1f;
            for (int i = 0; i < 400; i++)
            {
                yield return null;
                float speed = Mathf.Max((hand.position - lastHand).magnitude, (left.position - lastLeft).magnitude);
                lastHand = hand.position;
                lastLeft = left.position;
                if (!ai.IsAttacking)
                {
                    if (start >= 0f)
                        break;
                    continue;
                }
                ai.aggressive = false;
                if (start < 0f)
                    start = Time.time;
                float n = (Time.time - start) * strike.speed / strike.clip.length;
                peak = Mathf.Max(peak, speed);
                if (n >= strike.hitWindow.x - 0.03f && n <= strike.hitWindow.y + 0.03f)
                    inWindow = Mathf.Max(inWindow, speed);
            }
            combat.Hurt -= onHurt;
            string line = $"{profile} {strike.name} ({strike.state}, {strike.kind}): acertou {hurt}, mão {inWindow * 60f:F1} m/s na janela de {peak * 60f:F1}";
            Debug.Log("INIMIGO " + line);
            if (!hurt || start < 0f) problems.Add(line);
        }
        Assert.IsEmpty(problems, string.Join("\n", problems));
        Object.Destroy(enemy);
    }

    // O Ágil bate e salta para trás; encostado numa parede, fica onde está
    [UnityTest]
    public IEnumerator AgileEnemyHopsBackAfterStriking([Values(false, true)] bool cornered)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Inimigo.prefab");
        dummy.gameObject.SetActive(false);
        Vector3 origin = new Vector3(0f, 80f, 400f);
        GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        floor.transform.position = origin + Vector3.down * 0.5f;
        floor.transform.localScale = new Vector3(40f, 1f, 40f);
        GameObject wall = cornered ? GameObject.CreatePrimitive(PrimitiveType.Cube) : null;
        movement.Teleport(origin + Vector3.up * 0.05f, Quaternion.identity);
        yield return Frames(20);
        GameObject enemy = Object.Instantiate(prefab, origin + Vector3.forward * 1.9f, Quaternion.Euler(0f, 180f, 0f));
        enemy.name = "Ágil";
        var ai = enemy.GetComponent<SparringAI>();
        ai.damage = 0.01f;
        ai.chase = true;
        ai.telegraphTime = 0.1f;
        yield return Frames(5);
        Assert.IsNotEmpty(ai.retreatState, "sem salto para trás");
        ai.retreatChance = 1f;
        var anim = enemy.GetComponent<Animator>();
        bool struck = false, hopped = false;
        float from = 0f, far = 0f;
        // De longe (mais de 3 m) ele não recua: espera um golpe que termine perto
        for (int i = 0; i < (cornered ? 900 : 3600); i++)
        {
            health.Invulnerable = true; // sem levar dano, o player não é empurrado para longe dele
            yield return null;
            struck |= ai.IsAttacking;
            if (cornered)
            {
                // Parede sempre 1,2 m atrás dele, para onde quer que ele tenha andado
                wall.transform.SetPositionAndRotation(enemy.transform.position + Vector3.up * 1.5f - enemy.transform.forward * 1.4f, enemy.transform.rotation);
                wall.transform.localScale = new Vector3(4f, 3f, 0.4f);
                Physics.SyncTransforms();
            }
            Vector3 gap = enemy.transform.position - movement.transform.position;
            gap.y = 0f;
            bool now = anim.GetNextAnimatorStateInfo(0).IsName(ai.retreatState) || anim.GetCurrentAnimatorStateInfo(0).IsName(ai.retreatState);
            if (now && !hopped)
                (hopped, from) = (true, gap.magnitude);
            if (now)
                far = Mathf.Max(far, gap.magnitude);
            if (hopped && !now)
                break;
        }
        Debug.Log($"RECUO encurralado {cornered}: bateu {struck}, saltou {hopped}, de {from:F2} a {far:F2} m");
        Assert.IsTrue(struck, "não atacou");
        Assert.AreEqual(!cornered, hopped);
        if (hopped)
            Assert.Greater(far - from, 1.5f, "saltou sem sair do lugar");
    }

    [UnityTest]
    public IEnumerator EnemiesReactAndDieInTheirOwnWay([Values("Comum", "Ágil", "Bruto")] string profile)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Inimigo.prefab");
        GameObject enemy = Object.Instantiate(prefab, dummyHome + Vector3.up * 0.1f, Quaternion.identity);
        dummy.gameObject.SetActive(false);
        enemy.name = profile;
        enemy.GetComponent<SparringAI>().aggressive = false;
        var body = enemy.GetComponent<TrainingDummy>();
        body.facePlayer = false;
        body.armored = profile == "Bruto";
        body.respawns = false;
        body.Health.maxHealth = 1000f;
        body.Health.ResetHealth();
        yield return Frames(30);
        EnemyMoveset set = enemy.GetComponent<EnemyStyle>().Current;
        var anim = enemy.GetComponent<Animator>();
        string Playing()
        {
            AnimatorStateInfo now = anim.IsInTransition(0) ? anim.GetNextAnimatorStateInfo(0) : anim.GetCurrentAnimatorStateInfo(0);
            var all = set.hitFront.Concat(set.hitHeavy).Concat(set.deaths).Concat(set.guards).Append(set.hitBack).Append(set.hitLeft).Append(set.hitRight).Append(set.shrug);
            return all.Where(p => !string.IsNullOrEmpty(p.state)).FirstOrDefault(p => now.IsName(p.state)).state;
        }
        var seen = new HashSet<string>();
        for (int i = 0; i < 4; i++)
        {
            body.Health.TakeDamage(new DamageInfo { amount = 1f, direction = -enemy.transform.forward, knockback = 0.05f, heavy = i >= 2 });
            yield return Frames(4);
            string state = Playing();
            Debug.Log($"REACAO {profile} golpe {i} {(i >= 2 ? "forte" : "leve")}: {state}");
            Assert.IsNotNull(state);
            if (i >= 2)
                CollectionAssert.Contains(set.hitHeavy.Select(p => p.state).ToArray(), state);
            else if (body.armored)
                Assert.AreEqual(set.shrug.state, state);
            else
                CollectionAssert.Contains(set.hitFront.Select(p => p.state).ToArray(), state);
            seen.Add(state);
            yield return Frames(90);
        }
        body.Health.TakeDamage(new DamageInfo { amount = 5000f, direction = -enemy.transform.forward, knockback = 0.3f });
        yield return Frames(5);
        CollectionAssert.Contains(set.deaths.Select(p => p.state).ToArray(), Playing());
        yield return Frames(115); // 2 s ao todo: a arena conta com o corpo fora nesse tempo
        Assert.IsTrue(enemy == null, "não sumiu em 2 s depois de morrer");
    }
}

// Conferência dos assets, sem abrir a cena
public class MovesetContentTests
{
    private const string Rpg = "Assets/ExplosiveLLC/RPG Character Mecanim Animation Pack FREE/Animations/";

    private static T[] All<T>() where T : Object =>
        AssetDatabase.FindAssets("t:" + typeof(T).Name).Select(g => AssetDatabase.LoadAssetAtPath<T>(AssetDatabase.GUIDToAssetPath(g))).ToArray();

    private static Dictionary<string, Motion> States(string controller, int layer = 0)
    {
        var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(controller);
        return ctrl.layers[layer].stateMachine.states.ToDictionary(s => s.state.name, s => s.state.motion);
    }

    private static IEnumerable<(string where, AttackData attack)> Attacks(WeaponMoveset set)
    {
        foreach (FieldInfo field in typeof(WeaponMoveset).GetFields())
        {
            object value = field.GetValue(set);
            if (value is AttackData one && !string.IsNullOrEmpty(one.stateName))
                yield return (field.Name, one);
            else if (value is AttackData[] many)
                for (int i = 0; i < many.Length; i++)
                    yield return ($"{field.Name}[{i}]", many[i]);
        }
    }

    [Test]
    public void AttackTimesAreInOrder()
    {
        foreach (WeaponMoveset set in All<WeaponMoveset>())
            foreach ((string where, AttackData a) in Attacks(set))
            {
                string label = $"{set.displayName} {where} {a.name}";
                Assert.IsNotNull(a.clip, label);
                Assert.IsNotEmpty(a.hitWindows, label);
                Assert.Greater(a.FirstHitWindowStart, a.chainStart, label + ": entra depois do corte");
                Assert.GreaterOrEqual(a.comboTime, a.LastHitWindowEnd - 1e-3f, label + ": emenda antes de o corte acabar");
                Assert.GreaterOrEqual(a.recoveryTime, a.comboTime - 1e-3f, label);
                Assert.Greater(a.endTime, a.recoveryTime, label);
                foreach (Vector2 w in a.hitWindows)
                    Assert.GreaterOrEqual((w.y - w.x) * a.Duration, 0.03f, label + ": janela curta demais");
                if (a.branchTo == 0)
                    continue;
                AttackData[] other = where.StartsWith("leve") ? set.heavyCombo : set.lightCombo;
                Assert.LessOrEqual(a.branchTo, other.Length, label + ": continua num golpe que não existe");
                Assert.Greater(other[a.branchTo - 1].FirstHitWindowStart, a.branchStart, label + ": a troca entra depois do corte");
            }
    }

    // O ritmo redistribui o tempo: contínuo, e quase não muda a hora de emendar
    [Test]
    public void RhythmIsContinuousAndKeepsTheLength()
    {
        foreach (WeaponMoveset set in All<WeaponMoveset>())
            foreach ((string where, AttackData a) in Attacks(set))
            {
                float last = AttackRhythm.Rate(a, 0f), seconds = 0f;
                const int steps = 2000;
                for (int i = 1; i <= steps; i++)
                {
                    float n = i / (float)steps, rate = AttackRhythm.Rate(a, n);
                    Assert.Greater(rate, 0.2f, $"{set.displayName} {where} em {n}");
                    Assert.Less(rate, 3f, $"{set.displayName} {where} em {n}");
                    Assert.Less(Mathf.Abs(rate - last), 0.12f, $"{set.displayName} {where}: degrau em {n}");
                    if (n <= a.comboTime)
                        seconds += 1f / rate / steps;
                    last = rate;
                }
                Assert.AreEqual(a.comboTime, seconds, a.comboTime * 0.12f, $"{set.displayName} {where}: o ritmo mudou a duração");
            }
    }

    [Test]
    public void EnemyStatesExistWithTheirClips()
    {
        var states = States("Assets/Animations/SparringDummy.controller");
        var paced = AssetDatabase.LoadAssetAtPath<AnimatorController>("Assets/Animations/SparringDummy.controller").layers[0].stateMachine.states
            .Select(s => s.state).Where(s => s.speedParameterActive && s.speedParameter == "AttackSpeed").Select(s => s.name).ToHashSet();
        EnemyMoveset[] sets = All<EnemyMoveset>();
        CollectionAssert.AreEquivalent(new[] { "Comum", "Ágil", "Bruto" }, sets.Select(s => s.profile));
        foreach (EnemyMoveset set in sets)
        {
            foreach (EnemyMoveset.Strike s in set.attacks)
            {
                Assert.AreEqual(states[s.state], s.clip, set.profile + " " + s.name);
                Assert.IsTrue(paced.Contains(s.state), $"{set.profile} {s.name}: o estado ignora o ritmo do golpe (AttackSpeed)");
                Assert.Less(s.hitWindow.x, s.hitWindow.y, set.profile + " " + s.name);
            }
            foreach (EnemyMoveset.Pose p in Poses(set))
                Assert.AreEqual(states[p.state], p.clip, set.profile + " " + p.state);
            Assert.IsTrue(states.ContainsKey(set.moveState), set.moveState);
        }
    }

    private static IEnumerable<EnemyMoveset.Pose> Poses(EnemyMoveset set) =>
        set.guards.Concat(set.hitFront).Concat(set.hitHeavy).Concat(set.deaths)
           .Append(set.hitBack).Append(set.hitLeft).Append(set.hitRight).Append(set.shrug).Append(set.stunned).Append(set.retreat).Where(p => !string.IsNullOrEmpty(p.state));

    // Todo clipe de combate baixado tem um papel: golpe, postura, sacar/guardar, inimigo ou reação. O registro
    // (USO) é a tabela clipe por clipe.
    [Test]
    public void EveryCombatClipHasARole()
    {
        var uses = new Dictionary<string, List<string>>();
        void Use(Object clip, string where)
        {
            if (clip == null)
                return;
            string path = AssetDatabase.GetAssetPath(clip);
            if (path.EndsWith("slash5-queda.anim")) path = "Assets/EEJANAI_Team/FreeSwordAnimations/Animations/slash5.anim";
            if (path.EndsWith("slash9-aereo.anim")) path = "Assets/EEJANAI_Team/FreeSwordAnimations/Animations/slash9.anim";
            if (!uses.TryGetValue(path, out List<string> list))
                uses[path] = list = new List<string>();
            if (!list.Contains(where))
                list.Add(where);
        }
        void UseMotion(Motion motion, string where)
        {
            if (motion is BlendTree tree)
                foreach (ChildMotion child in tree.children)
                    UseMotion(child.motion, where);
            else
                Use(motion, where);
        }

        var upper = States("Assets/Animations/PlayerCombo.controller", 1);
        foreach (WeaponMoveset set in All<WeaponMoveset>())
        {
            foreach ((string where, AttackData a) in Attacks(set))
            {
                Use(a.clip, set.displayName + " " + where);
                Use(a.recoveryClip, set.displayName + " recuperação");
            }
            foreach ((string name, string state) in new[] { ("em luta", set.combatIdleState), ("em alerta", set.alertState), ("cansado", set.tiredState) })
                UseMotion(upper[state], $"{set.displayName} parado {name}");
        }
        UseMotion(upper["Stance-Aerial"], "armado no ar, em luta");
        UseMotion(upper["Stance-AerialRec"], "volta à pose depois de golpe no ar");
        UseMotion(upper["WeaponSheath"], "guardar a arma");
        foreach (KeyValuePair<string, Motion> s in States("Assets/Animations/PlayerCombo.controller").Concat(upper).Where(s => s.Key.StartsWith("TH-")))
            UseMotion(s.Value, "arremesso " + s.Key);
        UseMotion(upper["WeaponUnsheath"], "sacar a arma");
        var enemyStates = States("Assets/Animations/SparringDummy.controller");
        foreach (EnemyMoveset set in All<EnemyMoveset>())
        {
            foreach (EnemyMoveset.Strike s in set.attacks)
                Use(s.clip, $"inimigo {set.profile} golpe {s.name} ({s.kind})");
            foreach (EnemyMoveset.Pose p in Poses(set))
                Use(p.clip, $"inimigo {set.profile} {p.state}");
            UseMotion(enemyStates[set.moveState], $"inimigo {set.profile} correndo");
            if (!string.IsNullOrEmpty(set.getUpState))
                UseMotion(enemyStates[set.getUpState], $"inimigo {set.profile} levantando");
        }
        foreach (string state in new[] { "Launch", "AirIdle", "AirHitL", "AirHitR", "AirFall", "AirFallLoop", "FallImpact", "KnockbackFly", "KipUp", "GetUp", "Knockdown" })
            UseMotion(enemyStates[state], "inimigos " + state);

        var folders = new[]
        {
            "Assets/EEJANAI_Team/FreeSwordAnimations/Animations", Rpg + "2Hand-Sword", Rpg + "Unarmed",
            "Assets/Kevin Iglesias/Human Animations/Animations/Male/Combat", "Assets/Kevin Iglesias/Human Animations/Animations/Female/Combat",
            "Assets/Animations/Quaternius", "Assets/Animations/Combate",
        };
        // Locomoção, pulo e idles soltos não são de combate; o dano do player é escolhido pela defesa
        string[] notCombat = { "-Run-Forward.", "-Run-Forward-Left", "-Run-Forward-Right", "-Run-Backward", "-Run-Left", "-Run-Right", "-Strafe-", "-Walk", "-Jump", "Unarmed-Fall", "Sword-Fall", "-Land",
                               "DiveRoll", "-Idle-Static", "Hand-Sword-Idle.", "Q-Walk", "Q-Jog", "Q-Sprint", "Q-DoubleJump" };
        // A luta desarmada passou a ser a dos pacotes Brawler e Martial Art: estes são os socos e chutes de antes
        string[] retired = { "Unarmed-Attack-", "Unarmed-Idle.", "Q-Punch-Cross", "Q-Punch-Jab", "Q-Melee-Uppercut" };
        // Do pacote de arremesso só entra o que serve para armas: bola, o próprio bumerangue e as cópias femininas não
        string[] notWeapons = { "ThrowBall", "ThrowBoomerang01_R.", "ThrowBoomerang01_R - Hold", "HumanF@Throw", "CombatDeath01" };
        var missing = new List<string>();
        foreach (string folder in folders)
            foreach (string file in Directory.GetFiles(folder, "*.*", SearchOption.AllDirectories)
                         .Where(f => f.EndsWith(".anim") || f.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase)))
            {
                string path = file.Replace('\\', '/');
                if (!uses.TryGetValue(path, out List<string> list))
                {
                    bool combat = !notCombat.Concat(retired).Concat(notWeapons).Any(path.Contains);
                    Debug.Log($"USO {(combat ? "FALTA" : "fora ")} {Path.GetFileNameWithoutExtension(path)}");
                    if (combat)
                        missing.Add(path);
                    continue;
                }
                Debug.Log($"USO {Path.GetFileNameWithoutExtension(path)}: {string.Join("; ", list)}");
            }
        Assert.IsEmpty(missing, "clipes de combate sem papel:\n" + string.Join("\n", missing));
    }
}
