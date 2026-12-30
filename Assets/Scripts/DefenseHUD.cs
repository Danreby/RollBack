using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// Parte da defesa no HUD, montada por código (UiKit): a energia sob a vida do player, a postura sob a vida
// de cada inimigo e o aviso de finalizar em cima de quem está aberto.
public class DefenseHUD : MonoBehaviour
{
    [Tooltip("As barras de postura aparecem até esta distância (a mesma das barras de vida)")]
    public float barRange = 30f;

    private static readonly Color EnergyColor = new Color(1f, 0.72f, 0.28f);
    private static readonly Color PostureColor = new Color(1f, 0.8f, 0.35f);

    private class PostureBar
    {
        public EnemyPosture posture;
        public RectTransform root, fill;
        public Image image;
    }

    private RectTransform canvasRect;
    private Canvas canvas;
    private RectTransform energyFill, energyTrail;
    private Image energyImage, energyTrack;
    private Text prompt;
    private Text parryLabel;
    private readonly List<PostureBar> bars = new List<PostureBar>();
    private CombatEnergy energy;
    private PlayerDefense defense;
    private Finisher finisher;
    private Grapple grapple;
    private float trailValue = 1f;
    private float parryAt = -99f;
    private float breakAt = -99f;

    private void Awake()
    {
        canvasRect = UiKit.Canvas("Defense Canvas", transform, 12, false);
        canvas     = canvasRect.GetComponent<Canvas>();

        // Abaixo da vida (-110) e da carga do retrocesso (-134)
        var topLeft = new Vector2(0f, 1f);
        energyTrack = UiKit.Box("Energy", canvasRect, UiKit.Track);
        UiKit.Place(energyTrack, topLeft, new Vector2(28f, -152f), new Vector2(330f, 12f));
        Image trail = UiKit.Box("Trail", energyTrack.transform, new Color(1f, 1f, 1f, 0.6f));
        energyTrail = Bar(trail);
        energyImage = UiKit.Box("Fill", energyTrack.transform, EnergyColor);
        energyFill  = Bar(energyImage);
        Text key = UiKit.Label("Key", canvasRect, "V", 20, TextAnchor.MiddleLeft, EnergyColor);
        UiKit.Place(key, topLeft, new Vector2(368f, -146f), new Vector2(40f, 24f));

        prompt = UiKit.Label("Finish", canvasRect, "[F] Finalizar", 28, TextAnchor.MiddleCenter, UiKit.Accent);
        UiKit.Place(prompt, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(300f, 40f));
        prompt.enabled = false;

        parryLabel = UiKit.Label("Parry", canvasRect, "", 30, TextAnchor.MiddleCenter, UiKit.Accent);
        UiKit.Place(parryLabel, new Vector2(0.5f, 0.5f), new Vector2(0f, -330f), new Vector2(700f, 60f));
        parryLabel.enabled = false;
    }

    private static RectTransform Bar(Image image)
    {
        RectTransform rect = UiKit.Fill(image, 2f);
        rect.pivot = new Vector2(0f, 0.5f);
        return rect;
    }

    private void Start()
    {
        PlayerCombat player = FindFirstObjectByType<PlayerCombat>();
        if (player == null)
            return;
        energy   = player.GetComponent<CombatEnergy>();
        defense  = player.GetComponent<PlayerDefense>();
        finisher = player.GetComponent<Finisher>();
        grapple  = player.GetComponent<Grapple>();
        if (defense != null)
        {
            defense.Parried     += OnParried;
            defense.GuardBroken += OnGuardBroken;
        }
    }

    private void OnDestroy()
    {
        if (defense != null)
        {
            defense.Parried     -= OnParried;
            defense.GuardBroken -= OnGuardBroken;
        }
    }

    private void OnParried(DamageInfo info) => parryAt = Time.unscaledTime;
    private void OnGuardBroken() => breakAt = Time.unscaledTime;

    private void LateUpdate()
    {
        canvas.enabled = !GameMenu.IsOpen;
        if (!canvas.enabled)
            return;
        UpdateEnergy(Time.unscaledDeltaTime);
        UpdateParryLabel();
        Camera cam = Camera.main;
        if (cam == null)
            return;
        UpdatePostures(cam);
        UpdatePrompt(cam);
    }

    private void UpdateEnergy(float dt)
    {
        if (energy == null)
            return;
        float value = energy.Normalized;
        trailValue = value > trailValue ? value : Mathf.MoveTowards(trailValue, value, dt * 0.7f);
        energyFill.localScale  = new Vector3(value, 1f, 1f);
        energyTrail.localScale = new Vector3(trailValue, 1f, 1f);
        // Faltou energia (golpe pesado cansado ou guarda quebrada): o fundo pisca em vermelho
        float denied = Mathf.Clamp01(1f - (Time.unscaledTime - energy.LastDeniedTime) / 0.6f);
        energyTrack.color = Color.Lerp(UiKit.Track, UiKit.Danger, denied);
        // Pouca energia: um golpe a mais quebra a guarda
        energyImage.color = value < 0.25f ? Color.Lerp(EnergyColor, UiKit.Danger, 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 9f)) : EnergyColor;
    }

    private void UpdateParryLabel()
    {
        bool broke = breakAt > parryAt;
        float age  = Time.unscaledTime - Mathf.Max(parryAt, breakAt);
        parryLabel.enabled = age < 0.8f;
        if (!parryLabel.enabled)
            return;
        parryLabel.text = broke ? "Guarda quebrada" : "Aparou";
        Color color = broke ? UiKit.Danger : UiKit.Accent;
        color.a = Mathf.Clamp01((0.8f - age) / 0.3f);
        parryLabel.color = color;
        parryLabel.rectTransform.localScale = Vector3.one * (1f + 0.3f * Mathf.Max(0f, 1f - age * 8f));
    }

    private void UpdatePostures(Camera cam)
    {
        foreach (EnemyPosture posture in EnemyPosture.All)
            if (!HasBar(posture))
                CreateBar(posture);

        for (int i = bars.Count - 1; i >= 0; i--)
        {
            PostureBar bar = bars[i];
            if (bar.posture == null)
            {
                Destroy(bar.root.gameObject);
                bars.RemoveAt(i);
                continue;
            }
            // Só aparece quando interessa: postura mexida
            Vector2 local = Vector2.zero;
            bool show = bar.posture.isActiveAndEnabled && !bar.posture.Health.IsDead && bar.posture.Normalized < 0.995f
                        && Vector3.Distance(cam.transform.position, bar.posture.transform.position) <= barRange
                        && ToCanvas(cam, bar.posture.Dummy.HeadPosition, out local);
            bar.root.gameObject.SetActive(show);
            if (!show)
                continue;
            bar.root.anchoredPosition = local + new Vector2(0f, -11f);
            if (bar.posture.IsBroken)
            {
                bar.fill.localScale = Vector3.one;
                bar.image.color     = Color.Lerp(UiKit.Danger, Color.white, 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 14f));
            }
            else
            {
                // Esvazia dos dois lados para o meio: não se confunde com a vida
                bar.fill.localScale = new Vector3(bar.posture.Normalized, 1f, 1f);
                bar.image.color     = PostureColor;
            }
        }
    }

    private bool HasBar(EnemyPosture posture)
    {
        foreach (PostureBar bar in bars)
            if (bar.posture == posture)
                return true;
        return false;
    }

    private void CreateBar(EnemyPosture posture)
    {
        Image track = UiKit.Box("Posture", canvasRect, UiKit.Track);
        RectTransform root = UiKit.Place(track, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(120f, 6f));
        Image image = UiKit.Box("Fill", root, PostureColor);
        RectTransform fill = UiKit.Fill(image, 1f);
        fill.pivot = new Vector2(0.5f, 0.5f);
        root.SetAsFirstSibling();
        bars.Add(new PostureBar { posture = posture, root = root, fill = fill, image = image });
    }

    private void UpdatePrompt(Camera cam)
    {
        // Finalizar vem antes de agarrar, como no F
        EnemyPosture open = finisher != null ? finisher.Target : null;
        TrainingDummy target = open != null ? open.Dummy : grapple != null ? grapple.Target : null;
        Vector2 local = Vector2.zero;
        prompt.enabled = target != null && ToCanvas(cam, target.HeadPosition, out local);
        if (!prompt.enabled)
            return;
        prompt.text = open != null ? "[F] Finalizar" : "[F] Agarrar";
        prompt.rectTransform.anchoredPosition = local + new Vector2(0f, 96f); // acima da vida e da marca da mira
        prompt.rectTransform.localScale = Vector3.one * (1f + 0.06f * Mathf.Sin(Time.unscaledTime * 8f));
    }

    private bool ToCanvas(Camera cam, Vector3 world, out Vector2 local)
    {
        Vector3 screen = cam.WorldToScreenPoint(world);
        local = Vector2.zero;
        return screen.z > 0f && RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, screen, null, out local);
    }
}
