using UnityEngine;

// Lê teclado e mouse (Input Manager clássico) num lugar só. Os outros scripts
// consultam estas propriedades em vez de chamar Input diretamente, o que facilita
// trocar as teclas, migrar para o Input System novo ou simular input em testes.
[DefaultExecutionOrder(-100)]
public class PlayerInputReader : MonoBehaviour
{
    public KeyCode jumpKey     = KeyCode.Space;
    public KeyCode sprintKey   = KeyCode.LeftShift;
    [Tooltip("Segurado: anda em vez de correr (None = só a tecla que alterna)")]
    public KeyCode walkKey     = KeyCode.None;
    [Tooltip("Alterna entre andar e correr")]
    public KeyCode walkToggleKey = KeyCode.CapsLock;
    public KeyCode dodgeKey    = KeyCode.LeftAlt;
    public KeyCode dodgeAltKey = KeyCode.LeftControl;
    [Tooltip("Pegar arma do chão, usar, agarrar e finalizar")]
    public KeyCode interactKey = KeyCode.E;
    public KeyCode dropKey     = KeyCode.G;
    [Tooltip("Arremessa a arma da mão; segurado, mira. De mãos vazias, chama a arma de volta")]
    public KeyCode throwKey    = KeyCode.F;
    [Tooltip("Trava/destrava a mira no inimigo")]
    public KeyCode lockOnKey   = KeyCode.T;
    [Tooltip("Botão do mouse que também trava a mira (2 = o do meio, -1 = nenhum)")]
    public int lockOnMouseButton = 2;
    [Tooltip("Com a mira travada: passa para o próximo inimigo")]
    public KeyCode switchTargetKey = KeyCode.Tab;
    [Tooltip("Lançador: joga o inimigo para o alto")]
    public KeyCode launcherKey = KeyCode.V;
    [Tooltip("Segurado: volta no tempo")]
    public KeyCode rewindKey = KeyCode.R;
    [Tooltip("Segurado parado ou andando: carrega o pulo. Correndo: escorrega. Pendurado: solta")]
    public KeyCode crouchKey = KeyCode.C;
    [Tooltip("Segurado: guarda. Apertado na hora do golpe: apara")]
    public KeyCode guardKey = KeyCode.Q;
    [Tooltip("Botão lateral do mouse que também levanta a guarda (-1 = nenhum)")]
    public int guardMouseButton = 3;
    public int attackMouseButton = 0;
    [Tooltip("Golpe pesado")]
    public int heavyMouseButton = 1;
    [Tooltip("Botão do mouse alternativo para esquivar (-1 = nenhum)")]
    public int dodgeMouseButton = 4;

    [Tooltip("Desligue para controlar o personagem por código (ex.: testes automatizados)")]
    public bool readHardware = true;

    public Vector2 Move { get; set; }
    // Movimento do mouse neste frame (troca de alvo com um "puxão" lateral, com a mira travada)
    public Vector2 Look { get; set; }
    public bool SprintHeld { get; set; }
    public bool WalkHeld { get; set; }
    public bool WalkTogglePressed { get; set; }
    public bool JumpPressed { get; set; }
    public bool JumpHeld { get; set; }
    public bool AttackPressed { get; set; }
    public bool HeavyPressed { get; set; }
    public bool HeavyHeld { get; set; }
    public bool GuardPressed { get; set; }
    public bool GuardHeld { get; set; }
    public bool LauncherPressed { get; set; }
    public bool LauncherHeld { get; set; }
    public bool DodgePressed { get; set; }
    public bool InteractPressed { get; set; }
    public bool DropPressed { get; set; }
    public bool ThrowPressed { get; set; }
    public bool ThrowHeld { get; set; }
    public bool LockOnPressed { get; set; }
    public bool SwitchTargetPressed { get; set; }
    public bool RewindHeld { get; set; }
    public bool CrouchPressed { get; set; }
    public bool CrouchHeld { get; set; }
    // Ligado por menus e pelo retrocesso: o personagem não recebe nenhum comando (só o retrocesso é lido)
    public bool Blocked { get; set; }
    // Tecla numérica apertada neste frame (1 = punhos, 2..9 = armas, 10 = tecla 0); 0 = nenhuma
    public int WeaponSlotPressed { get; set; }

    private void Update()
    {
        if (Blocked)
        {
            Move = Vector2.zero;
            Look = Vector2.zero;
            SprintHeld = WalkHeld = JumpHeld = CrouchHeld = HeavyHeld = LauncherHeld = GuardHeld = ThrowHeld = false;
            ClearPressed();
            if (readHardware)
                RewindHeld = Input.GetKey(rewindKey);
            return;
        }
        if (!readHardware)
            return;

        RewindHeld = Input.GetKey(rewindKey);
        Vector2 move = new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
        Move = move.sqrMagnitude > 1f ? move.normalized : move;

        // Com o cursor solto (Esc) o clique serve só para recapturar o mouse.
        bool mouseCaptured = Cursor.lockState == CursorLockMode.Locked;
        Look = mouseCaptured ? new Vector2(Input.GetAxis("Mouse X"), Input.GetAxis("Mouse Y")) : Vector2.zero;

        SprintHeld      = Input.GetKey(sprintKey) || Input.GetKey(KeyCode.RightShift);
        WalkHeld        = Input.GetKey(walkKey);
        WalkTogglePressed = Input.GetKeyDown(walkToggleKey);
        JumpPressed     = Input.GetKeyDown(jumpKey);
        JumpHeld        = Input.GetKey(jumpKey);
        CrouchPressed   = Input.GetKeyDown(crouchKey);
        CrouchHeld      = Input.GetKey(crouchKey);
        AttackPressed   = mouseCaptured && Input.GetMouseButtonDown(attackMouseButton);
        HeavyPressed    = mouseCaptured && heavyMouseButton >= 0 && Input.GetMouseButtonDown(heavyMouseButton);
        HeavyHeld       = mouseCaptured && heavyMouseButton >= 0 && Input.GetMouseButton(heavyMouseButton);
        bool guardMouse = mouseCaptured && guardMouseButton >= 0;
        GuardPressed    = Input.GetKeyDown(guardKey) || (guardMouse && Input.GetMouseButtonDown(guardMouseButton));
        GuardHeld       = Input.GetKey(guardKey) || (guardMouse && Input.GetMouseButton(guardMouseButton));
        LauncherPressed = Input.GetKeyDown(launcherKey);
        LauncherHeld    = Input.GetKey(launcherKey);
        DodgePressed    = Input.GetKeyDown(dodgeKey) || Input.GetKeyDown(dodgeAltKey) || (mouseCaptured && dodgeMouseButton >= 0 && Input.GetMouseButtonDown(dodgeMouseButton));
        InteractPressed = Input.GetKeyDown(interactKey);
        DropPressed     = Input.GetKeyDown(dropKey);
        ThrowPressed    = Input.GetKeyDown(throwKey);
        ThrowHeld       = Input.GetKey(throwKey);
        LockOnPressed   = Input.GetKeyDown(lockOnKey) || (lockOnMouseButton >= 0 && Input.GetMouseButtonDown(lockOnMouseButton));
        SwitchTargetPressed = Input.GetKeyDown(switchTargetKey);

        WeaponSlotPressed = 0;
        for (int i = 1; i <= 9; i++)
            if (Input.GetKeyDown(KeyCode.Alpha0 + i) || Input.GetKeyDown(KeyCode.Keypad0 + i))
                WeaponSlotPressed = i;
        if (Input.GetKeyDown(KeyCode.Alpha0) || Input.GetKeyDown(KeyCode.Keypad0))
            WeaponSlotPressed = 10;
    }

    private void LateUpdate()
    {
        // Os "pressed" valem por um frame só, também quando vêm de código.
        ClearPressed();
    }

    private void ClearPressed()
    {
        JumpPressed     = false;
        CrouchPressed   = false;
        AttackPressed   = false;
        HeavyPressed    = false;
        GuardPressed    = false;
        LauncherPressed = false;
        DodgePressed    = false;
        InteractPressed = false;
        DropPressed     = false;
        ThrowPressed    = false;
        LockOnPressed   = false;
        SwitchTargetPressed = false;
        WalkTogglePressed = false;
        WeaponSlotPressed = 0;
    }
}
