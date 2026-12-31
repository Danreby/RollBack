using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

// O circuito de parkour da cena, percorrido por um jogador simulado: cada trecho sozinho, a partir do ponto de
// controle dele, e o trajeto inteiro com cronômetro, parciais e recorde.
public class CoursePlayTests
{
    private const string ScenePath = "Assets/Scenes/prototype.unity";

    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

    private ParkourCourse course;
    private PlayerCombat combat;
    private ThirdPersonController movement;
    private PlayerInputReader input;
    private ParkourController parkour;
    private ThirdPersonCamera view;
    private Transform frame;    // trecho atual: posições e direções abaixo são no eixo dele
    private Vector3 wish;
    private float clock, nextTrace;
    private ParkourController.State traced;
    private readonly List<string> trace = new List<string>();

    private SwingPoint Bar => (SwingPoint)typeof(ParkourController).GetField("bar", Private).GetValue(parkour);
    private bool Holding => parkour.Current == ParkourController.State.BarSwing || parkour.Current == ParkourController.State.LedgeHang;
    private Vector3 Local => frame.InverseTransformPoint(movement.transform.position);

    [UnitySetUp]
    public IEnumerator EnterScene()
    {
        EditorSceneManager.OpenScene(ScenePath);
        yield return new EnterPlayMode();
        Time.captureDeltaTime = 1f / 60f;
        course = Object.FindFirstObjectByType<ParkourCourse>();
        course.saveRecord = false;
        yield return null;
        combat   = Object.FindFirstObjectByType<PlayerCombat>();
        movement = combat.GetComponent<ThirdPersonController>();
        input    = combat.GetComponent<PlayerInputReader>();
        parkour  = combat.GetComponent<ParkourController>();
        view     = Object.FindFirstObjectByType<ThirdPersonCamera>();
        input.readHardware = false;
        foreach (SparringAI ai in Object.FindObjectsByType<SparringAI>(FindObjectsSortMode.None))
            ai.enabled = false;
    }

    [UnityTearDown]
    public IEnumerator LeaveScene()
    {
        Time.captureDeltaTime = 0f;
        TestSteps.Forget();
        yield return new ExitPlayMode();
    }

    [UnityTest]
    public IEnumerator EachSectionCanBeCompleted([Values(0, 1, 2, 3, 4, 5, 6, 7, 8)] int index)
    {
        yield return StandAt(index);
        clock = 0f;
        yield return Section(index);
        yield return Arrive(index + 1);
        Debug.Log($"PARKOUR circuito trecho {index + 1}: {clock:F1} s");
        Assert.AreEqual(ParkourController.State.None, parkour.Current);
        Assert.IsFalse(movement.ExternallyDriven, "o parkour não devolveu o controle");
    }

    [UnityTest]
    public IEnumerator WholeCourseIsTimedAndKeepsTheRecord()
    {
        var reached = new List<int>();
        course.Reached += (i, difference) => reached.Add(i);
        yield return StandAt(0);
        Assert.AreEqual(ParkourCourse.Phase.Ready, course.State);
        Assert.AreEqual(0f, course.Elapsed);
        clock = 0f;
        for (int i = 0; i < course.Sections; i++)
        {
            Enter(i);
            yield return Section(i);
            yield return Arrive(i + 1);
            Assert.AreEqual(i + 1, course.Current, "ponto de controle não marcou\n" + Trace());
        }
        Debug.Log($"PARKOUR circuito inteiro: {course.Elapsed:F1} s, {course.Falls} quedas");
        CollectionAssert.AreEqual(new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 }, reached);
        Assert.AreEqual(ParkourCourse.Phase.Finished, course.State);
        Assert.AreEqual(0, course.Falls);
        Assert.IsTrue(course.IsNewRecord);
        Assert.AreEqual(course.Elapsed, course.Record);
        float record = course.Record;
        yield return Seconds(0.5f);
        Assert.AreEqual(record, course.Elapsed, "o tempo não parou na chegada");
    }

    // Cair volta ao último ponto de controle sem perder a tentativa; voltar à largada recomeça
    [UnityTest]
    public IEnumerator FallingReturnsToTheLastCheckpoint()
    {
        yield return StandAt(0);
        yield return Section(0);
        yield return Arrive(1);
        Assert.AreEqual(1, course.Current);
        float charge = movement.GetComponent<TimeRewind>().Charge, time = course.Elapsed;
        Assert.Greater(charge, 50f, "o ponto de controle não devolveu retrocesso");
        Enter(1);
        Wish(1f, 0f);       // para fora, pelo lado
        for (float t = 0f; t < 6f && course.Falls == 0; t += Time.deltaTime)
            yield return Step();
        wish = Vector3.zero;
        yield return Seconds(0.5f);
        Assert.AreEqual(1, course.Falls);
        Assert.AreEqual(ParkourCourse.Phase.Running, course.State);
        Assert.AreEqual(1, course.Current);
        Assert.Greater(course.Elapsed, time, "a queda parou o tempo");
        Assert.Less(Local.magnitude, 0.3f, "não voltou ao ponto de controle");
        Assert.Less(Mathf.Abs(Mathf.DeltaAngle(view.Yaw, frame.eulerAngles.y)), 5f, "a câmera não voltou virada para o trecho");

        yield return StandAt(0);
        Assert.AreEqual(ParkourCourse.Phase.Ready, course.State);
        Assert.AreEqual(0f, course.Elapsed);
        Assert.AreEqual(0, course.Falls);
    }

    // Os marcos levam ao circuito e trazem de volta; longe dele não há cronômetro nem volta ao ponto
    [UnityTest]
    public IEnumerator PadsGoToTheCourseAndBack()
    {
        frame = course.checkpoints[0].point;
        Assert.AreEqual(ParkourCourse.Phase.Away, course.State);
        yield return UsePad(GameObject.Find("Marco do circuito").GetComponent<TravelPad>());
        Assert.AreEqual(ParkourCourse.Phase.Ready, course.State);
        Assert.Less(Local.magnitude, 4f);
        Vector3 start = frame.position;
        foreach (TravelPad pad in course.GetComponentsInChildren<TravelPad>())
        {
            yield return UsePad(pad);
            bool again = pad.name == "Marco da largada";
            Assert.AreEqual(again ? ParkourCourse.Phase.Ready : ParkourCourse.Phase.Away, course.State, pad.name);
            Assert.AreEqual(again, Vector3.Distance(movement.transform.position, start) < 5f, pad.name);
        }
    }

    private IEnumerator UsePad(TravelPad pad)
    {
        movement.Teleport(pad.transform.position + Vector3.up * 0.1f, Quaternion.identity);
        wish = Vector3.zero;
        yield return Seconds(0.6f);
        input.InteractPressed = true;
        yield return Seconds(0.6f);
        Assert.IsTrue(movement.IsGrounded, pad.name + " largou o jogador no ar");
    }

    // ---- Um trecho por vez ----

    private IEnumerator Section(int index)
    {
        input.SprintHeld = true;
        switch (index)
        {
            case 0: return Warmup();
            case 1: return Gaps();
            case 2: return WallToWall();
            case 3: return Chimney();
            case 4: return Mural();
            case 5: return Bars();
            case 6: return Vines();
            case 7: return Slope();
            default: return LastTower();
        }
    }

    private IEnumerator Warmup()
    {
        yield return RunTo(0f, 37.5f);
        yield return SlideTo(45f);
        yield return RunTo(0f, 52.8f);
        yield return Jump();
        yield return RunTo(0f, 65.4f);
        yield return Jump();
    }

    private IEnumerator Gaps()
    {
        yield return RunTo(0f, 4.6f);
        yield return Jump();
        yield return RunTo(1f, 17.5f);
        yield return Jump();
        yield return RunTo(2.4f, 25f);
        yield return RunTo(0f, 30.5f);
        yield return Jump();
        yield return RunTo(-2f, 37f);
        input.SprintHeld = false;
        yield return RunTo(-1.2f, 40.5f);
        yield return Jump();
        yield return Land(0f, 45.8f);
        yield return RunTo(0.6f, 46.6f);
        yield return Jump();
        yield return Land(1.8f, 51.6f);
        yield return RunTo(1f, 52.4f);
        yield return Jump();
        yield return Land(-1f, 57.4f);
        yield return RunTo(-0.6f, 58.2f);
        yield return Jump();
        yield return Land(0f, 63f);
        input.SprintHeld = true;
        yield return RunTo(0f, 72.6f);
        yield return Jump();
        yield return Seconds(0.45f);
        yield return Jump();
    }

    private IEnumerator WallToWall()
    {
        yield return RunTo(1.7f, 13.4f);
        yield return Jump();
        Wish(0f, 1f);
        yield return Until(ParkourController.State.WallRun, 0.8f);
        yield return RunTo(null, 26.5f);
        yield return Jump();
        Wish(-0.4f, 1f);
        yield return Until(ParkourController.State.WallRun, 1f);
        yield return RunTo(null, 43.5f);
        yield return Jump();
        Wish(0.4f, 1f);
        yield return Until(ParkourController.State.WallRun, 1f);
        Wish(0f, 1f);
        yield return RunTo(null, 61f);
        yield return Jump();
    }

    private IEnumerator Chimney()
    {
        input.SprintHeld = false;
        yield return RunTo(0f, 10.6f);
        Vector2 side = Vector2.up;
        Wish(0f, 1f);
        yield return Jump();
        for (float t = 0f; t < 16f && !(movement.IsGrounded && Local.y > 11.5f); t += Time.deltaTime)
        {
            if (movement.IsGrounded && Local.z > 10.5f)
            {
                side = Vector2.up;
                Look(0f, 1f);
                input.JumpPressed = true;
            }
            if (parkour.Current == ParkourController.State.WallSlide)
            {
                side = Vector3.Dot(movement.transform.forward, frame.forward) > 0f ? Vector2.down : Vector2.up;
                Look(side.x, side.y);
                Wish(side.x, side.y);
                input.JumpPressed = true;
            }
            yield return Step();
        }
        Assert.Greater(Local.y, 11.5f, "não saiu da chaminé\n" + Trace());
        Look(0f, 1f);
    }

    private IEnumerator Mural()
    {
        input.SprintHeld = false;
        yield return RunTo(0f, 7f);
        Wish(0f, 1f);
        yield return Jump();
        yield return Hold(() => Local.y > 2.2f && parkour.Current == ParkourController.State.LedgeHang, 0f, 1f, 5f, "segundo apoio");
        yield return Hold(() => Local.z > 9.6f && parkour.Current == ParkourController.State.LedgeHang, 1f, 0f, 14f, "a quina");
        Look(-1f, 0f);
        yield return Hold(() => Local.z > 11.2f, 0f, 1f, 5f, "o lado");
        yield return Hold(() => Local.y > 10f && movement.IsGrounded, -1f, 0f, 9f, "o topo");
    }

    private IEnumerator Bars()
    {
        yield return RunTo(0f, 4.7f);
        yield return Jump();
        yield return SwingPast(20f);
        yield return LandOrGrab();
        if (movement.IsGrounded)
        {
            yield return RunTo(0f, 47.6f);
            yield return Jump();
        }
        yield return SwingPast(59f);
    }

    private IEnumerator Vines()
    {
        yield return RunTo(0f, 4.7f);
        yield return Jump();
        yield return Swing(1);
        yield return Until(ParkourController.State.BarSwing, 1.5f);
        Look(1f, 0f);
        yield return Pump(2.5f, 1f, 0f);
        yield return Swing(3, 1f, 0f);
    }

    private IEnumerator Slope()
    {
        yield return RunTo(0f, 6f);
        yield return SlideTo(34.2f);
        yield return Jump();
        yield return SlideTo(68f);
        yield return RunTo(0f, 82f);
        yield return SlideTo(89f);
        yield return RunTo(0f, 94.5f);
        yield return Jump();
    }

    private IEnumerator LastTower()
    {
        input.SprintHeld = false;
        yield return RunTo(0f, 7f);
        wish = Vector3.zero;
        yield return Seconds(0.6f);
        input.CrouchPressed = input.CrouchHeld = true;
        yield return Seconds(1f);
        Wish(0f, 1f);
        yield return Step();
        input.CrouchHeld = false;
        yield return Seconds(0.3f);
        yield return Land();
        input.SprintHeld = true;
        yield return RunTo(1.7f, 19.5f);
        yield return Jump();
        Wish(0f, 1f);
        yield return Until(ParkourController.State.WallRun, 0.8f);
        yield return RunTo(null, 32f);
        yield return Jump();
        Wish(-0.4f, 1f);
        yield return Until(ParkourController.State.WallRun, 1f);
        Wish(0f, 1f);
        yield return RunTo(null, 49.5f);
        yield return Jump();
        yield return LandOrGrab();
        if (movement.IsGrounded)
        {
            yield return RunTo(0f, 83.6f);
            yield return Jump();
        }
        yield return SwingPast(97f);
        yield return LandOrGrab();
        input.SprintHeld = false;
        if (movement.IsGrounded)
        {
            yield return RunTo(-1.5f, 109f);
            yield return Jump();
        }
        yield return Hold(() => Local.y > 16f && movement.IsGrounded, 0f, 1f, 16f, "o topo da torre");
    }

    // ---- Movimentos ----

    private IEnumerator RunTo(float? x, float z)
    {
        for (float t = 0f; t < 12f && Local.z < z; t += Time.deltaTime)
        {
            if (x.HasValue)
                Wish(Mathf.Clamp((x.Value - Local.x) / Mathf.Max(1f, z - Local.z), -1f, 1f), 1f);
            yield return Step();
        }
        Assert.GreaterOrEqual(Local.z, z, "parou no caminho\n" + Trace());
    }

    private IEnumerator Jump()
    {
        input.JumpPressed = true;
        yield return Step();
    }

    private IEnumerator SlideTo(float z)
    {
        for (float t = 0f; t < 1f && movement.IsGrounded && movement.PlanarVelocity.magnitude < 9f; t += Time.deltaTime)
            yield return Step();
        input.CrouchPressed = input.CrouchHeld = true;
        yield return RunTo(0f, z);
        input.CrouchHeld = false;
    }

    private IEnumerator Land()
    {
        for (float t = 0f; t < 3f && !(movement.IsGrounded && parkour.Current == ParkourController.State.None); t += Time.deltaTime)
            yield return Step();
        Assert.IsTrue(movement.IsGrounded, "não pousou\n" + Trace());
    }

    // Mirando num ponto do chão
    private IEnumerator Land(float x, float z)
    {
        yield return Step();
        for (float t = 0f; t < 2f && !movement.IsGrounded; t += Time.deltaTime)
        {
            Vector3 away = new Vector3(x, 0f, z) - Local;
            away.y = 0f;
            wish   = frame.TransformDirection(Vector3.ClampMagnitude(away, 1f));
            yield return Step();
        }
        Assert.IsTrue(movement.IsGrounded, "não pousou\n" + Trace());
    }

    // Embalado, o voo passa por cima da plataforma e já pega a barra seguinte
    private IEnumerator LandOrGrab()
    {
        for (float t = 0f; t < 3f && !movement.IsGrounded && !Holding; t += Time.deltaTime)
            yield return Step();
        Assert.IsTrue(movement.IsGrounded || Holding, "não pousou\n" + Trace());
    }

    private IEnumerator Until(ParkourController.State state, float limit)
    {
        for (float t = 0f; t < limit && parkour.Current != state; t += Time.deltaTime)
            yield return Step();
        Assert.AreEqual(state, parkour.Current, Trace());
    }

    // Direcional apertado até chegar lá
    private IEnumerator Hold(System.Func<bool> done, float x, float z, float limit, string what)
    {
        Wish(x, z);
        for (float t = 0f; t < limit && !done(); t += Time.deltaTime)
            yield return Step();
        Assert.IsTrue(done(), $"não chegou: {what}\n{Trace()}");
    }

    // Balança e solta em cada barra ou cipó, embalando com W e S se precisar
    private IEnumerator Swing(int count, float x = 0f, float z = 1f)
    {
        for (int i = 0; i < count; i++)
        {
            yield return Until(ParkourController.State.BarSwing, 1.8f);
            Wish(x, z);
            for (float t = 0f; t < 9f && !(parkour.InBarWindow && parkour.BarAngle > 30f); t += Time.deltaTime)
            {
                float push = parkour.BarGoingForward ? 1f : -1f;
                Wish(x * push, z * push);
                yield return Step();
            }
            Assert.IsTrue(parkour.InBarWindow, "o balanço não chegou à hora de soltar\n" + Trace());
            Wish(x, z);
            yield return Jump();
            yield return Step();
        }
    }

    // De barra em barra até soltar da última, que está em z
    private IEnumerator SwingPast(float z)
    {
        for (bool last = false; !last;)
        {
            yield return Until(ParkourController.State.BarSwing, 1.8f);
            last = frame.InverseTransformPoint(Bar.transform.position).z > z;
            yield return Swing(1);
        }
    }

    private IEnumerator Pump(float seconds, float x, float z)
    {
        for (float t = 0f; t < seconds; t += Time.deltaTime)
        {
            float push = parkour.BarGoingForward ? 1f : -1f;
            Wish(x * push, z * push);
            yield return Step();
        }
    }

    // Segue até o ponto de controle e para nele
    private IEnumerator Arrive(int index)
    {
        Transform point = course.checkpoints[index].point;
        for (float t = 0f; t < 6f; t += Time.deltaTime)
        {
            if (parkour.Current == ParkourController.State.LedgeHang)
                input.JumpPressed = true;
            Vector3 away = point.position - movement.transform.position;
            bool on = Mathf.Abs(away.y) < 0.4f && movement.IsGrounded;
            away.y = 0f;
            if (on && away.magnitude < 1.5f)
                break;
            input.SprintHeld = false;
            // Passou do ponto embalado: virar no ar ou no rolamento o levaria rolando de volta para o vão
            bool past = Vector3.Dot(movement.PlanarVelocity, away) < 0f && (!movement.IsGrounded || parkour.Current == ParkourController.State.LandRoll);
            wish = past ? Vector3.zero : away.normalized;
            yield return Step();
        }
        Vector3 local = point.InverseTransformPoint(movement.transform.position);
        Assert.Less(new Vector2(local.x, local.z).magnitude, 2f, "não chegou ao ponto de controle\n" + Trace());
        Assert.AreEqual(0f, local.y, 0.4f, "não chegou ao ponto de controle\n" + Trace());
        wish = Vector3.zero;
        yield return Seconds(1f);
    }

    private void Enter(int index)
    {
        frame = course.checkpoints[index].point;
        trace.Clear();
        Look(0f, 1f);
    }

    private IEnumerator StandAt(int index)
    {
        Transform point = course.checkpoints[index].point;
        movement.Teleport(point.position + Vector3.up * 0.05f, point.rotation);
        wish = Vector3.zero;
        Enter(index);
        yield return Seconds(0.5f);
    }

    private void Wish(float x, float z) => wish = frame.TransformDirection(new Vector3(x, 0f, z).normalized);

    private void Look(float x, float z)
    {
        Vector3 direction = frame.TransformDirection(new Vector3(x, 0f, z));
        typeof(ThirdPersonCamera).GetField("yaw", Private)
            .SetValue(view, Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg);
    }

    private IEnumerator Step()
    {
        Vector3 local = Quaternion.Inverse(Quaternion.Euler(0f, view.transform.eulerAngles.y, 0f)) * wish;
        input.Move = Vector2.ClampMagnitude(new Vector2(local.x, local.z), 1f);
        yield return null;
        clock += Time.deltaTime;
        bool changed = parkour.Current != traced;
        traced = parkour.Current;
        if (!changed && clock < nextTrace && clock > nextTrace - 1f)
            yield break;
        nextTrace = clock + 0.12f;
        Vector3 p = Local;
        trace.Add($"{clock:F1}s ({p.x:F1} {p.y:F1} {p.z:F1}) {movement.PlanarVelocity.magnitude:F0}m/s {(movement.IsGrounded ? "chão" : "ar")} {parkour.Current}");
    }

    private IEnumerator Seconds(float seconds)
    {
        for (float t = 0f; t < seconds; t += Time.deltaTime)
            yield return Step();
    }

    // As últimas posições do trecho
    private string Trace() => string.Join("\n", trace.GetRange(Mathf.Max(0, trace.Count - 12), Mathf.Min(12, trace.Count)));
}
