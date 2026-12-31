using System;
using System.Globalization;
using UnityEngine;

// Circuito de parkour contra o relógio. O tempo corre ao sair da plataforma de largada e para na chegada; cada
// ponto de controle marca a parcial, devolve um pouco de retrocesso e passa a ser o lugar para onde a queda volta.
// Sair do circuito (pelo marco, por exemplo) desiste da tentativa.
public class ParkourCourse : MonoBehaviour
{
    public enum Phase { Away, Ready, Running, Finished }

    [Serializable]
    public class Checkpoint
    {
        [Tooltip("Nome do trecho que começa aqui")]
        public string name;
        [Tooltip("Onde o jogador volta, virado para o trecho (Z)")]
        public Transform point;
        [Tooltip("Área que conta como chegada, com a base no ponto")]
        public Vector3 size = new Vector3(10f, 12f, 10f);
        [Tooltip("Acende enquanto é o próximo destino")]
        public Renderer[] lights;
    }

    [Tooltip("O primeiro é a largada e o último, a chegada")]
    public Checkpoint[] checkpoints;
    [Tooltip("Metros abaixo do último chão em que a queda volta ao ponto de controle. Dá tempo de usar o retrocesso antes")]
    public float fallDepth = 14f;
    [Tooltip("Carga de retrocesso ganha em cada ponto de controle")]
    public float rewindCharge = 25f;
    [Tooltip("Volta ao último ponto de controle")]
    public KeyCode retryKey = KeyCode.X;
    [Tooltip("Longe assim (m) de qualquer peça do circuito, a tentativa acaba")]
    public float leaveDistance = 40f;
    [Tooltip("Guarda o recorde entre partidas")]
    public bool saveRecord = true;
    public Material lit, unlit;

    private const string RecordKey = "circuito.recorde";

    private ThirdPersonController movement;
    private PlayerInputReader input;
    private TimeRewind rewind;
    private ThirdPersonCamera view;
    private Bounds area;
    private float groundHeight;
    private float[] splits, best;

    public Phase State { get; private set; }
    // Último ponto de controle alcançado
    public int Current { get; private set; }
    public float Elapsed { get; private set; }
    public int Falls { get; private set; }
    public bool IsNewRecord { get; private set; }
    public int Sections => checkpoints.Length - 1;
    public bool HasRecord => best != null;
    public float Record => best != null ? best[best.Length - 1] : 0f;

    public event Action Started;
    // Ponto alcançado e a diferença (s) para a parcial do recorde, se houver um
    public event Action<int, float?> Reached;
    public event Action Fell;

    private void Awake()
    {
        area = new Bounds(transform.position, Vector3.zero);
        foreach (Checkpoint checkpoint in checkpoints)
            area.Encapsulate(checkpoint.point.position);
        foreach (Collider part in GetComponentsInChildren<Collider>())
            area.Encapsulate(part.bounds);
        splits = new float[checkpoints.Length];
        best   = saveRecord ? Parse(PlayerPrefs.GetString(RecordKey, "")) : null;
    }

    private void Start()
    {
        movement = FindFirstObjectByType<ThirdPersonController>();
        view     = FindFirstObjectByType<ThirdPersonCamera>();
        if (movement == null)
        {
            enabled = false;
            return;
        }
        input  = movement.GetComponent<PlayerInputReader>();
        rewind = movement.GetComponent<TimeRewind>();
        ShowNext();
    }

    private void Update()
    {
        Vector3 position = movement.transform.position;
        if (area.SqrDistance(position) > leaveDistance * leaveDistance)
        {
            if (State != Phase.Away)
                Begin(Phase.Away);
            return;
        }
        if (rewind != null && rewind.IsRewinding)
            return;

        if (movement.IsGrounded)
            groundHeight = position.y;
        bool atStart = Contains(0, position);
        if (State == Phase.Running)
        {
            Elapsed += Time.deltaTime;
            if (atStart)
                Begin(Phase.Ready);     // voltou para a largada: tentativa nova
            else if (Contains(Current + 1, position))
                Reach(Current + 1);
        }
        else if (atStart)
        {
            if (State != Phase.Ready)
                Begin(Phase.Ready);
        }
        else if (State == Phase.Ready)
        {
            State = Phase.Running;
            Started?.Invoke();
        }

        if (position.y < groundHeight - fallDepth)
        {
            if (State == Phase.Running)
                Falls++;
            Fell?.Invoke();
            ReturnToCheckpoint();
        }
        else if (State != Phase.Away && input.readHardware && !input.Blocked && !GameMenu.IsOpen && Input.GetKeyDown(retryKey))
            ReturnToCheckpoint();
    }

    public void ReturnToCheckpoint()
    {
        Transform point = checkpoints[Current].point;
        movement.Teleport(point.position + Vector3.up * 0.05f, Quaternion.Euler(0f, point.eulerAngles.y, 0f));
        groundHeight = point.position.y;
        if (view != null)
            view.SnapBehindTarget();
    }

    private void Begin(Phase phase)
    {
        State   = phase;
        Current = 0;
        Elapsed = 0f;
        Falls   = 0;
        IsNewRecord = false;
        ShowNext();
    }

    private void Reach(int index)
    {
        Current       = index;
        splits[index] = Elapsed;
        float? difference = best != null ? Elapsed - best[index] : (float?)null;
        if (rewind != null)
            rewind.AddCharge(rewindCharge);
        if (index == checkpoints.Length - 1)
            Finish();
        ShowNext();
        Reached?.Invoke(index, difference);
    }

    private void Finish()
    {
        State       = Phase.Finished;
        IsNewRecord = best == null || Elapsed < Record;
        if (!IsNewRecord)
            return;
        best = (float[])splits.Clone();
        if (!saveRecord)
            return;
        PlayerPrefs.SetString(RecordKey, string.Join(";", Array.ConvertAll(best, t => t.ToString("R", CultureInfo.InvariantCulture))));
        PlayerPrefs.Save();
    }

    // Só vale um recorde com uma parcial por ponto: mudando o circuito, ele recomeça
    private float[] Parse(string text)
    {
        string[] parts = text.Split(';');
        if (parts.Length != checkpoints.Length)
            return null;
        var times = new float[parts.Length];
        for (int i = 0; i < parts.Length; i++)
            if (!float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out times[i]))
                return null;
        return times;
    }

    private bool Contains(int index, Vector3 position)
    {
        if (index >= checkpoints.Length)
            return false;
        Checkpoint checkpoint = checkpoints[index];
        Vector3 local = Quaternion.Inverse(checkpoint.point.rotation) * (position - checkpoint.point.position);
        return Mathf.Abs(local.x) <= checkpoint.size.x * 0.5f && Mathf.Abs(local.z) <= checkpoint.size.z * 0.5f
               && local.y > -0.5f && local.y <= checkpoint.size.y;
    }

    private void ShowNext()
    {
        for (int i = 0; i < checkpoints.Length; i++)
            foreach (Renderer part in checkpoints[i].lights)
                part.sharedMaterial = i == Current + 1 ? lit : unlit;
    }

    public static string Format(float seconds)
    {
        int hundredths = Mathf.FloorToInt(seconds * 100f);
        return $"{hundredths / 6000}:{hundredths / 100 % 60:00},{hundredths % 100:00}";
    }

    private void OnDrawGizmosSelected()
    {
        if (checkpoints == null)
            return;
        Gizmos.color = Color.green;
        foreach (Checkpoint checkpoint in checkpoints)
        {
            if (checkpoint.point == null)
                continue;
            Gizmos.matrix = Matrix4x4.TRS(checkpoint.point.position, checkpoint.point.rotation, Vector3.one);
            Gizmos.DrawWireCube(Vector3.up * checkpoint.size.y * 0.5f, checkpoint.size);
        }
    }
}
