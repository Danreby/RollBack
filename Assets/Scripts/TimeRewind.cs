using System;
using UnityEngine;

// Retrocesso, a mecânica que dá nome ao jogo: segurando R o mundo congela e o player refaz o caminho
// dos últimos segundos de trás para frente, recuperando a vida que tinha. Caído sem vida, desfaz a morte.
//
// Só o player volta. Enquanto o tempo corre, guarda amostras de posição, rotação, vida e da pose do
// modelo visível (depois de todos os ajustes de pose). No retrocesso essas poses substituem a do frame, e ao
// soltar a pose gravada se mistura com a da animação por um instante.
//
// A carga vem de acertar golpes e de esquivar na hora certa.
[DefaultExecutionOrder(85)] // depois da pose final do modelo (80), antes das armas (90) e do cabelo (100)
[RequireComponent(typeof(PlayerCombat), typeof(Health))]
public class TimeRewind : MonoBehaviour
{
    [Tooltip("Quantos segundos de jogo dá para voltar")]
    public float maxSeconds = 4f;
    [Tooltip("Velocidade da volta (segundos gravados por segundo real)")]
    public float playbackSpeed = 2.5f;

    [Header("Carga")]
    public float maxCharge = 100f;
    public float startCharge = 50f;
    [Tooltip("Carga gasta por segundo gravado")]
    public float chargePerSecond = 25f;
    [Tooltip("Carga ganha por ponto de dano causado")]
    public float chargePerDamage = 0.25f;
    public float perfectDodgeCharge = 20f;

    [Header("Desfazer a morte")]
    [Tooltip("Volta no mínimo este tempo (s), mesmo com um toque rápido; a carga precisa cobrir")]
    public float minimumUndo = 1f;
    [Tooltip("Tempo (s) sem poder apanhar depois de voltar")]
    public float safeTime = 0.6f;

    private const float SampleInterval = 1f / 30f;
    private const float BlendTime = 0.2f;
    private const int BoneCount = (int)HumanBodyBones.LastBone;

    private class Sample
    {
        public float time;
        public float health;
        public Vector3 position;
        public Quaternion rotation;
        public readonly PoseData pose = new PoseData();
    }

    private class PoseData
    {
        public Vector3 hips;                // no espaço do player
        public Quaternion hipsRotation;
        public readonly Quaternion[] bones = new Quaternion[BoneCount]; // rotação local
        public readonly Vector3[] hands = new Vector3[2];               // mãos do esqueleto (seguram as armas)
        public readonly Quaternion[] handRotations = new Quaternion[2];
    }

    private PlayerCombat combat;
    private ThirdPersonController movement;
    private PlayerInputReader input;
    private Health health;
    private readonly Transform[] bones = new Transform[BoneCount];
    private readonly Transform[] sourceHands = new Transform[2];
    private Transform hips;

    private Sample[] samples;
    private int first, count;
    private float cursor;        // instante gravado em que o player está
    private float undoUntil;     // desfazendo a morte: só para depois deste instante
    private readonly PoseData shown = new PoseData();
    private float blend;
    private bool mustRelease;    // R segurado até o fim: só volta de novo depois de soltar

    public float Charge { get; private set; }
    public float NormalizedCharge => maxCharge > 0f ? Charge / maxCharge : 0f;
    public bool IsRewinding { get; private set; }
    public bool CanRewind => !IsRewinding && count > 1 && isActiveAndEnabled
                             && Charge >= (health.IsDead ? minimumUndo * chargePerSecond : 1f);
    // Caído sem vida, mas com carga para voltar
    public bool CanUndoDeath => health.IsDead && CanRewind;

    public event Action Started;
    public event Action Ended;

    private void Awake()
    {
        combat   = GetComponent<PlayerCombat>();
        movement = GetComponent<ThirdPersonController>();
        input    = GetComponent<PlayerInputReader>();
        health   = GetComponent<Health>();
        Charge   = Mathf.Min(startCharge, maxCharge);

        samples = new Sample[Mathf.CeilToInt(maxSeconds / SampleInterval) + 2];
        for (int i = 0; i < samples.Length; i++)
            samples[i] = new Sample();

        Animator skeleton = GetComponent<Animator>();
        var retarget      = GetComponentInChildren<HumanoidRetarget>();
        Animator body     = retarget != null ? retarget.GetComponent<Animator>() : skeleton;
        if (body == null || !body.isHuman)
            return;
        for (int i = 0; i < BoneCount; i++)
            bones[i] = body.GetBoneTransform((HumanBodyBones)i);
        hips = bones[(int)HumanBodyBones.Hips];
        if (skeleton != null && skeleton != body && skeleton.isHuman)
        {
            sourceHands[0] = skeleton.GetBoneTransform(HumanBodyBones.LeftHand);
            sourceHands[1] = skeleton.GetBoneTransform(HumanBodyBones.RightHand);
        }
    }

    private void OnEnable()
    {
        combat.HitLanded     += OnHitLanded;
        combat.PerfectDodged += OnPerfectDodged;
        health.Revived       += Forget;
        if (movement != null)
            movement.Teleported += OnTeleported;
    }

    private void OnDisable()
    {
        if (IsRewinding)
            Stop();
        combat.HitLanded     -= OnHitLanded;
        combat.PerfectDodged -= OnPerfectDodged;
        health.Revived       -= Forget;
        if (movement != null)
            movement.Teleported -= OnTeleported;
    }

    private void OnHitLanded(DamageInfo info, Health target) => AddCharge(info.amount * chargePerDamage);
    private void OnPerfectDodged() => AddCharge(perfectDodgeCharge);

    public void AddCharge(float amount)
    {
        Charge = Mathf.Clamp(Charge + amount, 0f, maxCharge);
    }

    // Levado para outro lugar (caiu do mapa, partida nova): o caminho antigo não vale mais
    private void OnTeleported()
    {
        if (!IsRewinding)
            Forget();
    }

    private void Forget()
    {
        first = 0;
        count = 0;
    }

    private Sample At(int index) => samples[(first + index) % samples.Length];

    private void Update()
    {
        bool held = input != null && input.RewindHeld;
        if (!held)
            mustRelease = false;
        if (!IsRewinding)
        {
            // Parado por outro motivo (pausa, fim de partida): não começa
            if (!held || mustRelease || !CanRewind || HitStop.IsFrozen)
                return;
            Begin();
        }

        float step   = Mathf.Min(Time.unscaledDeltaTime, 0.05f) * playbackSpeed;
        float oldest = At(0).time;
        float next   = Mathf.Max(cursor - step, oldest);
        if (chargePerSecond > 0f)
            next = Mathf.Max(next, cursor - Charge / chargePerSecond);
        AddCharge(-(cursor - next) * chargePerSecond);
        cursor = next;

        while (count > 2 && At(count - 2).time >= cursor)
            count--;
        Sample b = At(count - 1), a = At(count - 2);
        float t = Mathf.InverseLerp(a.time, b.time, cursor);
        movement.Teleport(Vector3.Lerp(a.position, b.position, t), Quaternion.Slerp(a.rotation, b.rotation, t));
        Mix(a.pose, b.pose, t, shown);
        // Voltar nunca tira vida
        health.Restore(Mathf.Max(health.Current, Mathf.Lerp(a.health, b.health, t)));

        bool finished = cursor <= oldest + 1e-4f || Charge <= 0.001f;
        if (finished || (!held && cursor <= undoUntil))
            Stop();
    }

    private void Begin()
    {
        cursor      = At(count - 1).time;
        undoUntil   = health.IsDead ? cursor - minimumUndo : float.MaxValue;
        IsRewinding = true;
        input.Blocked = true;
        HitStop.SetFrozen(this, true);
        combat.ResetAction();
        Started?.Invoke();
    }

    private void Stop()
    {
        IsRewinding   = false;
        mustRelease   = true;
        blend         = 1f;
        input.Blocked = false;
        HitStop.SetFrozen(this, false);
        combat.ResetAction();
        combat.GrantInvulnerability(safeTime);
        Ended?.Invoke();
    }

    private void LateUpdate()
    {
        if (hips == null)
            return;
        if (IsRewinding)
        {
            Apply(shown, 1f);
            return;
        }
        if (blend > 0f)
        {
            blend = Mathf.MoveTowards(blend, 0f, Time.deltaTime / BlendTime);
            Apply(shown, Mathf.SmoothStep(0f, 1f, blend));
        }
        Record();
    }

    // Sem vida não grava: a última amostra é sempre de um momento em que dava para continuar
    private void Record()
    {
        if (Time.deltaTime <= 0f || health.IsDead || (count > 0 && Time.time - At(count - 1).time < SampleInterval))
            return;
        if (count == samples.Length)
        {
            first = (first + 1) % samples.Length;
            count--;
        }
        Sample sample   = At(count++);
        sample.time     = Time.time;
        sample.health   = health.Current;
        sample.position = transform.position;
        sample.rotation = transform.rotation;
        Capture(sample.pose);
    }

    private void Capture(PoseData pose)
    {
        Quaternion toLocal = Quaternion.Inverse(transform.rotation);
        pose.hips         = toLocal * (hips.position - transform.position);
        pose.hipsRotation = toLocal * hips.rotation;
        for (int i = 1; i < BoneCount; i++)
            if (bones[i] != null)
                pose.bones[i] = bones[i].localRotation;
        for (int i = 0; i < 2; i++)
            if (sourceHands[i] != null)
            {
                pose.hands[i]         = toLocal * (sourceHands[i].position - transform.position);
                pose.handRotations[i] = toLocal * sourceHands[i].rotation;
            }
    }

    private void Mix(PoseData a, PoseData b, float t, PoseData result)
    {
        result.hips         = Vector3.Lerp(a.hips, b.hips, t);
        result.hipsRotation = Quaternion.Slerp(a.hipsRotation, b.hipsRotation, t);
        for (int i = 1; i < BoneCount; i++)
            if (bones[i] != null)
                result.bones[i] = Quaternion.Slerp(a.bones[i], b.bones[i], t);
        for (int i = 0; i < 2; i++)
            if (sourceHands[i] != null)
            {
                result.hands[i]         = Vector3.Lerp(a.hands[i], b.hands[i], t);
                result.handRotations[i] = Quaternion.Slerp(a.handRotations[i], b.handRotations[i], t);
            }
    }

    private void Apply(PoseData pose, float weight)
    {
        Vector3 origin      = transform.position;
        Quaternion rotation = transform.rotation;
        hips.SetPositionAndRotation(Vector3.Lerp(hips.position, origin + rotation * pose.hips, weight),
                                    Quaternion.Slerp(hips.rotation, rotation * pose.hipsRotation, weight));
        for (int i = 1; i < BoneCount; i++)
            if (bones[i] != null)
                bones[i].localRotation = Quaternion.Slerp(bones[i].localRotation, pose.bones[i], weight);
        for (int i = 0; i < 2; i++)
            if (sourceHands[i] != null)
                sourceHands[i].SetPositionAndRotation(
                    Vector3.Lerp(sourceHands[i].position, origin + rotation * pose.hands[i], weight),
                    Quaternion.Slerp(sourceHands[i].rotation, rotation * pose.handRotations[i], weight));
    }
}
