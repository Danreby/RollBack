using UnityEngine;
using UnityEngine.UI;

// HUD do circuito de parkour: tempo, trecho atual, diferença para o recorde e o resultado na chegada.
[RequireComponent(typeof(ParkourCourse))]
public class CourseHUD : MonoBehaviour
{
    [Range(0f, 1f)] public float volume = 0.45f;

    private const float BannerTime = 2.4f;
    private const float FlashTime = 0.35f;
    // Distância (m) em que uma placa some e em que volta a aparecer inteira: de perto ela taparia a tela
    private const float SignGone = 5f, SignFull = 9f;
    private static readonly Color Ahead = new Color(0.5f, 1f, 0.55f);

    private ParkourCourse course;
    private Canvas canvas;
    private Text clock, section, split, banner, detail;
    private Image flash;
    private TextMesh[] signs;
    private Transform view;
    private AudioSource source;
    private AudioClip chime, finish;
    private float bannerUntil, splitUntil, flashUntil;

    private void Awake()
    {
        course = GetComponent<ParkourCourse>();
        RectTransform root = UiKit.Canvas("Course Canvas", transform, 11, false);
        canvas = root.GetComponent<Canvas>();
        flash  = UiKit.Box("Flash", root, Color.clear);
        UiKit.Fill(flash);

        var top = new Vector2(0.5f, 1f);
        clock   = UiKit.Label("Clock", root, "", 46, TextAnchor.UpperCenter, Color.white);
        UiKit.Place(clock, top, new Vector2(0f, -22f), new Vector2(500f, 54f));
        section = UiKit.Label("Section", root, "", 24, TextAnchor.UpperCenter, new Color(1f, 1f, 1f, 0.85f));
        UiKit.Place(section, top, new Vector2(0f, -78f), new Vector2(700f, 32f));
        split   = UiKit.Label("Split", root, "", 30, TextAnchor.UpperCenter, Color.white);
        UiKit.Place(split, top, new Vector2(0f, -110f), new Vector2(500f, 38f));

        var middle = new Vector2(0.5f, 0.5f);
        banner = UiKit.Label("Banner", root, "", 72, TextAnchor.MiddleCenter, Color.white);
        UiKit.Place(banner, middle, new Vector2(0f, 330f), new Vector2(1400f, 90f));
        detail = UiKit.Label("Detail", root, "", 34, TextAnchor.UpperCenter, UiKit.Accent);
        UiKit.Place(detail, middle, new Vector2(0f, 265f), new Vector2(1400f, 120f));

        signs = GetComponentsInChildren<TextMesh>();
        source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        chime  = CombatAudio.CreateChime("Checkpoint", 0.5f, 880f, 1318.5f);
        finish = CombatAudio.CreateChime("Finish", 1.1f, 1046.5f, 1568f);
    }

    private void OnEnable()
    {
        course.Started += OnStarted;
        course.Reached += OnReached;
        course.Fell    += OnFell;
    }

    private void OnDisable()
    {
        course.Started -= OnStarted;
        course.Reached -= OnReached;
        course.Fell    -= OnFell;
    }

    private void OnDestroy()
    {
        Destroy(chime);
        Destroy(finish);
    }

    private void OnStarted()
    {
        splitUntil = 0f;
        ShowSection(0);
    }

    private void OnReached(int index, float? difference)
    {
        bool done = course.State == ParkourCourse.Phase.Finished;
        source.PlayOneShot(done ? finish : chime, volume);
        if (difference.HasValue)
        {
            split.text  = (difference.Value < 0f ? "-" : "+") + ParkourCourse.Format(Mathf.Abs(difference.Value));
            split.color = difference.Value < 0f ? Ahead : UiKit.Danger;
            splitUntil  = Time.unscaledTime + 4f;
        }
        if (!done)
        {
            ShowSection(index);
            return;
        }
        banner.text = course.IsNewRecord ? "Novo recorde!" : "Circuito completo";
        detail.text = "Tempo " + ParkourCourse.Format(course.Elapsed) + (course.IsNewRecord ? "" : "   Recorde " + ParkourCourse.Format(course.Record))
                    + (course.Falls == 0 ? "\nNenhuma queda" : course.Falls == 1 ? "\n1 queda" : "\n" + course.Falls + " quedas");
        bannerUntil = float.MaxValue;
    }

    private void OnFell() => flashUntil = Time.unscaledTime + FlashTime;

    private void ShowSection(int index)
    {
        banner.text = course.checkpoints[index].name;
        detail.text = "";
        bannerUntil = Time.unscaledTime + BannerTime;
    }

    private void LateUpdate()
    {
        ParkourCourse.Phase state = course.State;
        canvas.enabled = state != ParkourCourse.Phase.Away && !GameMenu.IsOpen;
        if (!canvas.enabled)
            return;

        FadeSigns();
        float now = Time.unscaledTime;
        clock.text = ParkourCourse.Format(course.Elapsed);
        if (state == ParkourCourse.Phase.Ready)
        {
            section.text = course.HasRecord ? "Recorde " + ParkourCourse.Format(course.Record) : "O tempo corre quando você sair da plataforma";
            bannerUntil  = 0f;
        }
        else if (state == ParkourCourse.Phase.Running)
            section.text = $"{course.Current + 1}/{course.Sections}  {course.checkpoints[course.Current].name}   [{course.retryKey}] Voltar ao ponto";
        else
            section.text = "";

        split.enabled  = now < splitUntil && state != ParkourCourse.Phase.Ready;
        float left     = bannerUntil - now;
        banner.enabled = detail.enabled = left > 0f;
        banner.color   = new Color(1f, 1f, 1f, Mathf.Clamp01(left / 0.5f));
        flash.color    = new Color(0f, 0f, 0f, Mathf.Clamp01((flashUntil - now) / FlashTime));
    }

    private void FadeSigns()
    {
        if (view == null && Camera.main != null)
            view = Camera.main.transform;
        if (view == null)
            return;
        foreach (TextMesh sign in signs)
            sign.color = new Color(1f, 1f, 1f, Mathf.InverseLerp(SignGone, SignFull, Vector3.Distance(view.position, sign.transform.position)));
    }
}
