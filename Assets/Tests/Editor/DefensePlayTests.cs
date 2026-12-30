using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

// Guarda, aparo, energia, contra-ataque, golpes dos inimigos, postura, finalização e reações de dano, em
// Play Mode na cena real, com o input simulado. O player é levado para um piso alto e vazio, para paredes
// e beiradas serem só as que cada teste põe.
public class DefensePlayTests
{
    private const string ScenePath = "Assets/Scenes/prototype.unity";
    private static readonly Vector3 Stage = new Vector3(0f, 80f, 400f);
    private static readonly string[] Weapons = { "Punhos", "Sword", "Espada Longa", "Espadao", "Adagas", "Espada e Escudo", "Espadas Duplas", "Alabarda", "Machados", "Machado de Guerra" };

    private PlayerCombat combat;
    private PlayerDefense defense;
    private CombatEnergy energy;
    private Finisher finisher;
    private GhostStep ghost;
    private ThirdPersonController movement;
    private PlayerInputReader input;
    private Health health;
    private TimeRewind rewind;
    private Animator animator;
    private ArenaDirector arena;

    [UnitySetUp]
    public IEnumerator EnterScene()
    {
        EditorSceneManager.OpenScene(ScenePath);
        yield return new EnterPlayMode();
        Time.captureDeltaTime = 1f / 60f;
        Random.InitState(7);
        yield return null;
        combat   = Object.FindFirstObjectByType<PlayerCombat>();
        defense  = combat.GetComponent<PlayerDefense>();
        energy   = combat.GetComponent<CombatEnergy>();
        finisher = combat.GetComponent<Finisher>();
        ghost    = combat.GetComponent<GhostStep>();
        movement = combat.GetComponent<ThirdPersonController>();
        input    = combat.GetComponent<PlayerInputReader>();
        health   = combat.GetComponent<Health>();
        rewind   = combat.GetComponent<TimeRewind>();
        animator = combat.GetComponent<Animator>();
        arena    = Object.FindFirstObjectByType<ArenaDirector>();
        input.readHardware = false;
        foreach (SparringAI ai in Object.FindObjectsByType<SparringAI>(FindObjectsSortMode.None))
            ai.enabled = false;
        Block(new Vector3(0f, -0.5f, 0f), new Vector3(60f, 1f, 60f));
        movement.Teleport(Stage + Vector3.up * 0.05f, Quaternion.identity);
        for (int i = 0; i < 90 && !movement.IsGrounded; i++)
            yield return null;
        yield return Frames(20);
        Assert.IsTrue(movement.IsGrounded, "o player não chegou ao chão");
    }

    [UnityTearDown]
    public IEnumerator LeaveScene()
    {
        Time.captureDeltaTime = 0f;
        TestSteps.Forget();
        yield return new ExitPlayMode();
    }

    // ---- Guarda ----

    [UnityTest]
    public IEnumerator GuardRaisesFastAndWalksFacingEnemy([ValueSource(nameof(Weapons))] string weapon)
    {
        Equip(weapon);
        SparringAI enemy = Enemy(4f, false);
        yield return Frames(40);
        int layer = animator.GetLayerIndex("UpperBody");
        PressGuard(true);
        yield return Frames(6);
        Assert.IsTrue(defense.IsGuarding, "a guarda não subiu em 0,1 s");
        Assert.Greater(animator.GetLayerWeight(layer), 0.9f, "os braços ainda não chegaram à guarda");

        // Anda para o lado, devagar, sem tirar os olhos do inimigo
        input.Move = Vector2.right;
        yield return Frames(30);
        Vector3 before = movement.transform.position;
        yield return Frames(30);
        float speed = Vector3.Distance(before, movement.transform.position) / 0.5f;
        Assert.That(speed, Is.InRange(1f, defense.guardSpeed + 0.4f), "velocidade andando em guarda");
        Assert.Less(Vector3.Angle(movement.transform.forward, ToEnemy(enemy)), 20f, "não encara o inimigo");
        Assert.Greater(animator.GetLayerWeight(layer), 0.9f, "a guarda caiu andando");

        input.Move = Vector2.zero;
        input.GuardHeld = false;
        yield return Frames(25);
        Assert.IsFalse(defense.IsGuarding);
        Assert.Less(animator.GetLayerWeight(layer), 0.1f, "o tronco ficou preso na guarda");
    }

    [UnityTest]
    public IEnumerator GuardBlocksFrontOnly()
    {
        SparringAI enemy = Enemy(2.2f, false);
        PressGuard(true);
        yield return Frames(40); // bem depois da janela do aparo
        float life = health.Current, before = energy.Current;
        Vector3 place = movement.transform.position;
        Strike(enemy, 20f, ToPlayer(enemy));
        Assert.AreEqual(PlayerDefense.Result.Blocked, defense.LastResult);
        Assert.AreEqual(20f * defense.blockedDamage, life - health.Current, 0.1f, "dano pela guarda");
        Assert.Less(energy.Current, before, "bloquear não gastou energia");
        yield return Frames(20);
        Assert.IsFalse(combat.IsStaggered, "bloqueando não deveria cambalear");
        Assert.IsTrue(defense.IsGuarding, "a guarda caiu ao bloquear");
        Assert.That(Vector3.Distance(place, movement.transform.position), Is.InRange(0.05f, 0.8f), "empurrão do bloqueio");

        yield return Frames(40);
        life = health.Current;
        Strike(enemy, 20f, movement.transform.forward); // pelas costas
        Assert.AreEqual(PlayerDefense.Result.Hit, defense.LastResult);
        Assert.AreEqual(20f, life - health.Current, 0.1f, "a guarda segurou um golpe pelas costas");
        Assert.IsTrue(combat.IsStaggered);
    }

    [UnityTest]
    public IEnumerator GuardCancelsAttackRecovery()
    {
        Equip("Sword");
        yield return Frames(40);
        input.AttackPressed = true;
        yield return Frames(2);
        AttackData attack = combat.CurrentMoveset.lightCombo[0];
        yield return Frames(Mathf.CeilToInt(attack.Duration * attack.LastHitWindowEnd * 60f) + 2);
        PressGuard(true);
        yield return Frames(4);
        Assert.IsTrue(defense.IsGuarding, "a recuperação do golpe segurou a guarda");
        // E da guarda sai golpe na hora
        input.AttackPressed = true;
        yield return Frames(3);
        Assert.IsTrue(combat.IsBusy, "o golpe não saiu da guarda");
        Assert.IsFalse(defense.IsGuarding);
    }

    [UnityTest]
    public IEnumerator EmptyEnergyBreaksGuard()
    {
        SparringAI enemy = Enemy(2.2f, false);
        PressGuard(true);
        yield return Frames(40);
        energy.Set(5f);
        float life = health.Current;
        Strike(enemy, 20f, ToPlayer(enemy));
        Assert.AreEqual(PlayerDefense.Result.Broken, defense.LastResult);
        Assert.AreEqual(20f * defense.brokenDamage, life - health.Current, 0.1f);
        yield return Frames(3);
        Assert.IsTrue(combat.IsStaggered, "a quebra não abriu o player");
        Assert.IsFalse(defense.IsGuarding);
        yield return Frames(90);
        Assert.IsFalse(combat.IsStaggered, "ficou preso na quebra");
        Assert.GreaterOrEqual(energy.Current, defense.energyAfterBreak - 1f, "a energia não voltou");
        Assert.IsTrue(defense.IsGuarding, "segurando o botão, a guarda deveria voltar");
    }

    [UnityTest]
    public IEnumerator EnergyRules()
    {
        Equip("Sword");
        SparringAI enemy = Enemy(1.8f, false);
        enemy.GetComponent<Health>().maxHealth = 1000f;
        enemy.GetComponent<Health>().ResetHealth();
        yield return Frames(40);
        energy.Set(50f);
        input.HeavyPressed = true;
        yield return Frames(3);
        Assert.AreEqual(50f - energy.heavyCost, energy.Current, 0.6f, "golpe pesado");
        yield return Frames(160);
        energy.Set(20f);
        input.AttackPressed = true;
        float highest = 0f;
        for (int i = 0; i < 40; i++)
        {
            yield return null;
            highest = Mathf.Max(highest, energy.Current);
        }
        Assert.Greater(highest, 20f + energy.lightHitGain - 0.5f, "golpe leve que acerta deveria devolver energia");
        // Parado, volta sozinha
        energy.Set(10f);
        yield return Frames(180);
        Assert.Greater(energy.Current, 20f, "não voltou sozinha");
    }

    // ---- Aparo ----

    [UnityTest]
    public IEnumerator ParryNeedsTiming()
    {
        SparringAI enemy = Enemy(2.2f, false);
        yield return Frames(20);
        energy.Set(50f);
        PressGuard(false);
        yield return Frames(6); // 0,1 s antes: dentro da janela
        float life = health.Current;
        Strike(enemy, 20f, ToPlayer(enemy));
        Assert.AreEqual(PlayerDefense.Result.Parried, defense.LastResult);
        Assert.AreEqual(life, health.Current, "aparo não tira vida");
        Assert.Greater(energy.Current, 65f, "aparo devolve energia");

        yield return Frames(60);
        PressGuard(true);
        yield return Frames(16); // 0,27 s: cedo demais, vira bloqueio
        Strike(enemy, 20f, ToPlayer(enemy));
        Assert.AreEqual(PlayerDefense.Result.Blocked, defense.LastResult, "aparou fora do tempo");
    }

    [UnityTest]
    public IEnumerator MashingShrinksParryWindow()
    {
        SparringAI enemy = Enemy(2.2f, false);
        yield return Frames(20);
        for (int i = 0; i < 4; i++)
        {
            PressGuard(true);
            yield return Frames(8);
        }
        Strike(enemy, 10f, ToPlayer(enemy)); // 0,13 s depois do último aperto: seria aparo se não martelasse
        Assert.AreEqual(PlayerDefense.Result.Blocked, defense.LastResult, "apertar sem parar garantiu o aparo");
        // Esperou um pouco: a janela inteira volta
        input.GuardHeld = false;
        yield return Frames(45);
        PressGuard(false);
        yield return Frames(8);
        Strike(enemy, 10f, ToPlayer(enemy));
        Assert.AreEqual(PlayerDefense.Result.Parried, defense.LastResult, "a janela não voltou");
    }

    [UnityTest]
    public IEnumerator ParryOpensRealEnemy([Values(SparringAI.AttackKind.Common, SparringAI.AttackKind.Blue)] SparringAI.AttackKind kind)
    {
        SparringAI enemy = Enemy(2f, true, Only(ProfileAttacks("Comum"), kind));
        EnemyPosture posture = enemy.GetComponent<EnemyPosture>();
        yield return ParryNext(enemy);
        Assert.AreEqual(PlayerDefense.Result.Parried, defense.LastResult, "não aparou o golpe de verdade");
        Assert.AreEqual(health.maxHealth, health.Current);
        Assert.IsTrue(posture.Dummy.IsOpen, "o inimigo não abriu");
        Assert.Less(posture.Normalized, 0.6f, "o aparo tirou pouca postura");
        yield return Frames(6);
        Assert.IsTrue(InState(enemy.GetComponent<Animator>(), "Parried"), "sem a animação de aparado");
        yield return Frames(66);
        Assert.IsTrue(InState(enemy.GetComponent<Animator>(), "Stunned"), "não ficou atordoado");
        yield return Frames(24); // 1,6 s depois do aparo
        Assert.IsTrue(posture.Dummy.IsOpen, "voltou cedo demais");
        yield return Frames(40);
        Assert.IsFalse(posture.Dummy.IsOpen, "ficou aberto demais");
    }

    // Aparar qualquer golpe da sequência acaba com ela: o inimigo fica atordoado e o próximo golpe não vem
    [UnityTest]
    public IEnumerator ParryEndsTheString([Values(0, 1, 2)] int parried)
    {
        SparringAI.AttackOption[] agile = ProfileAttacks("Ágil");
        SparringAI enemy = Enemy(2f, true, new[] { agile[0], agile[1], agile[2] });
        TrainingDummy dummy = enemy.GetComponent<TrainingDummy>();
        enemy.GetComponent<EnemyPosture>().Configure(500f);
        health.maxHealth = 1000f;
        health.ResetHealth();
        input.GuardHeld = parried > 0;      // os de antes param na guarda
        for (int i = 0; i < parried; i++)
        {
            yield return UntilImpact(enemy, 0.1f);
            for (int f = 0; f < 60 && enemy.TimeToImpact < 1f; f++)
                yield return null;
        }
        yield return ParryNext(enemy);
        Assert.AreEqual(PlayerDefense.Result.Parried, defense.LastResult, $"golpe {parried + 1} da sequência");
        float life = health.Current;
        Assert.IsTrue(dummy.IsOpen, "o aparo não atordoou");
        for (int i = 0; i < 100; i++)
        {
            yield return null;
            Assert.IsTrue(dummy.IsStunned, $"voltou a agir {i / 60f:F2} s depois do aparo");
        }
        Assert.AreEqual(life, health.Current, "o golpe seguinte veio mesmo assim");
    }

    // Atordoado pelo aparo, ele apanha sem armadura nem guarda
    [UnityTest]
    public IEnumerator ParriedEnemyCannotDefend([Values("Comum", "Ágil", "Bruto")] string profile)
    {
        SparringAI enemy = Enemy(1.8f, true, Only(ProfileAttacks(profile), SparringAI.AttackKind.Common));
        enemy.GetComponent<EnemyPosture>().Configure(500f);
        Health target = enemy.GetComponent<Health>();
        yield return ParryNext(enemy);
        Assert.AreEqual(PlayerDefense.Result.Parried, defense.LastResult);
        yield return Frames(30);
        float life = target.Current;
        target.TakeDamage(new DamageInfo { amount = 10f, direction = ToEnemy(enemy), point = enemy.transform.position + Vector3.up, source = movement.gameObject });
        Assert.AreEqual(life - 10f, target.Current, 0.01f, "defendeu atordoado");
    }

    // ---- Golpes dos inimigos ----

    [UnityTest]
    public IEnumerator GlintAlwaysComesTheSameTimeBefore([Values("Comum", "Ágil", "Bruto")] string profile)
    {
        health.maxHealth = 100000f;
        health.ResetHealth();
        EnemyProfile data = Profile(profile);
        SparringAI enemy = Enemy(2f, true, ProfileAttacks(profile));
        enemy.telegraphTime = data.telegraph;
        enemy.attackSpeed   = data.attackSpeed;
        int seen = DefenseEffects.GlintCount, checkedHits = 0;
        float glintAt = -1f, life = health.Current;
        for (int i = 0; i < 1800 && checkedHits < 8; i++)
        {
            yield return null;
            if (DefenseEffects.GlintCount != seen)
            {
                seen    = DefenseEffects.GlintCount;
                glintAt = Time.time;
            }
            if (health.Current < life && glintAt > 0f)
            {
                Assert.AreEqual(SparringAI.GlintLead, Time.time - glintAt, 0.035f, $"{profile}: antecedência do clarão ({enemy.CurrentKind})");
                checkedHits++;
                glintAt = -1f;
            }
            life = health.Current;
            if (combat.IsStaggered)
                combat.ResetAction();
        }
        Assert.GreaterOrEqual(checkedHits, 5, "quase nenhum golpe acertou");
    }

    [UnityTest]
    public IEnumerator RedGoesThroughGuardAndParry()
    {
        SparringAI enemy = Enemy(2f, true, Only(ProfileAttacks("Bruto"), SparringAI.AttackKind.Red));
        yield return ParryNext(enemy);
        Assert.Less(health.Current, health.maxHealth, "o golpe vermelho foi parado");
        Assert.AreEqual(PlayerDefense.Result.Hit, defense.LastResult);
        yield return Frames(3);
        Assert.IsTrue(combat.IsStaggered);
    }

    [UnityTest]
    public IEnumerator DodgeBeatsRedAndReadiesCounter()
    {
        SparringAI enemy = Enemy(2f, true, Only(ProfileAttacks("Bruto"), SparringAI.AttackKind.Red));
        yield return UntilImpact(enemy, 0.1f);
        input.DodgePressed = true;
        for (int i = 0; i < 40 && !defense.CounterReady; i++)
            yield return null;
        Assert.AreEqual(health.maxHealth, health.Current, "a esquiva não salvou");
        Assert.IsTrue(defense.CounterReady, "a esquiva perfeita não liberou o contra-ataque");
        Assert.AreEqual(enemy.GetComponent<Health>(), defense.CounterTarget);
    }

    // ---- Contra-ataque ----

    [UnityTest]
    public IEnumerator CounterReachesTheBack([ValueSource(nameof(Weapons))] string weapon)
    {
        Equip(weapon);
        SparringAI enemy = Enemy(2f, true, Only(ProfileAttacks("Comum"), SparringAI.AttackKind.Common));
        Health target = enemy.GetComponent<Health>();
        target.maxHealth = 1000f;
        target.ResetHealth();
        yield return ParryNext(enemy);
        Assert.IsTrue(defense.CounterReady);
        yield return Frames(8);
        Vector3 facing = enemy.transform.forward;
        input.AttackPressed = true;
        yield return Frames(2);
        Assert.IsTrue(ghost.IsActive, "o passo fantasma não saiu");
        for (int i = 0; i < 30 && ghost.IsActive; i++)
            yield return null;
        Vector3 side = movement.transform.position - enemy.transform.position;
        side.y = 0f;
        Assert.Greater(Vector3.Angle(facing, side), 120f, "não chegou às costas");
        Assert.Less(Vector3.Angle(movement.transform.forward, -side), 25f, "não está virado para o inimigo");
        float life = target.Current;
        for (int i = 0; i < 90 && target.Current >= life; i++)
            yield return Frames(1);
        Assert.Less(target.Current, life, "o contra-ataque não acertou");
    }

    [UnityTest]
    public IEnumerator CounterStaysOnThePlatform()
    {
        // Plataforma estreita: atrás do inimigo não há chão, e uma parede fecha um dos lados
        Vector3 center = new Vector3(100f, 0f, 0f);
        Block(center + new Vector3(0f, -0.5f, 0f), new Vector3(3f, 1f, 6f));
        Block(center + new Vector3(2f, 2f, 0f), new Vector3(1f, 5f, 6f));
        movement.Teleport(Stage + center + new Vector3(0f, 0.05f, 0f), Quaternion.identity);
        yield return Frames(20);
        SparringAI enemy = Enemy(2.3f, false);
        yield return Frames(10);
        PressGuard(false);
        yield return Frames(4);
        Strike(enemy, 10f, ToPlayer(enemy));
        Assert.IsTrue(defense.CounterReady);
        yield return Frames(8);
        input.AttackPressed = true;
        for (int i = 0; i < 90; i++)
        {
            yield return null;
            Vector3 local = movement.transform.position - Stage - center;
            Assert.Greater(local.y, -0.3f, "caiu da plataforma");
            Assert.Less(local.x, 1.5f, "atravessou a parede");
        }
    }

    // ---- Postura e finalização ----

    [UnityTest]
    public IEnumerator PostureBreaksAndComesBack()
    {
        SparringAI enemy = Enemy(6f, false);
        EnemyPosture posture = enemy.GetComponent<EnemyPosture>();
        posture.Damage(posture.maxPosture * 0.5f);
        yield return Frames(120);
        Assert.AreEqual(0.5f, posture.Normalized, 0.01f, "voltou antes da hora");
        yield return Frames(200);
        Assert.AreEqual(1f, posture.Normalized, 0.01f, "não voltou depois de 3 s sem apanhar");
        posture.Damage(1000f);
        Assert.IsTrue(posture.IsBroken);
        yield return Frames(90);
        Assert.IsTrue(InState(enemy.GetComponent<Animator>(), "Stunned"), "não está cambaleando");
        Assert.IsNull(finisher.Target, "longe demais para finalizar");
        yield return Frames(120);
        Assert.IsFalse(posture.IsBroken, "a quebra não acabou");
        Assert.AreEqual(1f, posture.Normalized, 0.01f);
    }

    [UnityTest]
    public IEnumerator FinisherKills([ValueSource(nameof(Weapons))] string weapon, [Values(0, 1)] int variation)
    {
        Equip(weapon);
        finisher.Variation = variation;
        SparringAI enemy = Enemy(2.6f, false);
        SparringAI other = Enemy(3f, false, null, 70f);
        other.chase = true;
        Health target = enemy.GetComponent<Health>();
        yield return Frames(40);
        health.Restore(50f);
        enemy.GetComponent<EnemyPosture>().Damage(1000f);
        yield return Frames(30);
        // O outro já está armando um golpe quando a finalização começa
        other.enabled = true;
        for (int i = 0; i < 90 && !other.IsTelegraphing; i++)
            yield return null;
        Assert.IsTrue(other.IsTelegraphing, "o outro inimigo não chegou a armar o golpe");
        Assert.AreEqual(enemy.GetComponent<EnemyPosture>(), finisher.Target, "sem aviso de finalizar");
        input.InteractPressed = true;
        yield return Frames(2);
        Assert.IsTrue(finisher.IsActive, "F não finalizou");

        float worstStep = 0f, closest = 99f;
        Vector3 last = movement.transform.position;
        int frames = 0;
        for (; frames < 400 && !finisher.HasStruck; frames++)
        {
            yield return null;
            Assert.IsTrue(health.Invulnerable, "dá para apanhar durante a finalização");
            Assert.IsFalse(other.IsTelegraphing || other.IsAttacking, "outro inimigo atacou no meio");
            worstStep = Mathf.Max(worstStep, Vector3.Distance(last, movement.transform.position));
            closest   = Mathf.Min(closest, Flat(enemy.transform.position - movement.transform.position).magnitude);
            last = movement.transform.position;
        }
        Debug.Log($"FINALIZAÇÃO {weapon}: {frames} frames até o golpe, passo máximo {worstStep:F2} m, menor distância {closest:F2} m");
        Assert.IsTrue(finisher.HasStruck, "o golpe final não saiu");
        Assert.IsTrue(target.IsDead, "sobreviveu à finalização");
        Assert.Less(worstStep, 0.35f, "o player deu um salto");
        Assert.Greater(closest, 0.75f, "um corpo entrou no outro");
        Assert.AreEqual(50f + health.maxHealth * finisher.heal, health.Current, 1f, "cura");
        for (int i = 0; i < 300 && finisher.IsActive; i++)
            yield return null;
        yield return Frames(30);
        AssertFree();
    }

    [UnityTest]
    public IEnumerator FinisherOnlyWoundsBrute()
    {
        Equip("Sword");
        SparringAI enemy = Enemy(2.4f, false);
        var dummy = enemy.GetComponent<TrainingDummy>();
        dummy.armored = true;
        dummy.Health.maxHealth = 240f;
        dummy.Health.ResetHealth();
        enemy.GetComponent<EnemyPosture>().Damage(1000f);
        yield return Frames(70);
        input.InteractPressed = true;
        yield return UntilStruck();
        float partial = finisher.partialDamage * 3f;
        Assert.That(dummy.Health.Current, Is.InRange(240f * 0.4f - partial - 1f, 240f * 0.4f + 1f), "60% da vida do Bruto");
        Assert.IsFalse(dummy.Health.IsDead);
        Assert.AreEqual(1f, enemy.GetComponent<EnemyPosture>().Normalized, 0.01f, "a postura não recomeçou");
        yield return Frames(200);
        AssertFree();
        Assert.IsTrue(dummy.IsStanding, "o Bruto não levantou");
    }

    // Sem ninguém quebrado por perto, F continua pegando arma; com alguém quebrado, F finaliza e a arma fica
    [UnityTest]
    public IEnumerator InteractPicksWeaponUnlessBroken()
    {
        WeaponPickup pickup = Object.FindFirstObjectByType<WeaponPickup>();
        movement.Teleport(pickup.transform.position + new Vector3(0.6f, 0.2f, 0f), Quaternion.identity);
        yield return Frames(40);
        SparringAI enemy = Enemy(2f, false);
        yield return Frames(20);
        enemy.GetComponent<EnemyPosture>().Damage(1000f);
        yield return Frames(20);
        input.InteractPressed = true;
        yield return Frames(3);
        Assert.IsTrue(finisher.IsActive, "F não finalizou");
        Assert.IsTrue(combat.Weapon == null, "pegou a arma com o mesmo toque");
        for (int i = 0; i < 400 && finisher.IsActive; i++)
            yield return null;
        yield return Frames(30);
        movement.Teleport(pickup.transform.position + new Vector3(0.6f, 0.2f, 0f), Quaternion.identity);
        yield return Frames(30);
        input.InteractPressed = true;
        yield return Frames(3);
        Assert.IsTrue(combat.Weapon != null, "sem inimigo quebrado, F deveria pegar a arma");
    }

    // ---- Interrupções ----

    [UnityTest]
    public IEnumerator FinisherSurvivesVanishedEnemy()
    {
        yield return StartFinisher();
        Object.Destroy(finisherVictim.gameObject);
        yield return Frames(20);
        Assert.IsFalse(finisher.IsActive, "a finalização continuou sem o inimigo");
        AssertFree();
    }

    [UnityTest]
    public IEnumerator FinisherSurvivesEnemyDyingEarly()
    {
        yield return StartFinisher();
        finisherVictim.GetComponent<Health>().TakeDamage(new DamageInfo { amount = 9999f, heavy = true, direction = Vector3.forward });
        yield return Frames(20);
        Assert.IsFalse(finisher.IsActive);
        AssertFree();
    }

    [UnityTest]
    public IEnumerator FinisherSurvivesRewind()
    {
        yield return Frames(90);
        yield return StartFinisher();
        rewind.AddCharge(100f);
        input.RewindHeld = true;
        yield return Frames(4);
        bool rewound = rewind.IsRewinding;
        yield return Frames(20);
        input.RewindHeld = false;
        for (int i = 0; i < 3000 && rewind.IsRewinding; i++)
            yield return null;
        yield return Frames(30);
        Assert.IsTrue(rewound, "o retrocesso não começou durante a finalização");
        Assert.IsFalse(finisher.IsActive, "a finalização sobreviveu ao retrocesso");
        Assert.IsFalse(finisherVictim.GetComponent<TrainingDummy>().Held, "o inimigo ficou preso");
        AssertFree();
    }

    [UnityTest]
    public IEnumerator PauseHoldsGuardAndFinisher()
    {
        GameMenu menu = Object.FindFirstObjectByType<GameMenu>();
        yield return StartFinisher();
        menu.Pause();
        yield return Frames(20);
        Assert.IsTrue(finisher.IsActive && !finisher.HasStruck, "a finalização andou com o jogo pausado");
        menu.Resume();
        yield return UntilStruck();
        for (int i = 0; i < 300 && finisher.IsActive; i++)
            yield return null;
        yield return Frames(30);
        AssertFree();
    }

    [UnityTest]
    public IEnumerator DeathAndRewindDropTheGuard()
    {
        rewind.AddCharge(100f);
        PressGuard(true);
        yield return Frames(60);
        Assert.IsTrue(defense.IsGuarding);
        health.TakeDamage(new DamageInfo { amount = 9999f, direction = movement.transform.forward });
        yield return Frames(3);
        Assert.IsTrue(health.IsDead);
        Assert.IsFalse(defense.IsGuarding, "morto em guarda");
        input.GuardHeld = false;
        input.RewindHeld = true;
        yield return Frames(2);
        input.RewindHeld = false;
        for (int i = 0; i < 3000 && rewind.IsRewinding; i++)
            yield return null;
        yield return Frames(20);
        Assert.IsFalse(health.IsDead);
        Assert.GreaterOrEqual(energy.Current, energy.afterRewind - 0.1f);
        PressGuard(true);
        yield return Frames(6);
        Assert.IsTrue(defense.IsGuarding, "a guarda não voltou depois do retrocesso");
    }

    // ---- Reações ----

    // O empurrão anda a distância do golpe e acaba: o corpo não segue patinando durante a reação
    [UnityTest]
    public IEnumerator HurtPushEndsWithTheBlow([Values(0.8f, 1.6f)] float knockback)
    {
        yield return Frames(30);
        Vector3 start = movement.transform.position;
        health.TakeDamage(new DamageInfo { amount = 5f, direction = Vector3.back, knockback = knockback, point = start + Vector3.up });
        yield return Frames(18);
        Vector3 stopped = movement.transform.position;
        yield return Frames(20);
        float pushed = Vector3.Distance(start, stopped), late = Vector3.Distance(stopped, movement.transform.position);
        Debug.Log($"DEFESA empurrão {knockback}: {pushed:F2} m em 0,3 s, depois {late:F2} m");
        Assert.AreEqual(knockback, pushed, 0.12f);
        Assert.Less(late, 0.05f, "continuou patinando");
    }

    // Derrubado contra a parede, o corpo inteiro cai do lado de cá dela
    [UnityTest]
    public IEnumerator FallenBodiesStayOutOfWalls([Values("inimigo", "inimigo morto", "inimigo lançado", "player")] string who)
    {
        SparringAI enemy = Enemy(3f, false);
        bool isPlayer = who == "player";
        Animator body = isPlayer ? animator : enemy.GetComponent<Animator>();
        Transform root = isPlayer ? movement.transform : enemy.transform;
        Vector3 away = isPlayer ? Vector3.back : Vector3.forward;
        float face = Vector3.Dot(root.position - Stage, away) + 0.7f;
        Block(new Vector3(0f, 4f, away.z * (face + 0.5f)), new Vector3(12f, 8f, 1f));
        yield return Frames(20);
        Health victim = body.GetComponent<Health>();
        bool dies = isPlayer || who == "inimigo morto";
        victim.TakeDamage(new DamageInfo
        {
            amount = dies ? 5000f : 5f, direction = away, knockback = 3f, heavy = true, point = root.position + Vector3.up,
            reaction = who == "inimigo lançado" ? HitReaction.Launch : HitReaction.Knockback, launchHeight = 2f,
        });
        var bones = new[] { HumanBodyBones.Hips, HumanBodyBones.Chest, HumanBodyBones.Head, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot, HumanBodyBones.LeftHand, HumanBodyBones.RightHand };
        float worst = -10f, sum = 0f;
        HumanBodyBones deepest = HumanBodyBones.Hips;
        int frames = 0;
        for (int i = 0; i < (who == "inimigo lançado" ? 130 : 70) && body != null; i++)
        {
            yield return new WaitForEndOfFrame();
            float now = -10f;
            foreach (HumanBodyBones bone in bones)
            {
                float depth = Vector3.Dot(body.GetBoneTransform(bone).position - Stage, away) - face;
                now = Mathf.Max(now, depth);
                if (depth <= worst)
                    continue;
                worst   = depth;
                deepest = bone;
            }
            sum += Mathf.Max(0f, now);
            frames++;
        }
        Debug.Log($"DEFESA caído na parede, {who}: {deepest} entrou {worst * 100f:F0} cm, média {sum / frames * 100f:F0} cm");
        Assert.Less(worst, 0.1f, "o corpo entrou na parede");
    }

    // Golpeando com o nariz na parede, cabeça, mãos e pés ficam do lado de cá dela
    [UnityTest]
    public IEnumerator BlowsAgainstAWallStayOutOfIt([Values("Sword", "Espadao", "Punhos")] string weapon)
    {
        Equip(weapon);
        const float Face = 0.45f;
        Block(new Vector3(0f, 2f, Face + 0.5f), new Vector3(12f, 4f, 1f));
        yield return Frames(20);
        var bones = new[] { HumanBodyBones.Head, HumanBodyBones.Chest, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot, HumanBodyBones.LeftHand, HumanBodyBones.RightHand };
        float worst = -10f;
        HumanBodyBones deepest = HumanBodyBones.Hips;
        for (int i = 0; i < 260; i++)
        {
            if (i % 40 == 0)
                input.AttackPressed = i < 120;
            if (i % 40 == 0 && i >= 120)
                input.HeavyPressed = true;
            yield return new WaitForEndOfFrame();
            foreach (HumanBodyBones bone in bones)
            {
                float depth = animator.GetBoneTransform(bone).position.z - Stage.z - Face;
                if (depth <= worst)
                    continue;
                worst   = depth;
                deepest = bone;
            }
        }
        Debug.Log($"DEFESA golpes na parede, {weapon}: {deepest} entrou {worst * 100f:F0} cm");
        Assert.Less(worst, 0.1f, "o corpo entrou na parede");
    }

    // Trocar de movimento não pode teleportar um membro: o quanto mãos, pés e cabeça andam num quadro, em relação ao quadril
    [UnityTest]
    public IEnumerator ChangingMovesDoesNotSnapThePose([Values("golpe parado", "golpe no ar", "pouso armado", "queda baixa")] string which)
    {
        Equip("Espadao");
        input.AttackPressed = true;
        yield return Frames(90);
        var bones = new[] { HumanBodyBones.Head, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot, HumanBodyBones.LeftHand, HumanBodyBones.RightHand };
        var last  = new Vector3[bones.Length];
        float worst = 0f;
        string where = "";
        bool ground = which == "golpe parado", acted = false, left = false;
        int after = 0;
        if (!ground)
            input.JumpPressed = true;
        for (int i = 0; i < 150 && after < (which == "queda baixa" ? 20 : 4); i++)
        {
            left |= !movement.IsGrounded;
            bool now = which == "pouso armado" ? left && movement.IsGrounded : i == (which == "golpe no ar" ? 14 : which == "queda baixa" ? 10 : 1);
            if (now && !acted)
            {
                acted = true;
                input.AttackPressed = which == "golpe parado" || which == "golpe no ar";
                input.HeavyPressed  = which == "queda baixa";
            }
            yield return new WaitForEndOfFrame();
            Vector3 hips = animator.GetBoneTransform(HumanBodyBones.Hips).position;
            for (int b = 0; b < bones.Length; b++)
            {
                Vector3 at = animator.GetBoneTransform(bones[b]).position - hips;
                float moved = Vector3.Distance(at, last[b]);
                last[b] = at;
                if (!acted || moved <= worst)
                    continue;
                worst = moved;
                where = $"{bones[b]}, quadro {after}";
            }
            if (acted)
                after++;
        }
        Debug.Log($"DEFESA troca de pose, {which}: {worst * 100f:F0} cm ({where})");
        Assert.IsTrue(acted, "a troca não aconteceu");
        Assert.Less(worst, which == "queda baixa" ? 0.75f : 0.36f, "a pose saltou num quadro: " + where);
    }

    // Uma parede entre os dois protege os dois; uma caixa baixa, ninguém
    [UnityTest]
    public IEnumerator WallsStopBlows([Values(3f, 0.8f)] float height)
    {
        Equip("Sword");
        Block(new Vector3(0f, height * 0.5f, 1.05f), new Vector3(8f, height, 0.2f));
        SparringAI enemy = Enemy(2.1f, true);
        enemy.chase = false;
        Health other = enemy.GetComponent<Health>();
        bool blocked = height > 2f;
        for (int i = 0; i < 400 && health.Current >= health.maxHealth; i++)
            yield return null;
        Assert.AreEqual(blocked, health.Current >= health.maxHealth, "golpe do inimigo");
        enemy.enabled = false;
        yield return Frames(90);
        for (int i = 0; i < 3; i++)
        {
            input.AttackPressed = true;
            yield return Frames(35);
        }
        Assert.AreEqual(blocked, other.Current >= other.maxHealth, "golpe do player");
    }

    [UnityTest]
    public IEnumerator HurtReactionFollowsTheSide([Values(true, false)] bool armed)
    {
        if (armed)
            Equip("Sword");
        yield return Frames(40);
        string set = armed ? "A" : "U";
        yield return HurtFrom(Vector3.left, 15f, false, $"D-Hurt-{set}-Left");
        yield return HurtFrom(Vector3.right, 15f, false, $"D-Hurt-{set}-Right");
        // Sem arma, as reações são as dos pacotes de luta
        yield return HurtFrom(Vector3.back, 15f, false, armed ? "D-Hurt-A-Back" : "BR-Hit-B");
        yield return HurtFrom(Vector3.forward, 6f, false, armed ? "D-Hurt-A-Light" : "MA-Hit-A");
        yield return HurtFrom(Vector3.forward, 15f, false, armed ? "D-Hurt-A-Front" : "BR-Hit-F", "MA-Hit-A");
        yield return HurtFrom(Vector3.forward, 25f, true, $"D-Hurt-{set}-Heavy");
    }

    [UnityTest]
    public IEnumerator RunningThroughLightHit()
    {
        input.Move = Vector2.up;
        yield return Frames(70);
        float speed = movement.PlanarVelocity.magnitude, life = health.Current;
        Assert.Greater(speed, defense.flinchSpeed, "não estava correndo");
        health.TakeDamage(new DamageInfo { amount = 8f, direction = -movement.transform.forward });
        yield return Frames(5);
        Assert.Less(health.Current, life);
        Assert.IsFalse(combat.IsStaggered, "golpe leve parou a corrida");
        Assert.Greater(movement.PlanarVelocity.magnitude, speed * 0.7f, "perdeu a corrida");
        Assert.Greater(animator.GetLayerWeight(animator.GetLayerIndex("UpperBody")), 0.5f, "sem tranco no tronco");
        yield return Frames(45);
        health.TakeDamage(new DamageInfo { amount = 25f, heavy = true, direction = -movement.transform.forward });
        yield return Frames(3);
        Assert.IsTrue(combat.IsStaggered, "golpe pesado deveria parar a corrida");
    }

    // ---- HUD ----

    [UnityTest]
    public IEnumerator HudFollowsTheRules()
    {
        var hud = Object.FindFirstObjectByType<DefenseHUD>();
        Assert.IsNotNull(hud);
        SparringAI enemy = Enemy(2.4f, false);
        yield return Frames(30);
        UnityEngine.UI.Text prompt = System.Array.Find(hud.GetComponentsInChildren<UnityEngine.UI.Text>(true), t => t.text == "[F] Finalizar");
        Assert.IsNotNull(prompt);
        Assert.IsFalse(prompt.enabled, "aviso sem inimigo quebrado");
        enemy.GetComponent<EnemyPosture>().Damage(1000f);
        yield return Frames(20);
        Assert.IsTrue(prompt.enabled, "sem aviso de finalizar");
        Object.FindFirstObjectByType<GameMenu>().Pause();
        yield return Frames(2);
        Assert.IsFalse(prompt.GetComponentInParent<Canvas>().enabled, "o HUD ficou por cima do menu");
        Object.FindFirstObjectByType<GameMenu>().Resume();
        yield return Frames(2);
    }

    // ---- Ajuda ----

    private SparringAI finisherVictim;

    private IEnumerator StartFinisher()
    {
        Equip("Espadao");
        finisherVictim = Enemy(2.4f, false);
        yield return Frames(30);
        finisherVictim.GetComponent<EnemyPosture>().Damage(1000f);
        yield return Frames(65);
        input.InteractPressed = true;
        yield return Frames(18);
        Assert.IsTrue(finisher.IsActive && !finisher.HasStruck, "a finalização não começou");
    }

    private IEnumerator UntilStruck()
    {
        for (int i = 0; i < 500 && !finisher.HasStruck; i++)
            yield return null;
        Assert.IsTrue(finisher.HasStruck, "o golpe final não saiu");
        yield return null;
    }

    private void AssertFree()
    {
        Assert.IsFalse(combat.IsScripted, "o player ficou preso na cena");
        Assert.IsFalse(SparringAI.OnHold, "os outros inimigos ficaram parados");
        Assert.IsFalse(HitStop.IsFrozen, "o tempo ficou travado");
        Assert.IsFalse(input.Blocked, "os comandos ficaram bloqueados");
    }

    private IEnumerator HurtFrom(Vector3 localSide, float amount, bool heavy, string expected, string other = "")
    {
        for (int i = 0; i < 200 && (combat.IsStaggered || health.Invulnerable); i++)
            yield return null;
        yield return Frames(20);
        health.ResetHealth();
        Vector3 from = movement.transform.TransformDirection(localSide);
        health.TakeDamage(new DamageInfo { amount = amount, heavy = heavy, direction = -from });
        yield return Frames(5);
        // Frente e pesado alternam entre dois clipes
        Assert.IsTrue(InState(animator, expected) || InState(animator, expected + "2") || InState(animator, other), "esperava " + expected);
        if (localSide != Vector3.forward)
            Assert.Greater(Vector3.Angle(movement.transform.forward, from), 60f, "virou para quem bateu de lado");
    }

    private static bool InState(Animator model, string state) =>
        model.GetCurrentAnimatorStateInfo(0).IsName(state) || model.GetNextAnimatorStateInfo(0).IsName(state);

    private void PressGuard(bool hold)
    {
        input.GuardPressed = true;
        input.GuardHeld    = hold;
    }

    // Espera o golpe de verdade chegar a "seconds" do acerto
    private IEnumerator UntilImpact(SparringAI enemy, float seconds)
    {
        for (int i = 0; i < 900 && enemy.TimeToImpact > seconds; i++)
            yield return null;
        Assert.LessOrEqual(enemy.TimeToImpact, seconds, "o inimigo não atacou");
    }

    private IEnumerator ParryNext(SparringAI enemy)
    {
        yield return UntilImpact(enemy, 0.1f);
        input.GuardHeld    = false;
        input.GuardPressed = true;
        for (int i = 0; i < 60 && enemy.TimeToImpact < 1f; i++)
            yield return null;
    }

    private void Strike(SparringAI enemy, float amount, Vector3 direction) =>
        health.TakeDamage(new DamageInfo { amount = amount, direction = direction, point = movement.transform.position + Vector3.up, guardCost = 1f, source = enemy.gameObject });

    private Vector3 ToEnemy(SparringAI enemy) => Flat(enemy.transform.position - movement.transform.position).normalized;
    private Vector3 ToPlayer(SparringAI enemy) => -ToEnemy(enemy);

    private static Vector3 Flat(Vector3 v)
    {
        v.y = 0f;
        return v;
    }

    // Um inimigo à frente. active = ataca (parado no lugar)
    private SparringAI Enemy(float distance, bool active, SparringAI.AttackOption[] attacks = null, float angle = 0f)
    {
        Quaternion turn = Quaternion.LookRotation(movement.transform.forward) * Quaternion.Euler(0f, angle, 0f);
        Vector3 position = movement.transform.position + turn * Vector3.forward * distance + Vector3.up * 0.05f;
        SparringAI enemy = Object.Instantiate(arena.enemyPrefab, position, turn * Quaternion.Euler(0f, 180f, 0f)).GetComponent<SparringAI>();
        enemy.cooldown = new Vector2(0.2f, 0.4f);
        enemy.enabled  = active;
        if (attacks != null)
        {
            // Com uma tabela pedida pelo teste, o conjunto do tipo não pode trocá-la
            Object.DestroyImmediate(enemy.GetComponent<EnemyStyle>());
            enemy.SetAttacks(attacks);
        }
        return enemy;
    }

    private EnemyProfile Profile(string name) => System.Array.Find(arena.profiles, p => p.name == name);
    private SparringAI.AttackOption[] ProfileAttacks(string name) =>
        System.Array.ConvertAll(System.Array.Find(arena.enemyPrefab.GetComponent<EnemyStyle>().movesets, m => m.profile == name).attacks, EnemyStyle.Convert);

    // Golpes soltos (sem sequência) de um tipo
    private static SparringAI.AttackOption[] Only(SparringAI.AttackOption[] table, SparringAI.AttackKind kind)
    {
        var list = new List<SparringAI.AttackOption>();
        foreach (SparringAI.AttackOption option in table)
            if (option.kind == kind && !option.chained)
                list.Add(option);
        Assert.IsNotEmpty(list, "a tabela não tem golpe " + kind);
        return list.ToArray();
    }

    private void Equip(string weapon)
    {
        foreach (WeaponPickup pickup in Object.FindObjectsByType<WeaponPickup>(FindObjectsSortMode.None))
            if (pickup.name == weapon)
            {
                pickup.Equip(combat);
                return;
            }
    }

    private static void Block(Vector3 center, Vector3 size)
    {
        GameObject block = GameObject.CreatePrimitive(PrimitiveType.Cube);
        block.transform.position   = Stage + center;
        block.transform.localScale = size;
    }

    // Espera em tempo de jogo: a pausa do impacto (HitStop) corre em tempo real e não pode comer a contagem
    private static IEnumerator Frames(int count)
    {
        float end = Time.time + (count - 0.5f) / 60f;
        for (int i = 0; i < count || (Time.time < end && !HitStop.IsFrozen && i < 6000); i++)
            yield return null;
    }
}
