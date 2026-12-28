using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Inimigo que fica entre a câmera e o personagem some da imagem (só a sombra continua) até sair da frente.
// No meio de uma roda de inimigos, um deles colado na lente escondia a luta inteira.
[DefaultExecutionOrder(150)] // depois da câmera
public class CameraClearance : MonoBehaviour
{
    [Tooltip("Mais perto da lente do que isto, some sempre (m)")]
    public float nearDistance = 1.7f;
    [Tooltip("Distância (m) até a linha entre a câmera e o personagem em que o corpo atrapalha")]
    public float blockRadius = 0.6f;
    [Tooltip("Quem está a menos disto do personagem faz parte da luta e nunca some por estar na linha (m)")]
    public float fightDistance = 2.2f;
    [Tooltip("Folga (m) para voltar a aparecer, para não piscar no limite")]
    public float margin = 0.35f;

    private const float BodyHeight = 2.45f; // corpo de escala 1; o Bruto é 1,3 vez maior
    private const float ChestHeight = 1.3f;

    private ThirdPersonCamera view;
    private readonly Dictionary<Health, List<Renderer>> hidden = new Dictionary<Health, List<Renderer>>();
    private readonly List<Health> gone = new List<Health>();

    public bool IsHidden(Health body) => hidden.ContainsKey(body);

    private void Awake() => view = GetComponent<ThirdPersonCamera>();

    private void OnDisable()
    {
        foreach (List<Renderer> renderers in hidden.Values)
            Show(renderers);
        hidden.Clear();
    }

    private void LateUpdate()
    {
        if (view.target == null)
            return;
        foreach (Health body in Health.Active)
        {
            if (body == null || view.target.IsChildOf(body.transform))
                continue;
            bool was = hidden.ContainsKey(body);
            if (Blocks(body.transform.position, Mathf.Max(0.1f, body.transform.lossyScale.y), was ? margin : 0f) == was)
                continue;
            if (was)
            {
                Show(hidden[body]);
                hidden.Remove(body);
            }
            else
                hidden.Add(body, Hide(body));
        }
        // Morreu, foi desligado ou destruído enquanto estava escondido
        gone.Clear();
        foreach (Health body in hidden.Keys)
            if (body == null || !Health.Active.Contains(body))
                gone.Add(body);
        foreach (Health body in gone)
        {
            Show(hidden[body]);
            hidden.Remove(body);
        }
    }

    private bool Blocks(Vector3 feet, float size, float slack)
    {
        Vector3 lens = transform.position;
        Vector3 player = view.target.position;
        float height   = BodyHeight * size;
        if (Flat(lens - feet).magnitude < nearDistance * size + slack && Mathf.Abs(lens.y - Nearest(feet, height, lens.y).y) < 1f)
            return true;
        if (Flat(player - feet).magnitude < fightDistance - slack)
            return false;
        Vector3 focus = player + Vector3.up * ChestHeight;
        Vector3 line  = focus - lens;
        float along   = Vector3.Dot(feet + Vector3.up * (height * 0.5f) - lens, line) / Mathf.Max(0.01f, line.sqrMagnitude);
        if (along <= 0f || along >= 1f)
            return false;
        Vector3 crossing = lens + line * along;
        return (crossing - Nearest(feet, height, crossing.y)).magnitude < blockRadius * size + slack;
    }

    // Ponto do corpo (dos pés à cabeça) na altura pedida
    private static Vector3 Nearest(Vector3 feet, float height, float level) =>
        new Vector3(feet.x, Mathf.Clamp(level, feet.y, feet.y + height), feet.z);

    private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

    private static List<Renderer> Hide(Health body)
    {
        var list = new List<Renderer>();
        foreach (Renderer part in body.GetComponentsInChildren<Renderer>())
        {
            if (part.shadowCastingMode != ShadowCastingMode.On)
                continue;
            part.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
            list.Add(part);
        }
        return list;
    }

    private static void Show(List<Renderer> renderers)
    {
        foreach (Renderer part in renderers)
            if (part != null)
                part.shadowCastingMode = ShadowCastingMode.On;
    }
}
