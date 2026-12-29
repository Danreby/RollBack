using UnityEngine;

// Escalada: W sobe, A e D vão para os lados, S desliza, Shift apressa, parado segura. O Espaço nunca larga a parede
// enquanto a câmera olha para ela: é um impulso para cima ou para o lado. Virando a câmera para fora, o corpo se abre
// numa mão só e olha para lá, e aí o Espaço salta para onde a câmera aponta.
// O fôlego é a energia de combate: subir gasta, segurar não recupera, sem ela o corpo escorrega.
public partial class ParkourController
{
    [Header("Escalar")]
    [Tooltip("Velocidade (m/s) subindo, e com Shift")]
    public Vector2 climbSpeed = new Vector2(1.5f, 2.6f);
    [Tooltip("Energia por segundo subindo, e com Shift")]
    public Vector2 climbCost = new Vector2(7f, 15f);
    [Tooltip("Energia de cada impulso com Espaço")]
    public float climbLeapCost = 10f;
    [Tooltip("Impulso com Espaço (m): para o lado e para cima")]
    public Vector2 climbLeap = new Vector2(1.5f, 1.25f);
    [Tooltip("Parte da energia que precisa voltar para escalar de novo depois de esgotar")]
    [Range(0f, 1f)] public float climbRecover = 0.25f;

    // Medidas do clipe (parkour.py: CLIMB_RISE, CLIMB_SIDE, CLIMB_SURGE, CLIMB_PEAK, CLIMB_REST)
    private const float ClimbRise = 1.0f, ClimbSide = 0.62f, ClimbSurge = 0.55f, ClimbPeak = 0.36f, ClimbRest = 0.46f;
    private const float LeapTime = 0.633f, HandReach = 2.75f;

    private CombatEnergy energy;
    private bool lookingOut, tired, climbResting, leapQueued;
    private float lookSide = 1f;                // para que lado o corpo abre: 1 direita, -1 esquerda
    private float climbPhase, climbRate, climbLean;
    private string climbClip;
    private Vector2 arrivalKeys;                // direcional que trouxe até a parede: vale como "para cima" até mudar
    private float wallReadyTime;
    private Vector3 leapNormal;

    // Olhando para fora da parede, pronto para saltar para onde a câmera aponta
    public bool LookingOut => lookingOut && (state == State.WallClimb || state == State.LedgeHang);
    public float LookSide => lookSide;

    private Vector3 View => movement.cameraTransform != null ? movement.cameraTransform.forward : transform.forward;
    private Vector3 FlatView => ParkourSensor.Flat(View);
    private Vector3 WallRight => Vector3.Cross(Vector3.up, -wallNormal);

    private void UpdateLook(Vector3 normal)
    {
        Vector3 view = FlatView;
        bool was     = lookingOut;
        lookingOut   = Vector3.Dot(view, normal) > (was ? 0.15f : 0.3f);
        float to     = Vector3.Dot(view, Vector3.Cross(Vector3.up, -normal));
        if (lookingOut && (!was || to * lookSide < -0.35f) && Mathf.Abs(to) > 0.02f)
            lookSide = Mathf.Sign(to);
    }

    // No ar, perto de uma parede: olhando para ela o Espaço é o pulo duplo
    private bool CanKick(Vector3 normal)
    {
        float view = Vector3.Dot(FlatView, normal);
        return view > 0.3f || (view > -0.3f && !PushingInto(normal));
    }

    private bool Tired
    {
        get
        {
            if (tired && (energy == null || energy.Normalized >= climbRecover))
                tired = false;
            return tired;
        }
    }

    private void Pay(float amount)
    {
        if (energy != null && !energy.Spend(amount))
            tired = true;
    }

    private void RememberKeys(Vector3 normal) => arrivalKeys = PushingInto(normal) ? input.Move.normalized : Vector2.zero;

    // Direcional na parede: x para o lado (de quem olha para ela), y para cima
    private Vector2 WallKeys()
    {
        Vector2 keys = input.Move;
        if (keys.magnitude < 0.3f)
        {
            arrivalKeys = Vector2.zero;
            return Vector2.zero;
        }
        if (arrivalKeys != Vector2.zero)
        {
            if (Vector2.Dot(keys.normalized, arrivalKeys) > 0.9f)
                return Vector2.up;
            arrivalKeys = Vector2.zero;
        }
        return keys;
    }

    private static bool WantsDown(Vector2 keys) => keys.y < -0.3f && -keys.y >= Mathf.Abs(keys.x);

    // Quanto do ciclo o corpo já andou: a mesma conta do clipe, para mão e pé apoiados não escorregarem
    private static float Climbed(float phase) => phase + ClimbSurge / (4f * Mathf.PI) * Mathf.Sin(4f * Mathf.PI * (phase - ClimbPeak));

    private static float NearestRest(float phase) => Mathf.Round((phase - ClimbRest) * 2f) * 0.5f + ClimbRest;

    private void StartWallClimb(Vector3 point, Vector3 normal)
    {
        wallNormal   = normal;
        wallPoint    = point;
        vertical     = 0f;
        along        = Vector3.zero;
        climbPhase   = ClimbRest;
        climbRate    = climbLean = 0f;
        climbResting = true;
        capsule.enabled = true;
        UpdateLook(normal);
        climbClip = RestClip();
        Enter(State.WallClimb, climbClip, 0.18f);
    }

    private string RestClip()
    {
        if (lookingOut)
            return lookSide > 0f ? "P-WallLook-R" : "P-WallLook-L";
        return Mathf.Repeat(climbPhase, 1f) < 0.7f ? "P-WallHold" : "P-WallHold-M";
    }

    private void UpdateWallClimb(float dt)
    {
        UpdateLook(wallNormal);
        Vector2 keys = lookingOut ? Vector2.zero : WallKeys();
        if (input.JumpPressed)
        {
            input.JumpPressed = false;
            if (lookingOut)
            {
                JumpOut();
                return;
            }
            if (StartWallLeap(keys))
                return;
        }
        if (input.CrouchPressed)
        {
            input.CrouchPressed = false;
            LeaveToAir(wallNormal + Vector3.down);
            wallReadyTime = grabReadyTime = Time.time + 0.45f;
            return;
        }
        if (!lookingOut && (Tired || WantsDown(keys)))
        {
            StartWallSlide(wallPoint, wallNormal, 0f);
            return;
        }

        float up = Mathf.Max(0f, keys.y), across = Mathf.Abs(keys.x) > 0.25f ? keys.x : 0f;
        if (up > 0f)
        {
            if (TryGrabLedge(-wallNormal, 0f))
                return;
            if (!CanClimbUp(0.15f))
                up = 0f;
        }
        if (across != 0f && !CanClimbAcross(Mathf.Sign(across), 0.5f))
            across = 0f;
        float total = up + Mathf.Abs(across);
        bool moving = total > 0.2f;
        float before = climbPhase;
        if (moving)
        {
            bool fast    = input.SprintHeld;
            float lean   = across / total;
            climbLean    = climbResting ? lean : Mathf.MoveTowards(climbLean, lean, 5f * dt);
            climbResting = false;
            climbRate    = Mathf.MoveTowards(climbRate, (fast ? climbSpeed.y : climbSpeed.x) * Mathf.Lerp(1f, 1.4f, Mathf.Abs(climbLean)) / ClimbRise, 9f * dt);
            climbPhase  += climbRate * dt;
            Pay((fast ? climbCost.y : climbCost.x) * dt);
        }
        else
        {
            if (energy != null)
                energy.HoldBreath();
            climbRate = 0f;
            if (!climbResting)
            {
                // Soltou o direcional: termina o passo até mãos e pés estarem todos na parede
                float rest   = NearestRest(climbPhase);
                climbPhase   = lookingOut ? rest : Mathf.MoveTowards(climbPhase, rest, 1.1f * dt);
                climbResting = Mathf.Approximately(climbPhase, rest);
                if (lookingOut)
                    before = climbPhase;
            }
        }
        if (Mathf.Floor((climbPhase - 0.42f) * 2f) != Mathf.Floor((before - 0.42f) * 2f) && steps != null)
            steps.ExternalStep();

        float step = (Climbed(climbPhase) - Climbed(before)) / dt;
        bool onWall = StickToWall(dt, (1f - Mathf.Abs(climbLean)) * ClimbRise * step, WallRight * (climbLean * ClimbSide * step));
        if (animator != null)
        {
            animator.SetFloat(PhaseHash, Mathf.Repeat(climbPhase, 1f));
            animator.SetFloat(SideHash, climbLean);
        }
        string clip = climbResting ? RestClip() : "P-WallClimb";
        if (clip != climbClip)
        {
            climbClip = clip;
            Play(clip, 0.15f);
        }
        lostTime = onWall ? 0f : lostTime + dt;
        if (lostTime > 0.1f)
            LeaveToAir(Vector3.zero);
        else if (!moving && stateTime > 0.15f && sensor.GroundDistance(transform.position, 0.3f) < 0.12f)
            LeaveToGround(Vector3.zero, 0.2f);
    }

    // Parede para as mãos e espaço para a cabeça, 'rise' metros acima
    private bool CanClimbUp(float rise)
    {
        Vector3 feet = transform.position;
        return sensor.Cast(feet + Vector3.up * (HandReach + rise - 0.15f), -wallNormal, Wall + 0.6f, out _)
               && !sensor.Cast(feet + Vector3.up, Vector3.up, standHeight - 1f + rise + 0.08f, out _);
    }

    private bool CanClimbAcross(float to, float reach)
    {
        Vector3 direction = WallRight * to;
        return !sensor.Cast(transform.position + Vector3.up * 1.25f, direction, reach + 0.1f, out _)
               && sensor.FindWall(transform.position + direction * reach, -wallNormal, Wall + 0.6f, true, out _, out Vector3 normal)
               && Vector3.Dot(normal, wallNormal) > 0.7f;
    }

    // ---- Impulso na parede ----

    private bool StartWallLeap(Vector2 keys)
    {
        if (Tired)
            return false;
        bool sideways = Mathf.Abs(keys.x) > 0.4f && Mathf.Abs(keys.x) > keys.y;
        Vector3 feet  = transform.position;
        if (!sideways)
        {
            // Com uma beirada ao alcance do impulso, ele acaba nela (pendurado, a que já segura não conta)
            if (sensor.FindLedge(feet, -wallNormal, 1.4f, state == State.LedgeHang ? Hang + 0.3f : 2f, Hang + climbLeap.y + 0.1f, out ParkourSensor.Ledge above)
                && Vector3.Dot(above.normal, wallNormal) > 0.7f && sensor.HasRoom(HangAt(above), standHeight, 0.25f))
            {
                Pay(climbLeapCost);
                capsule.enabled = false;
                ResetWallMemory();
                StartHop(above, "P-LedgeHopUp");
                return true;
            }
            for (float rise = climbLeap.y; rise > 0.4f; rise -= 0.2f)
                if (CanClimbUp(rise) && LeapTo(feet + Vector3.up * rise, "P-WallLeap-Up"))
                    return true;
            return false;
        }
        float to = Mathf.Sign(keys.x);
        Vector3 direction = WallRight * to;
        // De preferência a medida do clipe; sem parede ali, mais longe (cruza o vão) e por fim mais perto
        for (int i = 0; i < 6; i++)
        {
            float far = i < 4 ? climbLeap.x + 0.4f * i : climbLeap.x - 0.4f * (i - 3);
            if (!sensor.Cast(feet + Vector3.up * 1.25f + wallNormal * 0.1f, direction, far + 0.35f, out _)
                && LeapTo(feet + direction * far, to > 0f ? "P-WallLeap-R" : "P-WallLeap-L"))
                return true;
        }
        return false;
    }

    private bool LeapTo(Vector3 feet, string clip)
    {
        if (!sensor.FindWall(feet, -wallNormal, Wall + 0.7f, true, out Vector3 point, out Vector3 normal) || Vector3.Dot(normal, wallNormal) < 0.7f)
            return false;
        Vector3 end = point + normal * Wall;
        end.y = feet.y;
        if (!sensor.HasRoom(end, standHeight, 0.25f))
            return false;
        Pay(climbLeapCost);
        pathStart  = transform.position;
        pathEnd    = end;
        leapNormal = normal;
        leapQueued = false;
        capsule.enabled = true;
        Enter(State.WallLeap, clip, 0.06f);
        Earn("Impulso na parede", 0.04f);
        WallStepped?.Invoke();
        return true;
    }

    private void UpdateWallLeap(float dt)
    {
        float t    = stateTime / LeapTime;
        float move = Smooth(0.2f, 0.7f, t);
        if (input.JumpPressed)
        {
            input.JumpPressed = false;
            leapQueued = t > 0.35f;     // apertado no voo, já vale para o próximo
        }
        bool up = pathEnd.y - pathStart.y > 0.3f;
        Vector3 to = Vector3.Lerp(pathStart, pathEnd, move) + leapNormal * (0.1f * Mathf.Sin(Mathf.PI * move)) + Vector3.up * (up ? 0f : 0.14f * Mathf.Sin(Mathf.PI * move));
        capsule.Move(to - transform.position);
        wallNormal = Vector3.Slerp(wallNormal, leapNormal, move);
        wallPoint  = transform.position - wallNormal * Wall;
        Face(-wallNormal, dt, 18f);
        movement.SetExternalVelocity(Vector3.zero);
        if (t < (leapQueued ? 0.84f : 1f))
            return;
        UpdateLook(wallNormal);
        if (leapQueued && !lookingOut && StartWallLeap(WallKeys()))
            return;
        StartWallClimb(wallPoint, leapNormal);
    }

    // ---- Saltar para fora ----

    // Para onde a câmera olha, sem raspar na parede; olhar para cima lança mais alto, para baixo mais raso
    private void JumpOut()
    {
        Vector3 view = View, flat = FlatView;
        float away   = Vector3.Dot(flat, wallNormal);
        if (away < 0.34f)
        {
            Vector3 tangent = Vector3.ProjectOnPlane(flat, wallNormal).normalized;
            flat = tangent * 0.94f + wallNormal * 0.34f;
        }
        float height = view.y > -0.1f ? Mathf.Lerp(1f, 1.5f, Mathf.InverseLerp(-0.1f, 0.45f, view.y)) : Mathf.Lerp(1f, 0.4f, Mathf.InverseLerp(-0.4f, -0.85f, view.y));
        LeapOff(wallNormal, flat * (wallJumpAway + 1f), height);
    }
}
