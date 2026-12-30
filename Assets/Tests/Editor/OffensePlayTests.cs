using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

// Ataque na cena real, em Play Mode, com o input simulado: golpes direcionais, carregado, pausa, cancelamentos,
// combate aéreo, golpes que saem do parkour, troca de arma, estilo e impacto.
// O boneco vai para um chão vazio longe do mapa; os golpes são os reais de cada arma.
public class OffensePlayTests
{
    private const string ScenePath = "Assets/Scenes/prototype.unity";
    private static readonly Vector3 Origin = new Vector3(0f, 80f, 400f);
    private static readonly string[] Weapons = { "Punhos", "Sword", "Espada Longa", "Espadao", "Adagas", "Espada e Escudo", "Espadas Duplas", "Alabarda", "Machados", "Machado de Guerra" };

    private struct Hit
    {
        public DamageInfo info;
        public float time;
        public string move;
    }

    private PlayerCombat combat;
    private ThirdPersonController movement;
    private PlayerInputReader input;
    private ParkourController parkour;
    private TargetLock targetLock;
    private StyleMeter style;
    private Health health;
    private Animator animator;
    private TrainingDummy dummy;
    private Transform cam;
    private Vector3 wish; // direção pedida, no mundo
    private readonly List<Hit> hits = new List<Hit>();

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
        parkour    = combat.GetComponent<ParkourController>();
        targetLock = combat.GetComponent<TargetLock>();
        style      = combat.GetComponent<StyleMeter>();
        health     = combat.GetComponent<Health>();
        animator   = combat.GetComponent<Animator>();
        cam        = Object.FindFirstObjectByType<ThirdPersonCamera>().transform;
        input.readHardware = false;
        Object.FindFirstObjectByType<ArenaDirector>().saveRecord = false;
        foreach (SparringAI ai in Object.FindObjectsByType<SparringAI>(FindObjectsSortMode.None))
            ai.enabled = false;
        dummy = GameObject.Find("TrainingDummy 1").GetComponent<TrainingDummy>();
        Box(new Vector3(0f, -0.5f, 0f), new Vector3(300f, 1f, 300f));
        MoveDummy(Vector3.zero);
        hits.Clear();
        wish = Vector3.zero;
        combat.HitLanded += (info, target) => hits.Add(new Hit { info = info, time = Time.time, move = combat.MoveLabel });
        Equip("Sword");
        yield return Place(new Vector3(0f, 0f, -1.6f));
    }

    [UnityTearDown]
    public IEnumerator LeaveScene()
    {
        Time.captureDeltaTime = 0f;
        Time.timeScale = 1f;
        TestSteps.Forget();
        yield return new ExitPlayMode();
    }

    // ---- Direcionais ----

    [UnityTest]
    public IEnumerator StingerCrossesTheGapAndStopsInReach([ValueSource(nameof(Weapons))] string weapon, [Values(3.5f, 4.5f, 5.5f, 6.5f, 7f)] float distance)
    {
        Equip(weapon);
        yield return Place(new Vector3(0f, 0f, -distance));
        wish = Vector3.forward;
        float start = Time.time;
        Heavy(false);
        yield return Step();
        yield return Step();
        Assert.AreEqual(Set.stinger, combat.CurrentAttack, "não saiu a estocada");
        yield return Until(() => hits.Count > 0, 1.2f);
        Assert.IsNotEmpty(hits, "a estocada não alcançou o boneco");
        float took = hits[0].time - start, gap = Gap;
        Debug.Log($"ESTOCADA {weapon} {distance} m: acertou em {took:F2} s, parou a {gap:F2} m");
        Assert.Less(took, 0.75f, "demorou demais");
        Assert.That(gap, Is.InRange(combat.contactDistance - 0.15f, Set.idealDistance + 1.1f), "parou na distância errada");
        wish = Vector3.zero;
        yield return Free();
    }

    // Mira travada e para trás (ou parado): salta para trás de olho no alvo. Para o lado, continua a cambalhota
    [UnityTest]
    public IEnumerator LockedBackDodgeHopsFacingTheTarget([Values("trás", "parado", "lado", "sem mira")] string how)
    {
        yield return Place(new Vector3(0f, 0f, -2f));
        if (how != "sem mira")
        {
            targetLock.Acquire();
            Assert.IsTrue(targetLock.IsLocked, "a mira não travou");
        }
        wish = how == "parado" ? Vector3.zero : how == "lado" ? Vector3.right : Vector3.back;
        yield return Seconds(0.1f);
        Vector3 from = movement.transform.position;
        input.DodgePressed = true;
        yield return Until(() => combat.IsDodging, 0.5f);
        Assert.IsTrue(combat.IsDodging, "não esquivou");
        bool hop = how == "trás" || how == "parado";
        float turned = 0f, took = Time.time;
        yield return Step();
        yield return Step();
        Assert.AreEqual(hop, animator.GetNextAnimatorStateInfo(0).IsName(combat.dodgeBackState) || animator.GetCurrentAnimatorStateInfo(0).IsName(combat.dodgeBackState), "animação errada");
        while (combat.IsDodging && Time.time - took < 2f)
        {
            Vector3 to = dummy.transform.position - movement.transform.position;
            to.y = 0f;
            turned = Mathf.Max(turned, Vector3.Angle(movement.transform.forward, to));
            yield return Step();
        }
        Vector3 moved = movement.transform.position - from;
        Debug.Log($"ESQUIVA {how}: andou {moved.z:F2} m para o alvo e {moved.x:F2} de lado, virou até {turned:F0} graus, {Time.time - took:F2} s");
        if (hop)
        {
            Assert.Less(turned, 20f, "tirou os olhos do alvo");
            Assert.That(-moved.z, Is.InRange(1.5f, 3.6f), "distância do salto");
        }
        else
            Assert.Greater(turned, 60f, "a cambalhota não virou para onde ia");
        wish = Vector3.zero;
        yield return Free();
    }

    // De perto a estocada não teria para onde ir: continua a sequência pesada
    [UnityTest]
    public IEnumerator HeavyTowardsACloseTargetIsTheCommonOne()
    {
        wish = Vector3.forward;
        Heavy(false);
        yield return Step();
        Assert.AreEqual(Set.heavyCombo[0], combat.CurrentAttack);
        wish = Vector3.zero;
        yield return Free();
    }

    [UnityTest]
    public IEnumerator HeavyAwayFromTheTargetLaunches([Values(true, false)] bool locked)
    {
        if (locked)
        {
            targetLock.Acquire();
            Assert.IsTrue(targetLock.IsLocked, "não travou a mira");
        }
        wish = Vector3.back;
        yield return Step();
        Heavy(false);
        yield return Step();
        yield return Step();
        Assert.AreEqual(Set.launcher, combat.CurrentAttack, "para trás + pesado não lançou");
        yield return Until(() => dummy.IsAirborne, 1f);
        Assert.IsTrue(dummy.IsAirborne, "o boneco não subiu");
        wish = Vector3.zero;
        yield return Free();
    }

    // O direcional que chega um instante depois do botão ainda vale
    [UnityTest]
    public IEnumerator LateDirectionStillTurnsIntoAStinger()
    {
        yield return Place(new Vector3(0f, 0f, -4.5f));
        Heavy(false);
        yield return Step();
        Assert.AreEqual(Set.heavyCombo[0], combat.CurrentAttack);
        wish = Vector3.forward;
        yield return Step();
        yield return Step();
        Assert.AreEqual(Set.stinger, combat.CurrentAttack);
    }

    [UnityTest]
    public IEnumerator LauncherTapStaysDownAndHoldRises([ValueSource(nameof(Weapons))] string weapon, [Values(false, true)] bool hold)
    {
        Equip(weapon);
        yield return Place(new Vector3(0f, 0f, -1.6f));
        input.LauncherPressed = true;
        input.LauncherHeld    = hold;
        float top = 0f, dummyTop = 0f, busy = 0f, start = Time.time;
        for (int i = 0; i < 3000 && Time.time < start + 1f; i++)
        {
            yield return Step();
            top      = Mathf.Max(top, Local.y);
            dummyTop = Mathf.Max(dummyTop, dummy.transform.position.y - Origin.y);
            if (combat.IsBusy)
                busy = Time.time - start;
        }
        Debug.Log($"LANÇADOR {weapon} segurado {hold}: player {top:F2} m, boneco {dummyTop:F2} m, livre em {busy:F2} s");
        Assert.Greater(dummyTop, 1.2f, "o boneco não subiu");
        if (hold)
            Assert.Greater(top, 1.2f, "segurando, o player deveria subir junto");
        else
        {
            Assert.Less(top, 0.2f, "no toque o player deveria ficar no chão");
            Assert.Less(busy, weapon == "Sword" ? 0.5f : 0.8f, "o lançador do chão prende demais");
        }
    }

    // Segurar Q e já sair clicando: a subida não pode ser cortada, e os cliques viram combo no ar
    [UnityTest]
    public IEnumerator HoldingLauncherAndMashingFightsInTheAir([ValueSource(nameof(Weapons))] string weapon)
    {
        Equip(weapon);
        yield return Place(new Vector3(0f, 0f, -1.6f));
        int air = 0;
        combat.HitLanded += (info, target) => air += movement.IsGrounded ? 0 : 1;
        input.LauncherPressed = input.LauncherHeld = true;
        yield return Step();
        float top = 0f, end = Time.time + 1.6f;
        for (int i = 0; i < 3000 && Time.time < end; i++)
        {
            if (i % 8 == 0)
                input.AttackPressed = true;
            yield return Step();
            top = Mathf.Max(top, Local.y);
        }
        input.LauncherHeld = false;
        Debug.Log($"LANÇADOR E CLIQUES {weapon}: subiu {top:F2} m, {air} acertos no ar");
        Assert.Greater(top, 1.2f, "os cliques cortaram a subida");
        Assert.GreaterOrEqual(air, 2, "o combo não seguiu no ar");
    }

    // ---- Carregado e pausa ----

    // O toque sai no mesmo instante que o golpe pedido por código, sem esperar para ver se vai carregar
    [UnityTest]
    public IEnumerator HeavyTapHasNoDelay([ValueSource(nameof(Weapons))] string weapon)
    {
        Equip(weapon);
        var took = new List<float>();
        foreach (int held in new[] { 0, 5, 9 })
        {
            yield return Place(new Vector3(0f, 0f, -1.6f));
            // A pausa do golpe anterior corre em tempo real: com quadros rápidos ela sobra e estica esta medida
            for (int i = 0; i < 6000 && Time.timeScale < 1f; i++)
                yield return Step();
            hits.Clear();
            float start = Time.time;
            if (held == 0)
                combat.RequestHeavy();
            else
                Heavy(true);
            yield return Step();
            Assert.AreEqual(Set.heavyCombo[0], combat.CurrentAttack, "o pesado não saiu no mesmo frame");
            for (int i = 1; i < held; i++)
                yield return Step();
            input.HeavyHeld = false;
            yield return Until(() => hits.Count > 0, 1.5f);
            Assert.IsNotEmpty(hits, "o pesado não acertou");
            Assert.AreEqual(Set.heavyCombo[0].damage, hits[0].info.amount, 0.01f, "o toque mudou o dano");
            took.Add(hits[0].time - start);
        }
        Debug.Log($"TOQUE {weapon}: por código {took[0]:F3} s, 5 frames {took[1]:F3} s, 9 frames {took[2]:F3} s");
        Assert.Less(took[1], took[0] + 0.02f, "o toque ganhou atraso");
        Assert.Less(took[2], took[0] + 0.02f, "o toque um pouco mais longo ganhou atraso");
    }

    [UnityTest]
    public IEnumerator HeldHeavyChargesAndHitsHarder([ValueSource(nameof(Weapons))] string weapon)
    {
        Equip(weapon);
        yield return Place(new Vector3(0f, 0f, -1.6f));
        bool full = false;
        float released = -1f;
        combat.ChargeFilled   += () => full = true;
        combat.ChargeReleased += level => released = level;
        Heavy(true);
        yield return Until(() => combat.IsCharging, 0.5f);
        Assert.IsTrue(combat.IsCharging, "não começou a carregar");
        Assert.AreEqual(Set.charged, combat.CurrentAttack);
        yield return Seconds(1.2f);
        Assert.IsTrue(full, "não encheu");
        Assert.IsTrue(combat.IsCharging, "soltou sozinho");
        Assert.IsEmpty(hits, "acertou antes de soltar");
        Assert.Less(combat.NormalizedTime, Set.charged.FirstHitWindowStart, "a preparação passou do corte");
        float start = Time.time;
        input.HeavyHeld = false;
        yield return Until(() => hits.Count > 0, 1f);
        Assert.IsNotEmpty(hits, "o golpe carregado não acertou");
        Debug.Log($"CARREGADO {weapon}: acertou {hits[0].time - start:F2} s depois de soltar, dano {hits[0].info.amount:F0}");
        Assert.AreEqual(1f, released, 0.001f);
        Assert.Less(hits[0].time - start, 0.5f, "demorou para sair depois de soltar");
        Assert.AreEqual(Set.charged.damage, hits[0].info.amount, 0.01f);
        Assert.AreEqual("Golpe carregado", hits[0].move);
        yield return Free();
    }

    // Segurar o pesado prepara o golpe no lugar; o avanço só vem ao soltar e acaba com o corte
    [UnityTest]
    public IEnumerator ChargeStaysInPlaceUntilReleased([ValueSource(nameof(Weapons))] string weapon)
    {
        Equip(weapon);
        yield return Place(new Vector3(0f, 0f, -20f));
        Heavy(true);
        yield return Until(() => combat.IsCharging, 0.5f);
        Vector3 began = Local;
        yield return Seconds(0.6f);         // o passo da preparação, que é da animação
        Vector3 start = Local;
        float farthest = 0f;
        for (float t = 0f; t < 2f; t += Time.deltaTime)
        {
            yield return Step();
            farthest = Mathf.Max(farthest, Vector3.ProjectOnPlane(Local - start, Vector3.up).magnitude);
        }
        Assert.IsTrue(combat.IsCharging);
        Vector3 held = Local;
        input.HeavyHeld = false;
        yield return Until(() => !combat.IsAttacking || combat.NormalizedTime >= Set.charged.LastHitWindowEnd + 0.02f, 1.5f);
        Vector3 struck = Local;
        yield return Free();
        Debug.Log($"CARREGADO {weapon}: deu um passo de {(start - began).magnitude:F2} m, andou {farthest:F2} m segurando, {(struck - held).magnitude:F2} m no golpe e {(Local - struck).magnitude:F2} m depois");
        Assert.Less((start - began).magnitude, 1.1f);
        Assert.Less(farthest, 0.06f, "deslizou segurando o golpe");
        if (Set.charged.carrySpeed > 0f)
        {
            Assert.Greater((struck - held).magnitude, 0.5f, "não avançou ao soltar");
            Assert.Less((Local - struck).magnitude, 0.5f, "continuou deslizando depois do corte");
        }
    }

    // Carregando dá para girar e mirar em outro lado
    [UnityTest]
    public IEnumerator ChargeTurnsToAim()
    {
        yield return Place(new Vector3(0f, 0f, -20f));
        Heavy(true);
        yield return Seconds(0.5f);
        Assert.IsTrue(combat.IsCharging);
        wish = Vector3.right;
        yield return Seconds(0.5f);
        Assert.Less(Vector3.Angle(movement.transform.forward, Vector3.right), 10f, "não girou enquanto carregava");
        Assert.Less((Local - new Vector3(0f, 0f, -20f)).magnitude, 1.5f, "andou carregando");
        input.HeavyHeld = false;
        wish = Vector3.zero;
        yield return Free();
    }

    [UnityTest]
    public IEnumerator ChargeStopsWithDodgeDamageAndRewind([Values("esquiva", "dano", "retrocesso", "pulo")] string how)
    {
        Heavy(true);
        yield return Seconds(0.5f);
        Assert.IsTrue(combat.IsCharging);
        if (how == "esquiva") input.DodgePressed = true;
        else if (how == "pulo") input.JumpPressed = true;
        else if (how == "dano") health.TakeDamage(new DamageInfo { amount = 5f, direction = Vector3.back, knockback = 0.3f });
        else
        {
            combat.GetComponent<TimeRewind>().AddCharge(100f);
            input.RewindHeld = true;
        }
        yield return Step();
        yield return Step();
        Assert.IsFalse(combat.IsCharging, "continuou carregando");
        if (how == "esquiva") Assert.IsTrue(combat.IsDodging);
        if (how == "pulo") Assert.Greater(movement.VerticalVelocity, 2f, "não pulou");
        yield return Seconds(0.4f);
        input.RewindHeld = input.HeavyHeld = false;
        hits.Clear();
        yield return Seconds(1.5f);
        Assert.IsEmpty(hits, "o golpe cortado ainda saiu");
        yield return Free();
    }

    [UnityTest]
    public IEnumerator MenuDoesNotReleaseTheCharge()
    {
        var menu = Object.FindFirstObjectByType<GameMenu>();
        Heavy(true);
        yield return Seconds(0.5f);
        menu.Pause();
        for (int i = 0; i < 10; i++)
        {
            input.HeavyHeld = false; // com o menu aberto a leitura do teclado zera tudo
            yield return null;
        }
        Assert.IsTrue(combat.IsCharging, "abrir o menu soltou o golpe");
        input.HeavyHeld = true;
        menu.Resume();
        yield return Seconds(0.3f);
        Assert.IsTrue(combat.IsCharging);
        input.HeavyHeld = false;
        yield return Until(() => hits.Count > 0, 1f);
        Assert.IsNotEmpty(hits);
        yield return Free();
    }

    [UnityTest]
    public IEnumerator PauseAfterSecondHitChangesTheCombo([ValueSource(nameof(Weapons))] string weapon)
    {
        Equip(weapon);
        yield return Place(new Vector3(0f, 0f, -1.4f));
        bool opened = false;
        combat.PauseOpened += () => opened = true;
        yield return Light(0);
        yield return Light(1);
        yield return Until(() => opened, 1.5f);
        Assert.IsTrue(opened, "a janela da pausa não abriu");
        input.AttackPressed = true;
        yield return Step();
        Assert.AreEqual(Set.delayedCombo[0], combat.CurrentAttack, "o clique depois da pausa não mudou a sequência");
        if (Set.delayedCombo.Length == 1) // o espadão fecha a pausa num golpe só
        {
            yield return Free(4f);
            yield break;
        }
        yield return Until(() => combat.NormalizedTime > 0.3f, 1f);
        input.AttackPressed = true;
        yield return Until(() => combat.CurrentAttack == Set.delayedCombo[1], 1.5f);
        Assert.AreEqual(Set.delayedCombo[1], combat.CurrentAttack, "a sequência da pausa não continuou");
        yield return Free(4f);
    }

    // Sem pausa, a sequência comum segue; e a janela fecha sozinha
    [UnityTest]
    public IEnumerator SteadyClicksKeepTheCommonCombo()
    {
        yield return Light(0);
        yield return Light(1);
        yield return Light(2);
        yield return Free(4f);
        yield return Light(0);
        yield return Light(1);
        yield return Seconds(2.4f);
        input.AttackPressed = true;
        yield return Step();
        Assert.AreEqual(Set.lightCombo[0], combat.CurrentAttack, "a janela da pausa não fechou");
    }

    // ---- Cancelamentos ----

    [UnityTest]
    public IEnumerator HitCanBeCancelledIntoDodgeJumpAndGuard([Values("esquiva", "pulo", "guarda")] string how)
    {
        input.AttackPressed = true;
        yield return Until(() => hits.Count > 0, 1f);
        Assert.IsTrue(combat.CanCancelAttack);
        Assert.Less(combat.NormalizedTime, combat.CurrentAttack.comboTime, "o teste precisa cortar antes da hora de encadear");
        if (how == "esquiva") input.DodgePressed = true;
        else if (how == "pulo") input.JumpPressed = true;
        else input.GuardPressed = true;
        yield return Step();
        Assert.IsFalse(combat.IsAttacking, "o golpe não foi cortado");
        if (how == "esquiva") Assert.IsTrue(combat.IsDodging);
        if (how == "pulo") Assert.Greater(movement.VerticalVelocity, 4f, "não pulou");
        if (how == "guarda") Assert.IsTrue(combat.GetComponent<PlayerDefense>().IsGuarding, "não ergueu a guarda");
        yield return Free();
    }

    // Antes do corte só a esquiva sai; no meio dele o pedido espera
    [UnityTest]
    public IEnumerator WindUpOnlyCancelsIntoDodge()
    {
        yield return Place(new Vector3(0f, 0f, -20f)); // sem acertar ninguém
        input.HeavyPressed = true;
        yield return Step();
        yield return Step();
        input.JumpPressed = true;
        yield return Step();
        yield return Step();
        Assert.IsTrue(combat.IsAttacking && movement.IsGrounded, "o pulo cortou a preparação");
        input.DodgePressed = true;
        yield return Step();
        Assert.IsTrue(combat.IsDodging, "a esquiva não cortou a preparação");
        yield return Free();
        yield return Seconds(0.5f);

        input.HeavyPressed = true;
        yield return Step();
        AttackData attack = combat.CurrentAttack;
        Assert.IsNotNull(attack);
        yield return Until(() => combat.NormalizedTime > attack.FirstHitWindowStart + 0.01f, 1f);
        input.DodgePressed = true;
        yield return Step();
        Assert.IsTrue(combat.IsAttacking, "a esquiva cortou o golpe no meio do corte");
        yield return Until(() => combat.IsDodging, 1f);
        Assert.IsTrue(combat.IsDodging, "o pedido de esquiva se perdeu");
        yield return Free();
    }

    [UnityTest]
    public IEnumerator SwitchingWeaponsKeepsThePlaceInTheCombo([Values("Espada Longa", "Adagas", "Machado de Guerra", "Sword")] string from)
    {
        Equip(from == "Sword" ? "Espada Longa" : "Sword");
        Equip(from);
        MeleeWeapon first = combat.Weapon;
        yield return Place(new Vector3(0f, 0f, -1.6f));
        yield return Light(0);
        yield return Light(1);
        yield return Until(() => combat.CanCancelAttack, 1f);
        MeleeWeapon other = null;
        foreach (MeleeWeapon w in combat.Arsenal)
            if (w != first && (from == "Sword" || w.name == "Sword"))
                other = w;
        input.WeaponSlotPressed = other.slot;
        yield return Step();
        Assert.AreEqual(other, combat.Weapon, "não trocou no meio do golpe");
        Assert.IsTrue(combat.IsAttacking, "trocar de arma cortou o golpe");
        int before = hits.Count;
        input.AttackPressed = true;
        yield return Until(() => combat.CurrentAttack == Set.lightCombo[2], 1.2f);
        Assert.AreEqual(other.moveset.lightCombo[2], combat.CurrentAttack, "a sequência não continuou do mesmo ponto");
        yield return Until(() => hits.Count > before, 1.2f);
        Assert.Greater(hits.Count, before, $"a arma nova ({other.name}, {combat.MoveLabel}) não acertou: boneco a {Vector3.Distance(movement.transform.position, dummy.transform.position):F2} m, ângulo {Vector3.Angle(movement.transform.forward, dummy.transform.position - movement.transform.position):F0}");
        yield return Free(4f);
    }

    // ---- Ar ----

    [UnityTest]
    public IEnumerator EnemyStepBouncesAndGivesEverythingBack()
    {
        int steps = 0;
        combat.EnemyStepped += foe => steps++;
        yield return Place(new Vector3(0f, 2.6f, -1.2f), 0);
        yield return Step();
        // Gasta a esquiva no ar antes
        input.DodgePressed = true;
        wish = Vector3.back;
        yield return Step();
        Assert.IsTrue(combat.IsAirDashing, "a esquiva no ar não saiu");
        yield return Until(() => !combat.IsBusy, 1f);
        Assert.IsFalse(combat.CanAirDash);
        wish = Vector3.zero;
        movement.Teleport(Origin + new Vector3(0f, 2.6f, -1.2f), Quaternion.identity);
        yield return Step();
        Assert.IsFalse(movement.IsGrounded, "o teste precisa do player no ar");
        float before = Local.y;
        input.JumpPressed = true;
        yield return Step();
        Assert.IsTrue(combat.IsEnemyStepping, "não pisou no boneco");
        yield return Step();
        Assert.IsTrue(Playing("EnemyStep"), "sem a animação do pisão");
        yield return Until(() => steps > 0, 0.5f);
        Assert.AreEqual(1, steps);
        Assert.Greater(movement.VerticalVelocity, 6f, "o pisão não impulsionou");
        Assert.IsTrue(movement.CanDoubleJump, "não devolveu o pulo duplo");
        Assert.IsTrue(combat.CanAirDash, "não devolveu a esquiva no ar");
        float top = 0f, end = Time.time + 1f;
        for (int i = 0; i < 2000 && Time.time < end; i++)
        {
            yield return Step();
            top = Mathf.Max(top, Local.y);
        }
        Debug.Log($"PISÃO subiu {top - before:F2} m");
        Assert.That(top - before, Is.InRange(0.6f, 3.2f), "altura do pisão");
        yield return Free();
    }

    // Golpe aéreo que acertou, pisão, golpe de novo: o combo recomeça lá em cima
    [UnityTest]
    public IEnumerator EnemyStepCancelsAnAirAttackThatHit()
    {
        yield return Launched();
        yield return AirHits(1);
        Assert.IsTrue(combat.IsAirAttacking);
        input.JumpPressed = true;
        yield return Step();
        Assert.IsTrue(combat.IsEnemyStepping, "o pisão não cortou o golpe aéreo");
        yield return Until(() => !combat.IsBusy, 0.5f);
        int before = hits.Count;
        yield return AirHits(before + 2);
        Assert.IsFalse(movement.IsGrounded, "o combo não recomeçou no ar");
        yield return Free(4f);
    }

    [UnityTest]
    public IEnumerator AirDashOncePerJump()
    {
        yield return Place(new Vector3(0f, 5f, -20f), 0);
        wish = Vector3.right;
        yield return Step();
        yield return Step();
        Vector3 from = movement.transform.position;
        input.DodgePressed = true;
        yield return Step();
        Assert.IsTrue(combat.IsAirDashing, "a esquiva no ar não saiu");
        yield return Step();
        Assert.IsTrue(Playing("AirDash"), "sem a animação da esquiva no ar");
        yield return Until(() => !combat.IsAirDashing, 1f);
        Vector3 moved = movement.transform.position - from;
        Debug.Log($"ESQUIVA NO AR andou {moved.x:F1} m, desceu {-moved.y:F2} m");
        Assert.That(moved.x, Is.InRange(3f, 7f));
        Assert.Less(Mathf.Abs(moved.y), 0.4f, "não segurou a altura");
        input.DodgePressed = true;
        yield return Step();
        Assert.IsFalse(combat.IsDodging, "esquivou duas vezes no mesmo pulo");
        wish = Vector3.zero;
        yield return Until(() => movement.IsGrounded, 3f);
        yield return Seconds(0.5f);
        Assert.AreEqual(1f, movement.GravityScale, 1e-4f);
        input.JumpPressed = true;
        yield return Seconds(0.15f);
        input.DodgePressed = true;
        yield return Step();
        Assert.IsTrue(combat.IsAirDashing, "o chão não devolveu a esquiva no ar");
        yield return Free();
    }

    // O combo aéreo se mantém na altura do alvo, e o último golpe o crava no chão
    [UnityTest]
    public IEnumerator AirComboHoldsHeightAndEndsWithASlam([ValueSource(nameof(Weapons))] string weapon)
    {
        Equip(weapon);
        yield return Launched();
        float worst = 0f, end = Time.time + 4f;
        bool slammed = false;
        for (int i = 0; i < 4000 && Time.time < end && !slammed && !(movement.IsGrounded && hits.Count > 1); i++)
        {
            if (i % 4 == 0)
                input.AttackPressed = true;
            yield return Step();
            slammed = hits.Exists(h => h.info.reaction == HitReaction.Slam);
            if (hits.Count > 1 && dummy.IsAirborne && !slammed)
                worst = Mathf.Max(worst, Mathf.Abs(dummy.transform.position.y - movement.transform.position.y));
        }
        Debug.Log($"COMBO AÉREO {weapon}: {hits.Count} acertos, maior diferença de altura {worst:F2} m, cravou {slammed}");
        Assert.IsTrue(slammed, "o último golpe não jogou o alvo para baixo");
        Assert.Less(worst, 1.4f, "o player saiu da altura do alvo");
        yield return Until(() => !dummy.IsAirborne, 2f);
        Assert.IsFalse(dummy.IsAirborne);
        yield return Free(4f);
    }

    [UnityTest]
    public IEnumerator SlamFollowsTheTarget()
    {
        yield return Place(new Vector3(0f, 4.5f, -4.5f), 0);
        yield return Step();
        input.HeavyPressed = true;
        yield return Until(() => hits.Count > 0, 2f);
        Assert.IsNotEmpty(hits, "o golpe de queda não alcançou o alvo");
        Assert.That(Gap, Is.InRange(0.6f, 2.2f), "caiu longe ou em cima do alvo");
        yield return Free();
    }

    // Do ar, para a frente + pesado com o alvo longe: desce em diagonal e o corte sai na chegada, sem salto no caminho
    [UnityTest]
    public IEnumerator DiveArrivesWithTheCut([Values(4f, 6.5f, 9f)] float distance, [Values(1.6f, 4f)] float height)
    {
        yield return Place(new Vector3(0f, height, -distance), 0);
        wish = Vector3.forward;
        yield return Step();
        float start = Time.time, fastest = 0f;
        Heavy(false);
        yield return Step();
        Assert.AreEqual(Set.dive, combat.CurrentAttack, "não saiu o mergulho");
        Assert.AreEqual("Mergulho", combat.MoveLabel);
        Vector3 last = movement.transform.position;
        float landed = -1f, reach = 0f;     // a distância vale na chegada: depois o golpe arremessa o boneco
        for (int i = 0; i < 120 && (hits.Count == 0 || landed < 0f); i++)
        {
            float before = Time.time;
            yield return Step();
            if (Time.time > before)
                fastest = Mathf.Max(fastest, (movement.transform.position - last).magnitude / (Time.time - before));
            last = movement.transform.position;
            if (landed < 0f && movement.IsGrounded)
            {
                landed = Time.time;
                reach  = Gap;
            }
        }
        Assert.IsNotEmpty(hits, "o mergulho não alcançou o boneco");
        Debug.Log($"MERGULHO {distance} m de {height} m: chão em {landed - start:F2} s, acerto em {hits[0].time - start:F2} s, a {reach:F2} m, até {fastest:F0} m/s");
        Assert.AreEqual(landed, hits[0].time, 0.12f, "o corte e o chão não chegaram juntos");
        Assert.AreEqual(HitReaction.Slam, hits[0].info.reaction);
        Assert.Less(fastest, 50f, "teleporte no mergulho");
        Assert.Less(landed - start, 0.8f, "demorou demais");
        yield return Seconds(0.3f);
        Assert.AreEqual(1, hits.Count, "o mergulho bateu mais de uma vez");
        Assert.That(reach, Is.InRange(0.8f, Set.idealDistance + 1f), "parou na distância errada");
        wish = Vector3.zero;
        yield return Free();
    }

    [UnityTest]
    public IEnumerator DiveNeedsDirectionDistanceAndTheSword([Values("sem direção", "perto", "para o outro lado", "outra arma")] string why)
    {
        if (why == "outra arma")
            Equip("Espada Longa");
        yield return Place(new Vector3(0f, 3f, why == "perto" ? -2f : -6f), 0);
        wish = why == "sem direção" ? Vector3.zero : why == "para o outro lado" ? Vector3.back : Vector3.forward;
        yield return Step();
        Heavy(false);
        yield return Step();
        Assert.AreEqual(Set.slam, combat.CurrentAttack, "devia ser o golpe de queda comum");
        wish = Vector3.zero;
        yield return Free(4f);
    }

    // Parede no caminho ou dano no meio: o mergulho acaba e nada fica preso
    [UnityTest]
    public IEnumerator DiveInterruptedLeavesThePlayerFree([Values("parede", "dano")] string how)
    {
        if (how == "parede")
            Box(new Vector3(0f, 3f, -3f), new Vector3(8f, 6f, 0.5f));
        yield return Place(new Vector3(0f, 3f, -8f), 0);
        wish = Vector3.forward;
        yield return Step();
        Heavy(false);
        yield return Step();
        Assert.AreEqual(Set.dive, combat.CurrentAttack);
        wish = Vector3.zero;
        if (how == "dano")
        {
            yield return Seconds(0.24f);
            health.TakeDamage(new DamageInfo { amount = 5f, direction = Vector3.back });
        }
        yield return Free(4f);
        if (how == "parede")
            Assert.Less(movement.transform.position.z - Origin.z, -3f, "atravessou a parede");
    }

    // ---- Parkour ----

    [UnityTest]
    public IEnumerator SlideAttackKeepsTheSpeed([ValueSource(nameof(Weapons))] string weapon)
    {
        Equip(weapon);
        yield return Place(new Vector3(0f, 0f, -40f));
        wish = Vector3.forward;
        input.SprintHeld = true;
        yield return Until(() => Local.z > -18f, 6f);
        input.CrouchPressed = input.CrouchHeld = true;
        yield return Seconds(0.25f);
        Assert.AreEqual(ParkourController.State.GroundSlide, parkour.Current);
        float speed = movement.PlanarVelocity.magnitude;
        input.AttackPressed = true;
        yield return Step();
        input.CrouchHeld = false;
        Assert.AreEqual(Set.slideAttack, combat.CurrentAttack, "clique escorregando não usou o golpe próprio");
        float from = Local.z, start = Time.time;
        yield return Seconds(0.2f);
        float kept = (Local.z - from) / (Time.time - start);
        Debug.Log($"ESCORREGADA {speed:F1} m/s antes, {kept:F1} m/s no golpe");
        Assert.Greater(kept, speed * 0.65f, "perdeu o embalo");
        input.SprintHeld = false;
        wish = Vector3.zero;
        yield return Free();
    }

    [UnityTest]
    public IEnumerator WallAttackLeapsAtTheTarget([ValueSource(nameof(Weapons))] string weapon, [Values(false, true)] bool heavy)
    {
        Equip(weapon);
        MoveDummy(new Vector3(-3.5f, 0f, 24f));
        Box(new Vector3(1.6f, 4f, 30f), new Vector3(1f, 8f, 60f));
        yield return Place(Vector3.zero);
        wish = Vector3.forward;
        input.SprintHeld = true;
        yield return Until(() => Local.z > 5f, 3f);
        input.JumpPressed = true;
        yield return Until(() => parkour.Current == ParkourController.State.WallRun, 1f);
        Assert.AreEqual(ParkourController.State.WallRun, parkour.Current);
        yield return Until(() => Local.z > 17f, 2f);
        if (heavy) input.HeavyPressed = true;
        else       input.AttackPressed = true;
        yield return Step();
        Assert.AreEqual(heavy ? Set.slam : Set.wallAttack, combat.CurrentAttack);
        yield return Until(() => hits.Count > 0, 1.5f);
        Assert.IsNotEmpty(hits, "o ataque da parede não chegou ao alvo");
        input.SprintHeld = false;
        wish = Vector3.zero;
        yield return Free();
    }

    // Transpor uma mureta no meio da luta segura a nota; fora dela não rende nada
    [UnityTest]
    public IEnumerator ParkourKeepsTheStyleAlive([Values(false, true)] bool fighting)
    {
        yield return Place(new Vector3(0f, 0f, -30f));
        Box(new Vector3(0f, 0.55f, -22f), new Vector3(8f, 1.1f, 0.6f));
        bool scored = false, vaulted = false;
        style.ActionScored += (action, yield) => scored |= action == "Transposição";
        parkour.Vaulted    += () => vaulted = true;
        style.ResetStyle();
        if (fighting)
            style.Add("Golpe", 80f);
        wish = Vector3.forward;
        input.SprintHeld = true;
        yield return Until(() => vaulted, 4f);
        Assert.IsTrue(vaulted, "não passou por cima da mureta");
        Assert.AreEqual(fighting, scored);
        input.SprintHeld = false;
        wish = Vector3.zero;
        yield return Free();
    }

    // ---- Alvos difíceis ----

    // Alvo andando para o lado e para longe: o golpe leve ainda chega
    [UnityTest]
    public IEnumerator LightAttackSticksToAWalkingTarget()
    {
        yield return Place(new Vector3(0f, 0f, -3.4f));
        input.AttackPressed = true;
        for (int i = 0; i < 60 && hits.Count == 0; i++)
        {
            dummy.WalkVelocity = new Vector3(2f, 0f, 2.5f);
            yield return Step();
        }
        dummy.WalkVelocity = Vector3.zero;
        Assert.IsNotEmpty(hits, "o golpe não alcançou o alvo que andava");
        yield return Free();
    }

    [UnityTest]
    public IEnumerator TargetDyingMidDashLeavesThePlayerFree()
    {
        yield return Place(new Vector3(0f, 0f, -7f));
        wish = Vector3.forward;
        Heavy(false);
        yield return Until(() => combat.IsDashing, 0.3f);
        Assert.IsTrue(combat.IsDashing);
        yield return Seconds(0.1f);
        dummy.Health.TakeDamage(new DamageInfo { amount = 9999f, direction = Vector3.right });
        wish = Vector3.zero;
        yield return Seconds(0.4f);
        Assert.IsFalse(combat.IsDashing, "continuou viajando para um alvo morto");
        yield return Free();
    }

    [UnityTest]
    public IEnumerator DamageMidDashStopsIt()
    {
        yield return Place(new Vector3(0f, 0f, -7f));
        wish = Vector3.forward;
        Heavy(false);
        yield return Until(() => combat.IsDashing, 0.3f);
        Assert.IsTrue(combat.IsDashing);
        health.TakeDamage(new DamageInfo { amount = 5f, direction = Vector3.back, knockback = 0.3f });
        wish = Vector3.zero;
        Assert.IsFalse(combat.IsDashing);
        yield return Seconds(1f);
        Assert.IsEmpty(hits);
        yield return Free();
    }

    // Uma mureta no caminho para a estocada, em vez de deixá-la patinando
    [UnityTest]
    public IEnumerator WallStopsTheStinger()
    {
        yield return Place(new Vector3(0f, 0f, -6.5f));
        Box(new Vector3(0f, 0.6f, -3.5f), new Vector3(6f, 1.2f, 0.4f));
        wish = Vector3.forward;
        Heavy(false);
        yield return Until(() => combat.IsDashing, 0.3f);
        Assert.IsTrue(combat.IsDashing);
        yield return Until(() => !combat.IsDashing, 1f);
        Assert.IsFalse(combat.IsDashing, "ficou patinando na mureta");
        wish = Vector3.zero;
        Assert.Less(Local.z, -3.5f, "atravessou a mureta");
        yield return Free();
    }

    // ---- Estilo ----

    [UnityTest]
    public IEnumerator StyleRewardsVarietyDecaysAndDropsWithDamage()
    {
        style.ResetStyle();
        for (int i = 0; i < 8; i++) style.Add("Golpe repetido", 30f);
        float same = style.Value;
        style.ResetStyle();
        for (int i = 0; i < 8; i++) style.Add("Golpe " + i, 30f);
        float varied = style.Value;
        Assert.Greater(varied, same * 2f, "variar deveria render bem mais que repetir");
        Assert.AreEqual("B", style.Letter);

        yield return Seconds(1f);
        Assert.Less(style.Value, varied, "a nota não cai com o tempo");
        for (int i = 10; i < 20; i++) style.Add("Golpe " + i, 40f);
        int before = style.Rank;
        Assert.GreaterOrEqual(before, 4);
        health.TakeDamage(new DamageInfo { amount = 5f, direction = Vector3.back });
        Assert.AreEqual(before - 2, style.Rank, "o dano deveria derrubar duas notas");
        style.Add("Limite", 99999f);
        Assert.AreEqual("SSS", style.Letter);
        float value = style.Value;
        style.ResetStyle();
        StyleMeter.Award("Aparo", 10f); // a defesa soma por aqui
        Assert.AreEqual(10f, style.Value, 0.01f);
        Assert.Greater(value, 600f);
        yield return Free();
    }

    [UnityTest]
    public IEnumerator HitsScoreWithTheRankMultiplierAndTheLastKillSlowsTime()
    {
        var arena = Object.FindFirstObjectByType<ArenaDirector>();
        arena.breakTime = 0.2f;
        arena.StartArena();
        bool final = false;
        style.FinalBlow += () => final = true;
        yield return Until(() => arena.State == ArenaDirector.Phase.Fighting && arena.Alive > 0, 6f);
        yield return Seconds(1f);
        // Mata todos com golpes de verdade, um por um
        for (int guard = 0; guard < 30 && arena.Wave == 1 && !final; guard++)
        {
            TrainingDummy foe = null;
            foreach (TrainingDummy d in TrainingDummy.All)
            {
                if (d.TryGetComponent(out SparringAI ai))
                    ai.enabled = false;
                if (!d.Health.IsDead && !d.respawns && d.IsStanding)
                    foe = d;
            }
            if (foe == null)
            {
                yield return Seconds(0.2f);
                continue;
            }
            foe.Health.TakeDamage(new DamageInfo { amount = Mathf.Max(0f, foe.Health.Current - 1f), direction = Vector3.forward });
            movement.Teleport(foe.transform.position + foe.transform.forward * 1.4f, Quaternion.LookRotation(-foe.transform.forward));
            yield return Seconds(0.1f);
            input.AttackPressed = true;
            yield return Seconds(0.9f);
        }
        Assert.IsTrue(final, "o último inimigo da onda não teve câmera lenta");
        Assert.Greater(style.Score, 100, "os golpes não deram pontos");
        Debug.Log($"PONTOS {style.Score} na onda 1");
    }

    // ---- Impacto ----

    // A tremida desloca só o quadril do alvo e devolve o osso ao lugar; o rastro não deixa outro corpo no player
    [UnityTest]
    public IEnumerator ShakeAndTrailCleanUpAfterThemselves()
    {
        Transform hips = dummy.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Hips);
        yield return new WaitForEndOfFrame();
        Vector3 root = dummy.transform.position, rest = hips.position;
        HitShake.Play(dummy, 0.13f, 0.1f, Vector3.forward);
        float moved = 0f, end = Time.realtimeSinceStartup + 0.3f;   // a tremida corre em tempo real: contar quadros mede cedo demais
        while (Time.realtimeSinceStartup < end)
        {
            yield return new WaitForEndOfFrame();
            moved = Mathf.Max(moved, Vector3.Distance(hips.position, rest));
        }
        Assert.Greater(moved, 0.03f, "o alvo não tremeu");
        Assert.Less(Vector3.Distance(hips.position, rest), 0.05f, "o quadril não voltou");
        Assert.Less(Vector3.Distance(dummy.transform.position, root), 0.01f, "a tremida moveu o alvo");

        var trail = combat.GetComponent<AfterImage>();
        yield return Place(new Vector3(0f, 0f, -7f));
        wish = Vector3.forward;
        Heavy(false);
        yield return Until(() => trail.VisibleCount > 1, 1f);
        Assert.Greater(trail.VisibleCount, 1, "a estocada não deixou rastro");
        int bodies = 0;
        foreach (SkinnedMeshRenderer r in combat.GetComponentsInChildren<SkinnedMeshRenderer>())
            if (r.enabled) bodies++;
        Assert.AreEqual(1, bodies, "o rastro criou outro corpo no player");
        wish = Vector3.zero;
        yield return Seconds(1f);
        Assert.AreEqual(0, trail.VisibleCount, "o rastro não sumiu");
        yield return Free();
    }

    [UnityTest]
    public IEnumerator HeavierHitsPauseLonger()
    {
        float lightPause = 0f, heavyPause = 0f;
        for (int k = 0; k < 2; k++)
        {
            bool heavy = k == 1;
            yield return Place(new Vector3(0f, 0f, -1.6f));
            hits.Clear();
            if (heavy) input.HeavyPressed = true;
            else       input.AttackPressed = true;
            yield return Until(() => hits.Count > 0, 1f);
            Assert.IsNotEmpty(hits);
            float start = Time.unscaledTime;
            for (int i = 0; i < 3000 && HitStop.IsActive; i++)
                yield return Step();
            if (heavy) heavyPause = Time.unscaledTime - start;
            else       lightPause = Time.unscaledTime - start;
            yield return Free();
        }
        Debug.Log($"PAUSA leve {lightPause:F3} s, pesado {heavyPause:F3} s");
        Assert.Greater(heavyPause, lightPause * 1.2f);
        Assert.Less(heavyPause, 0.25f);
    }

    // ---- Apoio ----

    private WeaponMoveset Set => combat.CurrentMoveset;
    private Vector3 Local => movement.transform.position - Origin;
    private float Gap => new Vector2(movement.transform.position.x - dummy.transform.position.x, movement.transform.position.z - dummy.transform.position.z).magnitude;

    private bool Playing(string state)
    {
        return animator.GetCurrentAnimatorStateInfo(0).IsName(state) || animator.GetNextAnimatorStateInfo(0).IsName(state);
    }

    private void Heavy(bool hold)
    {
        input.HeavyPressed = true;
        input.HeavyHeld    = hold;
    }

    private void Equip(string weapon)
    {
        if (weapon == "Punhos")
            combat.SwitchWeapon(null);
        foreach (WeaponPickup pickup in Object.FindObjectsByType<WeaponPickup>(FindObjectsSortMode.None))
            if (pickup.name == weapon)
                pickup.Equip(combat);
    }

    private static void Box(Vector3 center, Vector3 size)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.transform.position   = Origin + center;
        go.transform.localScale = size;
        Physics.SyncTransforms();
    }

    private Vector3 dummySpot;

    private void MoveDummy(Vector3 position)
    {
        dummySpot = position;
        var body = dummy.GetComponent<CharacterController>();
        if (body != null)
            body.enabled = false;
        dummy.transform.SetPositionAndRotation(Origin + position + Vector3.up * 0.03f, Quaternion.LookRotation(Vector3.back));
        if (body != null)
            body.enabled = true;
        Physics.SyncTransforms();
    }

    // Player na posição pedida, olhando para +z, com o boneco de volta ao lugar dele e em pé
    private IEnumerator Place(Vector3 position, int settle = 30)
    {
        wish = Vector3.zero;
        input.SprintHeld = input.CrouchHeld = input.HeavyHeld = false;
        if (settle > 0)
        {
            combat.ResetAction();
            for (int i = 0; i < 400 && !dummy.IsStanding; i++)
                yield return Step();
            MoveDummy(dummySpot);
            dummy.Health.ResetHealth();
        }
        movement.Teleport(Origin + position + Vector3.up * 0.05f, Quaternion.identity);
        if (position.y > 0.5f)
            movement.Launch(Vector3.up * 0.5f);
        for (int i = 0; i < settle; i++)
            yield return Step();
    }

    // O player no ar, ao lado do boneco lançado
    private IEnumerator Launched()
    {
        yield return Place(new Vector3(0f, 0f, -1.6f));
        dummy.Health.maxHealth = 5000f;
        dummy.Health.ResetHealth();
        dummy.Health.TakeDamage(new DamageInfo { amount = 1f, direction = Vector3.forward, reaction = HitReaction.Launch, launchHeight = 2.6f });
        yield return Seconds(0.25f);
        movement.Teleport(dummy.transform.position + Vector3.back * 1.5f, Quaternion.identity);
        movement.Launch(Vector3.up * 0.5f);
        hits.Clear();
        yield return Step();
        Assert.IsTrue(dummy.IsAirborne && !movement.IsGrounded, "o lançamento do teste falhou");
    }

    private IEnumerator AirHits(int count)
    {
        float end = Time.time + 1.5f;
        for (int i = 0; i < 4000 && Time.time < end && hits.Count < count; i++)
        {
            if (i % 4 == 0)
                input.AttackPressed = true;
            yield return Step();
        }
        Assert.GreaterOrEqual(hits.Count, count, "o golpe aéreo não acertou");
    }

    // Clica até entrar no golpe leve pedido
    private IEnumerator Light(int index)
    {
        input.AttackPressed = true;
        float end = Time.time + 1.5f;
        for (int i = 0; i < 3000 && Time.time < end && combat.CurrentAttack != Set.lightCombo[index]; i++)
        {
            if (i > 0 && i % 6 == 0)
                input.AttackPressed = true;
            yield return Step();
        }
        Assert.AreEqual(Set.lightCombo[index], combat.CurrentAttack, $"não chegou ao golpe leve {index + 1}");
    }

    // O direcional é relativo à câmera: refeito a cada frame para manter a direção pedida no mundo
    private void ApplyWish()
    {
        Vector3 local = Quaternion.Inverse(Quaternion.Euler(0f, cam.eulerAngles.y, 0f)) * wish;
        input.Move = Vector2.ClampMagnitude(new Vector2(local.x, local.z), 1f);
    }

    private IEnumerator Step()
    {
        ApplyWish();
        yield return null;
    }

    // Tempo do jogo: a pausa do impacto corre em tempo real e não pode comer o limite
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

    // O jogo volta ao normal: nada preso, gravidade cheia, no chão
    private IEnumerator Free(float limit = 3f)
    {
        // Inclui a animação de pouso do parkour, que segura o personagem um instante depois de cair de alto
        yield return Until(() => !combat.IsBusy && movement.IsGrounded && !movement.ExternallyDriven, limit);
        Assert.IsFalse(combat.IsBusy, "o combate ficou preso");
        Assert.IsTrue(movement.IsGrounded, "ficou no ar");
        Assert.AreEqual(1f, movement.GravityScale, 1e-4f, "gravidade errada");
        Assert.IsFalse(movement.ExternallyDriven);
    }
}
