using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// HUD da partida: carga do retrocesso, onda e inimigos restantes, aviso para desfazer a morte e setas
// para quem vai atacar fora da tela. O CombatHUD cuida do resto (vida, combo, armas), e o StyleHUD, do estilo.
public class MatchHUD : MonoBehaviour
{
    [Tooltip("Distância até onde um ataque fora da tela é avisado")]
    public float warningRange = 9f;

    private const float EdgeMargin = 90f;
    private const float BannerTime = 2.2f;

    private TimeRewind rewind;
    private ArenaDirector arena;
    private RectTransform canvas;
    private Canvas canvasView;
    private RectTransform chargeFill;
    private Image chargeImage;
    private Text chargeKey, waveLabel, remainingLabel, scoreLabel, banner, undoLabel;
    private Image rewindTint;
    private Sprite arrowSprite;
    private float shownCharge, bannerUntil, shownScore;
    private int writtenScore = -1;
    private readonly List<Image> arrows = new List<Image>();

    private void Awake()
    {
        rewind = FindFirstObjectByType<TimeRewind>();
        arena  = FindFirstObjectByType<ArenaDirector>();
        canvas = UiKit.Canvas("Match Canvas", transform, 11, false);
        canvasView = canvas.GetComponent<Canvas>();
        arrowSprite = CreateArrow();
        Build();
        if (rewind != null)
            shownCharge = rewind.NormalizedCharge;
    }

    private void OnEnable()
    {
        if (arena != null)
            arena.WaveStarted += OnWaveStarted;
    }

    private void OnDisable()
    {
        if (arena != null)
            arena.WaveStarted -= OnWaveStarted;
    }

    private void OnDestroy()
    {
        Destroy(arrowSprite.texture);
        Destroy(arrowSprite);
    }

    private void Build()
    {
        rewindTint = UiKit.Box("Rewind Tint", canvas, Color.clear);
        UiKit.Fill(rewindTint);

        // Logo abaixo da vida, dividida em segundos de retrocesso
        var corner = new Vector2(0f, 1f);
        Image track = UiKit.Box("Rewind", canvas, UiKit.Track);
        UiKit.Place(track, corner, new Vector2(28f, -134f), new Vector2(330f, 12f));
        chargeImage = UiKit.Box("Fill", track.transform, UiKit.Rewind);
        chargeFill  = UiKit.Fill(chargeImage, 2f);
        chargeFill.pivot = new Vector2(0f, 0.5f);
        int seconds = rewind != null && rewind.chargePerSecond > 0f ? Mathf.RoundToInt(rewind.maxCharge / rewind.chargePerSecond) : 1;
        for (int i = 1; i < seconds; i++)
        {
            RectTransform mark = UiKit.Box("Mark", track.transform, new Color(0f, 0f, 0f, 0.85f)).rectTransform;
            mark.anchorMin = new Vector2((float)i / seconds, 0f);
            mark.anchorMax = new Vector2((float)i / seconds, 1f);
            mark.sizeDelta = new Vector2(2f, 0f);
        }
        chargeKey = UiKit.Label("Key", canvas, "R", 20, TextAnchor.MiddleLeft, UiKit.Rewind);
        UiKit.Place(chargeKey, corner, new Vector2(368f, -128f), new Vector2(30f, 24f));

        var top = new Vector2(0.5f, 1f);
        waveLabel = UiKit.Label("Wave", canvas, "", 38, TextAnchor.UpperCenter, Color.white);
        UiKit.Place(waveLabel, top, new Vector2(0f, -24f), new Vector2(500f, 46f));
        remainingLabel = UiKit.Label("Remaining", canvas, "", 22, TextAnchor.UpperCenter, new Color(1f, 1f, 1f, 0.8f));
        UiKit.Place(remainingLabel, top, new Vector2(0f, -70f), new Vector2(500f, 30f));
        scoreLabel = UiKit.Label("Score", canvas, "", 26, TextAnchor.UpperCenter, UiKit.Accent);
        UiKit.Place(scoreLabel, top, new Vector2(0f, -100f), new Vector2(500f, 34f));

        var middle = new Vector2(0.5f, 0.5f);
        banner = UiKit.Label("Banner", canvas, "", 110, TextAnchor.MiddleCenter, Color.white);
        UiKit.Place(banner, middle, new Vector2(0f, 250f), new Vector2(1200f, 140f));
        undoLabel = UiKit.Label("Undo", canvas, "Segure R para voltar no tempo", 44, TextAnchor.MiddleCenter, UiKit.Rewind);
        UiKit.Place(undoLabel, middle, new Vector2(0f, -330f), new Vector2(1200f, 60f));
    }

    private void OnWaveStarted(int wave)
    {
        banner.text = "Onda " + wave;
        bannerUntil = Time.unscaledTime + BannerTime;
    }

    private void LateUpdate()
    {
        canvasView.enabled = !GameMenu.IsOpen;
        float dt = Time.unscaledDeltaTime;
        UpdateRewind(dt);

        bool running = arena != null && arena.IsRunning;
        waveLabel.enabled      = running && arena.Wave > 0;
        remainingLabel.enabled = running;
        UpdateScore(running, dt);
        if (running)
        {
            waveLabel.text = "Onda " + arena.Wave;
            remainingLabel.text = arena.State == ArenaDirector.Phase.Break
                ? "Prepare-se"
                : arena.Remaining == 1 ? "1 inimigo" : arena.Remaining + " inimigos";
        }

        float left = bannerUntil - Time.unscaledTime;
        banner.enabled = running && left > 0f;
        if (banner.enabled)
        {
            banner.color = new Color(1f, 1f, 1f, Mathf.Clamp01(left / 0.5f));
            banner.rectTransform.localScale = Vector3.one * (1f + 0.4f * Mathf.Clamp01((left - BannerTime + 0.2f) / 0.2f));
        }
        UpdateWarnings();
    }

    // Os pontos sobem contando até o valor novo; o texto só é refeito quando o número na tela muda
    private void UpdateScore(bool running, float dt)
    {
        StyleMeter style = StyleMeter.Active;
        scoreLabel.enabled = running && style != null && style.Score > 0;
        if (style == null)
            return;
        if (style.Score < shownScore)
            shownScore = style.Score;
        shownScore = Mathf.MoveTowards(shownScore, style.Score, Mathf.Max(60f, (style.Score - shownScore) * 8f) * dt);
        int whole = Mathf.RoundToInt(shownScore);
        if (whole == writtenScore)
            return;
        writtenScore    = whole;
        scoreLabel.text = whole == 1 ? "1 ponto" : whole + " pontos";
    }

    private void UpdateRewind(float dt)
    {
        if (rewind == null)
            return;
        shownCharge = Mathf.MoveTowards(shownCharge, rewind.NormalizedCharge, dt * 1.5f);
        chargeFill.localScale = new Vector3(shownCharge, 1f, 1f);
        chargeKey.color  = new Color(UiKit.Rewind.r, UiKit.Rewind.g, UiKit.Rewind.b, rewind.CanRewind || rewind.IsRewinding ? 1f : 0.3f);
        chargeImage.color = rewind.IsRewinding ? Color.white : UiKit.Rewind;

        undoLabel.enabled = rewind.CanUndoDeath;
        if (undoLabel.enabled)
            undoLabel.rectTransform.localScale = Vector3.one * (1f + 0.04f * Mathf.Sin(Time.unscaledTime * 7f));

        Color tint = UiKit.Rewind;
        tint.a = Mathf.MoveTowards(rewindTint.color.a, rewind.IsRewinding ? 0.14f : 0f, dt * 0.8f);
        rewindTint.color = tint;
    }

    private void UpdateWarnings()
    {
        int used = 0;
        Camera cam = Camera.main;
        if (cam != null && rewind != null && !GameMenu.IsOpen)
            foreach (SparringAI enemy in SparringAI.All)
            {
                if (!enemy.IsTelegraphing || Vector3.Distance(enemy.transform.position, rewind.transform.position) > warningRange)
                    continue;
                Vector3 view = cam.WorldToViewportPoint(enemy.transform.position + Vector3.up * 1.3f);
                if (view.z > 0f && view.x > 0.02f && view.x < 0.98f && view.y > 0.02f && view.y < 0.98f)
                    continue;
                ShowArrow(used++, cam.transform.InverseTransformPoint(enemy.transform.position));
            }
        for (int i = used; i < arrows.Count; i++)
            arrows[i].enabled = false;
    }

    // Direção no plano do chão: à frente fica em cima, atrás fica embaixo
    private void ShowArrow(int index, Vector3 local)
    {
        if (index == arrows.Count)
        {
            Image created = UiKit.Box("Warning", canvas, UiKit.Danger);
            created.sprite = arrowSprite;
            UiKit.Place(created, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(64f, 64f));
            arrows.Add(created);
        }
        Image arrow = arrows[index];
        arrow.enabled = true;
        Vector2 direction = new Vector2(local.x, local.z).normalized;
        Vector2 half = canvas.rect.size * 0.5f - Vector2.one * EdgeMargin;
        float reach  = Mathf.Min(half.x / Mathf.Max(0.001f, Mathf.Abs(direction.x)), half.y / Mathf.Max(0.001f, Mathf.Abs(direction.y)));
        arrow.rectTransform.anchoredPosition = direction * reach;
        arrow.rectTransform.localRotation    = Quaternion.Euler(0f, 0f, Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg - 90f);
        arrow.rectTransform.localScale       = Vector3.one * (1f + 0.2f * Mathf.Sin(Time.unscaledTime * 18f));
    }

    private static Sprite CreateArrow()
    {
        const int size = 64;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                // Triângulo apontando para cima, com a borda suavizada
                float width = (1f - (float)y / size) * size * 0.5f;
                float alpha = Mathf.Clamp01(width - Mathf.Abs(x - (size - 1) * 0.5f));
                texture.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
            }
        texture.Apply();
        return Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
    }
}
