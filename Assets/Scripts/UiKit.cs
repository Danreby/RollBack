using System;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

// Peças de interface montadas por código, com o mesmo visual do CombatHUD.
public static class UiKit
{
    public static readonly Color Accent = new Color(1f, 0.843f, 0.353f);  // amarelo dos destaques do HUD
    public static readonly Color Rewind = new Color(0.4f, 0.9f, 1f);      // tudo que é retrocesso
    public static readonly Color Danger = new Color(1f, 0.3f, 0.2f);
    public static readonly Color Track  = new Color(0f, 0f, 0f, 0.6f);

    private static Font font;
    private static Font Font => font != null ? font : font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

    public static RectTransform Canvas(string name, Transform parent, int order, bool clickable)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        go.transform.SetParent(parent, false);
        var canvas = go.GetComponent<Canvas>();
        canvas.renderMode   = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = order;
        var scaler = go.GetComponent<CanvasScaler>();
        scaler.uiScaleMode         = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight  = 0.5f;
        if (clickable)
            go.AddComponent<GraphicRaycaster>();
        return go.GetComponent<RectTransform>();
    }

    // Posição e tamanho em pixels da tela de referência; âncora e pivô no mesmo ponto
    public static RectTransform Place(Component part, Vector2 anchor, Vector2 position, Vector2 size)
    {
        var rect = (RectTransform)part.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = anchor;
        rect.anchoredPosition = position;
        rect.sizeDelta        = size;
        return rect;
    }

    public static RectTransform Fill(Component part, float margin = 0f)
    {
        var rect = (RectTransform)part.transform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.one * margin;
        rect.offsetMax = Vector2.one * -margin;
        return rect;
    }

    public static Image Box(string name, Transform parent, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var image = go.GetComponent<Image>();
        image.color         = color;
        image.raycastTarget = false;
        return image;
    }

    public static Text Label(string name, Transform parent, string content, int size, TextAnchor anchor, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Text), typeof(Outline));
        go.transform.SetParent(parent, false);
        var text = go.GetComponent<Text>();
        text.font               = Font;
        text.text               = content;
        text.fontSize           = size;
        text.alignment          = anchor;
        text.color              = color;
        text.raycastTarget      = false;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow   = VerticalWrapMode.Overflow;
        go.GetComponent<Outline>().effectColor = new Color(0f, 0f, 0f, 0.75f);
        return text;
    }

    public static Button Button(Transform parent, string content, UnityAction action)
    {
        Image back = Box(content, parent, Color.white);
        back.raycastTarget = true;
        var button = back.gameObject.AddComponent<Button>();
        ColorBlock colors = button.colors;
        colors.normalColor      = new Color(1f, 1f, 1f, 0.08f);
        colors.highlightedColor = new Color(Accent.r, Accent.g, Accent.b, 0.45f);
        colors.selectedColor    = new Color(Accent.r, Accent.g, Accent.b, 0.3f);
        colors.pressedColor     = new Color(Accent.r, Accent.g, Accent.b, 0.7f);
        colors.fadeDuration     = 0.06f;
        button.colors = colors;
        button.onClick.AddListener(action);
        Text label = Label("Label", back.transform, content, 28, TextAnchor.MiddleLeft, Color.white);
        Fill(label).offsetMin = new Vector2(22f, 0f);
        return button;
    }

    public static Slider Slider(Transform parent, string content, float min, float max, float value, Action<float> changed)
    {
        var go = new GameObject(content, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        Text label  = Label("Label", go.transform, content, 22, TextAnchor.UpperLeft, Color.white);
        Place(label, new Vector2(0f, 1f), Vector2.zero, new Vector2(300f, 28f));
        Text amount = Label("Value", go.transform, "", 22, TextAnchor.UpperRight, Accent);
        Place(amount, new Vector2(1f, 1f), Vector2.zero, new Vector2(100f, 28f));

        // Área de clique mais alta que a barra desenhada
        Image hit = Box("Slider", go.transform, new Color(0f, 0f, 0f, 0f));
        hit.raycastTarget = true;
        RectTransform area = hit.rectTransform;
        area.anchorMin = Vector2.zero;
        area.anchorMax = new Vector2(1f, 0f);
        area.pivot     = new Vector2(0.5f, 0f);
        area.anchoredPosition = Vector2.zero;
        area.sizeDelta = new Vector2(0f, 28f);
        // O Slider controla as âncoras do preenchimento, então a altura vem da trilha
        Image track = Box("Track", area, new Color(1f, 1f, 1f, 0.18f));
        Band(track, 8f);
        Image fill = Box("Fill", track.transform, Accent);
        Fill(fill);
        Image handle = Box("Handle", area, Color.white);
        handle.raycastTarget = true;
        handle.rectTransform.sizeDelta = new Vector2(16f, 0f);

        var slider = area.gameObject.AddComponent<Slider>();
        slider.fillRect      = fill.rectTransform;
        slider.handleRect    = handle.rectTransform;
        slider.targetGraphic = handle;
        ColorBlock colors = slider.colors;
        colors.normalColor      = new Color(0.85f, 0.85f, 0.85f);
        colors.highlightedColor = Color.white;
        colors.selectedColor    = Accent;
        slider.colors   = colors;
        slider.minValue = min;
        slider.maxValue = max;
        slider.SetValueWithoutNotify(value);
        amount.text = Percent(value);
        slider.onValueChanged.AddListener(v =>
        {
            amount.text = Percent(v);
            changed(v);
        });
        return slider;
    }

    private static string Percent(float value) => Mathf.RoundToInt(value * 100f) + "%";

    private static void Band(Image image, float height)
    {
        RectTransform rect = image.rectTransform;
        rect.anchorMin = new Vector2(0f, 0.5f);
        rect.anchorMax = new Vector2(1f, 0.5f);
        rect.offsetMin = new Vector2(0f, -height * 0.5f);
        rect.offsetMax = new Vector2(0f, height * 0.5f);
    }
}
