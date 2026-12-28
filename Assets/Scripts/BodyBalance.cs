using System;
using UnityEngine;

// Peso do corpo por cima da animação da locomoção. Os ciclos de andar e correr são retos e têm velocidade
// constante; é aqui que o corpo reage ao que o jogador faz:
// - nas curvas o corpo inteiro tomba para dentro, girando em torno do chão, e a coluna completa;
// - ao arrancar o tronco vai à frente e ao frear ele fica para trás, com uma mola que passa um pouco do
//   ponto e volta (o embalo que falta quando a inclinação só acompanha a velocidade);
// - a cabeça olha primeiro para onde o personagem vai virar e continua nivelada com o tronco inclinado.
// Tudo é somado à pose deste frame, que é refeita do zero no seguinte: nada acumula.
[Serializable]
public class BodyBalance
{
    [Tooltip("Inclinação máxima do corpo para dentro da curva (graus). 0 desliga")]
    public float maxLean = 24f;
    [Tooltip("Graus de inclinação por (grau/s de giro × m/s de velocidade)")]
    public float leanAmount = 0.0075f;
    [Tooltip("Parte da inclinação da curva feita pelo corpo inteiro; o resto fica na coluna")]
    [Range(0f, 1f)] public float wholeBodyLean = 0.75f;
    [Tooltip("Inclinação máxima do tronco para frente/trás ao acelerar/frear (graus). 0 desliga")]
    public float maxAccelerationLean = 9f;
    [Tooltip("Graus de inclinação por m/s² de aceleração")]
    public float accelerationLeanAmount = 0.35f;
    [Tooltip("Inclinação extra do tronco para frente na disparada (graus, na velocidade máxima)")]
    public float sprintLean = 4f;
    [Tooltip("Velocidade da mola da inclinação (Hz): maior = mais seco")]
    public float frequency = 1.6f;
    [Tooltip("Amortecimento da mola: 1 = sem balanço, menor = passa do ponto e volta")]
    [Range(0.3f, 1f)] public float damping = 0.65f;
    [Tooltip("Quanto a cabeça vira para onde o personagem vai (graus, no máximo)")]
    public float maxHeadTurn = 35f;
    [Tooltip("Quanto da inclinação do tronco a cabeça desfaz para continuar olhando à frente")]
    [Range(0f, 1f)] public float headLevel = 0.55f;
    [Tooltip("Inclinação da cabeça para baixo que é normal e não precisa ser desfeita (graus)")]
    public float restingHeadPitch = 4f;

    private struct Spring
    {
        public float value, velocity;

        public void Step(float target, float frequency, float damping, float dt)
        {
            float w = 2f * Mathf.PI * frequency;
            int steps = Mathf.Max(1, Mathf.CeilToInt(dt * 120f)); // mesmo resultado em qualquer FPS
            float h = dt / steps;
            for (int i = 0; i < steps; i++)
            {
                velocity += (w * w * (target - value) - 2f * damping * w * velocity) * h;
                value += velocity * h;
            }
        }
    }

    private Transform root, hips, head, neck;
    private Transform[] spine;
    private Vector3 headForward; // frente do rosto no espaço da cabeça
    private Spring roll, pitch, headYaw;
    private float weight;

    // Chame com o personagem na pose do modelo (Awake), quando o rosto aponta para a frente da raiz
    public void Initialize(Animator animator)
    {
        root  = animator.transform;
        hips  = animator.GetBoneTransform(HumanBodyBones.Hips);
        neck  = animator.GetBoneTransform(HumanBodyBones.Neck);
        head  = animator.GetBoneTransform(HumanBodyBones.Head);
        spine = Array.FindAll(new[]
        {
            animator.GetBoneTransform(HumanBodyBones.Spine), animator.GetBoneTransform(HumanBodyBones.Chest),
            animator.GetBoneTransform(HumanBodyBones.UpperChest),
        }, b => b != null);
        if (head != null)
            headForward = Quaternion.Inverse(head.rotation) * root.forward;
    }

    public void Reset()
    {
        roll = pitch = headYaw = default;
        weight = 0f;
    }

    // yawRate: giro (graus/s); acceleration: aceleração para a frente (m/s²); sprint: 0 a 1;
    // turn: ângulo (graus) até a direção pedida; free: locomoção livre, no chão e sem golpe
    public void Apply(float dt, bool free, float yawRate, float speed, float acceleration, float sprint, float turn)
    {
        if (hips == null || spine.Length == 0)
            return;

        if (dt > 0f)
        {
            dt = Mathf.Min(dt, 0.1f);
            float rollTarget  = free ? Mathf.Clamp(-yawRate * speed * leanAmount, -maxLean, maxLean) : 0f;
            float pitchTarget = free ? Mathf.Clamp(acceleration * accelerationLeanAmount, -maxAccelerationLean, maxAccelerationLean)
                                       + sprintLean * sprint : 0f;
            // Meia-volta: olhar para trás por cima do ombro ficaria torcido, então a cabeça só antecipa curvas
            float turnTarget = free ? Mathf.Clamp(turn, -maxHeadTurn, maxHeadTurn) * Mathf.InverseLerp(170f, 110f, Mathf.Abs(turn)) : 0f;
            roll.Step(rollTarget, frequency, damping, dt);
            pitch.Step(pitchTarget, frequency, damping, dt);
            headYaw.Step(turnTarget, frequency * 1.5f, 1f, dt);
            weight = Mathf.MoveTowards(weight, free ? 1f : 0f, dt * 6f);
        }

        Vector3 up = root.up, forward = root.forward, right = root.right;

        // Corpo inteiro em torno do ponto de apoio
        Quaternion tilt = Quaternion.AngleAxis(roll.value * wholeBodyLean, forward);
        hips.SetPositionAndRotation(root.position + tilt * (hips.position - root.position), tilt * hips.rotation);

        // O resto distribuído pela coluna, de baixo para cima, para ela curvar em vez de quebrar num osso só
        Quaternion part = Quaternion.AngleAxis(headYaw.value * 0.3f / spine.Length, up)
                          * Quaternion.AngleAxis(roll.value * (1f - wholeBodyLean) / spine.Length, forward)
                          * Quaternion.AngleAxis(pitch.value / spine.Length, right);
        foreach (Transform bone in spine)
            bone.rotation = part * bone.rotation;

        if (head == null)
            return;
        // Cabeça: nivela o olhar e vira para a curva, metade no pescoço e metade na cabeça
        Vector3 gaze = head.rotation * headForward;
        float down   = Mathf.Asin(Mathf.Clamp(-Vector3.Dot(gaze, up), -1f, 1f)) * Mathf.Rad2Deg - restingHeadPitch;
        float level  = -Mathf.Clamp(down * headLevel, -20f, 30f) * weight;
        Quaternion look = Quaternion.AngleAxis(headYaw.value * 0.35f, up)
                          * Quaternion.AngleAxis(-roll.value * headLevel * 0.5f, forward)
                          * Quaternion.AngleAxis(level * 0.5f, right);
        if (neck != null)
            neck.rotation = look * neck.rotation;
        head.rotation = look * head.rotation;
    }
}
