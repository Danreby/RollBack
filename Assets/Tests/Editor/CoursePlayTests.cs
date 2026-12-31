using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using L = LinhaDoCircuito;

// O circuito de parkour da cena, percorrido por um jogador simulado que corre pela linha de LinhaDoCircuito: cada viga com
// chegadas diferentes, cada trecho sozinho a partir do ponto de controle dele e o trajeto inteiro, com cronômetro e embalo.
// Os lugares são (x, y, s): metros para a direita da linha, acima do chão dela e andados desde a largada.
public class CoursePlayTests
{
    private const string ScenePath = "Assets/Scenes/prototype.unity";
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

    private ParkourCourse course;
    private PlayerCombat combat;
    private ThirdPersonController movement;
    private PlayerInputReader input;
    private ParkourController parkour;
    private Momentum momentum;
    private ThirdPersonCamera view;
    private Vector3 wish;
    private float clock, nextTrace, along, slowFor;
    private bool followLine = true, mayFall;
    private float[] beams;
    private ParkourController.State traced;
    private readonly List<string> trace = new List<string>();
    private readonly List<string> slow = new List<string>();
    private float flowSum, speedSum;
    private int frames, falls;

    private SwingPoint Bar => (SwingPoint)typeof(ParkourController).GetField("bar", Private).GetValue(parkour);
    private bool Holding => parkour.Current == ParkourController.State.BarSwing || parkour.Current == ParkourController.State.LedgeHang;
    private Vector3 Local => L.Local(movement.transform.position, along, 30f);
    private float Speed => movement.PlanarVelocity.magnitude;

    [UnitySetUp]
    public IEnumerator EnterScene()
    {
        EditorSceneManager.OpenScene(ScenePath);
        yield return new EnterPlayMode();
        Time.captureDeltaTime = 1f / 60f;
        course = Object.FindFirstObjectByType<ParkourCourse>();
        course.saveRecord = false;
        typeof(ParkourCourse).GetField("best", Private).SetValue(course, null);     // o recorde de quem joga não entra na conta
        yield return null;
        combat   = Object.FindFirstObjectByType<PlayerCombat>();
        movement = combat.GetComponent<ThirdPersonController>();
        input    = combat.GetComponent<PlayerInputReader>();
        parkour  = combat.GetComponent<ParkourController>();
        momentum = combat.GetComponent<Momentum>();
        view     = Object.FindFirstObjectByType<ThirdPersonCamera>();
        input.readHardware = false;
        foreach (SparringAI ai in Object.FindObjectsByType<SparringAI>(FindObjectsSortMode.None))
            ai.enabled = false;
        beams = Beams();
        course.Fell += () => falls++;
    }

    [UnityTearDown]
    public IEnumerator LeaveScene()
    {
        Time.captureDeltaTime = 0f;
        TestSteps.Forget();
        yield return new ExitPlayMode();
    }

    // Onde começa cada viga (ou outra peça), pela linha
    private float[] Beams() => Places("Viga", 0.5f);

    private float[] Places(string piece, float half)
    {
        var found = new List<float>();
        foreach (Transform t in course.GetComponentsInChildren<Transform>().Where(t => t.name == piece))
        {
            float best = 0f, near = float.MaxValue;
            for (float s = 0f; s < L.Comprimento; s += 0.5f)
            {
                float d = (L.Ponto(s) - t.position).sqrMagnitude;
                if (d < near) { near = d; best = s; }
            }
            found.Add(best - half);
        }
        found.Sort();
        return found.ToArray();
    }

    // Cada viga, vindo parado de 'run' metros antes, apertando C a 'press' metros dela. hold: segura até passar; senão é um toque
    [UnityTest]
    public IEnumerator EveryBeamCanBeSlidUnder([Values(28f, 14f)] float run, [Values(3f, 7f)] float press, [Values(true, false)] bool hold)
    {
        var bad = new List<string>();
        foreach (float beam in beams)
        {
            float from = beam - run;
            for (float s = from; s < beam - 9f; s += 0.5f)      // só depois do último vão ou degrau
                if (!Physics.Raycast(L.Ponto(s, 0f, 1.5f), Vector3.down, 2.5f) || Mathf.Abs(L.Ponto(s + 0.5f).y - L.Ponto(s).y) > 0.5f)
                    from = s + 2f;
            yield return StandAtLine(from);
            input.SprintHeld = true;
            var seen = new HashSet<ParkourController.State>();
            float arrive = 0f, slowest = 99f, t = 0f;
            bool pressed = false;
            for (; t < 7f && Local.z < beam + 5f; t += Time.deltaTime)
            {
                Follow(0f);
                float left = beam - Local.z;
                if (!pressed && left <= press)
                {
                    pressed = true;
                    arrive  = Speed;
                    input.CrouchPressed = true;
                }
                input.CrouchHeld = pressed && hold && left > -1.6f;
                yield return Step();
                if (pressed)
                {
                    seen.Add(parkour.Current);
                    slowest = Mathf.Min(slowest, Speed);
                }
            }
            bool ok = Local.z >= beam + 5f && !seen.Contains(ParkourController.State.Crawl) && !seen.Contains(ParkourController.State.Charging);
            string line = $"viga {beam:F0} vindo de {beam - from:F0} m, C a {press} m {(hold ? "segurando" : "toque")}: chega a {arrive:F1} m/s, mínima {slowest:F1}, {t:F1} s, {string.Join(">", seen)} {(ok ? "ok" : "RUIM")}";
            Debug.Log("PARKOUR " + line);
            if (!ok)
                bad.Add(line);
            input.CrouchHeld = false;
        }
        Assert.IsEmpty(bad, string.Join("\n", bad));
    }

    // Parado encostado: um toque no C passa por baixo da viga, e o Shift sobe a mureta
    [UnityTest]
    public IEnumerator NobodyGetsStuckAtAnObstacle([Values("Viga", "Mureta")] string piece)
    {
        var bad = new List<string>();
        foreach (float s in Places(piece, piece == "Viga" ? 0.5f : 0.3f))
        {
            yield return StandAtLine(s - 1f);
            if (piece == "Viga")
                input.CrouchPressed = true;
            else
                input.SprintHeld = true;
            float t = 0f;
            for (; t < 4f && Local.z < s + 3f; t += Time.deltaTime)
            {
                Follow(0f);
                yield return Step();
            }
            Debug.Log($"PARKOUR parado em {piece} {s:F0}: {t:F1} s");
            if (Local.z < s + 3f)
                bad.Add($"{piece} {s:F0}\n{Trace()}");
        }
        Assert.IsEmpty(bad, string.Join("\n", bad));
    }

    // Correndo pela beira da pista, em cada viga e em cada mureta
    [UnityTest]
    public IEnumerator EveryObstacleCanBePassedOffCentre([Values(-2.9f, 2.9f)] float x)
    {
        var bad = new List<string>();
        foreach (float s in beams.Concat(Places("Mureta", 0.3f)))
        {
            float from = s - 16f;
            for (float a = from; a < s - 6f; a += 0.5f)
                if (!Physics.Raycast(L.Ponto(a, 0f, 1.5f), Vector3.down, 2.5f) || Mathf.Abs(L.Ponto(a + 0.5f).y - L.Ponto(a).y) > 0.5f)
                    from = a + 2f;
            yield return StandAtLine(from, x);
            input.SprintHeld = true;
            float t = 0f, slowest = 99f;
            for (; t < 5f && Local.z < s + 4f; t += Time.deltaTime)
            {
                Follow(x);
                Slide();
                yield return Step();
                if (Local.z > s - 4f)
                    slowest = Mathf.Min(slowest, Speed);
            }
            string line = $"obstáculo {s:F0} em x {x}: {t:F1} s, mínima {slowest:F1}, terminou em s {Local.z:F0} x {Local.x:F1}";
            Debug.Log("PARKOUR " + line);
            if (Local.z < s + 4f || slowest < 5f || Mathf.Abs(Local.y) > 1.5f)
                bad.Add(line);
        }
        Assert.IsEmpty(bad, string.Join("\n", bad));
    }

    // Quem cai nos fossos, embaixo dos paredões ou das barras volta à pista sozinho
    [UnityTest]
    public IEnumerator RecoveryRoutesLeadBack([Values(0, 1, 2, 3, 4, 5)] int route)
    {
        float o = L.Ache(route < 4 ? "Ondas" : route == 4 ? "Paredões" : "Barras").inicio;
        float wall = o + (route < 4 ? 40f * (route + 1) + 3.5f : route == 4 ? 107f : 77.2f);      // a frente do piso de volta
        float s = wall - (route < 4 ? 3f : route == 4 ? 12f : 8f);
        Assert.IsTrue(Physics.Raycast(L.Ponto(s, 0f, route < 4 ? 0f : -3f), Vector3.down, out RaycastHit floor, 14f), "não há chão embaixo");
        yield return StandAtLine(s);
        movement.Teleport(floor.point + Vector3.up * 0.05f, L.Giro(s));
        yield return Seconds(0.6f);
        ResetMeters();
        bool Back() => Local.z > wall + 0.3f && movement.IsGrounded && parkour.Current == ParkourController.State.None && Local.y > -0.5f;
        if (route < 4)
        {
            input.CrouchPressed = input.CrouchHeld = true;
            yield return Seconds(1f);
            wish = L.Frente(s);
            yield return Step();
            input.CrouchHeld = false;
            for (float t = 0f; t < 4f && !Back(); t += Time.deltaTime)
                yield return Step();
        }
        else if (route == 4)
        {
            followLine = false;
            float way = 1f;
            for (float t = 0f; t < 20f && !Back(); t += Time.deltaTime)
            {
                if (movement.IsGrounded)
                {
                    way = 1f;
                    input.JumpPressed = Local.z > wall - 2.2f || Local.y > -2.5f;     // embaixo da parede, ou já em cima dela
                }
                if (parkour.Current == ParkourController.State.WallSlide)
                {
                    way = Vector3.Dot(movement.transform.forward, L.Frente(s)) > 0f ? -1f : 1f;
                    input.JumpPressed = true;
                }
                wish = L.Frente(wall) * way;
                typeof(ThirdPersonCamera).GetField("yaw", Private).SetValue(view, L.Rumo(wall) * Mathf.Rad2Deg + (way > 0f ? 0f : 180f));
                yield return Step();
            }
        }
        else
        {
            yield return RunTo(0f, wall - 2.2f);
            yield return Jump();
            float still = 0f, before = 0f, side = 1f;
            for (float t = 0f; t < 25f && !Back(); t += Time.deltaTime)
            {
                // Para cima; quando não há apoio em cima, anda um pouco para o lado e tenta de novo
                still = Mathf.Abs(Local.y - before) > 0.02f ? 0f : still + Time.deltaTime;
                before = Local.y;
                if (still > 2.4f) { still = 0f; side = -side; }
                wish = still > 0.8f ? L.Direita(wall) * side : L.Frente(wall);
                yield return Step();
            }
        }
        Report("volta " + route);
        Assert.IsTrue(Back(), "não voltou à pista\n" + Trace());
    }

    [UnityTest]
    public IEnumerator EachSectionCanBeCompleted([Values(0, 1, 2, 3, 4, 5, 6, 7, 8, 9)] int index, [Values(false, true)] bool full)
    {
        yield return StandAt(index);
        ResetMeters();
        if (full)
            SetMomentum(1f);
        yield return Section(index);
        Report($"trecho {index + 1} {course.checkpoints[index].name}{(full ? " embalado" : "")}");
    }

    [UnityTest]
    public IEnumerator WholeCourseIsTimedAndKeepsTheRecord()
    {
        var reached = new List<int>();
        course.Reached += (i, difference) => reached.Add(i);
        yield return StandAt(0);
        Assert.AreEqual(ParkourCourse.Phase.Ready, course.State);
        Assert.AreEqual(0f, course.Elapsed);
        for (int i = 0; i < course.Sections; i++)
        {
            ResetMeters();
            yield return Section(i);
            Assert.AreEqual(i + 1, course.Current, "ponto de controle não marcou\n" + Trace());
            Report($"seguido {i + 1} {course.checkpoints[i].name}");
        }
        Debug.Log($"PARKOUR circuito inteiro: {course.Elapsed:F1} s, {course.Falls} quedas");
        CollectionAssert.AreEqual(Enumerable.Range(1, course.Sections), reached);
        Assert.AreEqual(ParkourCourse.Phase.Finished, course.State);
        Assert.AreEqual(0, course.Falls);
        Assert.IsTrue(course.IsNewRecord);
        float record = course.Record;
        wish = Vector3.zero;
        yield return Seconds(0.5f);
        Assert.AreEqual(record, course.Elapsed, "o tempo não parou na chegada");
    }

    // Cair volta ao último ponto de controle sem perder a tentativa; voltar à largada recomeça
    [UnityTest]
    public IEnumerator FallingReturnsToTheLastCheckpoint()
    {
        yield return StandAt(0);
        yield return Section(0);
        Assert.AreEqual(1, course.Current);
        float time = course.Elapsed;
        Transform point = course.checkpoints[1].point;
        yield return RunTo(0f, L.Ache("Ondas").inicio + 10f);
        followLine = false;
        mayFall = true;
        for (float t = 0f; t < 6f && course.Falls == 0; t += Time.deltaTime)
        {
            wish = L.Direita(L.Ache("Ondas").inicio + 10f);     // para fora, pelo lado
            yield return Step();
        }
        wish = Vector3.zero;
        yield return Seconds(0.5f);
        Assert.AreEqual(1, course.Falls);
        Assert.AreEqual(ParkourCourse.Phase.Running, course.State);
        Assert.AreEqual(1, course.Current);
        Assert.Greater(course.Elapsed, time, "a queda parou o tempo");
        Assert.Less((movement.transform.position - point.position).magnitude, 0.3f, "não voltou ao ponto de controle");
        Assert.Less(Mathf.Abs(Mathf.DeltaAngle(view.Yaw, point.eulerAngles.y)), 5f, "a câmera não voltou virada para o trecho");

        yield return StandAt(0);
        Assert.AreEqual(ParkourCourse.Phase.Ready, course.State);
        Assert.AreEqual(0f, course.Elapsed);
        Assert.AreEqual(0, course.Falls);
    }

    // Os marcos levam ao circuito e trazem de volta; longe dele não há cronômetro nem volta ao ponto
    [UnityTest]
    public IEnumerator PadsGoToTheCourseAndBack()
    {
        followLine = false;
        Vector3 start = course.checkpoints[0].point.position;
        Assert.AreEqual(ParkourCourse.Phase.Away, course.State);
        yield return UsePad(GameObject.Find("Marco do circuito").GetComponent<TravelPad>());
        Assert.AreEqual(ParkourCourse.Phase.Ready, course.State);
        Assert.Less((movement.transform.position - start).magnitude, 4f);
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

    // ---- Um trecho por vez, até o ponto de controle seguinte ----

    private IEnumerator Section(int index)
    {
        input.SprintHeld = true;
        float o = L.Trechos[index].inicio;
        switch (index)
        {
            case 0: break;
            case 1:
                for (int i = 1; i <= 4; i++)
                    yield return JumpAt(o + 40f * i - 3.6f);
                break;
            case 2:
                yield return RunTo(1.4f, o + 21f);
                yield return Jump();
                yield return WallRun(1, o + 43f);
                yield return WallRun(-1, o + 71f);
                yield return WallRun(1, o + 98f);
                break;
            case 3:
                yield return Climb(o + 14f);
                yield return Climb(o + 76f);
                break;
            case 4:
                yield return JumpAt(o + 13.4f);
                yield return SwingPast(o + 28f);
                yield return LandOrGrab();
                if (movement.IsGrounded)
                    yield return JumpAt(o + 61.4f);
                yield return SwingPast(o + 72f);
                break;
            case 5:
                yield return JumpAt(o + 69.4f);
                break;
            case 6:
                yield return JumpAt(o + 11.4f);
                yield return SwingPast(o + 36f);
                break;
            case 7:
                yield return JumpAt(o + 155.4f);
                break;
            case 8:
                yield return RunTo(-1.9f, o + 28f);
                yield return Jump();
                yield return WallRun(-1, o + 51f);
                yield return Land();
                yield return RunTo(-1.9f, o + 81f);
                yield return Jump();
                yield return WallRun(-1, o + 98f);
                break;
            default:
                yield return RunTo(1.4f, o + 15f);
                yield return Jump();
                yield return WallRun(1, o + 38f);
                yield return WallRun(-1, o + 66f);
                yield return LandOrGrab();
                if (movement.IsGrounded)
                    yield return JumpAt(o + 103.4f);
                yield return SwingPast(o + 116f);
                yield return Climb(o + 176f);
                yield return Climb(o + 204f);
                break;
        }
        float end = L.Local(course.checkpoints[index + 1].point.position, index + 1 < L.Trechos.Length ? L.Trechos[index + 1].inicio + 6f : L.Comprimento, 40f).z;
        yield return RunTo(0f, end);
        Assert.Less(Mathf.Abs(Local.y), 3f, "passou do ponto de controle por fora\n" + Trace());
    }

    // ---- Movimentos ----

    // Para onde corre: um ponto da linha mais à frente, a x metros dela
    private void Follow(float x)
    {
        Vector3 to = L.Ponto(Mathf.Min(Local.z + 5f, L.Comprimento), x) - movement.transform.position;
        to.y = 0f;
        wish = to.normalized;
    }

    // Escorrega sozinho por baixo da próxima viga
    private void Slide()
    {
        float next = beams.FirstOrDefault(b => b + 1.8f > Local.z);
        bool near  = next > 0f && next - Local.z < 6f && movement.IsGrounded;
        if (near && !input.CrouchHeld)
            input.CrouchPressed = true;
        input.CrouchHeld = near;
    }

    private IEnumerator RunTo(float? x, float s)
    {
        for (float t = 0f; t < 20f && Local.z < s; t += Time.deltaTime)
        {
            Follow(x ?? 0f);
            Slide();
            yield return Step();
        }
        Assert.GreaterOrEqual(Local.z, s, "parou no caminho\n" + Trace());
    }

    private IEnumerator Jump()
    {
        input.JumpPressed = true;
        yield return Step();
    }

    private IEnumerator JumpAt(float s)
    {
        yield return RunTo(0f, s);
        yield return Jump();
    }

    // Corre na parede do lado dado até s e salta dela
    private IEnumerator WallRun(int side, float s)
    {
        for (float t = 0f; t < 1.4f && parkour.Current != ParkourController.State.WallRun; t += Time.deltaTime)
        {
            Follow(side * 2.2f);
            yield return Step();
        }
        Assert.AreEqual(ParkourController.State.WallRun, parkour.Current, "não pegou a parede\n" + Trace());
        for (float t = 0f; t < 4f && Local.z < s && parkour.Current == ParkourController.State.WallRun; t += Time.deltaTime)
        {
            wish = L.Frente(Local.z);
            yield return Step();
        }
        Assert.GreaterOrEqual(Local.z, s, "a corrida na parede acabou antes\n" + Trace());
        yield return Jump();
    }

    // Sobe o muro que começa em s: pula contra ele e segura para a frente
    private IEnumerator Climb(float s)
    {
        yield return RunTo(0f, s - 3f);
        yield return Jump();
        for (float t = 0f; t < 6f && !(Local.z > s + 0.6f && movement.IsGrounded && parkour.Current == ParkourController.State.None); t += Time.deltaTime)
        {
            wish = L.Frente(s);
            yield return Step();
        }
        Assert.Greater(Local.z, s + 0.5f, "não subiu o muro\n" + Trace());
        Assert.Greater(Local.y, -0.5f, "não subiu o muro\n" + Trace());
    }

    private IEnumerator Land()
    {
        for (float t = 0f; t < 3f && !(movement.IsGrounded && parkour.Current == ParkourController.State.None); t += Time.deltaTime)
        {
            Follow(0f);
            yield return Step();
        }
        Assert.IsTrue(movement.IsGrounded, "não pousou\n" + Trace());
    }

    // Embalado, o voo passa por cima da plataforma e já pega a barra seguinte
    private IEnumerator LandOrGrab()
    {
        for (float t = 0f; t < 3f && !movement.IsGrounded && !Holding; t += Time.deltaTime)
        {
            Follow(0f);
            yield return Step();
        }
        Assert.IsTrue(movement.IsGrounded || Holding, "não pousou\n" + Trace());
    }

    private IEnumerator Until(ParkourController.State state, float limit)
    {
        for (float t = 0f; t < limit && parkour.Current != state; t += Time.deltaTime)
        {
            Follow(0f);
            yield return Step();
        }
        Assert.AreEqual(state, parkour.Current, Trace());
    }

    // De barra em barra (ou de cipó em cipó), soltando na hora boa, até soltar da que está depois de s
    private IEnumerator SwingPast(float s)
    {
        for (bool last = false; !last;)
        {
            yield return Until(ParkourController.State.BarSwing, 1.8f);
            last = L.Local(Bar.transform.position, along, 30f).z > s;
            float start = clock;
            for (float t = 0f; t < 9f && !(parkour.InBarWindow && parkour.BarAngle > 30f); t += Time.deltaTime)
            {
                wish = L.Frente(Local.z + 4f) * (parkour.BarGoingForward ? 1f : -1f);
                yield return Step();
            }
            Assert.IsTrue(parkour.InBarWindow, "o balanço não chegou à hora de soltar\n" + Trace());
            Debug.Log($"PARKOUR balanço em s {Local.z:F0}: {clock - start:F1} s");
            wish = L.Frente(Local.z + 4f);
            yield return Jump();
            yield return Step();
        }
    }

    private IEnumerator StandAt(int index)
    {
        yield return StandAtLine(L.Local(course.checkpoints[index].point.position, L.Trechos[index].inicio + 6f, 12f).z);
    }

    private IEnumerator StandAtLine(float s, float x = 0f)
    {
        along = s;
        input.SprintHeld = input.CrouchHeld = false;
        movement.Teleport(L.Ponto(s, x, 0.3f), L.Giro(s));
        typeof(ParkourCourse).GetField("groundHeight", Private).SetValue(course, L.Ponto(s).y);     // senão, ir para um trecho mais baixo contaria como queda
        wish = Vector3.zero;
        trace.Clear();
        yield return Seconds(0.6f);
    }

    private void SetMomentum(float amount) => typeof(Momentum).GetProperty("Amount").SetValue(momentum, amount);

    private void ResetMeters()
    {
        flowSum = speedSum = clock = nextTrace = 0f;
        frames  = 0;
        slow.Clear();
    }

    private void Report(string what) => Debug.Log($"PARKOUR {what}: {clock:F1} s, velocidade média {speedSum / Mathf.Max(1, frames):F1}, embalo médio {flowSum / Mathf.Max(1, frames):P0}, no fim {momentum.Amount:P0}; lento em: {string.Join(", ", slow)}");

    private IEnumerator Step()
    {
        if (followLine)
            typeof(ThirdPersonCamera).GetField("yaw", Private).SetValue(view, L.Rumo(Mathf.Min(along + 5f, L.Comprimento)) * Mathf.Rad2Deg);
        Vector3 local = Quaternion.Inverse(Quaternion.Euler(0f, view.transform.eulerAngles.y, 0f)) * wish;
        input.Move = Vector2.ClampMagnitude(new Vector2(local.x, local.z), 1f);
        yield return null;
        clock += Time.deltaTime;
        Assert.IsTrue(falls == 0 || mayFall, (falls == 0 ? "" : "caiu\n" + Trace()));
        Vector3 p = Local;
        along     = p.z;
        frames++;
        flowSum  += momentum.Amount;
        speedSum += Speed;
        slowFor   = Speed < 5f && !Holding ? slowFor + Time.deltaTime : 0f;
        if (slowFor > 0.25f && slowFor - Time.deltaTime <= 0.25f)
            slow.Add($"{p.z:F0} ({parkour.Current})");
        bool changed = parkour.Current != traced;
        traced = parkour.Current;
        if (!changed && clock < nextTrace && clock > nextTrace - 1f)
            yield break;
        nextTrace = clock + 0.12f;
        trace.Add($"{clock:F1}s (x {p.x:F1} y {p.y:F1} s {p.z:F1}) {Speed:F0}m/s {(movement.IsGrounded ? "chão" : "ar")} {parkour.Current}");
    }

    private IEnumerator Seconds(float seconds)
    {
        for (float t = 0f; t < seconds; t += Time.deltaTime)
            yield return Step();
    }

    // As últimas posições
    private string Trace() => string.Join("\n", trace.GetRange(Mathf.Max(0, trace.Count - 16), Mathf.Min(16, trace.Count)));
}
