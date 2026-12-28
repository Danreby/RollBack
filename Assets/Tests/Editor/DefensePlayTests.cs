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
    private static readonly string[] Weapons = { "Punhos", "Sword", "Espada Longa", "Espadao", "Adagas" };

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
        yield return Frames(80);
        Assert.IsFalse(posture.Dummy.IsOpen, "ficou aberto demais");
    }

    // Os três golpes do Ágil, um atrás do outro, aparados em sequência
    [UnityTest]
    public IEnumerator WholeStringCanBeParried()
    {
        SparringAI.AttackOption[] agile = ProfileAttacks("Ágil");
        SparringAI enemy = Enemy(2f, true, new[] { agile[0], agile[1], agile[2] });
        enemy.GetComponent<EnemyPosture>().Configure(500f);
        var kinds = new List<SparringAI.AttackKind>();
        float last = 0f;
        for (int i = 0; i < 3; i++)
        {
            yield return ParryNext(enemy);
            Assert.AreEqual(PlayerDefense.Result.Parried, defense.LastResult, $"golpe {i + 1} da sequência");
            kinds.Add(enemy.CurrentKind);
            if (i > 0)
                Assert.That(Time.time - last, Is.InRange(0.4f, 1.1f), "ritmo da sequência");
            last = Time.time;
        }
        Assert.AreEqual(SparringAI.AttackKind.Blue, kinds[2], "a sequência termina no azul");
        Assert.IsTrue(enemy.GetComponent<TrainingDummy>().IsOpen, "no fim da sequência o inimigo abre");
        Assert.AreEqual(health.maxHealth, health.Current);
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

    [UnityTest]
    public IEnumerator HurtReactionFollowsTheSide([Values(true, false)] bool armed)
    {
        if (armed)
            Equip("Sword");
        yield return Frames(40);
        string set = armed ? "A" : "U";
        yield return HurtFrom(Vector3.left, 15f, false, $"D-Hurt-{set}-Left");
        yield return HurtFrom(Vector3.right, 15f, false, $"D-Hurt-{set}-Right");
        yield return HurtFrom(Vector3.back, 15f, false, $"D-Hurt-{set}-Back");
        yield return HurtFrom(Vector3.forward, 6f, false, $"D-Hurt-{set}-Light");
        yield return HurtFrom(Vector3.forward, 15f, false, $"D-Hurt-{set}-Front");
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

    private IEnumerator HurtFrom(Vector3 localSide, float amount, bool heavy, string expected)
    {
        for (int i = 0; i < 200 && (combat.IsStaggered || health.Invulnerable); i++)
            yield return null;
        yield return Frames(20);
        health.ResetHealth();
        Vector3 from = movement.transform.TransformDirection(localSide);
        health.TakeDamage(new DamageInfo { amount = amount, heavy = heavy, direction = -from });
        yield return Frames(5);
        // Frente e pesado alternam entre dois clipes
        Assert.IsTrue(InState(animator, expected) || InState(animator, expected + "2"), "esperava " + expected);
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
