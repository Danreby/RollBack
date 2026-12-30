using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Pausa (Esc), com opções e controles, e a tela de fim da arena. Montado por código, como o HUD.
// Aberto, para o tempo (HitStop), solta o mouse (ThirdPersonCamera) e bloqueia os comandos do personagem.
[DefaultExecutionOrder(-110)] // antes da leitura do teclado: o Esc e o clique do menu não chegam ao jogo
public class GameMenu : MonoBehaviour
{
    private const float ColumnWidth = 420f;

    private static readonly string[,] Controls =
    {
        { "WASD", "mover" },
        { "Shift", "disparar" },
        { "Caps Lock", "alternar entre andar e correr" },
        { "Espaço", "pular, e de novo no ar" },
        { "WASD pendurado", "ir de um apoio a outro; Espaço vai na hora" },
        { "Câmera para fora", "pendurado: ele olha para lá e o Espaço salta" },
        { "Espaço num obstáculo", "passar por cima ou subir" },
        { "C (segurar)", "carregar um pulo alto" },
        { "Shift + C", "escorregar; no ar, segure C para cair deslizando" },
        { "C pendurado", "soltar e agarrar o apoio de baixo" },
        { "W e S (barra, cipó)", "alternar no ritmo para balançar; Espaço solta" },
        { "Shift + W / S no cipó", "subir ou descer; a câmera vira o balanço" },
        { "Clique", "golpe leve; pare um instante no 2º e o combo muda" },
        { "Botão direito", "golpe pesado; no ar, golpe de queda" },
        { "Botão direito (segurar)", "carregar o golpe" },
        { "Até o alvo + direito", "estocada; no ar, com a espada, mergulho" },
        { "Para trás + direito", "lançador" },
        { "V", "lançador; segurando, você sobe junto" },
        { "Espaço num inimigo", "no ar, pisar nele e subir de novo" },
        { "Shift + clique", "investida" },
        { "Q / botão lateral", "defender; na hora do golpe, aparar e atordoar" },
        { "Alt ou Ctrl", "esquivar, também no ar; na hora do golpe, esquiva perfeita" },
        { "R (segurar)", "voltar no tempo" },
        { "Botão do meio / T", "travar a mira" },
        { "Tab", "trocar de alvo" },
        { "E", "pegar, usar, finalizar ou agarrar (sem arma)" },
        { "F", "jogar a arma; segurando, mirar. De mãos vazias, chamá-la de volta" },
        { "G", "largar a arma" },
        { "1 a 9 e 0", "trocar de arma" },
        { "Scroll", "aproximar a câmera" },
        { "F2", "modo de animação" },
    };

    private static GameMenu instance;
    private static int closedFrame = -10;

    private PlayerInputReader input;
    private TimeRewind rewind;
    private ArenaDirector arena;
    private RectTransform canvas;
    private GameObject pausePanel, resultPanel;
    private Button resumeButton, leaveButton, retryButton;
    private Text resultWave, resultDetails, resultRecord;

    public static bool Exists => instance != null;
    public static bool IsOpen => instance != null && (instance.pausePanel.activeSelf || instance.resultPanel.activeSelf);
    public static bool JustClosed => Time.frameCount - closedFrame <= 1;

    public bool IsPaused => pausePanel.activeSelf;

    private void Awake()
    {
        instance    = this;
        closedFrame = -10;
        input  = FindFirstObjectByType<PlayerInputReader>();
        arena  = FindFirstObjectByType<ArenaDirector>();
        rewind = FindFirstObjectByType<TimeRewind>();
        if (EventSystem.current == null && FindFirstObjectByType<EventSystem>() == null)
            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule)).transform.SetParent(transform, false);

        canvas = UiKit.Canvas("Menu Canvas", transform, 50, true);
        BuildPause();
        BuildResult();
        pausePanel.SetActive(false);
        resultPanel.SetActive(false);
    }

    private void OnEnable()
    {
        if (arena != null)
            arena.Finished += ShowResult;
    }

    private void OnDisable()
    {
        if (arena != null)
            arena.Finished -= ShowResult;
        HitStop.SetFrozen(this, false);
        PlayerPrefs.Save();
    }

    private void OnDestroy()
    {
        if (instance == this)
            instance = null;
    }

    private void Update()
    {
        if (!Input.GetKeyDown(KeyCode.Escape))
            return;
        if (IsPaused)
            Resume();
        else
            Pause();
    }

    // ---- Ações ----

    public void Pause()
    {
        if (IsOpen || (rewind != null && rewind.IsRewinding))
            return;
        leaveButton.interactable = arena != null && arena.IsRunning;
        Open(pausePanel, resumeButton);
    }

    public void Resume()
    {
        if (!IsPaused)
            return;
        PlayerPrefs.Save();
        Close(pausePanel);
    }

    private void ShowResult()
    {
        resultWave.text    = "Onda " + arena.Wave;
        int score = StyleMeter.Active != null ? StyleMeter.Active.Score : 0;
        resultDetails.text = $"{arena.Kills} {(arena.Kills == 1 ? "inimigo derrotado" : "inimigos derrotados")}\nMaior combo: {arena.BestCombo}     Pontos: {score}";
        resultRecord.text  = arena.IsNewRecord ? "Novo recorde!" : $"Recorde: onda {arena.RecordWave}, {arena.RecordKills} inimigos";
        resultRecord.color = arena.IsNewRecord ? UiKit.Accent : new Color(1f, 1f, 1f, 0.7f);
        Open(resultPanel, retryButton);
    }

    private void Open(GameObject panel, Button first)
    {
        panel.SetActive(true);
        HitStop.SetFrozen(this, true);
        if (input != null)
            input.Blocked = true;
        if (EventSystem.current != null)
            EventSystem.current.SetSelectedGameObject(first.gameObject);
    }

    private void Close(GameObject panel)
    {
        panel.SetActive(false);
        closedFrame = Time.frameCount;
        HitStop.SetFrozen(this, false);
        if (input != null)
            input.Blocked = false;
    }

    private void Restart()
    {
        Close(pausePanel);
        HitStop.ResetAll();
        SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
    }

    private void LeaveArena(GameObject panel)
    {
        Close(panel);
        arena.Leave();
    }

    private static void Quit()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    // ---- Montagem ----

    private RectTransform BuildPanel(string panelName)
    {
        Image shade = UiKit.Box(panelName, canvas, new Color(0.02f, 0.03f, 0.05f, 0.82f));
        shade.raycastTarget = true;
        return UiKit.Fill(shade);
    }

    private void BuildPause()
    {
        RectTransform panel = BuildPanel("Pause");
        pausePanel = panel.gameObject;
        var top = new Vector2(0.5f, 1f);
        const float left = -340f, right = 300f;

        UiKit.Place(UiKit.Label("Title", panel, "Pausa", 72, TextAnchor.UpperLeft, Color.white), top, new Vector2(left, -120f), new Vector2(ColumnWidth, 90f));
        float y = -240f;
        resumeButton = AddButton(panel, "Continuar", Resume, left, ref y);
        AddButton(panel, "Recomeçar", Restart, left, ref y);
        leaveButton  = AddButton(panel, "Sair da arena", () => LeaveArena(pausePanel), left, ref y);
        AddButton(panel, "Sair do jogo", Quit, left, ref y);

        y -= 26f;
        AddSlider(panel, "Sensibilidade do mouse", 0.2f, 3f, GameSettings.Sensitivity, GameSettings.SetSensitivity, left, ref y);
        AddSlider(panel, "Volume", 0f, 1f, GameSettings.Volume, GameSettings.SetVolume, left, ref y);
        AddSlider(panel, "Tremor da câmera", 0f, 1f, GameSettings.Shake, GameSettings.SetShake, left, ref y);
        AddSlider(panel, "Efeito de velocidade", 0f, 1f, GameSettings.SpeedEffect, GameSettings.SetSpeedEffect, left, ref y);

        UiKit.Place(UiKit.Label("Controls", panel, "Controles", 34, TextAnchor.UpperLeft, UiKit.Accent), top, new Vector2(right, -240f), new Vector2(620f, 44f));
        y = -296f;
        for (int i = 0; i < Controls.GetLength(0); i++, y -= 25f)
        {
            UiKit.Place(UiKit.Label("Key", panel, Controls[i, 0], 21, TextAnchor.UpperLeft, Color.white), top, new Vector2(right, y), new Vector2(620f, 30f));
            Text action = UiKit.Label("Action", panel, Controls[i, 1], 21, TextAnchor.UpperLeft, new Color(1f, 1f, 1f, 0.7f));
            UiKit.Place(action, top, new Vector2(right + 250f, y), new Vector2(620f, 30f));
        }
    }

    private void BuildResult()
    {
        RectTransform panel = BuildPanel("Result");
        resultPanel = panel.gameObject;
        var top = new Vector2(0.5f, 1f);
        UiKit.Place(UiKit.Label("Title", panel, "Fim da arena", 36, TextAnchor.UpperCenter, new Color(1f, 1f, 1f, 0.7f)), top, new Vector2(0f, -210f), new Vector2(900f, 50f));
        resultWave = UiKit.Label("Wave", panel, "", 130, TextAnchor.UpperCenter, Color.white);
        UiKit.Place(resultWave, top, new Vector2(0f, -260f), new Vector2(900f, 150f));
        resultDetails = UiKit.Label("Details", panel, "", 32, TextAnchor.UpperCenter, Color.white);
        UiKit.Place(resultDetails, top, new Vector2(0f, -440f), new Vector2(900f, 90f));
        resultRecord = UiKit.Label("Record", panel, "", 34, TextAnchor.UpperCenter, Color.white);
        UiKit.Place(resultRecord, top, new Vector2(0f, -550f), new Vector2(900f, 50f));
        float y = -650f;
        retryButton = AddButton(panel, "Tentar de novo", () => { Close(resultPanel); arena.Retry(); }, 0f, ref y);
        AddButton(panel, "Voltar ao treino", () => LeaveArena(resultPanel), 0f, ref y);
    }

    private static Button AddButton(RectTransform panel, string label, UnityEngine.Events.UnityAction action, float x, ref float y)
    {
        Button button = UiKit.Button(panel, label, action);
        UiKit.Place(button, new Vector2(0.5f, 1f), new Vector2(x, y), new Vector2(ColumnWidth, 56f));
        y -= 66f;
        return button;
    }

    private static void AddSlider(RectTransform panel, string label, float min, float max, float value, System.Action<float> changed, float x, ref float y)
    {
        Slider slider = UiKit.Slider(panel, label, min, max, value, changed);
        UiKit.Place(slider.transform.parent, new Vector2(0.5f, 1f), new Vector2(x, y), new Vector2(ColumnWidth, 60f));
        y -= 76f;
    }
}
