using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Presentation only. SceneTransitionService owns scene readiness and input locking.
[DisallowMultipleComponent, RequireComponent(typeof(RectTransform))]
public sealed class TransitionImageSequence : MonoBehaviour
{
    [SerializeField] private Sprite[] frames = new Sprite[0];
    [SerializeField, Min(0.01f)] private float frameDuration = 0.12f;
    [Header("Artwork")]
    [SerializeField] private Sprite background;
    [SerializeField, Tooltip("Background for the trip back to the village.")] private Sprite returnBackground;
    [SerializeField, Min(0.01f)] private float frameScale = 1f;
    [SerializeField, Tooltip("Offset as a fraction of the background width and height. Positive Y is up.")]
    private Vector2 frameOffset;
    [Header("Region travel loading screen")]
    [SerializeField] private bool showLoadingOverlay;
    [SerializeField, Min(0f)] private float minimumDisplayTime = 2f;
    [SerializeField] private TMP_FontAsset loadingFont;
    [SerializeField] private string[] tips;

    private Image backdrop, display;
    private AspectRatioFitter artworkFit;
    private Coroutine playback;
    private TMP_Text tipLabel;
    private TMP_Text loadingLabel;
    private GameObject loadingOverlay;
    private int nextTip;
    private int loadingStep;
    private double shownAt;
    private static readonly string[] LoadingSteps = { "로딩.", "로딩..", "로딩..." };
    // The travel service also waits for the destination and its spawn point to be ready.
    public bool IsComplete => playback == null && (loadingOverlay == null || !loadingOverlay.activeSelf ||
        Time.realtimeSinceStartupAsDouble - shownAt >= minimumDisplayTime);

    public void Play(bool flipHorizontal = false) => BeginPlayback(background, flipHorizontal);

    public void PlayTravel(bool returningToVillage) =>
        BeginPlayback(returningToVillage ? returnBackground : background, returningToVillage);

    private void BeginPlayback(Sprite backgroundSprite, bool flipHorizontal)
    {
        Hide();
        EnsureDisplay();
        if (showLoadingOverlay) ShowLoadingOverlay();
        if (frames == null || frames.Length == 0 || System.Array.Exists(frames, frame => frame == null))
        {
            Debug.LogError("Transition sequence has missing frames; keeping the black fade.", this);
            return;
        }
        if (backgroundSprite != null)
        {
            backdrop.sprite = backgroundSprite;
            artworkFit.aspectRatio = backgroundSprite.rect.width / backgroundSprite.rect.height;
            artworkFit.enabled = true;
            backdrop.enabled = true;
        }
        else
        {
            artworkFit.enabled = false;
            Stretch((RectTransform)artworkFit.transform);
        }
        // Only the walking character faces the other direction on the return trip.
        display.rectTransform.localScale = new Vector3(flipHorizontal ? -1f : 1f, 1f, 1f);
        FitTipBelowWalker();
        display.enabled = true;
        playback = StartCoroutine(PlayFrames());
    }

    private void ShowLoadingOverlay()
    {
        if (loadingOverlay == null)
        {
            loadingOverlay = new GameObject("LoadingOverlay", typeof(RectTransform));
            loadingOverlay.transform.SetParent(transform, false);
            Stretch((RectTransform)loadingOverlay.transform);
            // Low on the screen, under the walking character's face (the screen centre covered it).
            tipLabel = CreateLabel("Tip", new Vector2(0.12f, 0.14f), new Vector2(0.88f, 0.14f),
                new Vector2(0f, 70f), Vector2.zero, 28f);
            loadingLabel = CreateLabel("LoadingIndicator", Vector2.right, Vector2.right,
                new Vector2(100f, 42f), new Vector2(-72f, 42f), 21f);
        }
        bool hasTip = tips != null && tips.Length > 0;
        tipLabel.transform.parent.gameObject.SetActive(hasTip);
        if (hasTip)
        {
            tipLabel.text = tips[nextTip % tips.Length];
            nextTip = (nextTip + 1) % tips.Length;
        }
        shownAt = Time.realtimeSinceStartupAsDouble;
        loadingStep = 0;
        loadingLabel.text = LoadingSteps[0];
        loadingOverlay.SetActive(true);
    }

    private IEnumerator PlayFrames()
    {
        // Do not derive an index from elapsed time: a slow load must never skip frames.
        foreach (Sprite frame in frames)
        {
            display.sprite = frame;
            yield return new WaitForSecondsRealtime(Mathf.Max(0.01f, frameDuration));
        }
        playback = null;
        // Keep the last sprite visible until the service explicitly calls Hide().
    }

    public void Hide()
    {
        if (playback != null) StopCoroutine(playback);
        playback = null;
        if (loadingOverlay != null) loadingOverlay.SetActive(false);
        if (display != null) display.enabled = false;
        if (backdrop != null) backdrop.enabled = false;
    }

    private void EnsureDisplay()
    {
        if (display != null) return;
        Stretch((RectTransform)transform);
        var art = new GameObject("SequenceArtwork", typeof(RectTransform));
        var artRect = (RectTransform)art.transform;
        artRect.SetParent(transform, false);
        Stretch(artRect);
        artworkFit = art.AddComponent<AspectRatioFitter>();
        artworkFit.enabled = false;
        artworkFit.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;

        backdrop = CreateArtImage("SequenceBackground", artRect);
        backdrop.raycastTarget = false;
        display = CreateArtImage("SequenceFrame", artRect);
        display.preserveAspect = true;
        RectTransform frame = display.rectTransform;
        Vector2 centre = Vector2.one * 0.5f + frameOffset;
        Vector2 halfSize = Vector2.one * (frameScale * 0.5f);
        frame.anchorMin = centre - halfSize;
        frame.anchorMax = centre + halfSize;
    }

    private static Image CreateArtImage(string name, RectTransform parent)
    {
        var child = new GameObject(name, typeof(RectTransform), typeof(Image));
        var rect = (RectTransform)child.transform;
        rect.SetParent(parent, false);
        Stretch(rect);
        var image = child.GetComponent<Image>();
        image.enabled = false;
        return image;
    }

    private TMP_Text CreateLabel(string labelName, Vector2 anchorMin, Vector2 anchorMax,
        Vector2 size, Vector2 position, float fontSize)
    {
        var panel = new GameObject(labelName, typeof(RectTransform), typeof(Image));
        panel.transform.SetParent(loadingOverlay.transform, false);
        var rect = (RectTransform)panel.transform;
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.sizeDelta = size;
        rect.anchoredPosition = position;
        var backdrop = panel.GetComponent<Image>();
        backdrop.color = new Color(0.09f, 0.07f, 0.05f, 0.8f);
        backdrop.raycastTarget = false;

        var textObject = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
        textObject.transform.SetParent(rect, false);
        var label = textObject.GetComponent<TextMeshProUGUI>();
        Stretch(label.rectTransform);
        if (loadingFont != null) label.font = loadingFont;
        label.enableAutoSizing = true;
        label.fontSizeMin = 14f;
        label.fontSizeMax = fontSize;
        label.alignment = TextAlignmentOptions.Center;
        label.margin = new Vector4(8f, 3f, 8f, 3f);
        label.color = new Color(1f, 0.96f, 0.86f);
        label.raycastTarget = false;
        return label;
    }

    private void Update()
    {
        if (loadingOverlay == null || !loadingOverlay.activeSelf) return;
        int step = (int)((Time.realtimeSinceStartupAsDouble - shownAt) / 0.35) % LoadingSteps.Length;
        if (step == loadingStep) return;
        loadingStep = step;
        loadingLabel.text = LoadingSteps[step];
    }

    private void OnRectTransformDimensionsChange() => FitTipBelowWalker();

    private void FitTipBelowWalker()
    {
        if (tipLabel == null || backdrop == null || !backdrop.enabled) return;
        Vector2 viewport = ((RectTransform)transform).rect.size;
        if (viewport.y <= 0f) return;
        float artHeight = Mathf.Max(viewport.y, viewport.x / artworkFit.aspectRatio);
        // Even the lowest sole in the ten authored poses stays inside the top 90% of its frame.
        float footHeight = viewport.y * 0.5f - artHeight * (0.4f * frameScale - frameOffset.y);
        const float margin = 5f;
        RectTransform panel = (RectTransform)tipLabel.transform.parent;
        float height = Mathf.Clamp(footHeight - 2f * margin, 32f, 70f);
        float authoredCentre = viewport.y * panel.anchorMin.y;
        float centre = Mathf.Min(authoredCentre, footHeight - margin - height * 0.5f);
        centre = Mathf.Max(centre, margin + height * 0.5f);
        panel.sizeDelta = new Vector2(0f, height);
        panel.anchoredPosition = new Vector2(0f, centre - authoredCentre);
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    private void OnDisable() => Hide();
}
