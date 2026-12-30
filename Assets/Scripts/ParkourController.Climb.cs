using System.Collections.Generic;
using UnityEngine;

// Escalada: só pendurado, de um apoio a outro. W vai para o apoio de cima (ou sobe na beirada) e, sem nada acima, anda até
// onde dá para subir; S vai para o de baixo; A e D andam pelo apoio e, na ponta, passam para o do lado. O Espaço faz o mesmo na hora. Sem apoio ao alcance ele fica onde
// está: só larga com C. Parede nenhuma segura o corpo: longe de um apoio ele escorrega.
// O salto para fora existe só com a câmera virada para fora e sem A ou D: o corpo se abre numa mão, olha para lá e o
// Espaço salta para onde a câmera aponta.
public partial class ParkourController
{
    [Header("Escalar de apoio em apoio")]
    [Tooltip("Distância máxima (m) até o apoio de baixo")]
    public float holdReachDown = 2.4f;
    [Tooltip("Quanto (m) para o lado as mãos alcançam um apoio de cima ou de baixo")]
    public float holdReachSide = 1.25f;
    [Tooltip("Sem nada acima ao alcance, até que distância (m) para os lados o W procura por onde subir")]
    public float holdSeekSide = 4f;
    [Tooltip("Tempo (s) segurando o direcional até passar para o próximo apoio, e com Shift")]
    public Vector2 holdDelay = new Vector2(0.15f, 0.04f);

    private readonly List<ParkourSensor.Ledge> holds = new List<ParkourSensor.Ledge>();
    private bool lookingOut;
    private float lookSide = 1f;                // para que lado o corpo abre: 1 direita, -1 esquerda
    private Vector2 heldKeys, heldMeaning;      // enquanto o direcional não muda, continua querendo dizer a mesma coisa
    private float wallReadyTime;
    private int moveWish;                       // para onde o direcional pede: 1 cima, -1 baixo, 2 lado, 0 nada
    private float seekSide;                     // W sem apoio acima: anda para este lado até alcançar um

    // Olhando para fora da parede, pronto para saltar para onde a câmera aponta
    public bool LookingOut => lookingOut && state == State.LedgeHang;
    public float LookSide => lookSide;

    private Vector3 View => movement.cameraTransform != null ? movement.cameraTransform.forward : transform.forward;
    private Vector3 FlatView => ParkourSensor.Flat(View);
    private Vector3 WallRight => Vector3.Cross(Vector3.up, -wallNormal);

    private void UpdateLook(Vector3 normal)
    {
        Vector3 view = FlatView;
        bool was     = lookingOut;
        // Pendurado, A ou D é quem quer seguir pelo apoio, para onde quer que a câmera olhe
        bool strafing = state == State.LedgeHang && Mathf.Abs(input.Move.x) > 0.5f && Mathf.Abs(input.Move.x) > Mathf.Abs(input.Move.y);
        lookingOut   = !strafing && Vector3.Dot(view, normal) > (was ? 0.35f : 0.5f);
        float to     = Vector3.Dot(view, Vector3.Cross(Vector3.up, -normal));
        if (lookingOut && (!was || to * lookSide < -0.35f) && Mathf.Abs(to) > 0.02f)
            lookSide = Mathf.Sign(to);
    }

    // No ar, perto de uma parede: olhando para ela o Espaço é o pulo duplo. Logo depois de soltar um apoio, só olhando para fora
    private bool CanKick(Vector3 normal)
    {
        float view = Vector3.Dot(FlatView, normal);
        return view > 0.5f || (view > -0.3f && Time.time >= droppedUntil && !PushingInto(normal));
    }

    // Quem chega à parede segurando o direcional contra ela quer subir, seja qual for a tecla
    private void RememberKeys(Vector3 normal)
    {
        heldKeys    = PushingInto(normal) ? input.Move.normalized : Vector2.zero;
        heldMeaning = Vector2.up;
    }

    // Direcional na parede: x para o lado (de quem olha para ela), y para cima. Com a câmera de frente para a parede, W é
    // cima; olhando ao longo dela, W é seguir para lá
    private Vector2 WallKeys(Vector3 normal)
    {
        Vector2 keys = input.Move;
        if (lookingOut || keys.magnitude < 0.3f)
        {
            heldKeys = Vector2.zero;
            return Vector2.zero;
        }
        keys.Normalize();
        if (heldKeys != Vector2.zero && Vector2.Dot(keys, heldKeys) > 0.9f)
            return heldMeaning;
        float facing = Vector3.Dot(FlatView, -normal), side = Mathf.Sign(Vector3.Dot(FlatView, Vector3.Cross(Vector3.up, -normal)));
        heldKeys     = keys;
        heldMeaning  = facing > 0.5f ? keys : facing < -0.5f ? -keys : new Vector2(side * keys.y, -side * keys.x);
        return heldMeaning;
    }

    // ---- De um apoio a outro ----

    // Para onde o direcional leva, pendurado. O Espaço vai na hora; segurando, espera um instante
    private bool MoveBetweenHolds(Vector2 keys, bool now)
    {
        bool rush = input.SprintHeld;
        int wanted = keys == Vector2.zero ? 0 : Mathf.Abs(keys.x) > Mathf.Abs(keys.y) + 0.05f ? 2 : keys.y > 0f ? 1 : -1;
        if (wanted != moveWish)
        {
            moveWish = wanted;
            moveHeld = 0f;
            seekSide = 0f;
        }
        else if (stateTime > (rush ? 0.12f : 0.3f))
            moveHeld += Time.deltaTime;
        if (wanted == 2)
            return now && StartSideHop(LedgeRight * Mathf.Sign(keys.x));
        if (!now && (wanted == 0 || moveHeld < (rush ? holdDelay.y : holdDelay.x)))
            return false;
        moveHeld = -0.1f;       // sem apoio ao alcance, procura de novo daqui a pouco
        if (wanted == -1)
            return StartDownHop(keys.x);
        if (!ledge.canStand)
        {
            if (StartUpHop(keys.x))
                return true;
            seekSide = SideToClimb();
            return now && seekSide != 0f && StartSideHop(LedgeRight * seekSide, false, 0f, 0.5f);
        }
        StartLedgeClimb();
        return true;
    }

    // De que lado, seguindo nesta altura, há um apoio acima (ou a beirada do bloco)? 1 direita, -1 esquerda, 0 nenhum
    private float SideToClimb()
    {
        Vector3 feet = HangPosition;
        for (float x = holdReachSide + 0.25f; x <= holdSeekSide + 0.01f; x += 0.25f)
            for (int side = -1; side <= 1; side += 2)
            {
                sensor.FindLedges(feet + LedgeRight * (x * side), -ledge.normal, 1.4f, Hang + LowestRise, Hang + ledgeHopUp, holds);
                foreach (ParkourSensor.Ledge hold in holds)
                    if ((hold.canStand || hold.edge.y - ledge.edge.y >= HoldRise) && Vector3.Dot(hold.normal, ledge.normal) > 0.7f
                        && FitsHands(hold) && HasHangRoom(HangAt(hold), hold.normal))
                        return side;
            }
        return 0f;
    }

    // Quanto (m) acima das mãos precisa estar o próximo apoio; onde dá para ficar em pé, basta estar um pouco acima
    private const float HoldRise = 0.5f, LowestRise = 0.2f;

    // O apoio mais perto entre 'low' e 'high' metros acima das mãos, puxando para o lado do direcional (lean, -1 a 1)
    // minRise: abaixo disto só serve a beirada de um lugar onde dá para subir
    private bool FindHold(Vector3 feet, Vector3 normal, float lean, float low, float high, out ParkourSensor.Ledge best, float minRise = float.NegativeInfinity)
    {
        best = default;
        Vector3 right  = Vector3.Cross(Vector3.up, -normal);
        float cheapest = float.MaxValue;
        for (float x = -holdReachSide; x <= holdReachSide + 0.01f; x += 0.25f)
        {
            sensor.FindLedges(feet + right * x, -normal, 1.4f, Hang + low, Hang + high, holds);
            foreach (ParkourSensor.Ledge hold in holds)
            {
                if (hold.edge.y - feet.y - Hang < minRise && !hold.canStand)
                    continue;
                float cost = Mathf.Abs(x - lean * 0.75f) + 0.5f * Mathf.Abs(hold.edge.y - feet.y - Hang);
                if (cost >= cheapest || Vector3.Dot(hold.normal, normal) < 0.7f || !FitsHands(hold) || !CanReach(feet, HangAt(hold), hold.normal))
                    continue;
                cheapest = cost;
                best     = hold;
            }
        }
        return cheapest < float.MaxValue;
    }

    // Cabem as duas mãos, na mesma altura?
    private bool FitsHands(ParkourSensor.Ledge hold)
    {
        Vector3 feet = HangAt(hold), aside = Vector3.Cross(Vector3.up, hold.normal) * 0.28f;
        return sensor.FindLedge(feet + aside, -hold.normal, 0.8f, Hang - 0.1f, Hang + 0.1f, out _)
               && sensor.FindLedge(feet - aside, -hold.normal, 0.8f, Hang - 0.1f, Hang + 0.1f, out _);
    }

    // Cabe o corpo pendurado? As pernas podem ficar rentes a um apoio logo abaixo (o de onde ele veio): o corpo só se
    // afasta um pouco da parede
    private bool HasHangRoom(Vector3 feet, Vector3 normal) =>
        sensor.HasRoom(feet, standHeight, 0.25f) || sensor.HasRoom(feet + normal * 0.14f, standHeight, 0.25f);

    // Há lugar para o corpo no destino e nada no caminho
    private bool CanReach(Vector3 from, Vector3 to, Vector3 normal)
    {
        Vector3 path = to - from;
        return HasHangRoom(to, normal) && !sensor.Cast(from + Vector3.up * 1.25f, path.normalized, path.magnitude, out _)
               && !sensor.Cast(from + Vector3.up * 2.3f, path.normalized, path.magnitude, out _);
    }

    private bool StartUpHop(float lean)
    {
        if (!FindHold(HangPosition, ledge.normal, lean, LowestRise, ledgeHopUp, out ParkourSensor.Ledge above, HoldRise))
            return false;
        StartHop(above, "P-LedgeHopUp");
        return true;
    }

    private bool StartDownHop(float lean)
    {
        if (!FindHold(HangPosition, ledge.normal, lean, -holdReachDown, -0.5f, out ParkourSensor.Ledge below))
            return false;
        StartHop(below, "P-LedgeHopDown");
        return true;
    }

    // Escorregando, o Espaço alcança um apoio logo acima
    private bool ReachUpFromSlide(float lean)
    {
        if (!FindHold(transform.position, wallNormal, lean, 0.1f, 1.3f, out ParkourSensor.Ledge above))
            return false;
        capsule.enabled = false;
        ResetWallMemory();
        StartHop(above, "P-LedgeHopUp");
        return true;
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
