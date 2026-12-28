using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

// Retrocesso, inimigos, arena e pausa na cena real, em Play Mode, com o input simulado.
public class RewindArenaTests
{
    private const string ScenePath = "Assets/Scenes/prototype.unity";

    private PlayerCombat combat;
    private ThirdPersonController movement;
    private PlayerInputReader input;
    private Health health;
    private TimeRewind rewind;
    private ArenaDirector arena;
    private GameMenu menu;

    [UnitySetUp]
    public IEnumerator EnterScene()
    {
        EditorSceneManager.OpenScene(ScenePath);
        yield return new EnterPlayMode();
        Time.captureDeltaTime = 1f / 60f;
        Random.InitState(7);
        yield return null;
        combat   = Object.FindFirstObjectByType<PlayerCombat>();
        movement = combat.GetComponent<ThirdPersonController>();
        input    = combat.GetComponent<PlayerInputReader>();
        health   = combat.GetComponent<Health>();
        rewind   = combat.GetComponent<TimeRewind>();
        arena    = Object.FindFirstObjectByType<ArenaDirector>();
        menu     = Object.FindFirstObjectByType<GameMenu>();
        arena.saveRecord   = false;
        input.readHardware = false;
        foreach (SparringAI ai in Object.FindObjectsByType<SparringAI>(FindObjectsSortMode.None))
            ai.enabled = false;
        for (int i = 0; i < 90 && !movement.IsGrounded; i++)
            yield return null;
        Assert.IsTrue(movement.IsGrounded, "o player não chegou ao chão");
    }

    [UnityTearDown]
    public IEnumerator LeaveScene()
    {
        Time.captureDeltaTime = 0f;
        TestSteps.Forget();
        yield return new ExitPlayMode();
    }

    // ---- Retrocesso ----

    [UnityTest]
    public IEnumerator RewindReturnsToPastPositionAndHealth()
    {
        rewind.AddCharge(100f);
        yield return Frames(20);
        Vector3 start = movement.transform.position;
        input.Move = Vector2.up;
        yield return Frames(90);
        input.Move = Vector2.zero;
        Hurt(30f);
        yield return Frames(10);
        float walked = Vector3.Distance(start, movement.transform.position), chargeBefore = rewind.Charge;
        Assert.Greater(walked, 4f, "o player não andou");

        yield return Rewind();
        Assert.Less(Vector3.Distance(start, movement.transform.position), 0.6f, "não voltou ao ponto de partida");
        Assert.AreEqual(health.maxHealth, health.Current, 0.5f, "não recuperou a vida que tinha");
        Assert.Less(rewind.Charge, chargeBefore, "não gastou carga");
        AssertPlayable();

        // E continua dando para jogar
        input.Move = Vector2.up;
        Vector3 back = movement.transform.position;
        yield return Frames(40);
        Assert.Greater(Vector3.Distance(back, movement.transform.position), 1.5f, "o player ficou preso depois de voltar");
    }

    [UnityTest]
    public IEnumerator RewindUndoesDeath()
    {
        rewind.AddCharge(100f);
        yield return Frames(120);
        Hurt(1000f);
        yield return Frames(20);
        Assert.IsTrue(health.IsDead && rewind.CanUndoDeath, "deveria poder desfazer a morte");
        // Um toque basta: volta o mínimo sozinho
        input.RewindHeld = true;
        yield return null;
        input.RewindHeld = false;
        yield return UntilRewound();
        Assert.IsFalse(health.IsDead, "continuou morto");
        Assert.Greater(health.Current, 1f);
        AssertPlayable();
        yield return Frames(200);
        Assert.IsFalse(combat.IsStaggered, "não saiu do chão");
    }

    [UnityTest]
    public IEnumerator RewindWithoutChargeDoesNothing()
    {
        yield return Frames(60);
        rewind.AddCharge(-1000f);
        input.RewindHeld = true;
        yield return Frames(5);
        Assert.IsFalse(rewind.IsRewinding, "voltou sem carga");
        AssertPlayable();
        Hurt(1000f);
        yield return Frames(5);
        Assert.IsFalse(rewind.CanUndoDeath, "desfaria a morte sem carga");
    }

    [UnityTest]
    public IEnumerator TeleportClearsRewindHistory()
    {
        rewind.AddCharge(100f);
        yield return Frames(60);
        Vector3 destination = movement.transform.position + new Vector3(3f, 0.1f, 0f);
        movement.Teleport(destination, Quaternion.identity);
        yield return Frames(20);
        yield return Rewind();
        Assert.Less(Vector3.Distance(destination, movement.transform.position), 0.6f, "voltou para antes do teleporte");
        AssertPlayable();
    }

    // Quando o retrocesso acaba, a pose gravada se mistura com a da animação: nenhum osso dá um salto
    [UnityTest]
    public IEnumerator RewindKeepsBodyContinuous()
    {
        rewind.AddCharge(100f);
        input.Move = Vector2.up;
        yield return Frames(120);
        Animator body = combat.GetComponent<Animator>();
        Transform root = movement.transform;
        var bones = new[] { HumanBodyBones.Head, HumanBodyBones.LeftHand, HumanBodyBones.RightHand, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot };
        var last = new Vector3[bones.Length];
        float worst = 0f;
        string where = "";
        input.RewindHeld = true;
        for (int f = 0; f < 90; f++)
        {
            if (f == 30)
                input.RewindHeld = false;
            yield return new WaitForEndOfFrame();
            for (int i = 0; i < bones.Length; i++)
            {
                Vector3 p = root.InverseTransformPoint(body.GetBoneTransform(bones[i]).position);
                float jump = f > 0 ? Vector3.Distance(p, last[i]) : 0f;
                if (jump > worst)
                {
                    worst = jump;
                    where = $"{bones[i]} no frame {f}";
                }
                last[i] = p;
            }
        }
        Debug.Log($"RETROCESSO maior salto {worst:F2} m ({where})");
        Assert.Less(worst, 0.35f, "salto na pose: " + where);
    }

    // ---- Inimigos ----

    [UnityTest]
    public IEnumerator ChasingEnemyReachesAndHitsPlayer()
    {
        SparringAI enemy = CreateEnemy(9f);
        float before = health.Current;
        for (int i = 0; i < 900 && health.Current >= before; i++)
            yield return null;
        Assert.Less(health.Current, before, $"o inimigo parou a {Distance(enemy):F1} m e não acertou o player parado");
    }

    [UnityTest]
    public IEnumerator OnlyAllowedAttackersAtOnce()
    {
        health.maxHealth = 100000f;
        health.ResetHealth();
        var enemies = new List<SparringAI>();
        for (int i = 0; i < 5; i++)
            enemies.Add(CreateEnemy(6f, i * 72f));
        int most = 0, attacks = 0;
        for (int i = 0; i < 1200; i++)
        {
            yield return null;
            int now = enemies.FindAll(e => e.IsTelegraphing || e.IsAttacking).Count;
            most = Mathf.Max(most, now);
            attacks += now > 0 ? 1 : 0;
        }
        Assert.Greater(attacks, 60, "quase ninguém atacou");
        Assert.LessOrEqual(most, AttackTokens.Max, "atacaram juntos demais");
    }

    [UnityTest]
    public IEnumerator DestroyedEnemyReturnsToken()
    {
        SparringAI enemy = CreateEnemy(3f);
        for (int i = 0; i < 600 && !enemy.IsTelegraphing; i++)
            yield return null;
        Assert.AreEqual(1, AttackTokens.InUse, "o inimigo não pegou a vez");
        Object.Destroy(enemy.gameObject);
        yield return null;
        Assert.AreEqual(0, AttackTokens.InUse, "a vez ficou presa num inimigo destruído");
    }

    [UnityTest]
    public IEnumerator BruteIgnoresLightHits()
    {
        SparringAI brute = CreateEnemy(3f);
        var dummy = brute.GetComponent<TrainingDummy>();
        dummy.armored = true;
        for (int i = 0; i < 600 && !brute.IsTelegraphing; i++)
            yield return null;
        dummy.Health.TakeDamage(Blow(5f, false, HitReaction.Normal));
        yield return null;
        Assert.IsTrue(brute.IsTelegraphing, "golpe leve interrompeu o bruto");
        Assert.Less(dummy.Health.Current, dummy.Health.maxHealth, "golpe leve não tirou vida");
        dummy.Health.TakeDamage(Blow(5f, true, HitReaction.Heavy));
        yield return null;
        Assert.IsFalse(brute.IsTelegraphing, "golpe pesado deveria interromper");
    }

    // ---- Arena ----

    [UnityTest]
    public IEnumerator ArenaSpawnsAndAdvancesWaves()
    {
        int trainers = TrainingDummy.All.Count;
        arena.breakTime = 0.5f;
        arena.StartArena();
        for (int wave = 1; wave <= 4; wave++)
        {
            for (int i = 0; i < 400 && arena.Wave < wave; i++)
                yield return null;
            Assert.AreEqual(wave, arena.Wave, "a onda não começou");
            for (int i = 0; i < 1500 && arena.State == ArenaDirector.Phase.Fighting; i++)
            {
                Assert.LessOrEqual(arena.Alive, arena.maxAlive);
                if (i % 20 == 0)
                    foreach (TrainingDummy enemy in new List<TrainingDummy>(TrainingDummy.All))
                        enemy.Health.TakeDamage(Blow(1000f, true, HitReaction.Heavy));
                health.Restore(health.maxHealth);
                yield return null;
            }
            Assert.AreEqual(ArenaDirector.Phase.Break, arena.State, "a onda não terminou");
        }
        Assert.Greater(arena.Kills, 8);
        arena.Leave();
        yield return Frames(120);
        Assert.AreEqual(trainers, TrainingDummy.All.Count, "os bonecos de treino não voltaram");
        AssertPlayable();
    }

    [UnityTest]
    public IEnumerator DeathInArenaEndsRunAndRetryRestarts()
    {
        arena.StartArena();
        for (int i = 0; i < 400 && arena.Wave < 1; i++)
            yield return null;
        yield return Frames(60);
        rewind.AddCharge(-1000f);
        Hurt(1000f);
        for (int i = 0; i < 600 && arena.State != ArenaDirector.Phase.Over; i++)
            yield return null;
        Assert.AreEqual(ArenaDirector.Phase.Over, arena.State, "a partida não acabou");
        Assert.IsTrue(GameMenu.IsOpen, "o resultado não apareceu");
        yield return null;
        Assert.AreEqual(0f, Time.timeScale, "o jogo continuou atrás do resultado");

        Click("Tentar de novo");
        yield return Frames(30);
        Assert.IsTrue(arena.IsRunning, "não recomeçou");
        Assert.AreEqual(health.maxHealth, health.Current, "recomeçou sem a vida cheia");
        AssertPlayable();
    }

    // Uma arma no chão ao lado do cristal: o primeiro F pega a arma, o segundo entra na arena
    [UnityTest]
    public IEnumerator InteractDoesOneThingAtATime()
    {
        WeaponPickup pickup = Object.FindFirstObjectByType<WeaponPickup>();
        Vector3 spot = pickup.transform.position;
        spot.y = movement.transform.position.y;
        arena.transform.position = spot;
        movement.Teleport(spot + new Vector3(0.6f, 0.2f, 0f), Quaternion.identity);
        yield return Frames(30);
        input.InteractPressed = true;
        yield return Frames(2);
        Assert.IsTrue(combat.Weapon != null, "não pegou a arma");
        Assert.IsFalse(arena.IsRunning, "pegou a arma e entrou na arena com o mesmo toque");
        yield return Frames(30);
        input.InteractPressed = true;
        yield return Frames(2);
        Assert.IsTrue(arena.IsRunning, "não entrou na arena");
    }

    // Os primeiros adversários de cada tipo aparecem com certeza na estreia
    [UnityTest]
    public IEnumerator WavesFollowBudget()
    {
        for (int wave = 1; wave <= 12; wave++)
        {
            List<EnemyProfile> built = arena.BuildWave(wave);
            int cost = 0;
            foreach (EnemyProfile profile in built)
            {
                cost += profile.cost;
                Assert.LessOrEqual(profile.firstWave, wave, profile.name + " apareceu cedo demais");
            }
            Assert.AreEqual(2 + wave, cost, "orçamento da onda " + wave);
            foreach (EnemyProfile profile in arena.profiles)
                if (profile.firstWave == wave)
                    Assert.Contains(profile, built, "estreia de " + profile.name);
        }
        yield return null;
    }

    // ---- Pausa ----

    [UnityTest]
    public IEnumerator PauseStopsAndRestoresTime()
    {
        rewind.AddCharge(100f);
        yield return Frames(60);
        menu.Pause();
        input.Move = Vector2.up;
        input.RewindHeld = true;
        yield return Frames(5);
        Assert.AreEqual(0f, Time.timeScale);
        Assert.IsFalse(rewind.IsRewinding, "voltou no tempo com o jogo pausado");
        input.RewindHeld = false;
        menu.Resume();
        yield return Frames(3);
        AssertPlayable();

        // Durante o retrocesso a pausa não abre, então uma trava nunca fica presa na outra
        input.RewindHeld = true;
        yield return Frames(2);
        Assert.IsTrue(rewind.IsRewinding);
        menu.Pause();
        Assert.IsFalse(menu.IsPaused);
        input.RewindHeld = false;
        yield return UntilRewound();
        AssertPlayable();
    }

    [UnityTest]
    public IEnumerator FrozenTimeReleasesWithLastOwner()
    {
        object a = new object(), b = new object();
        HitStop.SetFrozen(a, true);
        HitStop.SetFrozen(b, true);
        HitStop.SetFrozen(a, false);
        Assert.AreEqual(0f, Time.timeScale, "soltou com outra trava ativa");
        HitStop.SetFrozen(b, false);
        Assert.AreEqual(1f, Time.timeScale);
        HitStop.SetFrozen(a, true);
        HitStop.ResetAll();
        Assert.AreEqual(1f, Time.timeScale);
        yield return null;
    }

    // ---- Ajuda ----

    private static IEnumerator Frames(int count)
    {
        for (int i = 0; i < count; i++)
            yield return null;
    }

    private IEnumerator Rewind()
    {
        input.RewindHeld = true;
        yield return null;
        yield return null;
        Assert.IsTrue(rewind.IsRewinding, "o retrocesso não começou");
        yield return UntilRewound();
        input.RewindHeld = false;
    }

    // O retrocesso corre em tempo real; o limite é de frames, para o teste nunca travar
    private IEnumerator UntilRewound()
    {
        for (int i = 0; i < 5000 && rewind.IsRewinding; i++)
            yield return null;
        Assert.IsFalse(rewind.IsRewinding, "o retrocesso não terminou");
        yield return null;
    }

    private void AssertPlayable()
    {
        Assert.IsFalse(HitStop.IsFrozen, "o tempo ficou travado");
        Assert.IsFalse(input.Blocked, "os comandos ficaram bloqueados");
    }

    private void Hurt(float amount) => health.TakeDamage(Blow(amount, false, HitReaction.Normal));

    private DamageInfo Blow(float amount, bool heavy, HitReaction reaction)
    {
        return new DamageInfo { amount = amount, heavy = heavy, reaction = reaction, direction = Vector3.forward, point = movement.transform.position + Vector3.up };
    }

    private SparringAI CreateEnemy(float distance, float angle = 0f)
    {
        Vector3 position = movement.transform.position + Quaternion.Euler(0f, angle, 0f) * Vector3.forward * distance + Vector3.up * 0.1f;
        SparringAI enemy = Object.Instantiate(arena.enemyPrefab, position, Quaternion.Euler(0f, angle + 180f, 0f)).GetComponent<SparringAI>();
        enemy.chase = true;
        return enemy;
    }

    private float Distance(SparringAI enemy) => Vector3.Distance(enemy.transform.position, movement.transform.position);

    private static void Click(string label)
    {
        foreach (var button in Object.FindObjectsByType<UnityEngine.UI.Button>(FindObjectsSortMode.None))
            if (button.name == label)
            {
                button.onClick.Invoke();
                return;
            }
        Assert.Fail("botão não encontrado: " + label);
    }
}
