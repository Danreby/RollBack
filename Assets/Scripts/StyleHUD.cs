using UnityEngine;
using UnityEngine.UI;

// Medidor de estilo na tela, à direita: letra grande da nota, barra até a próxima e o nome das últimas ações.
// Fica no objeto do HUD. Lê tudo do StyleMeter do player.
public class StyleHUD : MonoBehaviour
{
    public StyleMeter meter;

    private static readonly string[] Names = { "Discreto", "Certeiro", "Brutal", "Arrasador", "Sanguinário", "Selvagem", "Supremo" };
    private static readonly Color[] Colors =
    {
        new Color(0.72f, 0.77f, 0.82f), new Color(0.55f, 0.85f, 1f), new Color(0.5f, 1f, 0.6f), new Color(1f, 0.85f, 0.35f),
        new Color(1f, 0.55f, 0.2f), new Color(1f, 0.3f, 0.25f), new Color(1f, 0.25f, 0.6f)
    };

    private const int Lines = 4;
    private const float LineTime = 1.9f, LineHeight = 32f;

    private class Line
    {
        public Text text;
        public CanvasGroup group;
        public float age = 999f;
        public float slot;
        public int repeats;
        public string action;
    }

    private Canvas canvasView;
    private CanvasGroup group;
    private Text letter, title;
    private Image fill, flash;
    private readonly Line[] lines = new Line[Lines]; // 0 = a mais nova
    private float punch, shownFill, flashAlpha, drop;

    private void Awake()
    {
        RectTransform canvas = UiKit.Canvas("Style Canvas", transform, 12, false);
        canvasView = canvas.GetComponent<Canvas>();
        var root = new GameObject("Style", typeof(RectTransform), typeof(CanvasGroup)).GetComponent<RectTransform>();
        root.SetParent(canvas, false);
        var corner = new Vector2(1f, 1f);
        UiKit.Place(root, corner, new Vector2(-48f, -28f), new Vector2(420f, 360f));
        group = root.GetComponent<CanvasGroup>();
        group.alpha = 0f;

        flash = UiKit.Box("Flash", root, Color.clear);
        UiKit.Place(flash, corner, new Vector2(10f, -14f), new Vector2(330f, 112f));
        letter = UiKit.Label("Letter", root, "D", 128, TextAnchor.MiddleRight, Colors[0]);
        letter.fontStyle = FontStyle.BoldAndItalic;
        UiKit.Place(letter, corner, new Vector2(-6f, 0f), new Vector2(400f, 140f));
        title = UiKit.Label("Title", root, "", 26, TextAnchor.MiddleRight, Color.white);
        title.fontStyle = FontStyle.Italic;
        UiKit.Place(title, corner, new Vector2(-6f, -138f), new Vector2(400f, 32f));
        Image track = UiKit.Box("Track", root, UiKit.Track);
        UiKit.Place(track, corner, new Vector2(0f, -176f), new Vector2(260f, 12f));
        fill = UiKit.Box("Fill", track.transform, Color.white);
        UiKit.Fill(fill, 2f).pivot = new Vector2(1f, 0.5f);

        for (int i = 0; i < Lines; i++)
        {
            Text text = UiKit.Label("Action", root, "", 24, TextAnchor.MiddleRight, Color.white);
            UiKit.Place(text, corner, new Vector2(0f, LineY(i)), new Vector2(420f, 30f));
            lines[i] = new Line { text = text, group = text.gameObject.AddComponent<CanvasGroup>(), slot = i };
            lines[i].group.alpha = 0f;
        }
    }

    private static float LineY(float slot) => -200f - slot * LineHeight;

    private void OnEnable()
    {
        if (meter == null)
            meter = FindFirstObjectByType<StyleMeter>();
        if (meter == null)
            return;
        meter.ActionScored += OnAction;
        meter.RankChanged  += OnRank;
        ShowRank(meter.Rank);
    }

    private void OnDisable()
    {
        if (meter == null)
            return;
        meter.ActionScored -= OnAction;
        meter.RankChanged  -= OnRank;
    }

    private void OnAction(string action, float yield)
    {
        punch = Mathf.Max(punch, 0.1f);
        // O mesmo golpe em seguida (duas janelas, dois inimigos) conta na linha que já está lá
        Line newest = lines[0];
        if (newest.action == action && newest.age < 0.6f)
        {
            newest.repeats++;
            newest.age = 0.1f;
            newest.text.text = $"{action}  x{newest.repeats + 1}";
            return;
        }
        Line line = lines[Lines - 1];
        for (int i = Lines - 1; i > 0; i--)
            lines[i] = lines[i - 1];
        lines[0]     = line;
        line.action  = action;
        line.repeats = 0;
        line.age     = 0f;
        line.slot    = 0f;
        line.text.text  = action;
        // Repetido demais: aparece apagado, para dar a dica de variar
        line.text.color = yield >= 0.99f ? Color.white : new Color(1f, 1f, 1f, Mathf.Lerp(0.35f, 0.8f, yield));
    }

    private void OnRank(int rank, bool up)
    {
        ShowRank(rank);
        shownFill = up ? 0f : 1f;
        if (up)
        {
            punch      = 0.55f;
            flashAlpha = 0.5f;
        }
        else
            drop = 1f;
    }

    private void ShowRank(int rank)
    {
        letter.text  = StyleMeter.Letters[rank];
        letter.color = Colors[rank];
        title.text   = Names[rank];
        title.color  = Colors[rank];
        fill.color   = Colors[rank];
    }

    private void LateUpdate()
    {
        canvasView.enabled = !GameMenu.IsOpen;
        if (meter == null)
            return;
        float dt = Time.unscaledDeltaTime;
        bool visible = meter.IsActive;
        group.alpha = Mathf.MoveTowards(group.alpha, visible ? 1f : 0f, dt * (visible ? 9f : 2f));

        // Entra grande e assenta; caindo, escorrega para baixo e volta
        punch = Mathf.Lerp(punch, 0f, 1f - Mathf.Exp(-11f * dt));
        drop  = Mathf.MoveTowards(drop, 0f, dt * 3.5f);
        flashAlpha = Mathf.MoveTowards(flashAlpha, 0f, dt * 2.2f);
        letter.rectTransform.localScale = Vector3.one * (1f + punch);
        letter.rectTransform.anchoredPosition = new Vector2(-6f, -26f * drop * drop);
        Color c = letter.color;
        flash.color = new Color(c.r, c.g, c.b, flashAlpha * 0.5f);
        shownFill = Mathf.Lerp(shownFill, meter.Progress, 1f - Mathf.Exp(-14f * dt));
        fill.rectTransform.localScale = new Vector3(shownFill, 1f, 1f);

        for (int i = 0; i < Lines; i++)
        {
            Line line = lines[i];
            line.age += dt;
            line.slot = Mathf.Lerp(line.slot, i, 1f - Mathf.Exp(-16f * dt));
            float enter = Mathf.Clamp01(line.age / 0.12f);
            line.group.alpha = Mathf.Min(enter, Mathf.Clamp01((LineTime - line.age) / 0.35f)) * (1f - i * 0.16f);
            line.text.rectTransform.anchoredPosition = new Vector2(40f * (1f - enter) * (1f - enter), LineY(line.slot));
        }
    }
}
