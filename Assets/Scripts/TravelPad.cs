using UnityEngine;

// Marco que leva o jogador a outro ponto do mapa (F). Usado para ir ao percurso de parkour e voltar.
// Não funciona durante a arena.
public class TravelPad : MonoBehaviour
{
    [Tooltip("Onde o jogador aparece, virado para a frente (Z) deste objeto")]
    public Transform destination;
    [Tooltip("Texto da ação: aparece como [F] texto")]
    public string label = "Viajar";
    public float useDistance = 2f;

    private PlayerCombat player;
    private ThirdPersonController movement;
    private PlayerInputReader input;
    private ArenaDirector arena;
    private string prompt;

    private void Start()
    {
        player = FindFirstObjectByType<PlayerCombat>();
        arena  = FindFirstObjectByType<ArenaDirector>();
        prompt = "[F] " + label;
        if (player == null || destination == null)
        {
            enabled = false;
            return;
        }
        movement = player.GetComponent<ThirdPersonController>();
        input    = player.GetComponent<PlayerInputReader>();
    }

    private void OnDisable() => CombatHUD.SetPrompt(this, null);

    private void Update()
    {
        Vector3 away = player.transform.position - transform.position;
        bool near = Mathf.Abs(away.y) < 2f && new Vector2(away.x, away.z).magnitude <= useDistance
                    && movement.IsGrounded && !player.IsBusy && (arena == null || !arena.IsRunning);
        CombatHUD.SetPrompt(this, near ? prompt : null);
        if (!near || !input.InteractPressed)
            return;
        input.InteractPressed = false;
        CombatHUD.SetPrompt(this, null);
        movement.Teleport(destination.position, Quaternion.Euler(0f, destination.eulerAngles.y, 0f));
    }
}
