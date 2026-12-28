using UnityEngine;

// Tremida de quem leva o golpe: durante a pausa do impacto o corpo do alvo vibra no lugar, e o golpe parece
// entrar nele. Corre em tempo real (a pausa quase para o tempo do jogo) e desloca só o osso do quadril, por
// cima da pose do frame, então não move o alvo de verdade nem briga com a física dele.
[DefaultExecutionOrder(20)]
public class HitShake : MonoBehaviour
{
    private struct Shake
    {
        public Transform bone;
        public Vector3 axis;
        public Vector3 clean, written;
        public float strength, duration, age;
        public bool touched;
    }

    private const float Frequency = 26f; // vai e vem por segundo

    private static HitShake instance;
    private readonly Shake[] shakes = new Shake[8];

    public static void Play(Component target, float strength, float seconds, Vector3 direction)
    {
        if (target == null || strength <= 0f || seconds <= 0f || !Application.isPlaying)
            return;
        Animator animator = target.GetComponentInChildren<Animator>();
        Transform bone = animator != null && animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.Hips) : null;
        if (bone == null)
            return;
        if (instance == null)
            instance = new GameObject("HitShake").AddComponent<HitShake>();
        instance.Add(bone, strength, seconds, direction);
    }

    private void Add(Transform bone, float strength, float seconds, Vector3 direction)
    {
        int slot = -1;
        for (int i = 0; i < shakes.Length; i++)
        {
            if (shakes[i].bone == bone)
            {
                Restore(ref shakes[i]);
                slot = i;
                break;
            }
            if (shakes[i].bone == null && slot < 0)
                slot = i;
        }
        if (slot < 0)
            slot = 0;
        // De um lado para o outro do golpe, onde a câmera costuma ver melhor
        Vector3 axis = Vector3.Cross(Vector3.up, direction);
        shakes[slot] = new Shake
        {
            bone     = bone,
            axis     = (axis.sqrMagnitude > 0.01f ? axis.normalized : Vector3.right) * 0.8f + direction.normalized * 0.6f,
            strength = strength,
            duration = seconds
        };
    }

    private void LateUpdate()
    {
        for (int i = 0; i < shakes.Length; i++)
        {
            ref Shake shake = ref shakes[i];
            if (shake.bone == null)
            {
                shake = default;
                continue;
            }
            shake.age += Time.unscaledDeltaTime;
            Vector3 now = shake.bone.localPosition;
            // Se o Animator não escreveu neste frame, o valor ainda é o deslocado: parte do limpo
            if (!shake.touched || now != shake.written)
                shake.clean = now;
            if (shake.age >= shake.duration)
            {
                shake.bone.localPosition = shake.clean;
                shake = default;
                continue;
            }
            float left  = 1f - shake.age / shake.duration;
            float wave  = Mathf.Cos(shake.age * Frequency * 2f * Mathf.PI);
            shake.bone.localPosition = shake.clean;
            shake.bone.position     += shake.axis * (wave * left * shake.strength);
            shake.written = shake.bone.localPosition;
            shake.touched = true;
        }
    }

    private static void Restore(ref Shake shake)
    {
        if (shake.bone != null && shake.touched && shake.bone.localPosition == shake.written)
            shake.bone.localPosition = shake.clean;
    }

    private void OnDisable()
    {
        for (int i = 0; i < shakes.Length; i++)
        {
            Restore(ref shakes[i]);
            shakes[i] = default;
        }
        if (instance == this)
            instance = null;
    }
}
