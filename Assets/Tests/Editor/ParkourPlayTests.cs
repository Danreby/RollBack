using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

// Parkour na cena real, em Play Mode, com o input simulado. Cada teste monta as próprias paredes num
// lugar vazio, longe do mapa: mudar o percurso de treino não quebra nada aqui.
public class ParkourPlayTests
{
    private const string ScenePath = "Assets/Scenes/prototype.unity";
    private static readonly Vector3 Origin = new Vector3(0f, 80f, 400f);

    private PlayerCombat combat;
    private ThirdPersonController movement;
    private PlayerInputReader input;
    private ParkourController parkour;
    private Animator animator;
    private Health health;
    private Transform cam;
    private Vector3 wish; // direção pedida, no mundo

    [UnitySetUp]
    public IEnumerator EnterScene()
    {
        EditorSceneManager.OpenScene(ScenePath);
        yield return new EnterPlayMode();
        Time.captureDeltaTime = 1f / 60f;
        yield return null;
        combat   = Object.FindFirstObjectByType<PlayerCombat>();
        movement = combat.GetComponent<ThirdPersonController>();
        input    = combat.GetComponent<PlayerInputReader>();
        parkour  = combat.GetComponent<ParkourController>();
        animator = combat.GetComponent<Animator>();
        health   = combat.GetComponent<Health>();
        cam      = Object.FindFirstObjectByType<ThirdPersonCamera>().transform;
        input.readHardware = false;
        foreach (SparringAI ai in Object.FindObjectsByType<SparringAI>(FindObjectsSortMode.None))
            ai.enabled = false;
        Box(new Vector3(0f, -0.5f, 0f), new Vector3(300f, 1f, 300f));
        yield return Place(Vector3.zero, Vector3.forward);
    }

    [UnityTearDown]
    public IEnumerator LeaveScene()
    {
        Time.captureDeltaTime = 0f;
        TestSteps.Forget();
        yield return new ExitPlayMode();
    }

    // ---- Corrida na parede ----

    [UnityTest]
    public IEnumerator WallRunHoldsHeightAndJumpsAway([Values(-1f, 1f)] float side)
    {
        Box(new Vector3(side * 1.6f, 4f, 30f), new Vector3(1f, 8f, 60f));   // face a 1,1 m do caminho
        yield return RunAndJump(Vector3.forward);
        yield return Until(ParkourController.State.WallRun, 0.6f);
        Assert.IsTrue(Playing(side > 0f ? "P-WallRun-R" : "P-WallRun-L"), "animação do lado errado");
        float start = Height, lowest = Height, time = 0f, startZ = Local.z;
        while (parkour.Current == ParkourController.State.WallRun && time < 0.9f)
        {
            yield return Step();
            time  += Time.deltaTime;
            lowest = Mathf.Min(lowest, Height);
        }
        Assert.Greater(time, 0.85f, "caiu da parede cedo demais");
        Assert.Greater(lowest, start - 0.3f, "não sustentou a altura");
        Assert.Greater((Local.z - startZ) / time, 9f, "perdeu a velocidade");
        Assert.AreEqual(0.8f, 1.1f - side * Local.x, 0.12f, "fora da distância da animação");
        Assert.AreEqual(Mathf.Sign(side), Mathf.Sign(parkour.CameraRoll));

        input.JumpPressed = true;
        yield return Step();
        yield return Step();
        Assert.AreEqual(ParkourController.State.None, parkour.Current);
        Assert.Greater(movement.VerticalVelocity, 6f, "não subiu no salto");
        Assert.Less(movement.PlanarVelocity.x * side, -4f, "não saltou para longe da parede");
        Assert.Greater(movement.PlanarVelocity.z, 6f, "perdeu o embalo no salto");
        yield return Seconds(1.5f);
        AssertPlayable();
    }

    // A mesma parede não serve duas vezes sem tocar o chão, mas a da frente serve
    [UnityTest]
    public IEnumerator WallRunChainsAcrossWallsButNotOnTheSameOne()
    {
        Box(new Vector3(1.6f, 6f, 60f), new Vector3(1f, 12f, 120f));
        yield return RunAndJump(Vector3.forward);
        yield return Until(ParkourController.State.WallRun, 0.6f);
        yield return Until(ParkourController.State.None, 3f);
        for (float t = 0f; t < 1.5f && !movement.IsGrounded; t += Time.deltaTime)
        {
            wish = new Vector3(0.5f, 0f, 1f);
            yield return Step();
            Assert.AreNotEqual(ParkourController.State.WallRun, parkour.Current, "grudou de novo na mesma parede no ar");
        }

        Box(new Vector3(-5f, 6f, 60f), new Vector3(1f, 12f, 120f));
        yield return Place(new Vector3(0f, 0f, 0f), Vector3.forward);
        yield return RunAndJump(Vector3.forward);
        yield return Until(ParkourController.State.WallRun, 0.6f);
        yield return Seconds(0.4f);
        input.JumpPressed = true;
        yield return Step();
        yield return Until(ParkourController.State.WallRun, 1f);
        Assert.IsTrue(Playing("P-WallRun-L"), "deveria correr na parede da esquerda");
    }

    // Saltar um instante depois de a parede acabar ainda vale
    [UnityTest]
    public IEnumerator WallJumpHasCoyoteTime()
    {
        Box(new Vector3(1.6f, 4f, 10f), new Vector3(1f, 8f, 14f));
        yield return RunAndJump(Vector3.forward);
        yield return Until(ParkourController.State.WallRun, 0.8f);
        yield return Until(ParkourController.State.None, 3f);
        Assert.IsFalse(movement.IsGrounded);
        yield return Seconds(0.08f);
        bool jumped = false;
        parkour.WallJumped += () => jumped = true;
        input.JumpPressed = true;
        yield return Step();
        Assert.IsTrue(jumped, "o salto atrasado não valeu");
    }

    // ---- Parede de frente ----

    [UnityTest]
    public IEnumerator RunUpWallGrabLedgeAndClimb()
    {
        Box(new Vector3(0f, 2.75f, 15f), new Vector3(8f, 5.5f, 10f));   // face em z = 10, topo a 5,5 m
        yield return RunAndJump(Vector3.forward, 7f);
        yield return Until(ParkourController.State.WallRunUp, 0.6f);
        yield return Until(ParkourController.State.LedgeHang, 1f);
        wish = Vector3.zero;
        yield return Seconds(0.6f);
        Assert.AreEqual(5.5f - 2.8f, Height, 0.05f, "pendurado na altura errada");
        Assert.AreEqual(10f - 0.48f, Local.z, 0.05f, "pendurado na distância errada");
        foreach (HumanBodyBones hand in new[] { HumanBodyBones.LeftHand, HumanBodyBones.RightHand })
        {
            Vector3 p = animator.GetBoneTransform(hand).position - Origin;
            Assert.Less(Mathf.Abs(p.y - 5.5f), 0.25f, $"{hand} longe da beirada na altura ({p.y:F2})");
            Assert.Less(Mathf.Abs(p.z - 10f), 0.3f, $"{hand} longe da beirada ({p.z:F2})");
        }
        input.JumpPressed = true;
        yield return Step();
        Assert.AreEqual(ParkourController.State.LedgeClimb, parkour.Current);
        yield return Until(ParkourController.State.None, 1.2f);
        yield return Seconds(0.3f);
        Assert.IsTrue(movement.IsGrounded, "não ficou em pé em cima");
        Assert.AreEqual(5.5f, Height, 0.15f);
        AssertPlayable();
    }

    [UnityTest]
    public IEnumerator ShimmyStopsAtTheEdgeAndDrops()
    {
        Box(new Vector3(0f, 2.75f, 15f), new Vector3(4f, 5.5f, 10f));   // de x = -2 a 2
        Box(new Vector3(2.55f, 2f, 15f), new Vector3(1f, 4f, 9.4f));    // encostado no lado: não há quina para virar
        yield return RunAndJump(Vector3.forward, 7f);
        yield return Until(ParkourController.State.LedgeHang, 1.5f);
        wish = Vector3.right;
        yield return Seconds(0.8f);
        Assert.Greater(Local.x, 0.3f, "não andou pendurado");
        Assert.IsTrue(Playing("P-LedgeRight"));
        yield return Seconds(3f);
        Assert.AreEqual(ParkourController.State.LedgeHang, parkour.Current, "caiu da ponta");
        Assert.That(Local.x, Is.InRange(1.1f, 2f), "não parou na ponta");
        wish = Vector3.zero;
        input.CrouchPressed = true;
        yield return Seconds(1.2f);
        Assert.IsTrue(movement.IsGrounded, "não soltou a beirada");
        AssertPlayable();
    }

    // Pendurado, segurar para o lado contorna o bloco inteiro: quinas por fora, sem soltar o direcional
    [UnityTest]
    public IEnumerator ShimmyTurnsOutsideCorners()
    {
        Box(new Vector3(0f, 2.75f, 12f), new Vector3(3f, 5.5f, 4f));    // faces em z = 10 e x = 1,5
        yield return RunAndJump(Vector3.forward, 7f);
        yield return Until(ParkourController.State.LedgeHang, 1.5f);
        wish = Vector3.right;
        yield return Seconds(0.2f);             // o corpo leva 0,12 s até a pegada
        float before = Height;
        Vector3 last = Local;
        float worst = 0f;
        for (float t = 0f; t < 3.4f; t += Time.deltaTime)
        {
            yield return Step();
            if (t > 0.3f)
                worst = Mathf.Max(worst, Vector3.Distance(Local, last) / Time.deltaTime);
            last = Local;
        }
        Assert.AreEqual(ParkourController.State.LedgeHang, parkour.Current, "caiu na quina");
        Assert.AreEqual(1.5f + 0.48f, Local.x, 0.06f, "não passou para a outra face");
        Assert.Greater(Local.z, 10.4f, "não seguiu pela outra face");
        Assert.Greater(Vector3.Dot(movement.transform.forward, Vector3.left), 0.98f, "não virou para a parede nova");
        Assert.AreEqual(before, Height, 0.05f);
        Assert.Less(worst, 6f, "teleporte na quina");
        wish = Vector3.zero;
        yield return Seconds(0.4f);
        Assert.AreEqual(ParkourController.State.LedgeHang, parkour.Current);
    }

    [UnityTest]
    public IEnumerator ShimmyTurnsInsideCorners()
    {
        Box(new Vector3(0f, 2.75f, 15f), new Vector3(12f, 5.5f, 10f));  // face em z = 10
        Box(new Vector3(4f, 2.75f, 7f), new Vector3(4f, 5.5f, 6f));     // face em x = 2, de z = 4 a 10
        yield return RunAndJump(Vector3.forward, 7f);
        yield return Until(ParkourController.State.LedgeHang, 1.5f);
        wish = Vector3.right;
        yield return Seconds(3.2f);
        Assert.AreEqual(ParkourController.State.LedgeHang, parkour.Current, "caiu na quina");
        Assert.AreEqual(2f - 0.48f, Local.x, 0.06f, "não passou para a parede do lado");
        Assert.Less(Local.z, 9.45f, "não seguiu pela parede do lado");
        Assert.Greater(Vector3.Dot(movement.transform.forward, Vector3.right), 0.98f);
    }

    // Espaço com o lado: salta o vão até a outra beirada
    [UnityTest]
    public IEnumerator SideHopCrossesTheGap([Values(-1f, 1f)] float side)
    {
        Box(new Vector3(0f, 2.75f, 15f), new Vector3(3f, 5.5f, 10f));               // até x = 1,5
        Box(new Vector3(side * 5.2f, 2.9f, 15f), new Vector3(4f, 5.8f, 10f));       // de x = 3,2 em diante, 30 cm mais alto
        yield return RunAndJump(Vector3.forward, 7f);
        yield return Until(ParkourController.State.LedgeHang, 1.5f);
        wish = Vector3.right * side;
        yield return Seconds(0.45f);
        input.JumpPressed = true;
        yield return Step();
        Assert.AreEqual(ParkourController.State.LedgeHop, parkour.Current, "não saltou");
        Assert.IsTrue(Playing(side > 0f ? "P-LedgeHopRight" : "P-LedgeHopLeft"));
        Assert.IsTrue(combat.GetComponent<Health>().Invulnerable || parkour.IsCommitted);
        wish = Vector3.zero;
        yield return Until(ParkourController.State.LedgeHang, 1.2f);
        yield return Seconds(0.2f);
        Assert.Greater(Local.x * side, 3.2f, "não chegou à outra beirada");
        Assert.AreEqual(5.8f - 2.8f, Height, 0.06f, "pendurado na altura errada");
    }

    // Prateleiras rasas: Espaço sobe de uma para a outra até a última
    [UnityTest]
    public IEnumerator UpHopClimbsShelves()
    {
        Box(new Vector3(0f, 6f, 11f), new Vector3(8f, 12f, 2f));                    // parede lisa, face em z = 10
        foreach (float top in new[] { 5.3f, 7.1f, 8.9f })
            Box(new Vector3(0f, top - 0.15f, 9.85f), new Vector3(2f, 0.3f, 0.3f));  // 30 cm para fora
        yield return RunAndJump(Vector3.forward, 7f);
        yield return Until(ParkourController.State.LedgeHang, 2f);
        wish = Vector3.zero;
        yield return Seconds(0.4f);
        Assert.AreEqual(5.3f - 2.8f, Height, 0.08f, "não agarrou a primeira prateleira");
        foreach (float top in new[] { 7.1f, 8.9f })
        {
            input.JumpPressed = true;
            yield return Step();
            Assert.AreEqual(ParkourController.State.LedgeHop, parkour.Current, $"não saltou para {top}");
            yield return Until(ParkourController.State.LedgeHang, 1.2f);
            yield return Seconds(0.15f);
            Assert.AreEqual(top - 2.8f, Height, 0.08f);
        }
        for (int i = 0; i < 60; i++)            // não há mais nada acima: fica onde está
        {
            input.JumpPressed = i % 12 == 0;
            yield return Step();
            Assert.AreEqual(ParkourController.State.LedgeHang, parkour.Current, "largou a última prateleira");
        }
        Assert.AreEqual(8.9f - 2.8f, Height, 0.08f);
    }

    // Barra: agarra, balança com as mãos nela, e solta no embalo; com outra adiante, chega nela
    [UnityTest]
    public IEnumerator BarSwingChainsToTheNextBar()
    {
        Bar(new Vector3(0f, 4.6f, 9f));
        Bar(new Vector3(0f, 4.9f, 13.2f));
        yield return RunAndJump(Vector3.forward, 6.4f);
        yield return Until(ParkourController.State.BarSwing, 1f);
        yield return Seconds(0.3f);
        for (int i = 0; i < 60; i++)
        {
            yield return new WaitForEndOfFrame();
            foreach (HumanBodyBones hand in new[] { HumanBodyBones.LeftHand, HumanBodyBones.RightHand })
            {
                Vector3 p = animator.GetBoneTransform(hand).position - Origin;
                Assert.Less(new Vector2(p.y - 4.6f, p.z - 9f).magnitude, 0.36f, $"{hand} longe da barra ({p})");     // do punho à barra
            }
        }
        yield return UntilBarWindow();
        input.JumpPressed = true;
        yield return Until(ParkourController.State.BarLeap, 0.2f);
        Assert.IsTrue(Playing("P-BarLeap"));
        Vector3 before = animator.GetBoneTransform(HumanBodyBones.Hips).position;
        for (int i = 0; i < 60 && parkour.Current == ParkourController.State.BarLeap; i++)
        {
            yield return new WaitForEndOfFrame();
            Vector3 hips = animator.GetBoneTransform(HumanBodyBones.Hips).position;
            Assert.Less((hips - before).magnitude, 0.5f, "o corpo pulou de lugar no voo");
            before = hips;
        }
        Assert.AreEqual(ParkourController.State.BarSwing, parkour.Current, "não agarrou a segunda barra");
        yield return Seconds(0.2f);
        yield return new WaitForEndOfFrame();
        foreach (HumanBodyBones hand in new[] { HumanBodyBones.LeftHand, HumanBodyBones.RightHand })
        {
            Vector3 p = animator.GetBoneTransform(hand).position - Origin;
            Assert.Less(new Vector2(p.y - 4.9f, p.z - 13.2f).magnitude, 0.36f, $"{hand} longe da segunda barra ({p})");
        }
        yield return UntilBarWindow();
        input.JumpPressed = true;
        yield return Step();
        wish = Vector3.forward;
        yield return Seconds(1.6f);
        Assert.IsTrue(movement.IsGrounded);
        Assert.Greater(Local.z, 16f, "soltou sem embalo");
        yield return Until(ParkourController.State.None, 1f);   // solta a quase 7 m, a queda termina rolando
        AssertPlayable();
    }

    // ---- Cipós ----

    private static SwingVine Vine(Vector3 anchor, float length = 6f)
    {
        var vine = new GameObject("Cipó de teste");
        vine.SetActive(false);
        vine.transform.position = Origin + anchor;
        var swing = vine.AddComponent<SwingVine>();
        swing.length = length;
        vine.SetActive(true);
        return swing;
    }

    private IEnumerator GrabVine()
    {
        yield return RunAndJump(Vector3.forward, 6.4f);
        yield return Until(ParkourController.State.BarSwing, 1f);
        Assert.IsTrue(parkour.OnVine);
    }

    private IEnumerator HangStillOnVine()
    {
        yield return GrabVine();
        wish = Vector3.zero;
        input.SprintHeld = false;
        yield return Seconds(11f);
        Assert.IsTrue(parkour.OnVine);
        Assert.Less(parkour.BarAmplitude, 12f, "solto, o balanço não morreu");
    }

    // W e S no ritmo, com o atraso de quem reage à virada
    private IEnumerator PumpVine(float seconds)
    {
        bool forward = true;
        int late = 0;
        for (float t = 0f; t < seconds; t += Time.deltaTime)
        {
            late    = parkour.BarGoingForward == forward ? 0 : late + 1;
            forward = late > 7 ? parkour.BarGoingForward : forward;
            wish    = forward ? Vector3.forward : Vector3.back;
            yield return Step();
        }
    }

    private void AssertOnVine(SwingVine vine, ref float knee, string when)
    {
        foreach (HumanBodyBones hand in new[] { HumanBodyBones.LeftHand, HumanBodyBones.RightHand })
            Assert.Less(vine.DistanceTo(animator.GetBoneTransform(hand).position), 0.3f, $"{hand} longe do cipó {when}");    // o punho fica a uns 13 cm
        knee = Mathf.Min(knee, Bend(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot),
                               Bend(HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot));
    }

    // As regras da barra: chegar rende balanço, ele morre sozinho, W sem S não sustenta, W e S no ritmo embalam
    [UnityTest]
    public IEnumerator VineSwingNeedsBothKeys()
    {
        SwingVine vine = Vine(new Vector3(0f, 8.5f, 9f));
        float knee = 180f, top = 0f;
        yield return GrabVine();
        Assert.Greater(parkour.BarAmplitude, 25f, "a velocidade da chegada não virou balanço");
        wish = Vector3.zero;
        yield return Seconds(0.3f);
        for (int i = 0; i < 150; i++)
        {
            yield return Step();
            yield return new WaitForEndOfFrame();
            AssertOnVine(vine, ref knee, $"no quadro {i}");
        }
        yield return Seconds(9f);
        Assert.Less(parkour.BarAmplitude, 12f, "solto, o balanço não morreu");
        wish = Vector3.forward;
        for (int i = 0; i < 480; i++)
        {
            yield return Step();
            top = Mathf.Max(top, parkour.BarAmplitude);
        }
        Assert.Less(top, 32f, "segurar W sozinho balançou demais");
        Assert.Less(parkour.BarAmplitude, 14f, "segurar W manteve o balanço");
        yield return PumpVine(7f);
        Assert.Greater(parkour.BarAmplitude, 45f, "W e S no ritmo não embalaram");
        for (int i = 0; i < 120; i++)
        {
            wish = parkour.BarGoingForward ? Vector3.forward : Vector3.back;
            yield return Step();
            yield return new WaitForEndOfFrame();
            AssertOnVine(vine, ref knee, "embalado");
        }
        Assert.Greater(knee, -3f, "joelho dobrado para a frente");
        wish = Vector3.forward;
        yield return UntilBarWindow();
        input.JumpPressed = true;
        yield return Until(ParkourController.State.None, 0.3f);
        Assert.Greater(movement.PlanarVelocity.magnitude, 8f, "o balanço não virou velocidade");
        yield return Seconds(0.5f);
        Assert.AreEqual(ParkourController.State.None, parkour.Current, "agarrou de novo o cipó que soltou");
    }

    // De cipó em cipó, e de volta para uma barra: o voo é medido até as mãos chegarem
    [UnityTest]
    public IEnumerator VineChainsToVineAndBar()
    {
        Vine(new Vector3(0f, 8.5f, 9f));
        SwingVine second = Vine(new Vector3(0f, 8.5f, 17f));
        Bar(new Vector3(0f, 5f, 24f));
        yield return GrabVine();
        yield return UntilBarWindow();
        input.JumpPressed = true;
        yield return Until(ParkourController.State.BarLeap, 0.2f);
        Assert.IsTrue(Playing("P-VineLeap"));
        Vector3 before = animator.GetBoneTransform(HumanBodyBones.Hips).position;
        for (int i = 0; i < 60 && parkour.Current == ParkourController.State.BarLeap; i++)
        {
            wish = Vector3.back;        // S no voo é ritmo adiantado, não desistência
            yield return Step();
            yield return new WaitForEndOfFrame();
            Vector3 hips = animator.GetBoneTransform(HumanBodyBones.Hips).position;
            Assert.Less((hips - before).magnitude, 0.5f, "o corpo pulou de lugar no voo");
            before = hips;
        }
        Assert.IsTrue(parkour.OnVine, "não agarrou o segundo cipó");
        wish = Vector3.zero;
        yield return Seconds(0.25f);
        yield return new WaitForEndOfFrame();
        float knee = 180f;
        AssertOnVine(second, ref knee, "depois do voo");
        yield return UntilBarWindow();
        input.JumpPressed = true;
        yield return Until(ParkourController.State.BarLeap, 0.2f);
        Assert.IsTrue(Playing("P-BarLeap"));
        yield return Until(ParkourController.State.BarSwing, 1f);
        Assert.IsFalse(parkour.OnVine, "a barra não foi agarrada");
        yield return UntilBarWindow();
        input.JumpPressed = true;
        yield return Until(ParkourController.State.None, 0.4f);
        yield return Seconds(2.2f);
        AssertPlayable();
    }

    // Shift + W sobe e Shift + S desce, sem passar das pontas; quem chega disparando não sobe sem querer
    [UnityTest]
    public IEnumerator VineClimbsWithinItsEnds()
    {
        SwingVine vine = Vine(new Vector3(0f, 8.5f, 9f));
        yield return GrabVine();
        float start = parkour.VineGrip;
        wish = Vector3.forward;
        yield return Seconds(0.6f);
        Assert.AreEqual(start, parkour.VineGrip, 0.001f, "o Shift da corrida subiu sozinho");
        input.SprintHeld = false;
        wish = Vector3.zero;
        yield return Seconds(9f);
        input.SprintHeld = true;
        wish = Vector3.forward;
        float knee = 180f;
        for (int i = 0; i < 90; i++)
        {
            yield return Step();
            yield return new WaitForEndOfFrame();
            if (i > 15)
                Assert.IsTrue(parkour.VineClimbing && Playing("P-VineClimb"));
            Assert.Less(vine.DistanceTo(animator.GetBoneTransform(HumanBodyBones.Hips).position), 0.85f, "o corpo se afastou do cipó");
            AssertAHandOn(vine, i);
            knee = Mathf.Min(knee, Bend(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot),
                                   Bend(HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot));
        }
        Assert.Greater(knee, -3f, "joelho dobrado para a frente");
        Assert.Less(parkour.VineGrip, start - 1f, "não subiu");
        yield return Seconds(4f);
        Assert.AreEqual(vine.MinGrip, parkour.VineGrip, 0.05f, "parou longe do galho");
        Assert.IsFalse(parkour.VineClimbing);
        wish = Vector3.back;
        yield return Seconds(9f);
        Assert.Greater(parkour.VineGrip, start, "não desceu");
        Assert.GreaterOrEqual(Local.y, -0.05f, "desceu para dentro do chão");
        input.SprintHeld = false;
        wish = Vector3.zero;
        input.CrouchPressed = true;
        yield return Until(ParkourController.State.None, 0.2f);
        yield return Seconds(1.2f);
        AssertPlayable();
    }

    private void AssertAHandOn(SwingVine vine, int frame)
    {
        float near = Mathf.Min(vine.DistanceTo(animator.GetBoneTransform(HumanBodyBones.LeftHand).position), vine.DistanceTo(animator.GetBoneTransform(HumanBodyBones.RightHand).position));
        Assert.Less(near, 0.25f, $"subindo sem nenhuma mão no cipó, quadro {frame}");
    }

    private void LookTo(Vector3 direction)
    {
        typeof(ThirdPersonCamera).GetField("yaw", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            .SetValue(cam.GetComponent<ThirdPersonCamera>(), Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg);
    }

    // O balanço vai para onde a câmera olha, sem A nem D, e solta para lá. Virando de costas o corpo não troca de lugar
    [UnityTest]
    public IEnumerator VineSwingsWhereTheCameraLooks([Values(0f, 90f, -90f, 180f)] float turn)
    {
        SwingVine vine = Vine(new Vector3(0f, 8.5f, 9f));
        yield return GrabVine();
        input.SprintHeld = false;
        wish = Vector3.zero;
        yield return Seconds(0.3f);
        Vector3 look = Quaternion.Euler(0f, turn, 0f) * Vector3.forward;
        LookTo(look);
        yield return Step();
        yield return new WaitForEndOfFrame();
        float knee = 180f;
        Vector3 before = animator.GetBoneTransform(HumanBodyBones.Hips).position, pace = Vector3.zero;
        int frame = Time.frameCount;
        for (int i = 0; i < 72; i++)
        {
            yield return Step();
            yield return new WaitForEndOfFrame();
            // Uma volta deste laço passa mais de um quadro: a conta é por quadro
            Vector3 hips = animator.GetBoneTransform(HumanBodyBones.Hips).position;
            Vector3 now  = (hips - before) / (Time.frameCount - frame);
            Assert.Less(now.magnitude, 0.3f, $"o corpo pulou de lugar na volta {i}");
            if (i > 0)
                Assert.Less((now - pace).magnitude, 0.1f, $"o corpo deu um tranco na volta {i}");
            before = hips;
            pace   = now;
            frame  = Time.frameCount;
            AssertOnVine(vine, ref knee, $"virando, no quadro {i}");
        }
        Assert.Greater(Vector3.Dot(parkour.SwingForward, look), 0.98f, "o balanço não foi para onde a câmera olha");
        Assert.Greater(Vector3.Dot(movement.transform.forward, look), 0.95f, "o corpo não virou junto");

        for (int i = 0; i < 300; i++)
        {
            wish = (parkour.BarGoingForward ? look : -look) + Quaternion.Euler(0f, 90f, 0f) * look * 0.7f;    // D apertado não desvia
            yield return Step();
        }
        Assert.Greater(Vector3.Dot(parkour.SwingForward, look), 0.98f, "A ou D desviaram o balanço");
        Assert.Greater(parkour.BarAmplitude, 40f, "W e S deixaram de embalar para o lado novo");
        wish = Vector3.zero;
        yield return UntilBarWindow();
        input.JumpPressed = true;
        yield return Until(ParkourController.State.None, 0.3f);
        Assert.Greater(Vector3.Dot(movement.PlanarVelocity, look), 6f, "não saiu para onde a câmera olha");
        yield return Seconds(2f);
        AssertPlayable();
    }

    // Olhar para uma parede colada ao cipó não atravessa nem prende o corpo
    [UnityTest]
    public IEnumerator VineLookingAtAWallStaysOut()
    {
        Vine(new Vector3(0f, 8.5f, 9f));
        Box(new Vector3(2.5f, 4f, 9f), new Vector3(1f, 8f, 12f));       // face em x = 2
        yield return GrabVine();
        input.SprintHeld = false;
        LookTo(Vector3.right);
        int still = 0;
        for (int i = 0; i < 300; i++)
        {
            wish = parkour.BarGoingForward ? Vector3.right : Vector3.left;
            float angle = parkour.BarAngle;
            yield return Step();
            still = Mathf.Abs(parkour.BarAngle - angle) < 0.01f ? still + 1 : 0;
            Assert.Less(Local.x, 1.75f, "entrou na parede");
            Assert.Less(still, 12, "o balanço travou na parede");
        }
        Assert.Greater(Vector3.Dot(parkour.SwingForward, Vector3.right), 0.95f);
        input.JumpPressed = true;
        for (int i = 0; i < 240 && parkour.OnVine; i++)
            yield return Step();
        Assert.IsFalse(parkour.OnVine, "o Espaço não soltou");
    }

    // O balanço do cipó é largo: uma parede devolve o corpo, e o Espaço continua soltando
    [UnityTest]
    public IEnumerator VineBouncesOffWalls()
    {
        Vine(new Vector3(0f, 8.5f, 9f));
        Box(new Vector3(0f, 4f, 11.6f), new Vector3(8f, 8f, 1f));
        yield return GrabVine();
        wish = Vector3.zero;
        bool bounced = false;
        for (int i = 0; i < 240; i++)
        {
            bool going = parkour.BarGoingForward;
            yield return Step();
            bounced |= going && !parkour.BarGoingForward && parkour.BarAngle > 5f;
            Assert.Less(Local.z, 11.1f, "atravessou a parede");
        }
        Assert.IsTrue(bounced);
        Assert.IsTrue(parkour.OnVine);
        input.JumpPressed = true;
        for (int i = 0; i < 240 && parkour.OnVine; i++)
            yield return Step();
        Assert.IsFalse(parkour.OnVine, "o Espaço não soltou");
    }

    [UnityTest]
    public IEnumerator VineAlwaysLetsGo()
    {
        SwingVine vine = Vine(new Vector3(0f, 8.5f, 9f));
        yield return HangStillOnVine();
        wish = Vector3.forward;
        yield return Seconds(0.8f);
        wish = Vector3.zero;
        input.JumpPressed = true;
        yield return Until(ParkourController.State.None, 2.5f);
        yield return Step();
        Assert.IsFalse(vine.IsHeld);
        yield return Seconds(1.8f);
        Assert.IsTrue(movement.IsGrounded);
        AssertPlayable();
        yield return Seconds(6f);
        Vector3 tip = vine.Tip - vine.transform.position;
        Assert.Less(new Vector2(tip.x, tip.z).magnitude, 1.5f, "largado, o cipó não sossegou");
        Assert.AreEqual(-vine.length, tip.y, 0.25f, "o cipó esticou ou encolheu");
    }

    private IEnumerator UntilBarWindow()
    {
        for (int i = 0; i < 180 && !(parkour.InBarWindow && parkour.BarAngle > 30f); i++)
            yield return Step();
        Assert.IsTrue(parkour.InBarWindow, "o balanço não chegou à hora de soltar");
    }

    // Pendura na barra e espera o balanço da chegada morrer
    private IEnumerator HangStill()
    {
        Bar(new Vector3(0f, 4.6f, 9f));
        yield return RunAndJump(Vector3.forward, 6.4f);
        yield return Until(ParkourController.State.BarSwing, 1f);
        wish = Vector3.zero;
        float before = parkour.BarAmplitude;
        yield return Seconds(7f);
        Assert.AreEqual(ParkourController.State.BarSwing, parkour.Current);
        Assert.Less(parkour.BarAmplitude, 12f, $"solto, o balanço não morreu (chegou com {before:F0} graus)");
    }

    // Balançar é alternar W e S no ritmo; segurar uma tecla só não mantém o balanço
    [UnityTest]
    public IEnumerator BarSwingNeedsBothKeys()
    {
        yield return HangStill();
        float top = 0f;
        wish = Vector3.forward;
        for (int i = 0; i < 300; i++)
        {
            yield return Step();
            top = Mathf.Max(top, parkour.BarAmplitude);
        }
        Assert.Less(top, 32f, "segurar W sozinho balançou demais");
        Assert.Less(parkour.BarAmplitude, 14f, "segurar W manteve o balanço");

        // Quem joga reage à virada com um pequeno atraso
        bool forward = true;
        int late = 0;
        for (int i = 0; i < 270; i++)
        {
            late    = parkour.BarGoingForward == forward ? 0 : late + 1;
            forward = late > 7 ? parkour.BarGoingForward : forward;
            wish    = forward ? Vector3.forward : Vector3.back;
            yield return Step();
        }
        Assert.Greater(parkour.BarAmplitude, 50f, "W e S no ritmo não embalaram");
        wish = Vector3.forward;
        yield return UntilBarWindow();
        input.JumpPressed = true;
        yield return Until(ParkourController.State.None, 0.3f);
        Assert.Greater(movement.PlanarVelocity.magnitude, 6f, "o balanço feito na mão não virou velocidade");
    }

    // Com qualquer balanço o Espaço solta: parado na hora, balançando pouco na primeira subida
    [UnityTest]
    public IEnumerator BarAlwaysLetsGo()
    {
        yield return HangStill();
        wish = Vector3.forward;
        yield return Seconds(0.5f);
        wish = Vector3.zero;
        input.JumpPressed = true;
        yield return Until(ParkourController.State.None, 1.6f);
        yield return Seconds(1.5f);
        Assert.IsTrue(movement.IsGrounded);
        AssertPlayable();
    }

    // Joelho só dobra para trás: vale parado, balançando e voando para a outra barra
    [UnityTest]
    public IEnumerator BarPoseIsAnatomical()
    {
        Bar(new Vector3(0f, 4.6f, 14f));
        yield return HangStill();
        float worst = 180f;
        string where = "";
        bool leaped = false;
        for (int i = 0; i < 420 && !(leaped && parkour.Current == ParkourController.State.BarSwing); i++)
        {
            wish = parkour.BarGoingForward ? Vector3.forward : Vector3.back;
            if (i > 270 && parkour.InBarWindow && parkour.BarAngle > 30f)
                input.JumpPressed = true;
            leaped |= parkour.Current == ParkourController.State.BarLeap;
            yield return Step();
            yield return new WaitForEndOfFrame();
            foreach (bool left in new[] { true, false })
            {
                float knee = Bend(left ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg, left ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg,
                                  left ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot);
                if (knee < worst)
                {
                    worst = knee;
                    where = $"{parkour.Current} {parkour.BarAngle:F0} graus, quadro {i}";
                }
            }
        }
        Assert.IsTrue(leaped, "não chegou a voar para a outra barra");
        Assert.AreEqual(ParkourController.State.BarSwing, parkour.Current, "S apertado no voo derrubou da segunda barra");
        Assert.Greater(worst, -3f, "joelho dobrado para a frente em " + where);
    }

    // Dobra da junta do meio, em graus: positiva quando o osso de baixo vai para trás do de cima
    private float Bend(HumanBodyBones top, HumanBodyBones middle, HumanBodyBones end)
    {
        Vector3 a = animator.GetBoneTransform(top).position, b = animator.GetBoneTransform(middle).position, c = animator.GetBoneTransform(end).position;
        Vector3 upper = movement.transform.InverseTransformDirection(b - a), lower = movement.transform.InverseTransformDirection(c - b);
        return Vector3.Angle(upper, lower) * Mathf.Sign(upper.y * lower.z - upper.z * lower.y);
    }

    // A barra devolve a velocidade da chegada, e a hora de soltar faz diferença
    [UnityTest]
    public IEnumerator BarReleaseRewardsTiming()
    {
        Bar(new Vector3(0f, 4.6f, 9f));
        Bar(new Vector3(20f, 4.6f, 9f));
        var momentum = movement.GetComponent<Momentum>();
        var speed    = new float[2];
        var gained   = new float[2];
        for (int late = 0; late < 2; late++)
        {
            yield return Place(new Vector3(20f * late, 0f, -8f), Vector3.forward);
            momentum.Clear();
            wish = Vector3.forward;
            input.SprintHeld = true;
            for (int i = 0; i < 200 && Local.z < 5.9f; i++)
                yield return Step();
            float arrival = movement.PlanarVelocity.magnitude;
            input.JumpPressed = true;
            yield return Until(ParkourController.State.BarSwing, 1f);
            if (late == 0)
                yield return UntilBarWindow();
            else
                for (int i = 0; i < 200 && !(Seen(parkour.BarAngle) && parkour.BarAngle < 26f && parkour.BarAngle > 14f); i++)
                    yield return Step();
            float before = momentum.Amount;
            input.JumpPressed = true;
            yield return Until(ParkourController.State.None, 0.3f);
            speed[late]  = movement.PlanarVelocity.magnitude;
            gained[late] = momentum.Amount - before;
            if (late == 0)
                Assert.Greater(speed[0], arrival * 0.95f, "a barra comeu a velocidade da corrida");
        }
        Assert.Greater(speed[0], speed[1] + 1f, "soltar na hora exata não rende mais velocidade");
        Assert.Greater(gained[0], gained[1] + 0.05f, "soltar na hora exata não rende mais embalo");
    }

    private float lastBarAngle;
    private bool Seen(float angle)      // já voltando: o ângulo diminuiu desde a última leitura
    {
        bool back = angle < lastBarAngle;
        lastBarAngle = angle;
        return back;
    }

    // Embalo: a disparada sozinha enche só o começo, e com a barra cheia corre mais, pula mais alto e se perde parando
    [UnityTest]
    public IEnumerator MomentumChangesTheRun()
    {
        var momentum = movement.GetComponent<Momentum>();
        wish = Vector3.forward;
        input.SprintHeld = true;
        yield return Seconds(6f);
        float alone = movement.PlanarVelocity.magnitude;
        Assert.LessOrEqual(momentum.Amount, momentum.runningLimit + 0.01f, "correr sozinho encheu a barra");
        Assert.Greater(momentum.Amount, 0.1f, "a disparada não rende embalo");
        foreach (string move in new[] { "a", "b", "c", "d" })
            momentum.Gain(move, 0.25f);
        Assert.IsTrue(momentum.IsFull);
        yield return Seconds(1.2f);
        float rushing = movement.PlanarVelocity.magnitude;
        Assert.Greater(rushing, alone + 1.8f, "embalo cheio não deixa correr mais");
        input.SprintHeld = false;
        yield return Seconds(0.25f);
        Assert.Greater(movement.PlanarVelocity.magnitude, rushing - 4f, "soltar o Shift matou a velocidade de uma vez");
        wish = Vector3.zero;
        yield return Seconds(4f);
        Assert.Less(momentum.Amount, 0.05f, "parado, o embalo não some");
    }

    [UnityTest]
    public IEnumerator MomentumRewardsVarietyAndIsLostOnHit()
    {
        var momentum = movement.GetComponent<Momentum>();
        momentum.Clear();
        momentum.Gain("Barra", 0.2f);
        float first = momentum.Amount;
        momentum.Gain("Barra", 0.2f);
        Assert.Less(momentum.Amount - first, 0.15f, "repetir o mesmo movimento rende o mesmo");
        momentum.Gain("Obstáculo", 0.5f);
        float before = momentum.Amount;
        combat.GetComponent<Health>().TakeDamage(new DamageInfo { amount = 1f, direction = Vector3.forward, point = movement.transform.position + Vector3.up });
        Assert.Less(momentum.Amount, before - 0.3f, "apanhar não tira embalo");
        yield return Seconds(0.2f);
    }

    [TestCase("Sword", CarryStyle.OneHand)]
    [TestCase("Espada Longa", CarryStyle.Shoulder)]
    [TestCase("Espadao", CarryStyle.Shoulder)]
    [TestCase("Adagas", CarryStyle.Free)]
    [TestCase("Espada e Escudo", CarryStyle.OneHand)]
    [TestCase("Espadas Duplas", CarryStyle.Pair)]
    [TestCase("Alabarda", CarryStyle.Shoulder)]
    [TestCase("Machados", CarryStyle.Pair)]
    [TestCase("Machado de Guerra", CarryStyle.Shoulder)]
    public void SceneWeaponsKeepTheirCarryStyle(string weaponName, CarryStyle style)
    {
        WeaponPickup pickup = System.Array.Find(Object.FindObjectsByType<WeaponPickup>(FindObjectsSortMode.None), p => p.name == weaponName);
        Assert.AreEqual(style, pickup.GetComponent<MeleeWeapon>().carryStyle);
    }

    // Correndo, cada arma tem o seu lugar, e o braço esquerdo balança solto como na corrida desarmada
    [UnityTest]
    public IEnumerator WeaponsAreCarriedNaturallyWhileRunning([Values("Sword", "Espada Longa", "Espadao", "Machado de Guerra", "Espada e Escudo", "Alabarda", "Machados", "Espadas Duplas")] string weaponName)
    {
        foreach (WeaponPickup pickup in Object.FindObjectsByType<WeaponPickup>(FindObjectsSortMode.None))
            if (pickup.name == weaponName)
                pickup.Equip(combat);
        wish = Vector3.forward;
        yield return Seconds(1.6f);
        Transform left  = animator.GetBoneTransform(HumanBodyBones.LeftHand), right = animator.GetBoneTransform(HumanBodyBones.RightHand);
        Transform chest = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
        Transform elbow = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
        CarryStyle style = combat.Weapon.carryStyle;
        bool shoulder = style == CarryStyle.Shoulder, pair = style == CarryStyle.Pair;
        float nearest = 9f, farthest = -9f, lowest = 9f, twisted = 0f, pointing = -9f, ahead = 9f;
        for (int i = 0; i < 60; i++)
        {
            ApplyWish();
            yield return new WaitForEndOfFrame();
            float z  = movement.transform.InverseTransformPoint(left.position).z;
            nearest  = Mathf.Min(nearest, z);
            farthest = Mathf.Max(farthest, z);
            Vector3 blade = movement.transform.InverseTransformDirection(combat.Weapon.GripAxisWorld);
            Vector3 hand  = movement.transform.InverseTransformPoint(right.position);
            lowest = Mathf.Min(lowest, hand.y + blade.y * 1.2f);
            twisted = Mathf.Max(twisted, Mathf.Abs(ForearmTwist(chest, elbow, right)));
            pointing = Mathf.Max(pointing, blade.z);
            ahead    = Mathf.Min(ahead, hand.z - movement.transform.InverseTransformPoint(chest.position).z);
            if (shoulder)
                Assert.Greater(right.position.y, chest.position.y - 0.3f, "a arma grande deveria ir no ombro");
        }
        // O antebraço humano gira uns 80 graus para cada lado; mais do que isso o braço parece virado do avesso
        Assert.Less(twisted, 65f, "o antebraço está torcido");
        if (!pair)
        {
            Assert.Less(pointing, -0.5f, "a lâmina não aponta para trás");
            Assert.Greater(ahead, -0.1f, "a mão da arma ficou para trás do corpo");
        }
        if (weaponName != "Espada e Escudo")
            Assert.Greater(farthest - nearest, 0.35f, "o braço livre não balança");
        Assert.Greater(lowest, 0.05f, "a lâmina arrasta no chão");
        wish = Vector3.zero;
        yield return Seconds(1.5f);
        Assert.Less(animator.GetComponent<MotionMatchingLocomotion>().CarryWeight, 0.05f, "parado, a arma não voltou para a guarda");
    }

    // Giro (graus) do antebraço em torno dele mesmo, em relação ao braço
    private static float ForearmTwist(Transform upper, Transform fore, Transform hand)
    {
        Quaternion bend = Quaternion.Inverse(upper.rotation) * fore.rotation;
        Vector3 along   = Quaternion.Inverse(fore.rotation) * (hand.position - fore.position).normalized;
        (Quaternion.FromToRotation(bend * along, along) * bend).ToAngleAxis(out float angle, out Vector3 axis);
        return (angle > 180f ? angle - 360f : angle) * Mathf.Sign(Vector3.Dot(axis, along));
    }

    // Quem aperta Espaço várias vezes contra a parede quer subir: nada disso pode jogar o personagem para trás
    [UnityTest]
    public IEnumerator SpaceAgainstTheWallNeverKicksBack()
    {
        Box(new Vector3(0f, 2.75f, 12f), new Vector3(12f, 5.5f, 4f));       // face em z = 10
        int kicks = 0;
        parkour.WallJumped += () => kicks++;
        foreach (int every in new[] { 7, 13, 19, 26 })
        {
            yield return Place(new Vector3(0f, 0f, 4f), Vector3.forward);
            wish = Vector3.forward;
            for (int i = 0; i < 60 && Local.z < 8.6f; i++)
                yield return Step();
            for (int i = 0; i < 200 && Height < 5.45f; i++)
            {
                if (i % every == 0)
                    input.JumpPressed = true;
                yield return Step();
            }
            Assert.AreEqual(0, kicks, $"chutou a parede apertando a cada {every} quadros");
            Assert.Greater(Height, 5.4f, $"não subiu apertando a cada {every} quadros");
        }
        wish = Vector3.zero;
        yield return Until(ParkourController.State.None, 1.5f);
        yield return Seconds(0.5f);
        AssertPlayable();
    }

    // Deslizando: para o lado leva junto, Shift desce rápido, a chegada tem animação própria, e sem tecla ele continua descendo
    [UnityTest]
    public IEnumerator WallSlideSteersAndSpeedsUp()
    {
        Box(new Vector3(0f, 25f, 11f), new Vector3(40f, 50f, 2f));
        yield return Place(new Vector3(0f, 30f, 9.3f), Vector3.forward, 0);
        yield return Seconds(0.25f);            // já caindo: sem queda ele subiria correndo, e do alto da subida o deslize não tem batida
        wish = Vector3.forward;
        yield return Until(ParkourController.State.WallSlide, 1.5f);
        Assert.IsTrue(Playing("P-WallSlideIn"), "sem a animação de chegada");
        wish = Vector3.back;
        yield return Seconds(0.6f);
        wish = Vector3.back + Vector3.right * 0.9f;
        yield return Seconds(0.8f);
        Assert.AreEqual(ParkourController.State.WallSlide, parkour.Current, "soltou a parede ao ir para o lado");
        Assert.Greater(Local.x, 0.9f, "não foi para o lado");
        input.SprintHeld = true;
        yield return Seconds(0.5f);
        float before = Height;
        yield return Seconds(0.3f);
        Assert.Greater((before - Height) / 0.3f, 5.5f, "Shift não acelerou o deslize");
        input.SprintHeld = false;
        wish = Vector3.zero;
        yield return Seconds(0.4f);
        before = Height;
        yield return Seconds(0.5f);
        Assert.That((before - Height) / 0.5f, Is.InRange(2f, 3.4f), "sem direcional, não continuou descendo devagar");
        input.CrouchPressed = true;
        yield return Step();
        Assert.AreEqual(ParkourController.State.None, parkour.Current, "C não soltou a parede");
        yield return Seconds(0.4f);
        Assert.AreEqual(ParkourController.State.None, parkour.Current, "grudou de novo logo depois de soltar");
    }

    [UnityTest]
    public IEnumerator WallSlideIsSlowAndKicksOff()
    {
        Box(new Vector3(0f, 15f, 11f), new Vector3(20f, 30f, 2f));      // face em z = 10, alta demais para agarrar
        yield return Place(new Vector3(0f, 14f, 9.3f), Vector3.forward, 0);
        yield return Seconds(0.25f);
        wish = Vector3.forward;
        yield return Until(ParkourController.State.WallSlide, 1.5f);
        wish = Vector3.back;
        yield return Seconds(0.8f);
        Assert.IsTrue(Playing("P-WallSlide"));
        float before = Height;
        yield return Seconds(0.3f);
        Assert.That((before - Height) / 0.3f, Is.InRange(2f, 3.4f), "velocidade do deslize");
        before = Height;
        LookTo(Vector3.back);
        yield return Step();
        input.JumpPressed = true;
        yield return Step();
        Assert.IsTrue(Playing("P-WallKick") || Playing("P-WallKick-L"));
        float top = Height;
        for (int i = 0; i < 24; i++)
        {
            yield return Step();
            top = Mathf.Max(top, Height);
        }
        Assert.Greater(top - before, 1.4f, "o salto da parede não subiu");
        Assert.Less(Local.z, 8f, "o salto não se afastou da parede");
    }

    // ---- Escalar ----

    // Parede com apoios (x, altura do topo), todos com 1,8 m de largura e 35 cm para fora; face em z = 10
    private static void HoldWall(params Vector2[] holds)
    {
        Box(new Vector3(0f, 10f, 11f), new Vector3(24f, 20f, 2f));
        foreach (Vector2 at in holds)
            Box(new Vector3(at.x, at.y - 0.1f, 9.825f), new Vector3(1.8f, 0.2f, 0.35f));
    }

    private static readonly Vector2[] Route = { new Vector2(0f, 5f), new Vector2(0.6f, 6.9f), new Vector2(3.4f, 7.3f), new Vector2(2.8f, 9.2f) };

    private IEnumerator HangOn(Vector2 hold)
    {
        yield return Place(new Vector3(hold.x, hold.y - 2.6f, 9.1f), Vector3.forward, 0);
        LookTo(Vector3.forward);
        wish = Vector3.forward;
        yield return Until(ParkourController.State.LedgeHang, 0.6f);
        wish = Vector3.zero;
        yield return Seconds(0.4f);
        AssertOn(hold);
    }

    private void AssertOn(Vector2 hold)
    {
        Assert.AreEqual(ParkourController.State.LedgeHang, parkour.Current, $"não está pendurado em {hold}");
        Assert.AreEqual(hold.y - 2.8f, Height, 0.05f, $"altura errada em {hold}");
        Assert.That(Local.x, Is.InRange(hold.x - 0.75f, hold.x + 0.75f), $"mãos fora do apoio {hold}");
        Assert.AreEqual(9.65f - 0.48f, Local.z, 0.05f, $"longe do apoio {hold}");
    }

    // Parede nenhuma segura, com lajota ou lisa: sem tecla, com W, olhando para fora ou apertando Espaço, ele só desce, até o chão
    [UnityTest]
    public IEnumerator WallsOnlySlideDown([Values(0, 1, 2, 3)] int trying, [Values(false, true)] bool smooth)
    {
        Box(new Vector3(0f, 15f, 11f), new Vector3(20f, 30f, 2f), smooth);
        yield return Place(new Vector3(0f, 9f, 9.3f), Vector3.forward, 0);
        LookTo(Vector3.forward);
        yield return Seconds(0.25f);
        wish = Vector3.forward;
        yield return Until(ParkourController.State.WallSlide, 1.5f);
        wish = trying == 1 ? Vector3.forward : Vector3.zero;
        if (trying == 2)
            LookTo(Vector3.back);
        yield return Seconds(0.6f);
        float last = Height, slowest = float.MaxValue;
        for (int i = 0; parkour.Current == ParkourController.State.WallSlide && i < 300; i++)
        {
            if (trying == 3 && i % 10 == 0)
                input.JumpPressed = true;
            yield return Step();
            if (parkour.Current != ParkourController.State.WallSlide)
                break;
            slowest = Mathf.Min(slowest, (last - Height) / Time.deltaTime);
            last    = Height;
        }
        Assert.AreEqual(ParkourController.State.None, parkour.Current, "segurou-se na parede");
        Assert.Greater(slowest, 2f, "parou de escorregar");
        Assert.Less(Height, 0.3f, "largou a parede antes do chão");
        yield return Seconds(0.5f);
        AssertPlayable();
    }

    // Correndo contra a parede ele ainda sobe no embalo, e no fim escorrega em vez de ficar
    [UnityTest]
    public IEnumerator RunningUpAWallEndsInASlide()
    {
        Box(new Vector3(0f, 10f, 15f), new Vector3(20f, 20f, 10f));
        yield return RunAndJump(Vector3.forward, 7f);
        yield return Until(ParkourController.State.WallRunUp, 1.5f);
        input.SprintHeld = false;
        float top = Height;
        for (float t = 0f; t < 6f && !(movement.IsGrounded && parkour.Current == ParkourController.State.None); t += Time.deltaTime)
        {
            yield return Step();
            top = Mathf.Max(top, Height);
            if (Height < 0.3f)
                wish = Vector3.zero;
        }
        Assert.Greater(top, 1.5f, "não subiu no embalo");
        Assert.Less(Height, 0.3f, "não voltou ao chão");
    }

    // Só com W: corre, agarra e vai de apoio em apoio até ficar em pé no topo
    [UnityTest]
    public IEnumerator HoldingForwardClimbsToTheTop()
    {
        Box(new Vector3(0f, 5f, 15f), new Vector3(8f, 10f, 10f));
        foreach ((float x, float top, float width) in new[] { (0f, 5f, 2f), (0.8f, 7f, 2f), (0f, 8.6f, 2f), (0f, 10f, 8f) })
            Box(new Vector3(x, top - 0.1f, 9.825f), new Vector3(width, 0.2f, 0.35f));
        yield return RunAndJump(Vector3.forward, 7f);
        yield return Until(ParkourController.State.LedgeHang, 2f);
        input.SprintHeld = false;
        for (float t = 0f; t < 8f && Height < 9.9f; t += Time.deltaTime)
        {
            yield return Step();
            Assert.That(parkour.Current, Is.EqualTo(ParkourController.State.LedgeHang).Or.EqualTo(ParkourController.State.LedgeHop).Or.EqualTo(ParkourController.State.LedgeClimb));
        }
        yield return Until(ParkourController.State.None, 1f);
        wish = Vector3.zero;
        yield return Seconds(0.4f);
        Assert.AreEqual(10f, Height, 0.15f, "não chegou ao topo");
        AssertPlayable();
    }

    // W, S, A e D levam ao apoio daquele lado, segurando a tecla ou com o Espaço, e as mãos ficam na borda
    [UnityTest]
    public IEnumerator KeysMoveFromHoldToHold([Values(false, true)] bool space)
    {
        HoldWall(Route);
        yield return HangOn(Route[0]);
        foreach ((Vector2 keys, int to, string clip) in new[]
                 {
                     (Vector2.up, 1, "P-LedgeHopUp"), (Vector2.right, 2, "P-LedgeHopRight"), (Vector2.up, 3, "P-LedgeHopUp"),
                     (Vector2.down, 2, "P-LedgeHopDown"), (Vector2.left, 1, "P-LedgeHopLeft"), (Vector2.down, 0, "P-LedgeHopDown"),
                 })
        {
            for (float t = 0f; t < 2.5f && parkour.Current == ParkourController.State.LedgeHang; t += Time.deltaTime)
            {
                input.Move = keys;
                input.JumpPressed = space && t > 0.1f && t < 0.13f;
                yield return null;
            }
            Assert.AreEqual(ParkourController.State.LedgeHop, parkour.Current, $"{keys} não levou ao apoio {to}");
            Assert.IsTrue(Playing(clip), $"{keys} sem {clip}");
            input.Move = Vector2.zero;
            wish = Vector3.zero;
            float farthest = 0f;
            for (float t = 0f; t < 1f && parkour.Current == ParkourController.State.LedgeHop; t += Time.deltaTime)
            {
                yield return Step();
                farthest = Mathf.Max(farthest, Mathf.Abs(Local.z - 9.17f));
            }
            yield return Seconds(0.4f);
            AssertOn(Route[to]);
            Assert.Less(farthest, 0.1f, "afastou-se da parede no caminho");
            yield return new WaitForEndOfFrame();
            foreach (HumanBodyBones hand in new[] { HumanBodyBones.LeftHand, HumanBodyBones.RightHand })
            {
                Vector3 p = animator.GetBoneTransform(hand).position - Origin;
                Assert.Less(Mathf.Abs(p.y - Route[to].y), 0.25f, $"{hand} longe da borda na altura");
                Assert.Less(Mathf.Abs(p.z - 9.65f), 0.3f, $"{hand} longe da borda");
                Assert.Less(Mathf.Abs(p.x - Route[to].x), 0.95f, $"{hand} fora do apoio");
            }
        }
    }

    // Do último apoio ele alcança a beirada do bloco e sobe, com W segurado ou com um Espaço de cada vez. No apoio largo não
    // sobra parede livre ao lado: o corpo passa rente à prateleira
    [UnityTest]
    public IEnumerator TopHoldReachesTheEdgeOfTheBlock([Values(0.5f, 0.8f, 1.2f, 1.7f, 2.1f)] float gap, [Values(1.8f, 5f)] float width, [Values(false, true)] bool space)
    {
        var hold = new Vector2(0f, 20f - gap);
        HoldWall();
        Box(new Vector3(0f, hold.y - 0.1f, 9.825f), new Vector3(width, 0.2f, 0.35f));
        yield return HangOn(hold);
        yield return ClimbToTop(20f, space);
        Assert.Greater(Local.z, 10f);
        AssertPlayable();
    }

    // Pendurado, segue para cima até ficar em pé em 'top'
    private IEnumerator ClimbToTop(float top, bool space)
    {
        var path = new List<string>();
        for (int i = 0; i < 420 && !(parkour.Current == ParkourController.State.None && Height > top - 0.2f); i++)
        {
            ParkourController.State was = parkour.Current;
            wish = space ? Vector3.zero : Vector3.forward;
            input.JumpPressed = space && i % 40 == 10 && was == ParkourController.State.LedgeHang;
            yield return Step();
            if (was != parkour.Current)
                path.Add($"{parkour.Current} {Height:F1}");
        }
        wish = Vector3.zero;
        yield return Seconds(0.4f);
        Assert.AreEqual(top, Height, 0.1f, $"não subiu no bloco: {string.Join(", ", path)}");
    }

    // Na ponta de um apoio, com o próximo longe das mãos, W anda (e passa para o apoio do lado) até onde dá para subir
    [UnityTest]
    public IEnumerator UpFindsTheWayAlongTheHold([Values("mesmo apoio", "apoio do lado", "beirada")] string where, [Values(-1f, 1f)] float side, [Values(false, true)] bool space)
    {
        float top = where == "beirada" ? 5f : 20f;
        if (where == "beirada")     // só dá para subir no degrau mais baixo do bloco, longe daqui
            Box(new Vector3(4.2f * side, 2.5f, 11f), new Vector3(3f, 5f, 2f));
        Box(new Vector3(0f, 10f, 11f), new Vector3(where == "beirada" ? 5.4f : 24f, 20f, 2f));
        var holds = where == "mesmo apoio" ? new[] { new Vector3(0f, 16.6f, 5f), new Vector3(2.6f * side, 18.4f, 1.6f) }
                  : where == "apoio do lado" ? new[] { new Vector3(0f, 16.6f, 1.8f), new Vector3(2.8f * side, 16.6f, 1.8f), new Vector3(3.4f * side, 18.4f, 1.6f) }
                  : new[] { new Vector3(0f, 3.6f, 5f) };
        foreach (Vector3 at in holds)
            Box(new Vector3(at.x, at.y - 0.1f, 9.825f), new Vector3(at.z, 0.2f, 0.35f));
        yield return HangOn(new Vector2(where == "mesmo apoio" ? -0.5f * side : 0f, holds[0].y));
        yield return ClimbToTop(top, space);
        AssertPlayable();
    }

    // Na beirada do bloco ele também anda para o lado e volta para o apoio de baixo
    [UnityTest]
    public IEnumerator EdgeAndTopHoldGoBothWays()
    {
        var hold = new Vector2(0f, 18.6f);
        HoldWall();
        Box(new Vector3(0f, hold.y - 0.1f, 9.825f), new Vector3(5f, 0.2f, 0.35f));
        yield return HangOn(hold);
        wish = Vector3.forward;
        yield return Until(ParkourController.State.LedgeHop, 1f);
        wish = Vector3.zero;
        yield return Until(ParkourController.State.LedgeHang, 1f);
        yield return Seconds(0.4f);
        Assert.AreEqual(20f - 2.8f, Height, 0.05f, "não chegou à beirada do bloco");
        float x = Local.x;
        wish = Vector3.right;
        yield return Seconds(0.8f);
        Assert.Greater(Local.x, x + 0.3f, "não andou pela beirada");
        wish = Vector3.back;
        yield return Until(ParkourController.State.LedgeHop, 1f);
        wish = Vector3.zero;
        yield return Until(ParkourController.State.LedgeHang, 1f);
        yield return Seconds(0.4f);
        Assert.AreEqual(hold.y - 2.8f, Height, 0.05f, "não voltou para o apoio");
    }

    // Com dois apoios acima, a diagonal escolhe o daquele lado
    [UnityTest]
    public IEnumerator DiagonalPicksTheHoldOnThatSide([Values(-1f, 1f)] float side)
    {
        HoldWall(new Vector2(0f, 5f), new Vector2(-1.1f, 6.8f), new Vector2(1.1f, 6.8f));
        yield return HangOn(new Vector2(0f, 5f));
        input.Move = new Vector2(0.7f * side, 0.7f);
        for (int i = 0; i < 30 && parkour.Current == ParkourController.State.LedgeHang; i++)
            yield return null;
        yield return Until(ParkourController.State.LedgeHang, 1f);
        input.Move = Vector2.zero;
        yield return Seconds(0.4f);
        AssertOn(new Vector2(1.1f * side, 6.8f));
    }

    // Sem apoio ao alcance nenhuma tecla larga o último; C larga rente à parede, sem empurrar para fora
    [UnityTest]
    public IEnumerator LonelyHoldOnlyLetsGoWithCrouch()
    {
        HoldWall(new Vector2(0f, 9f));
        yield return HangOn(new Vector2(0f, 9f));
        foreach (Vector2 keys in new[] { Vector2.up, Vector2.down, Vector2.left, Vector2.right, new Vector2(0.7f, -0.7f) })
            for (int i = 0; i < 90; i++)
            {
                input.Move = keys;
                input.JumpPressed = i % 20 == 10;
                yield return null;
                Assert.That(parkour.Current, Is.EqualTo(ParkourController.State.LedgeHang).Or.EqualTo(ParkourController.State.LedgeHop), $"{keys} largou o apoio");
                Assert.AreEqual(9f - 2.8f, Height, 0.35f);
            }
        wish = Vector3.zero;
        yield return Seconds(0.8f);
        input.CrouchPressed = true;
        yield return Step();
        Assert.AreEqual(ParkourController.State.None, parkour.Current, "C não soltou");
        for (int i = 0; i < 40; i++)
        {
            input.JumpPressed = i == 8;         // Espaço logo depois de soltar é o pulo duplo, nunca um chute para fora
            yield return Step();
            Assert.Greater(Local.z, 8.7f, "foi jogado para fora");
        }
        yield return Seconds(2f);
        AssertPlayable();
    }

    // Escorregando perto de um apoio, o Espaço ou o W alcança o que está logo acima
    [UnityTest]
    public IEnumerator SlidingReachesTheHoldAbove([Values(false, true)] bool space)
    {
        HoldWall(new Vector2(0f, 9f));
        yield return Place(new Vector3(1.3f, 6.4f, 9.3f), Vector3.forward, 0);
        LookTo(Vector3.forward);
        yield return Seconds(0.2f);
        wish = Vector3.forward;
        yield return Until(ParkourController.State.WallSlide, 1.5f);
        if (space)
            wish = Vector3.zero;
        input.JumpPressed = space;
        yield return Until(ParkourController.State.LedgeHop, space ? 0.05f : 0.3f);
        yield return Until(ParkourController.State.LedgeHang, 1f);
        wish = Vector3.zero;
        yield return Seconds(0.4f);
        AssertOn(new Vector2(0f, 9f));
    }

    // Escorregando em cima de um apoio, os pés param nele em vez de encalhar na quina
    [UnityTest]
    public IEnumerator SlidingOntoAHoldStandsOnIt()
    {
        HoldWall(new Vector2(0f, 9f));
        yield return Place(new Vector3(0f, 12f, 9.3f), Vector3.forward, 0);
        LookTo(Vector3.forward);
        yield return Seconds(0.25f);
        wish = Vector3.forward;
        yield return Until(ParkourController.State.WallSlide, 1.5f);
        wish = Vector3.zero;
        yield return Until(ParkourController.State.None, 2f);
        yield return Seconds(0.6f);
        Assert.AreEqual(9f, Height, 0.08f, "não ficou em pé no apoio");
        AssertPlayable();
    }

    // Os apoios da cena levam até o alto só com W: o mural perto do início e as duas faces da torre
    [UnityTest]
    public IEnumerator SceneHoldsReachTheTop([Values("mural", "frente", "fundos")] string where)
    {
        Transform course = GameObject.Find("Percurso de parkour").transform, wall = GameObject.Find("Mural de apoios").transform;
        Vector3 foot = where == "mural" ? wall.TransformPoint(new Vector3(0f, 0f, -4f)) : course.TransformPoint(where == "frente" ? new Vector3(26f, 0f, 22.5f) : new Vector3(29.3f, 0f, 31.6f));
        Vector3 into = where == "mural" ? wall.forward : where == "frente" ? course.forward : -course.forward;
        float top    = where == "mural" ? wall.position.y + 9f : course.position.y + 10.15f;
        movement.Teleport(foot + Vector3.up * 0.05f, Quaternion.LookRotation(into));
        LookTo(into);
        yield return Seconds(0.5f);
        wish = into;
        yield return Seconds(0.25f);
        input.JumpPressed = true;
        var path = new List<string>();
        for (float t = 0f; t < 16f && movement.transform.position.y < top - 0.1f; t += Time.deltaTime)
        {
            float before = movement.transform.position.y;
            ParkourController.State was = parkour.Current;
            yield return Step();
            if (was != parkour.Current)
                path.Add($"{parkour.Current} {movement.transform.position.y - foot.y:F1}");
            if (where == "fundos" && parkour.Current == ParkourController.State.LedgeHang)
                wish = Mathf.Abs(movement.transform.position.y + 2.8f - course.position.y - 5.3f) < 0.1f ? -Vector3.Cross(Vector3.up, into) * -1f : into;
        }
        yield return Until(ParkourController.State.None, 1.5f);
        wish = Vector3.zero;
        yield return Seconds(0.5f);
        Debug.Log($"PARKOUR apoios {where}: {string.Join(", ", path)}");
        Assert.AreEqual(top, movement.transform.position.y, 0.15f, string.Join(", ", path));
        AssertPlayable();
    }

    // Com a câmera na parede ou ao longo dela, nenhuma combinação de teclas com Espaço joga o personagem para fora
    [UnityTest]
    public IEnumerator SpaceNeverLeavesTheHolds([Values(0f, 45f, -60f, 90f, -100f)] float turn)
    {
        HoldWall(Route);
        yield return HangOn(Route[0]);
        LookTo(Quaternion.Euler(0f, turn, 0f) * Vector3.forward);
        int kicks = 0, hops = 0;
        parkour.WallJumped += () => kicks++;
        parkour.LedgeGrabbed += () => hops++;
        var keys = new[] { Vector2.up, Vector2.right, Vector2.left, Vector2.down, Vector2.zero, new Vector2(0.7f, 0.7f), new Vector2(-0.7f, -0.7f) };
        for (int i = 0; i < 1000; i++)
        {
            input.Move = keys[i / 70 % keys.Length];
            input.JumpPressed = i % 17 == 0;
            yield return null;
            Assert.IsFalse(parkour.LookingOut, "olhou para fora com a câmera na parede");
            Assert.That(parkour.Current, Is.EqualTo(ParkourController.State.LedgeHang).Or.EqualTo(ParkourController.State.LedgeHop), $"largou o apoio no quadro {i}");
            Assert.AreEqual(9.17f, Local.z, 0.15f, $"afastou-se da parede no quadro {i}");
        }
        Assert.AreEqual(0, kicks);
        Assert.Greater(hops, 3, "quase não saiu do lugar");
    }

    // Com a câmera para fora, A e D ainda andam pelo apoio, para o lado que a tela mostra
    [UnityTest]
    public IEnumerator StrafingWithTheCameraOutKeepsHanging([Values(-1f, 1f)] float to)
    {
        Box(new Vector3(0f, 5f, 15f), new Vector3(12f, 10f, 10f));
        yield return Place(new Vector3(0f, 7.4f, 9.3f), Vector3.forward, 0);
        wish = Vector3.forward;
        yield return Until(ParkourController.State.LedgeHang, 0.6f);
        wish = Vector3.zero;
        LookTo(Vector3.back);
        yield return Seconds(0.6f);
        Assert.IsTrue(parkour.LookingOut);
        int kicks = 0;
        parkour.WallJumped += () => kicks++;
        for (int i = 0; i < 90; i++)
        {
            input.Move = Vector2.right * to;
            input.JumpPressed = i == 60;
            yield return null;
        }
        Assert.AreEqual(0, kicks, "saltou para fora andando de lado");
        Assert.Greater(-Local.x * to, 0.6f, "não andou para o lado pedido");
        yield return Seconds(1f);
        Assert.IsTrue(parkour.LookingOut, "não voltou a olhar para fora");
    }

    // Virando a câmera para fora, o corpo olha para lá, espera, e o Espaço salta para onde ela aponta
    [UnityTest]
    public IEnumerator LookingOutJumpsWhereTheCameraPoints([Values(180f, 125f, -125f, 95f, 115f)] float turn)
    {
        Box(new Vector3(0f, 11.4f, 15f), new Vector3(60f, 22.8f, 10f));
        yield return Place(new Vector3(0f, 20.2f, 9.3f), Vector3.forward, 0);
        LookTo(Vector3.forward);
        wish = Vector3.forward;
        yield return Until(ParkourController.State.LedgeHang, 0.6f);
        wish = Vector3.zero;
        yield return Seconds(0.4f);
        Transform head = animator.GetBoneTransform(HumanBodyBones.Head);
        Vector3 look = Quaternion.Euler(0f, turn, 0f) * Vector3.forward;
        bool enough  = Vector3.Dot(look, Vector3.back) > 0.5f;          // de raspão ainda não é olhar para fora
        LookTo(look);
        Vector3 start = Local;
        yield return Seconds(1f);
        yield return new WaitForEndOfFrame();
        Assert.AreEqual(enough, parkour.LookingOut);
        Assert.AreEqual(ParkourController.State.LedgeHang, parkour.Current);
        Assert.Less(Vector3.Distance(start, Local), 0.05f, "saiu do lugar");
        if (!enough)
            yield break;
        Assert.IsTrue(Playing("P-LedgeLook-R") || Playing("P-LedgeLook-L"), "o corpo não virou para fora");
        Assert.IsTrue(Playing(look.x >= 0f && turn != 180f ? "P-LedgeLook-R" : "P-LedgeLook-L") || turn == 180f, "virou para o lado errado");
        Vector3 hand = animator.GetBoneTransform(parkour.LookSide > 0f ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand).position - Origin;
        Assert.Less(10f - hand.z, 0.15f, "a mão de apoio saiu da parede");
        Camera view = cam.GetComponentInChildren<Camera>();
        Vector3 seen = view.WorldToViewportPoint(head.position);
        Debug.Log($"PARKOUR olhando para fora {turn}: câmera a {Vector3.Distance(view.transform.position, head.position):F1} m, cabeça em {seen}");
        Assert.Greater(Vector3.Distance(view.transform.position, head.position), 1.6f, "câmera colada no corpo");
        Assert.That(seen.x, Is.InRange(0.1f, 0.9f));
        // Com a lente do lado de dentro da parede, o vidro mostra onde a mão e o pé se apoiam
        float inside = view.transform.position.z - Origin.z - 10f;
        if (inside > 0.4f || inside < 0f)
            Assert.AreEqual(inside > 0f, GameObject.Find("WallGlass") != null, "vidro da parede");
        input.JumpPressed = true;
        yield return Step();
        Assert.IsTrue(Playing("P-WallKick") || Playing("P-WallKick-L"));
        yield return Seconds(0.15f);
        Assert.Greater(Vector3.Dot(movement.PlanarVelocity.normalized, look), 0.97f, "não saltou para onde a câmera olha");
        yield return Seconds(0.3f);
        Assert.Less(Local.z, 8.8f, "não se afastou");
        Assert.Greater(Vector3.Dot(movement.transform.forward, look), 0.9f, "não ficou de frente para o salto");
        yield return Seconds(0.7f);
        Assert.IsNull(GameObject.Find("WallGlass"), "o vidro ficou depois do salto");
        yield return Seconds(2.5f);
        wish = Vector3.zero;
        AssertPlayable();
    }

    // O corpo só se vira para fora com a câmera, e volta com ela; S na beirada sozinha não larga
    [UnityTest]
    public IEnumerator LedgeLooksOutOnlyWithTheCamera()
    {
        Box(new Vector3(0f, 2.5f, 15f), new Vector3(8f, 5f, 10f));      // topo a 5 m
        yield return RunAndJump(Vector3.forward, 7f);
        yield return Until(ParkourController.State.LedgeHang, 2f);
        wish = Vector3.zero;
        input.SprintHeld = false;
        yield return Seconds(0.5f);
        Assert.IsTrue(Playing("P-LedgeGrab") || Playing("P-LedgeHang"));
        LookTo(Vector3.back);
        yield return Seconds(0.6f);
        Assert.IsTrue(Playing("P-LedgeLook-R") || Playing("P-LedgeLook-L"), "não olhou para fora");
        LookTo(Vector3.forward);
        yield return Seconds(0.4f);
        Assert.IsTrue(Playing("P-LedgeHang"), "não voltou a olhar para a parede");
        wish = Vector3.back;
        yield return Seconds(1f);
        Assert.AreEqual(ParkourController.State.LedgeHang, parkour.Current, "S largou a beirada");
        wish = Vector3.zero;
        yield return Seconds(0.3f);
        LookTo(Vector3.back);
        yield return Seconds(0.3f);
        input.JumpPressed = true;
        yield return Step();
        yield return Seconds(0.3f);
        Assert.Less(movement.PlanarVelocity.z, -5f, "não saltou para fora");
        yield return Seconds(2f);
        AssertPlayable();
    }

    [UnityTest]
    public IEnumerator WallJumpsClimbBetweenTwoWalls()
    {
        Box(new Vector3(0f, 20f, 11f), new Vector3(20f, 40f, 2f));      // faces em z = 10 e z = 5
        Box(new Vector3(0f, 21.5f, 4f), new Vector3(20f, 37f, 2f));     // com passagem por baixo
        yield return Place(new Vector3(0f, 0f, 7.5f), Vector3.forward);
        wish = Vector3.forward;
        input.JumpPressed = true;
        yield return Step();
        float top = 0f;
        for (float t = 0f; t < 7f; t += Time.deltaTime)
        {
            ParkourController.State state = parkour.Current;
            if (state == ParkourController.State.WallSlide)
            {
                input.JumpPressed = true;       // vira a câmera para a outra parede e salta
                wish = Vector3.Dot(movement.transform.forward, Vector3.forward) > 0f ? Vector3.back : Vector3.forward;
                LookTo(wish);
            }
            yield return Step();
            top = Mathf.Max(top, Height);
        }
        Assert.Greater(top, 12f, "não subiu saltando entre as paredes");
    }

    // C solta e agarra a beirada seguinte, mais embaixo, sem voltar para a mesma
    [UnityTest]
    public IEnumerator DropCatchesTheLedgeBelow()
    {
        Box(new Vector3(0f, 6f, 11f), new Vector3(8f, 12f, 2f));
        foreach (float top in new[] { 5.3f, 7.1f })
            Box(new Vector3(0f, top - 0.15f, 9.85f), new Vector3(2f, 0.3f, 0.3f));
        yield return RunAndJump(Vector3.forward, 7f);
        yield return Until(ParkourController.State.LedgeHang, 2f);
        wish = Vector3.zero;
        yield return Seconds(0.4f);
        input.JumpPressed = true;
        yield return Step();
        yield return Until(ParkourController.State.LedgeHop, 0.2f);
        yield return Until(ParkourController.State.LedgeHang, 1.2f);
        yield return Seconds(0.3f);
        Assert.AreEqual(7.1f - 2.8f, Height, 0.08f);
        input.CrouchPressed = true;
        yield return Step();
        yield return Step();
        Assert.AreEqual(ParkourController.State.None, parkour.Current, "não soltou");
        Assert.IsTrue(Playing("P-LedgeDrop"));
        yield return Until(ParkourController.State.LedgeHang, 1f);
        yield return Seconds(0.2f);
        Assert.AreEqual(5.3f - 2.8f, Height, 0.08f, "não agarrou a de baixo");
        input.CrouchPressed = true;
        yield return Step();
        yield return Seconds(1.2f);
        Assert.IsTrue(movement.IsGrounded, "a última beirada segurou de novo");
        AssertPlayable();
    }

    // Subindo, o direcional para o lado vira corrida lateral, com altura e velocidade
    [UnityTest]
    public IEnumerator WallRunUpTurnsSideways([Values(-1f, 1f)] float to)
    {
        Box(new Vector3(0f, 15f, 11f), new Vector3(80f, 30f, 2f));
        yield return RunAndJump(Vector3.forward, 7f);
        yield return Until(ParkourController.State.WallRunUp, 0.6f);
        yield return Seconds(0.2f);
        wish = Vector3.right * to;
        yield return Until(ParkourController.State.WallRun, 0.2f);
        Assert.IsTrue(Playing(to > 0f ? "P-WallRun-L" : "P-WallRun-R"), "animação do lado errado");
        float x = Local.x, height = Height;
        yield return Seconds(0.5f);
        Assert.AreEqual(ParkourController.State.WallRun, parkour.Current, "soltou a parede na virada");
        Assert.Greater((Local.x - x) * to, 3.5f, "não ganhou velocidade para o lado");
        Assert.Greater(Height, height - 0.1f, "caiu na virada");
    }

    // Correndo de lado, uma quina fechada não para a corrida: ela segue subindo pela outra parede
    [UnityTest]
    public IEnumerator WallRunClimbsTheWallAtTheCorner()
    {
        Box(new Vector3(1.6f, 6f, 15f), new Vector3(1f, 12f, 30f));     // face em x = 1,1
        Box(new Vector3(0f, 6f, 21f), new Vector3(12f, 12f, 2f));       // face em z = 20
        yield return RunAndJump(Vector3.forward);
        yield return Until(ParkourController.State.WallRun, 0.6f);
        yield return Until(ParkourController.State.WallRunUp, 2f);
        float start = Height;
        yield return Seconds(0.35f);
        Assert.Greater(Height, start + 1f, "não subiu pela parede da quina");
        Assert.AreEqual(20f - 0.48f, Local.z, 0.15f);
    }

    // ---- Corpo e parede ----

    // Deslizando, as mãos ficam na parede: nada entra nela, sempre há um apoio, e o corpo não para de se mexer
    [UnityTest]
    public IEnumerator WallSlideKeepsContactAndMoves()
    {
        Box(new Vector3(0f, 40f, 11f), new Vector3(60f, 80f, 2f));      // face em z = 10
        yield return Place(new Vector3(0f, 60f, 9.3f), Vector3.forward, 0);
        yield return Seconds(0.25f);
        wish = Vector3.forward;
        yield return Until(ParkourController.State.WallSlide, 1.5f);
        wish = Vector3.back;
        yield return Seconds(0.7f);
        Transform left = animator.GetBoneTransform(HumanBodyBones.LeftHand), right = animator.GetBoneTransform(HumanBodyBones.RightHand);
        Transform head = animator.GetBoneTransform(HumanBodyBones.Head), hips = animator.GetBoneTransform(HumanBodyBones.Hips);
        float deepest = 0f, farthest = 0f, stillest = float.MaxValue, moved = 0f, chunk = 0f;
        float loose = 0f, longest = 0f;
        string worst = "";
        Vector3 lastHead = head.position - movement.transform.position, lastHips = hips.position - movement.transform.position;
        for (float t = 0f; t < 2.4f; t += Time.deltaTime)
        {
            ApplyWish();
            yield return new WaitForEndOfFrame();
            float l = 10f - (left.position - Origin).z, r = 10f - (right.position - Origin).z;
            deepest  = Mathf.Max(deepest, -Mathf.Min(l, r));
            // Uma mão escapa e a outra bate para segurar: um instante sem apoio faz parte, um trecho solto não
            loose   = Mathf.Min(l, r) > 0.16f ? loose + Time.deltaTime : 0f;
            longest = Mathf.Max(longest, loose);
            if (Mathf.Min(l, r) > farthest)
                worst = $"E {l * 100f:F0} D {r * 100f:F0} cm, fase {animator.GetCurrentAnimatorStateInfo(0).normalizedTime:F2}, corpo a {10f - (movement.transform.position - Origin).z:F2} m";
            farthest = Mathf.Max(farthest, Mathf.Min(l, r));
            Vector3 h = head.position - movement.transform.position, p = hips.position - movement.transform.position;
            moved += Vector3.Distance(h, lastHead) + Vector3.Distance(p, lastHips);
            lastHead = h;
            lastHips = p;
            chunk += Time.deltaTime;
            if (chunk > 0.3f)
            {
                stillest = Mathf.Min(stillest, moved);
                moved = chunk = 0f;
            }
        }
        Debug.Log($"PARKOUR deslize: mão mais funda {deepest * 100f:F0} cm, mais longe {farthest * 100f:F0} cm ({worst}), solto por {longest:F2} s, trecho mais parado {stillest * 100f:F1} cm em 0,3 s");
        Assert.Less(deepest, 0.02f, "a mão entrou na parede");
        Assert.Less(farthest, 0.3f, "as duas mãos longe da parede: " + worst);
        Assert.Less(longest, 0.17f, "ficou sem mão na parede: " + worst);
        Assert.Greater(stillest, 0.03f, "o corpo parou");
    }

    // Mesmo soltando o peso com Shift, o corpo inteiro continua na imagem do jogo
    [UnityTest]
    public IEnumerator FastWallSlideStaysInFrame()
    {
        Box(new Vector3(0f, 40f, 11f), new Vector3(60f, 80f, 2f));      // face em z = 10
        yield return Place(new Vector3(0f, 70f, 9.3f), Vector3.forward, 0);
        yield return Seconds(0.25f);
        wish = Vector3.forward;
        yield return Until(ParkourController.State.WallSlide, 1.5f);
        wish = Vector3.back;
        input.SprintHeld = true;
        Camera view = cam.GetComponentInChildren<Camera>();
        Transform head = animator.GetBoneTransform(HumanBodyBones.Head), foot = animator.GetBoneTransform(HumanBodyBones.RightFoot);
        float lowest = 1f, highest = 0f, clock = 0f, wall = 0f;
        for (float t = 0f; t < 2.5f; t += Time.deltaTime)
        {
            ApplyWish();
            yield return new WaitForEndOfFrame();
            clock += Time.unscaledDeltaTime;
            wall  += Time.deltaTime;
            if (t < 1f)
                continue;
            lowest  = Mathf.Min(lowest, view.WorldToViewportPoint(foot.position).y);
            highest = Mathf.Max(highest, view.WorldToViewportPoint(head.position).y);
        }
        Debug.Log($"PARKOUR quadro no deslize com Shift: pé em {lowest:F2}, cabeça em {highest:F2} (0 = embaixo, 1 = em cima); relógio real / jogo {clock / wall:F2}");
        Assert.AreEqual(ParkourController.State.WallSlide, parkour.Current);
        Assert.Greater(lowest, 0.05f, "o pé saiu por baixo");
        Assert.Less(highest, 0.95f, "a cabeça saiu por cima");
    }

    // Chute da parede: a raiz vira 180° de uma vez, mas nenhum osso salta no mundo
    [UnityTest]
    public IEnumerator WallKickHasNoPop()
    {
        Box(new Vector3(0f, 25f, 11f), new Vector3(40f, 50f, 2f));
        yield return Place(new Vector3(0f, 24f, 9.3f), Vector3.forward, 0);
        yield return Seconds(0.25f);
        wish = Vector3.forward;
        yield return Until(ParkourController.State.WallSlide, 1.5f);
        wish = Vector3.zero;
        LookTo(Quaternion.Euler(0f, 150f, 0f) * Vector3.forward);
        var bones = new[] { HumanBodyBones.Head, HumanBodyBones.LeftHand, HumanBodyBones.RightHand, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot, HumanBodyBones.Hips };
        var last  = new Vector3[bones.Length];
        float worst = 0f;
        string where = "";
        for (int f = 0; f < 90; f++)
        {
            if (f == 40)
                input.JumpPressed = true;
            ApplyWish();
            yield return new WaitForEndOfFrame();
            for (int i = 0; i < bones.Length; i++)
            {
                Vector3 p = animator.GetBoneTransform(bones[i]).position;
                float jump = f > 0 ? Vector3.Distance(p, last[i]) : 0f;
                if (f >= 40 && f < 50 && jump > worst)
                {
                    worst = jump;
                    where = $"{bones[i]} no quadro {f - 40} do chute";
                }
                last[i] = p;
            }
        }
        Debug.Log($"PARKOUR chute: maior passo de um osso {worst:F2} m ({where})");
        Assert.Less(worst, 0.55f, "salto na pose: " + where);   // o corpo todo já anda 0,21 m por quadro
    }

    // ---- Inércia do corpo ----

    // Pousar, frear, bater e apanhar mexem o corpo de forma visível, e ele assenta sem ficar tremendo
    [UnityTest]
    public IEnumerator BodyReactsAndSettles()
    {
        var body = combat.GetComponent<BodyFollowThrough>();
        var hit  = new DamageInfo { direction = Vector3.back, amount = 1f, source = combat.gameObject };
        float peak = 0f;
        IEnumerator Watch(float seconds, bool arm)
        {
            peak = 0f;
            for (float t = 0f; t < seconds; t += Time.deltaTime)
            {
                yield return Step();
                peak = Mathf.Max(peak, (arm ? body.ArmAngle : body.TorsoAngle).magnitude);
            }
        }
        // Correndo em linha reta não há o que balançar
        wish = Vector3.forward;
        input.SprintHeld = true;
        yield return Seconds(2.5f);
        yield return Watch(1f, true);
        float steady = peak;
        wish = Vector3.zero;
        input.SprintHeld = false;
        yield return Watch(0.8f, true);
        float brake = peak;
        yield return Seconds(1.5f);
        yield return Watch(0.5f, true);
        float rest = peak;
        yield return Place(new Vector3(0f, 3f, 0f), Vector3.forward, 0);
        yield return Seconds(0.1f);     // o chão de antes ainda vale por um instante depois de mudar de lugar
        while (!movement.IsGrounded)
            yield return Step();
        yield return Watch(0.5f, false);
        float land = peak;
        yield return Seconds(1.5f);
        body.Kick(hit.direction, body.hitKick);
        yield return Watch(0.4f, false);
        float hurt = peak;
        yield return Seconds(1.5f);
        body.Kick(hit.direction, body.recoilKick);
        yield return Watch(0.4f, false);
        float recoil = peak;
        yield return Seconds(1.2f);
        yield return Watch(0.4f, false);
        Debug.Log($"PARKOUR corpo (graus): correndo {steady:F1}, freada {brake:F1}, parado {rest:F1}, pouso {land:F1}, golpe levado {hurt:F1}, golpe dado {recoil:F1}, assentado {peak:F2}");
        Assert.Less(steady, 2f, "balança correndo em linha reta");
        Assert.Greater(brake, 4f, "a freada não aparece");
        Assert.Less(rest, 0.5f, "parado e ainda balançando");
        Assert.That(land, Is.InRange(5f, 26f), "pouso");
        Assert.That(hurt, Is.InRange(6f, 20f), "golpe levado");
        Assert.That(recoil, Is.InRange(2.5f, 10f), "golpe dado");
        Assert.Less(peak, 0.5f, "não assentou");
    }

    // ---- Obstáculos, escorregada e pulo carregado ----

    // Cada obstáculo pede um salto: baixo passa sentado, com corrida é uma mão, disparando é mergulho com as duas
    [UnityTest]
    public IEnumerator VaultFitsTheObstacle([Values("P-VaultSlide", "P-Vault", "P-VaultKong")] string clip)
    {
        float height = clip == "P-VaultSlide" ? 0.8f : 1.2f;
        Box(new Vector3(0f, height * 0.5f, 30f), new Vector3(8f, height, 0.5f));
        yield return Place(new Vector3(0f, 0f, 18f), Vector3.forward);
        wish = Vector3.forward;
        input.SprintHeld = clip == "P-VaultKong";
        while (!input.SprintHeld && Local.z < 28.4f)
            yield return Step();
        input.JumpPressed = !input.SprintHeld;
        yield return Until(ParkourController.State.Vault, 2f);
        yield return Step();
        Assert.IsTrue(Playing(clip) || clip == "P-Vault" && Playing("P-VaultMirror"), "salto errado para o obstáculo");
        // Na passagem, a mão de apoio chega perto do tampo e nada do corpo afunda nele
        Transform left = animator.GetBoneTransform(HumanBodyBones.LeftHand), right = animator.GetBoneTransform(HumanBodyBones.RightHand), hips = animator.GetBoneTransform(HumanBodyBones.Hips);
        float touch = float.MaxValue, sunk = 0f;
        while (parkour.Current == ParkourController.State.Vault)
        {
            ApplyWish();
            yield return new WaitForEndOfFrame();
            foreach (Transform bone in new[] { left, right, hips })
            {
                Vector3 at = bone.position - Origin;
                if (Mathf.Abs(at.z - 30f) > 0.3f)
                    continue;
                sunk = Mathf.Max(sunk, height - at.y);
                if (bone != hips)
                    touch = Mathf.Min(touch, at.y - height);
            }
        }
        Debug.Log($"PARKOUR {clip}: mão a {touch * 100f:F0} cm do tampo, afundou {sunk * 100f:F0} cm");
        Assert.Less(touch, 0.25f, "a mão passou longe do obstáculo");
        Assert.Less(sunk, 0.06f, "atravessou o obstáculo");
        yield return Seconds(0.3f);
        AssertPlayable();
    }

    // Agachar um instante antes de tocar o chão vale para a chegada: sai do salto escorregando
    [UnityTest]
    public IEnumerator CrouchBeforeLandingSlidesOnArrival()
    {
        yield return RunAndJump(Vector3.forward);
        while (movement.VerticalVelocity > -6f)
            yield return Step();
        input.CrouchPressed = input.CrouchHeld = true;
        yield return Until(ParkourController.State.GroundSlide, 0.3f);
        input.CrouchHeld = false;
        yield return Seconds(1.2f);
        AssertPlayable();
    }

    // Túnel baixo sem saída: a escorregada acaba lá dentro, ele segue agachado, dá meia-volta e só levanta do lado de fora
    [UnityTest]
    public IEnumerator SlidingIntoADeadEndCrawlsBackOut()
    {
        float height = movement.GetComponent<CharacterController>().height, roof = height * 0.68f;
        Box(new Vector3(0f, roof + 0.5f, 14f), new Vector3(8f, 1f, 7f));
        Box(new Vector3(0f, 1.5f, 18f), new Vector3(8f, 3f, 1f));
        wish = Vector3.forward;
        input.SprintHeld = true;
        while (Local.z < 7.5f)
            yield return Step();
        input.CrouchPressed = input.CrouchHeld = true;
        yield return Until(ParkourController.State.GroundSlide, 0.3f);
        yield return Until(ParkourController.State.Crawl, 3f);
        input.CrouchHeld = input.SprintHeld = false;
        yield return Seconds(1f);
        Assert.AreEqual(ParkourController.State.Crawl, parkour.Current, "levantou debaixo do teto");
        Assert.IsTrue(Playing("P-CrawlIdle"), "anda contra a parede");
        wish = Vector3.back;
        yield return Seconds(0.6f);
        Assert.IsTrue(Playing("P-Crawl"), "não anda agachado");
        float worst = 0f;
        for (float t = 0f; t < 4f && parkour.Current == ParkourController.State.Crawl; t += Time.deltaTime)
        {
            yield return Step();
            yield return new WaitForEndOfFrame();
            if (Local.z > 10.8f && Local.z < 17f)
                worst = Mathf.Max(worst, animator.GetBoneTransform(HumanBodyBones.Head).position.y + 0.12f - Origin.y - roof);
        }
        Debug.Log($"PARKOUR túnel: teto a {roof:F2} m, cabeça passou {worst * 100f:F0} cm, saiu em z {Local.z:F1}");
        Assert.AreEqual(ParkourController.State.None, parkour.Current, "não saiu do túnel");
        Assert.Less(Local.z, 10.8f, "levantou dentro do túnel");
        Assert.Less(worst, 0.05f, "a cabeça atravessa o teto");
        yield return Seconds(0.5f);
        wish = Vector3.zero;
        yield return Seconds(0.5f);
        AssertPlayable();
    }

    // C segurado no ar, muito antes do chão: chega escorregando, disparando ou só correndo, de um pulo ou de uma queda alta
    [UnityTest]
    public IEnumerator HoldingCrouchInTheAirSlidesOnLanding([Values(true, false)] bool sprint, [Values(0f, 7f)] float height)
    {
        if (height > 0f)
        {
            Box(new Vector3(0f, height * 0.5f, 0f), new Vector3(6f, height, 16f));
            yield return Place(new Vector3(0f, height, 0f), Vector3.forward);
        }
        bool rolled = false;
        parkour.Rolled += () => rolled = true;
        wish = Vector3.forward;
        input.SprintHeld = sprint;
        while (Local.z < 6.5f)
            yield return Step();
        input.JumpPressed = true;
        yield return Seconds(0.15f);
        Assert.IsFalse(movement.IsGrounded);
        input.CrouchPressed = input.CrouchHeld = true;
        float air = 0f;
        for (; air < 3f && !movement.IsGrounded; air += Time.deltaTime)
            yield return Step();
        Assert.Greater(air, 0.35f, "o C foi apertado perto demais do chão para o teste valer");
        yield return Until(ParkourController.State.GroundSlide, 0.05f);
        Assert.IsFalse(rolled, "rolou em vez de escorregar");
        float start = Local.z;
        yield return Seconds(0.4f);
        Assert.AreEqual(ParkourController.State.GroundSlide, parkour.Current, "a escorregada acabou no começo");
        Assert.Greater(Local.z - start, 2.4f, "quase não deslizou");
        input.CrouchHeld = false;
        yield return Seconds(1.2f);
        AssertPlayable();
    }

    // Só a tecla ainda apertada conta, e só com o corpo em movimento
    [UnityTest]
    public IEnumerator LandingOnlySlidesHoldingCrouchAndMoving([Values(true, false)] bool moving)
    {
        wish = moving ? Vector3.forward : Vector3.zero;
        input.SprintHeld = moving;
        yield return Seconds(1f);
        input.JumpPressed = true;
        yield return Seconds(0.15f);
        input.CrouchPressed = input.CrouchHeld = true;
        yield return Seconds(0.1f);
        input.CrouchHeld = !moving;     // correndo, solta o C no ar; parado, segura até o chão
        for (float t = 0f; t < 2f; t += Time.deltaTime)
        {
            yield return Step();
            Assert.AreNotEqual(ParkourController.State.GroundSlide, parkour.Current);
        }
        input.CrouchHeld = false;
        yield return Seconds(0.6f);
        AssertPlayable();
    }

    // Espaço no meio do vault fica guardado e lança o corpo no fim, sem perder a corrida
    [UnityTest]
    public IEnumerator JumpOutOfAVaultKeepsTheSpeed()
    {
        Box(new Vector3(0f, 0.5f, 30f), new Vector3(8f, 1f, 0.6f));
        wish = Vector3.forward;
        input.SprintHeld = true;
        yield return Until(ParkourController.State.Vault, 5f);
        float entry = movement.PlanarVelocity.magnitude;
        yield return Step();
        input.JumpPressed = true;
        yield return Until(ParkourController.State.None, 1f);
        Assert.IsFalse(movement.IsGrounded, "o pulo guardado não saiu");
        Assert.Greater(movement.VerticalVelocity, 5f);
        Assert.Greater(movement.PlanarVelocity.magnitude, entry - 0.5f, "perdeu a corrida");
        yield return Seconds(2f);
        AssertPlayable();
    }

    // Pular no meio da escorregada é um salto longo: vai bem mais longe que o pulo parado no lugar
    [UnityTest]
    public IEnumerator SlideJumpIsALongJump()
    {
        wish = Vector3.forward;
        input.SprintHeld = true;
        yield return Seconds(1.2f);
        input.CrouchPressed = input.CrouchHeld = true;
        yield return Until(ParkourController.State.GroundSlide, 0.2f);
        yield return Seconds(0.25f);
        input.JumpPressed = true;
        yield return Step();
        input.CrouchHeld = false;
        float start = Local.z;
        Assert.IsFalse(movement.IsGrounded);
        Assert.Greater(movement.PlanarVelocity.magnitude, 12f, "saiu devagar");
        while (!movement.IsGrounded)
            yield return Step();
        Debug.Log($"PARKOUR salto longo: {Local.z - start:F1} m");
        Assert.Greater(Local.z - start, 8f);
        yield return Seconds(1f);
        AssertPlayable();
    }

    // Ladeira abaixo a escorregada acelera e continua enquanto o botão estiver apertado
    [UnityTest]
    public IEnumerator SlidingDownhillGainsSpeed()
    {
        GameObject ramp = GameObject.CreatePrimitive(PrimitiveType.Cube);
        ramp.transform.position   = Origin + new Vector3(0f, 12f, 40f);
        ramp.transform.rotation   = Quaternion.Euler(20f, 0f, 0f);
        ramp.transform.localScale = new Vector3(20f, 1f, 80f);
        Physics.SyncTransforms();
        yield return Place(new Vector3(0f, 22f, 14f), Vector3.forward, 60);
        wish = Vector3.forward;
        input.SprintHeld = true;
        yield return Seconds(0.9f);
        input.CrouchPressed = input.CrouchHeld = true;
        yield return Until(ParkourController.State.GroundSlide, 0.3f);
        yield return Seconds(0.3f);
        yield return Seconds(1.2f);
        Assert.AreEqual(ParkourController.State.GroundSlide, parkour.Current, "a escorregada acabou na descida");
        // No plano, depois desse tempo ela já teria caído para menos que a corrida
        Assert.Greater(movement.PlanarVelocity.magnitude, movement.sprintTopSpeed + 1f, "não ganhou velocidade");
    }

    [UnityTest]
    public IEnumerator SprintVaultsWithoutLosingSpeed([Values(0.8f, 1.35f)] float height)
    {
        Box(new Vector3(0f, height * 0.5f, 30f), new Vector3(8f, height, 0.6f));
        wish = Vector3.forward;
        input.SprintHeld = true;
        yield return Until(ParkourController.State.Vault, 5f);
        float entry = movement.PlanarVelocity.magnitude;
        yield return Until(ParkourController.State.None, 1.2f);
        yield return Seconds(0.15f);
        Assert.IsTrue(movement.IsGrounded, "não chegou ao chão do outro lado");
        Assert.Greater(Local.z, 30.6f, "não passou o obstáculo");
        Assert.Greater(movement.PlanarVelocity.magnitude, entry * 0.8f, "perdeu a velocidade");
        AssertPlayable();
    }

    [UnityTest]
    public IEnumerator JumpAtBlockMantles()
    {
        Box(new Vector3(0f, 0.95f, 8f), new Vector3(8f, 1.9f, 6f));     // face em z = 5
        yield return Place(new Vector3(0f, 0f, 4f), Vector3.forward);
        wish = Vector3.forward;
        input.JumpPressed = true;
        yield return Step();
        Assert.AreEqual(ParkourController.State.Mantle, parkour.Current);
        yield return Until(ParkourController.State.None, 1f);
        yield return Seconds(0.2f);
        Assert.AreEqual(1.9f, Height, 0.12f);
        AssertPlayable();
    }

    [UnityTest]
    public IEnumerator SlidePassesUnderBeamAndStandsUpAfter()
    {
        Box(new Vector3(0f, 2.75f, 30f), new Vector3(8f, 2.5f, 1.5f));  // vão de 1,5 m
        wish = Vector3.forward;
        input.SprintHeld = true;
        while (Local.z < 25f)
            yield return Step();
        input.CrouchPressed = input.CrouchHeld = true;
        yield return Step();
        Assert.AreEqual(ParkourController.State.GroundSlide, parkour.Current);
        Assert.IsTrue(movement.IsGrounded, "escorregando no chão, mas o jogo o considera no ar");
        yield return Seconds(0.5f);
        input.CrouchHeld = false;
        yield return Until(ParkourController.State.None, 3f);
        Assert.Greater(Local.z, 31f, "não passou por baixo");
        Assert.AreEqual(2.4f, movement.GetComponent<CharacterController>().height, 0.01f, "continuou agachado");
        AssertPlayable();
    }

    [UnityTest]
    public IEnumerator ChargedJumpGrowsWithTheCharge()
    {
        var tops = new List<float>();
        foreach (float hold in new[] { 0.2f, 0.5f, 1f })
        {
            input.CrouchPressed = input.CrouchHeld = true;
            yield return Seconds(hold);
            Assert.AreEqual(ParkourController.State.Charging, parkour.Current);
            Assert.IsTrue(movement.IsGrounded, "carregando no chão, mas o jogo o considera no ar");
            input.CrouchHeld = false;
            float top = 0f;
            for (float t = 0f; t < 3f; t += Time.deltaTime)
            {
                yield return Step();
                top = Mathf.Max(top, Height);
            }
            tops.Add(top);
            AssertPlayable();
        }
        Debug.Log($"PARKOUR pulo carregado: {string.Join(" / ", tops.ConvertAll(t => t.ToString("F1")))} m");
        Assert.Less(tops[0] + 0.8f, tops[1]);
        Assert.Less(tops[1] + 0.8f, tops[2]);
        Assert.That(tops[2], Is.InRange(5f, 6.2f));
    }

    [UnityTest]
    public IEnumerator HardLandingRollsWhenMoving([Values(true, false)] bool moving)
    {
        yield return Place(new Vector3(0f, 6f, 0f), Vector3.forward, 0);
        wish = moving ? Vector3.forward : Vector3.zero;
        yield return Until(moving ? ParkourController.State.LandRoll : ParkourController.State.HeroLand, 2f);
        yield return Seconds(0.1f);
        Assert.IsTrue(movement.IsGrounded, "pousou, mas o jogo ainda o considera no ar");
        yield return Until(ParkourController.State.None, 1.5f);
        AssertPlayable();
    }

    // ---- Convivência com o resto do jogo ----

    // Dano, retrocesso e teleporte no meio de qualquer movimento devolvem o personagem inteiro
    [UnityTest]
    public IEnumerator InterruptionsLeaveNothingBehind([Values("dano", "teleporte", "golpe")] string what, [Values(false, true)] bool climbing)
    {
        Box(new Vector3(0f, 15f, 11f), new Vector3(20f, 30f, 2f));
        if (climbing)
            Box(new Vector3(0f, 10.4f, 9.825f), new Vector3(3f, 0.2f, 0.35f));
        foreach (bool wall in new[] { true, false })
        {
            if (wall)
            {
                yield return Place(new Vector3(0f, 8f, 9.3f), Vector3.forward, 0);
                wish = Vector3.forward;
                yield return Until(climbing ? ParkourController.State.LedgeHang : ParkourController.State.WallSlide, 1.5f);
            }
            else
            {
                wish = Vector3.back;
                input.SprintHeld = true;
                yield return Seconds(1f);
                input.CrouchPressed = input.CrouchHeld = true;
                yield return Until(ParkourController.State.GroundSlide, 0.5f);
            }
            if (what == "dano")
                health.TakeDamage(new DamageInfo { amount = 5f, direction = Vector3.back, point = movement.transform.position });
            else if (what == "golpe")
                combat.RequestAttack();
            else
                movement.Teleport(Origin + new Vector3(20f, 0.1f, 0f), Quaternion.identity);
            yield return Step();
            yield return Step();
            Assert.AreEqual(ParkourController.State.None, parkour.Current, $"{what} não interrompeu");
            wish = Vector3.zero;
            input.SprintHeld = input.CrouchHeld = false;
            yield return Seconds(2.5f);
            if (wall && climbing && what == "golpe" && parkour.Current == ParkourController.State.LedgeHang)
            {
                // Depois do golpe o apoio ainda estava à mão: ele o agarra de novo, e C solta
                input.CrouchPressed = true;
                yield return Seconds(2f);
            }
            // O chute no ar segura a queda: o pouso pode começar depois do prazo
            float landing = 0f;
            for (; landing < 1f && parkour.Current == ParkourController.State.HeroLand; landing += Time.deltaTime)
                yield return Step();
            Debug.Log($"PARKOUR {what} parede {wall}: pouso ainda durou {landing:F2} s");
            AssertPlayable();
        }
    }

    [UnityTest]
    public IEnumerator RewindFromLedgeWorks()
    {
        Box(new Vector3(0f, 2.75f, 15f), new Vector3(8f, 5.5f, 10f));
        var rewind = combat.GetComponent<TimeRewind>();
        rewind.AddCharge(100f);
        yield return RunAndJump(Vector3.forward, 7f);
        yield return Until(ParkourController.State.LedgeHang, 1.5f);
        wish = Vector3.zero;
        yield return Seconds(0.5f);
        input.RewindHeld = true;
        yield return Seconds(1.2f);
        input.RewindHeld = false;
        for (int i = 0; i < 300 && rewind.IsRewinding; i++)
            yield return Step();
        yield return Seconds(1.5f);
        Assert.AreEqual(ParkourController.State.None, parkour.Current);
        AssertPlayable();
    }

    // A arma vai para as costas quando as mãos seguram a beirada, e volta
    [UnityTest]
    public IEnumerator WeaponIsSheathedWhileHanging()
    {
        foreach (WeaponPickup pickup in Object.FindObjectsByType<WeaponPickup>(FindObjectsSortMode.None))
            if (pickup.name == "Sword")
                pickup.Equip(combat);
        Box(new Vector3(0f, 2.75f, 15f), new Vector3(8f, 5.5f, 10f));
        yield return RunAndJump(Vector3.forward, 7f);
        yield return Until(ParkourController.State.LedgeHang, 1.5f);
        wish = Vector3.zero;
        yield return Seconds(0.5f);
        yield return new WaitForEndOfFrame();
        Assert.Greater(GripToHand(), 0.5f, "continuou com a espada na mão");
        input.CrouchPressed = true;
        yield return Seconds(1.5f);
        yield return new WaitForEndOfFrame();
        Assert.Less(GripToHand(), 0.2f, "a espada não voltou para a mão");
    }

    private float GripToHand()
    {
        MeleeWeapon held = combat.Weapon;
        return Vector3.Distance(held.transform.TransformPoint(held.mainHandGrip), animator.GetBoneTransform(HumanBodyBones.RightMiddleProximal).position);
    }

    // Nenhum osso salta ao trocar de movimento: corrida, parede, salto, beirada e subida
    [UnityTest]
    public IEnumerator PoseStaysContinuousThroughAChain()
    {
        Box(new Vector3(1.6f, 4f, 16f), new Vector3(1f, 8f, 26f));
        Box(new Vector3(-4f, 2.9f, 42f), new Vector3(16f, 5.8f, 12f));
        var bones = new[] { HumanBodyBones.Head, HumanBodyBones.LeftHand, HumanBodyBones.RightHand, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot, HumanBodyBones.Hips };
        var last  = new Vector3[bones.Length];
        float worst = 0f;
        string where = "";
        var seen = new HashSet<ParkourController.State>();
        input.SprintHeld = true;
        for (int f = 0; f < 420; f++)
        {
            wish = Vector3.forward;
            if (f == 50 || (parkour.Current == ParkourController.State.WallRun && Local.z > 26f))
                input.JumpPressed = true;
            ApplyWish();
            yield return new WaitForEndOfFrame();
            seen.Add(parkour.Current);
            for (int i = 0; i < bones.Length; i++)
            {
                Vector3 p  = animator.GetBoneTransform(bones[i]).position - movement.transform.position;
                float jump = f > 5 ? Vector3.Distance(p, last[i]) : 0f;
                if (jump > worst)
                {
                    worst = jump;
                    where = $"{bones[i]} no frame {f}, {parkour.Current}";
                }
                last[i] = p;
            }
        }
        Debug.Log($"PARKOUR maior salto de um osso {worst:F2} m ({where}); passou por {string.Join(", ", seen)}");
        Assert.IsTrue(seen.Contains(ParkourController.State.WallRun), "não correu na parede");
        Assert.IsTrue(seen.Contains(ParkourController.State.LedgeClimb), "não subiu a beirada");
        Assert.Less(worst, 0.62f, "salto na pose: " + where);
    }

    // O percurso de treino é alcançável pelo marco, e dá para voltar
    [UnityTest]
    public IEnumerator TravelPadsGoToTheCourseAndBack()
    {
        foreach (string pad in new[] { "Marco do percurso", "Marco de volta" })
        {
            TravelPad travel = GameObject.Find(pad).GetComponent<TravelPad>();
            movement.Teleport(travel.transform.position + Vector3.up * 0.1f, Quaternion.identity);
            yield return Seconds(0.5f);
            input.InteractPressed = true;
            yield return Step();
            yield return Seconds(0.5f);
            Assert.Less(Vector3.Distance(movement.transform.position, travel.destination.position), 1f, pad + " não levou ao destino");
            AssertPlayable();
        }
    }

    // ---- Apoio ----

    private Vector3 Local => movement.transform.position - Origin;
    private float Height => Local.y;

    private bool Playing(string state)
    {
        return animator.GetCurrentAnimatorStateInfo(0).IsName(state) || animator.GetNextAnimatorStateInfo(0).IsName(state);
    }

    // smooth: parede lisa, sem as lajotas do mapa
    private static void Box(Vector3 center, Vector3 size, bool smooth = false)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.transform.position   = Origin + center;
        go.transform.localScale = size;
        if (!smooth)
            go.GetComponent<Renderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/PrototypeMap/Map_Walls.mat");
        Physics.SyncTransforms();
    }

    private static void Bar(Vector3 center)
    {
        var bar = new GameObject("Barra de teste");
        bar.transform.position = Origin + center;
        bar.AddComponent<SwingBar>().length = 3f;
    }

    private IEnumerator Place(Vector3 position, Vector3 facing, int settle = 30)
    {
        wish = Vector3.zero;
        input.SprintHeld = input.CrouchHeld = false;
        movement.Teleport(Origin + position + Vector3.up * 0.05f, Quaternion.LookRotation(facing));
        for (int i = 0; i < settle; i++)
            yield return Step();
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

    private IEnumerator Seconds(float seconds)
    {
        for (float t = 0f; t < seconds; t += Time.deltaTime)
            yield return Step();
    }

    private IEnumerator Until(ParkourController.State state, float limit)
    {
        for (float t = 0f; t < limit && parkour.Current != state; t += Time.deltaTime)
            yield return Step();
        Assert.AreEqual(state, parkour.Current, $"não chegou a {state} em {limit:F1} s (posição {Local}, velocidade {movement.PlanarVelocity.magnitude:F1})");
    }

    private IEnumerator RunAndJump(Vector3 direction, float jumpAt = 5f)
    {
        wish = direction;
        input.SprintHeld = true;
        for (int i = 0; i < 300 && Vector3.Dot(Local, direction) < jumpAt; i++)
            yield return Step();
        input.JumpPressed = true;
        yield return Step();
        Assert.IsFalse(movement.IsGrounded, "não pulou");
    }

    private void AssertPlayable()
    {
        Assert.AreEqual(ParkourController.State.None, parkour.Current);
        Assert.IsFalse(movement.ExternallyDriven, "o parkour não devolveu o controle");
        Assert.IsTrue(movement.GetComponent<CharacterController>().enabled, "colisão desligada");
        Assert.IsFalse(combat.IsBusy, "combate preso");
        Assert.AreEqual(1f, Time.timeScale, 0.001f);
    }
}
