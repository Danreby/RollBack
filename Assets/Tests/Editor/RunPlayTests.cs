using System.Collections;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

// Corrida na cena real, em Play Mode: saída, parada, arrancada, freada e meia-volta, e o que a câmera
// e o cachecol fazem com a velocidade. O chão de teste fica num lugar vazio, longe do mapa.
public class RunPlayTests
{
    private const string ScenePath = "Assets/Scenes/prototype.unity";
    private static readonly Vector3 Origin = new Vector3(0f, 80f, 800f);

    private PlayerCombat combat;
    private ThirdPersonController movement;
    private PlayerInputReader input;
    private RunMoves moves;
    private Animator animator;
    private ThirdPersonCamera view;
    private Camera lens;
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
        moves    = combat.GetComponent<RunMoves>();
        animator = combat.GetComponent<Animator>();
        view     = Object.FindFirstObjectByType<ThirdPersonCamera>();
        lens     = view.GetComponent<Camera>();
        input.readHardware = false;
        foreach (SparringAI ai in Object.FindObjectsByType<SparringAI>(FindObjectsSortMode.None))
            ai.enabled = false;
        Box(new Vector3(0f, -0.5f, 0f), new Vector3(400f, 1f, 400f));
        movement.Teleport(Origin + Vector3.up * 0.05f, Quaternion.identity);
        ThirdPersonCamera.RecenterBehindTarget();
        yield return Seconds(0.5f);
    }

    [UnityTearDown]
    public IEnumerator LeaveScene()
    {
        Time.captureDeltaTime = 0f;
        TestSteps.Forget();
        yield return new ExitPlayMode();
    }

    // ---- Movimentos ----

    [UnityTest]
    public IEnumerator RunStartsAndStopsWithTheBody()
    {
        wish = Vector3.forward;
        yield return Steps(3);
        Assert.AreEqual(RunMoves.Move.Start, moves.Current, "saiu sem a animação de começar");
        yield return Seconds(1.2f);
        Assert.AreEqual(RunMoves.Move.None, moves.Current, "não entregou para o ciclo da corrida");
        Assert.Greater(Speed, 6.5f);
        wish = Vector3.zero;
        yield return Steps(3);
        Assert.AreEqual(RunMoves.Move.Stop, moves.Current, "parou sem a animação de parar");
        yield return Seconds(1f);
        AssertFree();
        Assert.Less(Speed, 0.2f);
    }

    [UnityTest]
    public IEnumerator SprintLaunchesFromStandstill()
    {
        yield return Sprint(Vector3.forward, 0.05f);
        Assert.AreEqual(RunMoves.Move.Launch, moves.Current);
        yield return Seconds(1.2f);
        Assert.AreEqual(RunMoves.Move.None, moves.Current, "a arrancada não acabou");
        Assert.Greater(Speed, 12f, "a arrancada segurou a velocidade");
    }

    // Ladeira abaixo a disparada continua no chão: antes cada passo virava uma queda curta
    [UnityTest]
    public IEnumerator SprintStaysOnTheGroundDownhill([Values(10f, 20f, 32f)] float slope)
    {
        var ramp = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
        ramp.localScale = new Vector3(20f, 1f, 90f);
        ramp.SetPositionAndRotation(Origin + Vector3.up * 60f, Quaternion.Euler(slope, 0f, 0f));
        Physics.SyncTransforms();
        movement.Teleport(ramp.TransformPoint(new Vector3(0f, 0.5f, -0.42f)) + Vector3.up * 0.1f, Quaternion.identity);
        yield return Seconds(0.3f);
        yield return Sprint(Vector3.forward, 1f);
        int airborne = 0, frames = 0;
        for (; frames < 100; frames++)
        {
            yield return Steps(1);
            if (!movement.IsGrounded)
                airborne++;
        }
        Debug.Log($"LADEIRA {slope} graus: {airborne} de {frames} frames fora do chão, {Speed:F1} m/s");
        Assert.AreEqual(0, airborne, "perdeu o chão descendo");
        Assert.Greater(Speed, 11.5f, "a ladeira segurou a disparada");
    }

    [UnityTest]
    public IEnumerator ReleasingTheStickSkids()
    {
        yield return Sprint(Vector3.forward, 2f);
        float from = Local.z;
        wish = Vector3.zero;
        yield return Steps(3);
        Assert.AreEqual(RunMoves.Move.Skid, moves.Current);
        Assert.Greater(moves.SkidAmount, 0.5f, "derrapou sem poeira");
        yield return Seconds(1.2f);
        AssertFree();
        Assert.That(Local.z - from, Is.InRange(2f, 6f), "distância da freada");
    }

    [UnityTest]
    public IEnumerator SkidIsCancelledByMovingAgain()
    {
        yield return Sprint(Vector3.forward, 2f);
        wish = Vector3.zero;
        yield return Seconds(0.15f);
        wish = Vector3.forward;
        yield return Steps(3);
        Assert.AreNotEqual(RunMoves.Move.Skid, moves.Current, "a freada prendeu o jogador");
        yield return Seconds(0.8f);
        Assert.Greater(Speed, 11f);
    }

    [UnityTest]
    public IEnumerator TurningBackPivots([Values(-170f, 170f)] float angle)
    {
        yield return Sprint(Vector3.forward, 2f);
        Vector3 back = Quaternion.Euler(0f, angle, 0f) * Vector3.forward;
        wish = back;
        yield return Steps(3);
        Assert.AreEqual(RunMoves.Move.Pivot, moves.Current);
        yield return Seconds(0.15f);
        Assert.Less(Speed, 8f, "não freou para cravar o pé");
        yield return Seconds(0.75f);
        Assert.Greater(Vector3.Dot(movement.PlanarVelocity, back), 10f, "não explodiu para o outro lado");
        Assert.Less(Vector3.Angle(movement.transform.forward, back), 20f, "terminou virado para o lado errado");
        yield return Seconds(0.5f);
        AssertFree();
    }

    [UnityTest]
    public IEnumerator AttackAndJumpInterruptEveryMove([Values(true, false)] bool jump, [Values(true, false)] bool pivot)
    {
        yield return Sprint(Vector3.forward, 2f);
        wish = pivot ? Vector3.back : Vector3.zero;
        yield return Seconds(0.1f);
        Assert.IsTrue(moves.IsPlaying);
        if (jump) input.JumpPressed = true; else input.AttackPressed = true;
        yield return Steps(4);
        Assert.IsFalse(moves.IsPlaying, "o movimento de corrida não cedeu");
        if (jump) Assert.IsFalse(movement.IsGrounded, "não pulou");
        else Assert.IsTrue(movement.IsActionLocked, "não atacou");
        wish = Vector3.zero;
        input.SprintHeld = false;
        yield return Seconds(2.5f);
        AssertFree();
    }

    // ---- Câmera e cachecol ----

    [UnityTest]
    public IEnumerator SprintBringsTheCameraLowAndClose()
    {
        float fov = lens.fieldOfView, height = CameraOffset.y, distance = CameraOffset.magnitude;
        yield return Sprint(Vector3.forward, 2.5f);
        Assert.Greater(lens.fieldOfView, fov + 12f, "o campo de visão não abriu");
        Assert.Less(CameraOffset.y, height - 1f, "a câmera não desceu");
        Assert.Less(CameraOffset.magnitude, distance - 1.5f, "a câmera não chegou perto");
        input.SprintHeld = false;
        wish = Vector3.zero;
        yield return Seconds(3f);
        Assert.AreEqual(fov, lens.fieldOfView, 1.5f, "o campo de visão não voltou");
        Assert.AreEqual(distance, CameraOffset.magnitude, 0.6f, "a distância não voltou");
    }

    [UnityTest]
    public IEnumerator CameraSwingsBehindTheSprinter()
    {
        // Direção fixa no mundo, 60 graus fora da câmera: ela precisa alcançar sozinha
        Vector3 side = Quaternion.Euler(0f, 60f, 0f) * Vector3.forward;
        yield return Sprint(side, 3f);
        Assert.Less(Mathf.Abs(Mathf.DeltaAngle(view.Yaw, 60f)), 15f, "a câmera ficou de lado");
    }

    [UnityTest]
    public IEnumerator ThinPillarDoesNotSnapTheCamera()
    {
        yield return Sprint(Vector3.forward, 2.5f);
        Vector3 middle = (view.transform.position + movement.transform.position + Vector3.up * 1.5f) * 0.5f;
        Box(middle - Origin + Vector3.forward * 4f, new Vector3(0.5f, 6f, 0.5f), true);
        float last = CameraOffset.magnitude;
        for (int i = 0; i < 45; i++)
        {
            yield return Steps(1);
            Assert.Less(Mathf.Abs(CameraOffset.magnitude - last), 0.6f, $"a câmera pulou no quadro {i}");
            last = CameraOffset.magnitude;
        }
    }

    // Só some quem tapa o personagem; quem está lutando com ele, ou fora da linha, continua na imagem
    [UnityTest]
    public IEnumerator EnemyBlockingTheLensDisappears()
    {
        var clearance = view.GetComponent<CameraClearance>();
        Health enemy = Object.FindFirstObjectByType<TrainingDummy>().GetComponent<Health>();
        enemy.GetComponent<TrainingDummy>().enabled = false;
        if (enemy.TryGetComponent(out CharacterController body))
            body.enabled = false;
        Renderer skin = enemy.GetComponentInChildren<SkinnedMeshRenderer>();
        Vector3 back = CameraOffset;
        back.y = 0f;
        Vector3 player = movement.transform.position;
        foreach ((Vector3 place, bool blocks, string message) in new[]
        {
            (player + back * 0.7f, true, "o inimigo na frente da câmera continuou tapando o personagem"),
            (player + back.normalized * 1.2f, false, "sumiu um inimigo que está lutando com o personagem"),
            (player - back.normalized * 3f, false, "sumiu um inimigo atrás do personagem"),
            (player + back * 0.7f + view.transform.right * 2f, false, "sumiu um inimigo fora da linha"),
        })
        {
            enemy.transform.position = place;
            yield return Steps(3);
            Assert.AreEqual(blocks, clearance.IsHidden(enemy), message);
            Assert.AreEqual(blocks, skin.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly, message);
        }
    }

    [UnityTest]
    public IEnumerator SolidWallStillPushesTheCamera()
    {
        // Parede larga logo atrás do personagem: a câmera não pode ficar do outro lado
        Box(new Vector3(0f, 5f, -2.5f), new Vector3(30f, 10f, 1f));
        yield return Seconds(1f);
        Assert.Greater(view.transform.position.z - Origin.z, -2f, "a câmera ficou atrás da parede");
    }

    [UnityTest]
    public IEnumerator ScarfStreamsBehind()
    {
        Scarf scarf = combat.GetComponentInChildren<Scarf>();
        Assert.IsNotNull(scarf, "sem cachecol");
        yield return Sprint(Vector3.forward, 2f);
        Assert.Less(scarf.Stream.z, -0.6f, "o cachecol não ficou para trás");
        input.SprintHeld = false;
        wish = Vector3.zero;
        yield return Seconds(2.5f);
        Assert.Less(scarf.Stream.y, -0.5f, "o cachecol não caiu ao parar");
    }

    // ---- No ar ----

    // Distância do quadril ao pé mais alto: pequena com os joelhos recolhidos
    private float LegReach()
    {
        float hips = animator.GetBoneTransform(HumanBodyBones.Hips).position.y;
        return hips - Mathf.Max(animator.GetBoneTransform(HumanBodyBones.LeftFoot).position.y, animator.GetBoneTransform(HumanBodyBones.RightFoot).position.y);
    }

    [UnityTest]
    public IEnumerator JumpTucksAtTheTopAndReachesForTheGround()
    {
        input.JumpPressed = true;
        float top = float.MaxValue, landing = 0f;
        for (int i = 0; i < 90; i++)
        {
            yield return Steps(1);
            if (movement.IsGrounded && i > 10)
                break;
            if (i < 10)
                continue;
            top     = Mathf.Min(top, LegReach());
            landing = LegReach();
        }
        Assert.IsTrue(movement.IsGrounded, "não pousou");
        Assert.Greater(landing, top + 0.25f, "o corpo ficou parado numa pose só no ar");
    }

    [UnityTest]
    public IEnumerator RunningOffALedgeFalls([Values(false, true)] bool sprint)
    {
        Box(new Vector3(0f, 11.5f, 0f), new Vector3(6f, 1f, 6f));
        movement.Teleport(Origin + Vector3.up * 12.05f, Quaternion.identity);
        ThirdPersonCamera.RecenterBehindTarget();
        yield return Seconds(0.3f);
        input.SprintHeld = sprint;
        wish = Vector3.forward;
        for (int i = 0; i < 120 && movement.IsGrounded; i++)
            yield return Steps(1);
        Assert.IsFalse(movement.IsGrounded, "não saiu da beirada");
        yield return Seconds(0.45f);
        AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(0);
        Assert.IsTrue(state.IsName("JumpFall") || state.IsName("AirFall"), "continuou correndo no vazio");
        yield return Seconds(0.45f);
        Assert.IsFalse(movement.IsGrounded);
        Assert.IsTrue(animator.GetCurrentAnimatorStateInfo(0).IsName("AirFall"), "queda longa sem a animação dela");
    }

    // ---- Auxiliares ----

    private Vector3 Local => movement.transform.position - Origin;
    private float Speed => movement.PlanarVelocity.magnitude;
    private Vector3 CameraOffset => view.transform.position - movement.transform.position;

    private void AssertFree()
    {
        Assert.AreEqual(RunMoves.Move.None, moves.Current, "o movimento não terminou");
        Assert.IsTrue(movement.InFreeLocomotion, "o personagem ficou preso");
        Assert.IsTrue(animator.GetCurrentAnimatorStateInfo(0).IsName("Locomotion") || animator.IsInTransition(0), "o Animator não voltou para a locomoção");
    }

    private static void Box(Vector3 center, Vector3 size, bool trigger = false)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.transform.position   = Origin + center;
        go.transform.localScale = size;
        if (trigger) // só a câmera interessa: o personagem passa por dentro
            Physics.IgnoreCollision(go.GetComponent<Collider>(), Object.FindFirstObjectByType<PlayerCombat>().GetComponent<CharacterController>());
        Physics.SyncTransforms();
    }

    private IEnumerator Sprint(Vector3 direction, float seconds)
    {
        wish = direction;
        input.SprintHeld = true;
        yield return Seconds(seconds);
    }

    // O direcional é relativo à câmera: refeito a cada frame para manter a direção pedida no mundo
    private IEnumerator Steps(int count)
    {
        for (int i = 0; i < count; i++)
        {
            Vector3 local = Quaternion.Inverse(Quaternion.Euler(0f, view.transform.eulerAngles.y, 0f)) * wish;
            input.Move = Vector2.ClampMagnitude(new Vector2(local.x, local.z), 1f);
            yield return null;
        }
    }

    private IEnumerator Seconds(float seconds) => Steps(Mathf.RoundToInt(seconds * 60f));
}
