using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// HUD montado por código (não precisa de prefab nem de Canvas na cena): controles,
// aviso de interação, arsenal (teclas numéricas), contador de combo, barras de vida dos bonecos, marcador
// do alvo da mira assistida e números de dano. A mira travada tem o seu próprio indicador 3D
// (LockOnIndicator): com ela ligada o marcador simples some. O medidor de estilo é o StyleHUD.
public class CombatHUD : MonoBehaviour
{
    public PlayerCombat player;
    public bool showControls = true;
    [Tooltip("Tempo sem acertar até o contador de combo zerar")]
    public float comboResetTime = 2.5f;
    [Tooltip("Barras de vida só aparecem até esta distância")]
    public float healthBarRange = 30f;

    private class HealthBar
    {
        public TrainingDummy dummy;
        public RectTransform root;
        public RectTransform fill;
        public RectTransform trail;
        public float trailValue = 1f;
    }

    private class DamageNumber
    {
        public Text text;
        public Vector3 worldPosition;
        public float age;
        public float lifetime;
    }

    private static CombatHUD instance;
    private static object promptOwner;
    private static string promptText;

    private RectTransform canvasRect;
    private Canvas canvasView;
    private Font font;
    private Text promptLabel;
    private Text weaponLabel;
    private Text comboNumber;
    private RectTransform comboRoot;
    private CanvasGroup comboGroup;
    private RectTransform targetMarker;
    private RectTransform reticle;
    private readonly Image[] reticleParts = new Image[5];
    private float reticleSpread = 30f;
    private WeaponThrow throwing;
    private TargetLock targetLock;
    private Text arsenalLabel;
    private float comboPunch;
    private int comboCount;
    private float lastHitTime = -999f;

    // Vida do player, aviso de esquiva perfeita e flash vermelho ao levar dano
    private Health playerHealth;
    private Momentum momentum;
    private RectTransform momentumFill;
    private Text momentumLabel;
    private CanvasGroup momentumGroup;
    private string momentumMove;
    private bool momentumExact;
    private float momentumMoveTime = -10f;
    private RectTransform playerHpFill, playerHpTrail;
    private float playerHpTrailValue = 1f;
    private Text perfectDodgeLabel;
    private float perfectDodgeTime = -999f;
    private Image hurtOverlay;
    private float hurtFlash;
    private readonly List<HealthBar> bars = new List<HealthBar>();
    private readonly List<DamageNumber> numbers = new List<DamageNumber>();

    // Chamado por quem quer mostrar um aviso ("[E] Pegar espada"); texto nulo esconde.
    public static void SetPrompt(object owner, string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            if (promptOwner == owner)
            {
                promptOwner = null;
                promptText  = null;
            }
            return;
        }
        promptOwner = owner;
        promptText  = text;
    }

    private void Awake()
    {
        instance    = this;
        promptOwner = null; // estáticos sobrevivem entre Plays com "domain reload" desligado
        promptText  = null;
        font        = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        BuildCanvas();
    }

    private void OnEnable()
    {
        if (player == null)
            player = FindFirstObjectByType<PlayerCombat>();
        if (player != null)
        {
            player.HitLanded      += OnHitLanded;
            player.WeaponChanged  += OnWeaponChanged;
            player.ArsenalChanged += RefreshArsenal;
            player.Hurt           += OnPlayerHurt;
            player.PerfectDodged  += OnPerfectDodge;
            targetLock   = player.GetComponent<TargetLock>();
            throwing     = player.GetComponent<WeaponThrow>();
            playerHealth = player.GetComponent<Health>();
            momentum     = player.GetComponent<Momentum>();
            if (momentum != null)
                momentum.Gained += OnMomentumGained;
            OnWeaponChanged(player.Weapon);
        }
    }

    private void OnDisable()
    {
        if (player != null)
        {
            player.HitLanded      -= OnHitLanded;
            player.WeaponChanged  -= OnWeaponChanged;
            player.ArsenalChanged -= RefreshArsenal;
            player.Hurt           -= OnPlayerHurt;
            player.PerfectDodged  -= OnPerfectDodge;
            if (momentum != null)
                momentum.Gained -= OnMomentumGained;
        }
    }

    private void OnPlayerHurt(DamageInfo info)
    {
        hurtFlash = info.heavy ? 0.6f : 0.4f;
    }

    private void OnPerfectDodge()
    {
        perfectDodgeTime = Time.unscaledTime;
    }

    private void OnMomentumGained(string move, float amount, bool exact)
    {
        momentumMove     = move;
        momentumExact    = exact;
        momentumMoveTime = Time.unscaledTime;
    }

    private void BuildPlayerStatus()
    {
        // Barra de vida do player, logo abaixo do arsenal
        RectTransform hpRoot = CreateImage("PlayerHealth", canvasRect, new Color(0f, 0f, 0f, 0.6f));
        Place(hpRoot, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(28f, -110f), new Vector2(360f, 18f));
        playerHpTrail = CreateImage("Trail", hpRoot, new Color(1f, 1f, 1f, 0.8f));
        playerHpFill  = CreateImage("Fill", hpRoot, new Color(0.3f, 0.85f, 0.45f));
        foreach (RectTransform part in new[] { playerHpTrail, playerHpFill })
        {
            part.anchorMin = Vector2.zero;
            part.anchorMax = Vector2.one;
            part.pivot     = new Vector2(0f, 0.5f);
            part.offsetMin = new Vector2(2f, 2f);
            part.offsetMax = new Vector2(-2f, -2f);
        }

        // Embalo: uma linha fina debaixo da vida, que só aparece quando há algum
        RectTransform momentumRoot = CreateImage("Momentum", canvasRect, new Color(0f, 0f, 0f, 0.6f));
        Place(momentumRoot, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(28f, -170f), new Vector2(330f, 12f));
        momentumGroup       = momentumRoot.gameObject.AddComponent<CanvasGroup>();
        momentumGroup.alpha = 0f;
        momentumFill        = CreateImage("Fill", momentumRoot, UiKit.Accent);
        momentumFill.anchorMin = Vector2.zero;
        momentumFill.anchorMax = Vector2.one;
        momentumFill.pivot     = new Vector2(0f, 0.5f);
        momentumFill.offsetMin = new Vector2(2f, 2f);
        momentumFill.offsetMax = new Vector2(-2f, -2f);
        momentumLabel = CreateText("Label", momentumRoot, 20, TextAnchor.UpperLeft, Color.white);
        Place(momentumLabel.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, -14f), new Vector2(360f, 28f));

        perfectDodgeLabel = CreateText("PerfectDodge", canvasRect, 64, TextAnchor.MiddleCenter, new Color(0.55f, 0.9f, 1f));
        perfectDodgeLabel.text = "ESQUIVA PERFEITA!";
        Place(perfectDodgeLabel.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 180f), new Vector2(1000f, 90f));
        perfectDodgeLabel.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        perfectDodgeLabel.enabled = false;

        // Flash vermelho nas bordas da tela ao levar dano
        hurtOverlay = CreateImage("HurtFlash", canvasRect, new Color(0.8f, 0f, 0f, 0f)).GetComponent<Image>();
        Place(hurtOverlay.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, true);
        hurtOverlay.sprite = CreateVignetteSprite();
        hurtOverlay.rectTransform.SetAsFirstSibling();
    }

    private static Sprite CreateVignetteSprite()
    {
        const int size = 64;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        float half = (size - 1) * 0.5f;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = Mathf.Max(Mathf.Abs(x - half), Mathf.Abs(y - half)) / half;
                float a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.55f, 1f, d));
                texture.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
        texture.Apply();
        return Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
    }

    private void UpdatePlayerStatus(float dt)
    {
        if (playerHealth != null && playerHpFill != null)
        {
            float value = playerHealth.Normalized;
            playerHpTrailValue = value > playerHpTrailValue ? value : Mathf.MoveTowards(playerHpTrailValue, value, dt * 0.5f);
            playerHpFill.localScale  = new Vector3(value, 1f, 1f);
            playerHpTrail.localScale = new Vector3(playerHpTrailValue, 1f, 1f);
        }

        if (momentum != null && momentumFill != null)
        {
            float amount = momentum.Amount;
            momentumGroup.alpha     = Mathf.MoveTowards(momentumGroup.alpha, amount > 0.02f ? 1f : 0f, dt * 4f);
            momentumFill.localScale = new Vector3(amount, 1f, 1f);
            float since = Time.unscaledTime - momentumMoveTime;
            bool recent = since < 1.4f && momentumMove != null;
            momentumLabel.text  = recent ? (momentumExact ? momentumMove + " na hora exata" : momentumMove) : momentum.IsFull ? "Embalo máximo" : "Embalo";
            Color tone = momentumExact && recent || momentum.IsFull ? UiKit.Accent : Color.white;
            tone.a = recent ? 1f : 0.65f;
            momentumLabel.color = tone;
        }

        float age = Time.unscaledTime - perfectDodgeTime;
        bool showPerfect = age < 1.2f;
        perfectDodgeLabel.enabled = showPerfect;
        if (showPerfect)
        {
            Color c = perfectDodgeLabel.color;
            c.a = age < 0.9f ? 1f : 1f - (age - 0.9f) / 0.3f;
            perfectDodgeLabel.color = c;
            perfectDodgeLabel.rectTransform.localScale = Vector3.one * (1f + 0.35f * Mathf.Max(0f, 1f - age * 6f));
        }

        hurtFlash = Mathf.MoveTowards(hurtFlash, 0f, dt * 1.2f);
        hurtOverlay.color = new Color(0.85f, 0f, 0f, hurtFlash);
    }

    private void OnDestroy()
    {
        if (instance == this)
            instance = null;
        if (hurtOverlay != null && hurtOverlay.sprite != null)
        {
            Destroy(hurtOverlay.sprite.texture);
            Destroy(hurtOverlay.sprite);
        }
    }

    // ---- Montagem ----

    private void BuildCanvas()
    {
        var canvasGo = new GameObject("HUD Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        canvasGo.transform.SetParent(transform, false);
        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode   = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 10;
        var scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode         = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight  = 0.5f;
        canvasRect = canvasGo.GetComponent<RectTransform>();
        canvasView = canvas;

        if (showControls)
        {
            // A lista completa fica na pausa (GameMenu)
            Text controls = CreateText("Controls", canvasRect, 20, TextAnchor.LowerLeft, new Color(1f, 1f, 1f, 0.7f));
            controls.text = "Esc  pausa e controles";
            Place(controls.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(28f, 24f), new Vector2(500f, 30f));
        }

        weaponLabel = CreateText("Weapon", canvasRect, 30, TextAnchor.UpperLeft, Color.white);
        Place(weaponLabel.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(28f, -24f), new Vector2(500f, 40f));
        arsenalLabel = CreateText("Arsenal", canvasRect, 22, TextAnchor.UpperLeft, Color.white);
        Place(arsenalLabel.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(28f, -66f), new Vector2(900f, 34f));

        BuildPlayerStatus();

        promptLabel = CreateText("Prompt", canvasRect, 32, TextAnchor.MiddleCenter, new Color(1f, 0.95f, 0.7f));
        Place(promptLabel.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 200f), new Vector2(700f, 50f));
        promptLabel.enabled = false;

        var comboGo = new GameObject("Combo", typeof(RectTransform), typeof(CanvasGroup));
        comboRoot   = comboGo.GetComponent<RectTransform>();
        comboRoot.SetParent(canvasRect, false);
        Place(comboRoot, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-60f, 80f), new Vector2(260f, 160f));
        comboGroup       = comboGo.GetComponent<CanvasGroup>();
        comboGroup.alpha = 0f;
        comboNumber      = CreateText("Count", comboRoot, 96, TextAnchor.LowerRight, new Color(1f, 0.85f, 0.35f));
        Place(comboNumber.rectTransform, new Vector2(0f, 0.3f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero, true);
        Text hits = CreateText("Label", comboRoot, 30, TextAnchor.UpperRight, Color.white);
        hits.text = "acertos";
        Place(hits.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0.3f), Vector2.zero, Vector2.zero, true);

        reticle = new GameObject("Reticle", typeof(RectTransform)).GetComponent<RectTransform>();
        reticle.SetParent(canvasRect, false);
        Place(reticle, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
        for (int i = 0; i < reticleParts.Length; i++)
        {
            RectTransform part = CreateImage("Part", reticle, Color.white);
            part.sizeDelta        = i == 0 ? new Vector2(5f, 5f) : new Vector2(3f, 13f);
            part.localEulerAngles = new Vector3(0f, 0f, i * 90f);
            reticleParts[i]       = part.GetComponent<Image>();
        }
        reticle.gameObject.SetActive(false);

        targetMarker = CreateImage("Target", canvasRect, new Color(1f, 0.85f, 0.35f, 0.9f));
        targetMarker.sizeDelta        = new Vector2(16f, 16f);
        targetMarker.localEulerAngles = new Vector3(0f, 0f, 45f);
        targetMarker.gameObject.SetActive(false);
    }

    private Text CreateText(string objectName, RectTransform parent, int size, TextAnchor anchor, Color color)
    {
        var go   = new GameObject(objectName, typeof(RectTransform), typeof(Text), typeof(Outline));
        var text = go.GetComponent<Text>();
        go.transform.SetParent(parent, false);
        text.font               = font;
        text.fontSize           = size;
        text.alignment          = anchor;
        text.color              = color;
        text.raycastTarget      = false;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow   = VerticalWrapMode.Overflow;
        go.GetComponent<Outline>().effectColor = new Color(0f, 0f, 0f, 0.75f);
        return text;
    }

    private static RectTransform CreateImage(string objectName, RectTransform parent, Color color)
    {
        var go = new GameObject(objectName, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var image = go.GetComponent<Image>();
        image.color         = color;
        image.raycastTarget = false;
        return go.GetComponent<RectTransform>();
    }

    private static void Place(RectTransform rect, Vector2 anchorMin, Vector2 anchorMax, Vector2 position, Vector2 size, bool stretch = false)
    {
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        if (stretch)
        {
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            return;
        }
        rect.pivot            = anchorMin;
        rect.anchoredPosition = position;
        rect.sizeDelta        = size;
    }

    private HealthBar CreateBar(TrainingDummy dummy)
    {
        var bar = new HealthBar { dummy = dummy };
        bar.root = CreateImage("HealthBar", canvasRect, new Color(0f, 0f, 0f, 0.6f));
        bar.root.sizeDelta = new Vector2(120f, 12f);
        bar.trail = CreateImage("Trail", bar.root, new Color(1f, 1f, 1f, 0.85f));
        bar.fill  = CreateImage("Fill", bar.root, new Color(0.85f, 0.2f, 0.15f));
        foreach (RectTransform part in new[] { bar.trail, bar.fill })
        {
            part.anchorMin = new Vector2(0f, 0f);
            part.anchorMax = new Vector2(1f, 1f);
            part.pivot     = new Vector2(0f, 0.5f);
            part.offsetMin = new Vector2(2f, 2f);
            part.offsetMax = new Vector2(-2f, -2f);
        }
        bars.Add(bar);
        return bar;
    }

    // ---- Eventos ----

    private void OnHitLanded(DamageInfo info, Health target)
    {
        comboCount  = Time.unscaledTime - lastHitTime <= comboResetTime ? comboCount + 1 : 1;
        lastHitTime = Time.unscaledTime;
        comboPunch  = info.heavy ? 0.6f : 0.35f;
        comboNumber.text = comboCount.ToString();
        SpawnDamageNumber(info);
    }

    private void OnWeaponChanged(MeleeWeapon weapon)
    {
        if (weaponLabel != null)
            weaponLabel.text = "Arma: " + (weapon != null ? weapon.DisplayName : "Punhos");
        RefreshArsenal();
    }

    private void RefreshArsenal()
    {
        if (arsenalLabel == null || player == null)
            return;
        var sb = new System.Text.StringBuilder();
        AppendSlot(sb, 1, "Punhos", player.Weapon == null);
        foreach (MeleeWeapon w in player.Arsenal)
            if (w != null)
                AppendSlot(sb, w.slot, w.DisplayName, w == player.Weapon);
        arsenalLabel.text = sb.ToString();
    }

    private static void AppendSlot(System.Text.StringBuilder sb, int slot, string label, bool active)
    {
        if (sb.Length > 0)
            sb.Append("    ");
        sb.Append(active ? "<color=#ffd75a>" : "<color=#ffffffaa>");
        sb.Append('[').Append(slot % 10).Append("] ").Append(label).Append("</color>");
    }

    private void SpawnDamageNumber(DamageInfo info)
    {
        DamageNumber number = numbers.Find(n => !n.text.gameObject.activeSelf);
        if (number == null)
        {
            number = new DamageNumber { text = CreateText("Damage", canvasRect, 34, TextAnchor.MiddleCenter, Color.white) };
            number.text.rectTransform.sizeDelta = new Vector2(160f, 50f);
            numbers.Add(number);
        }
        number.text.gameObject.SetActive(true);
        number.text.text     = Mathf.RoundToInt(info.amount).ToString();
        number.text.fontSize = info.heavy ? 48 : 34;
        number.text.color    = info.heavy ? new Color(1f, 0.6f, 0.2f) : Color.white;
        number.worldPosition = info.point + Random.insideUnitSphere * 0.25f;
        number.age           = 0f;
        number.lifetime      = info.heavy ? 1.1f : 0.8f;
    }

    // ---- Atualização ----

    // Mira do arremesso: fecha e fica amarela quando a arma vai no inimigo
    private void UpdateReticle()
    {
        bool show = throwing != null && throwing.IsAiming && (targetLock == null || !targetLock.IsLocked);
        if (reticle.gameObject.activeSelf != show)
            reticle.gameObject.SetActive(show);
        if (!show)
        {
            reticleSpread = 30f;
            return;
        }
        bool on = throwing.Target != null;
        reticleSpread = Mathf.Lerp(reticleSpread, on ? 11f : 17f, 1f - Mathf.Exp(-16f * Time.unscaledDeltaTime));
        for (int i = 0; i < reticleParts.Length; i++)
        {
            if (i > 0)
                reticleParts[i].rectTransform.anchoredPosition = Quaternion.Euler(0f, 0f, i * 90f) * Vector3.up * reticleSpread;
            reticleParts[i].color = on ? UiKit.Accent : new Color(1f, 1f, 1f, 0.85f);
        }
    }

    private void LateUpdate()
    {
        UpdateReticle();
        canvasView.enabled = !GameMenu.IsOpen;
        float dt   = Time.unscaledDeltaTime;
        Camera cam = Camera.main;

        promptLabel.enabled = !string.IsNullOrEmpty(promptText);
        if (promptLabel.enabled)
            promptLabel.text = promptText;

        UpdateCombo(dt);
        UpdatePlayerStatus(dt);
        if (cam == null)
            return;
        UpdateHealthBars(cam, dt);
        UpdateTargetMarker(cam);
        UpdateDamageNumbers(cam, dt);
    }

    private void UpdateCombo(float dt)
    {
        bool visible     = comboCount > 1 && Time.unscaledTime - lastHitTime <= comboResetTime;
        comboGroup.alpha = Mathf.MoveTowards(comboGroup.alpha, visible ? 1f : 0f, dt * (visible ? 10f : 3f));
        comboPunch       = Mathf.MoveTowards(comboPunch, 0f, dt * 3f);
        comboRoot.localScale = Vector3.one * (1f + comboPunch);
        if (!visible && comboGroup.alpha <= 0f)
            comboCount = 0;
    }

    private void UpdateHealthBars(Camera cam, float dt)
    {
        foreach (TrainingDummy dummy in TrainingDummy.All)
            if (!HasBar(dummy))
                CreateBar(dummy);

        for (int i = bars.Count - 1; i >= 0; i--)
        {
            HealthBar bar = bars[i];
            if (bar.dummy == null)
            {
                // Boneco destruído: a barra vai junto
                Destroy(bar.root.gameObject);
                bars.RemoveAt(i);
                continue;
            }
            bool alive = bar.dummy.isActiveAndEnabled;
            Vector2 local = Vector2.zero;
            bool onScreen = alive && WorldToCanvas(cam, bar.dummy.HeadPosition, out local)
                            && Vector3.Distance(cam.transform.position, bar.dummy.transform.position) <= healthBarRange;
            bar.root.gameObject.SetActive(onScreen);
            if (!onScreen)
                continue;

            bar.root.anchoredPosition = local;
            float value = bar.dummy.Health.Normalized;
            // A faixa branca "alcança" a vida atual com atraso: dá para ver quanto o golpe tirou.
            bar.trailValue = value > bar.trailValue ? value : Mathf.MoveTowards(bar.trailValue, value, dt * 0.6f);
            bar.fill.localScale  = new Vector3(value, 1f, 1f);
            bar.trail.localScale = new Vector3(bar.trailValue, 1f, 1f);
        }
    }

    private bool HasBar(TrainingDummy dummy)
    {
        foreach (HealthBar bar in bars)
            if (bar.dummy == dummy)
                return true;
        return false;
    }

    private void UpdateTargetMarker(Camera cam)
    {
        Health target = player != null ? player.PreviewTarget : null;
        if (targetLock != null && targetLock.IsLocked)
            target = null; // a mira travada tem o indicador de prismas
        Vector2 local = Vector2.zero;
        bool show = target != null && WorldToCanvas(cam, target.transform.position + Vector3.up * 3.1f, out local);
        targetMarker.gameObject.SetActive(show);
        if (show)
            targetMarker.anchoredPosition = local + new Vector2(0f, Mathf.Sin(Time.unscaledTime * 6f) * 4f);
    }

    private void UpdateDamageNumbers(Camera cam, float dt)
    {
        foreach (DamageNumber number in numbers)
        {
            if (!number.text.gameObject.activeSelf)
                continue;
            number.age += dt;
            float t = number.age / number.lifetime;
            if (t >= 1f || !WorldToCanvas(cam, number.worldPosition + Vector3.up * (1.2f * t), out Vector2 local))
            {
                number.text.gameObject.SetActive(false);
                continue;
            }
            number.text.rectTransform.anchoredPosition = local;
            Color c = number.text.color;
            c.a = 1f - t * t;
            number.text.color = c;
            number.text.rectTransform.localScale = Vector3.one * (1f + 0.4f * Mathf.Max(0f, 1f - t * 6f));
        }
    }

    private bool WorldToCanvas(Camera cam, Vector3 world, out Vector2 local)
    {
        Vector3 screen = cam.WorldToScreenPoint(world);
        local = Vector2.zero;
        if (screen.z <= 0f)
            return false;
        // Elementos criados com âncora no centro do Canvas
        return RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, screen, null, out local);
    }
}
