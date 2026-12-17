using System;
using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// New-game intro: comic prologue (자료/프롤로그) then the heroine's monologue (자료/대화일러스트).
// Own prefab + overlay Canvas (Resources/Prologue/PrologueSequence, built by PrologueAssetBuilder); it never
// touches GameplayUI. Started only by MainMenuController after GameSaveSystem.NewGame() succeeds, so
// Continue/Load never plays it and nothing is saved about it.
// While it plays: game time is paused (Time.timeScale = 0), the scene's input components and gameplay
// windows are disabled, and every other Canvas below the travel curtain is hidden. Everything is restored
// and this object destroyed when the last line is dismissed.
// Layout: CanvasScaler 1920x1080 (Expand) + a centered 1920x1080 "Stage" RectTransform; each cut is a
// cropped sprite at its authored pixel position, so the page keeps its composition at any resolution.
[DisallowMultipleComponent]
public sealed class PrologueSequence : MonoBehaviour
{
    public enum CutMotion { Fade, SlideFromLeft, SlideFromRight }

    [Serializable]
    public sealed class Cut
    {
        public RectTransform target;
        [Tooltip("Clears the previous page's cuts before this one appears.")]
        public bool newPage;
        public CutMotion motion;
    }

    [Serializable]
    public sealed class Line
    {
        [TextArea(2, 4)] public string text;
        public Sprite illustration;
        public Vector2 illustrationPosition;
    }

    public const string ResourcePath = "Prologue/PrologueSequence";
    public const int SortingOrder = 30000;

    public static bool IsPlaying => current != null;
    public static event Action Finished;

    private static PrologueSequence current;
    private Action<Scene> onCompleted;

    [SerializeField] private Canvas canvas;
    [SerializeField] private CanvasGroup rootGroup;
    [SerializeField] private CanvasGroup comicGroup;
    [SerializeField] private Cut[] cuts = new Cut[0];
    [SerializeField] private CanvasGroup dialogueGroup;
    [SerializeField] private Image illustration;
    [SerializeField] private TMP_Text dialogueText;
    [SerializeField] private RectTransform nextArrow;
    [SerializeField] private Line[] lines = new Line[0];
    [SerializeField, Min(0f)] private float fadeSeconds = 0.35f;
    [SerializeField, Min(0f)] private float slideSeconds = 0.7f;
    [SerializeField, Min(0f)] private float pageFadeSeconds = 0.3f;
    [SerializeField, Min(1f)] private float charactersPerSecond = 40f;
    [SerializeField, Min(0f)] private float inputDebounceSeconds = 0.25f;
    [SerializeField] private float arrowBobPixels = 8f;
    [SerializeField] private float arrowBobSpeed = 4f;
    [Header("Skip")]
    [SerializeField] private bool showSkipButton = true;
    [SerializeField] private string skipLabel = "건너뛰기";
    [SerializeField, Tooltip("Top-right corner offset on the 1920x1080 canvas (right, top margins).")]
    private Vector2 skipMargin = new Vector2(40f, 36f);
    [SerializeField] private Vector2 skipSize = new Vector2(200f, 72f);

    private Scene gameplayScene;
    private float previousTimeScale = 1f;
    private float nextInputTime;
    private Vector2 arrowBase;
    private readonly List<Behaviour> disabledBehaviours = new List<Behaviour>();
    private readonly List<Canvas> hiddenCanvases = new List<Canvas>();
    private readonly List<int> revealedOnPage = new List<int>();
    private Vector2[] cutHomes;
    private bool locked;
    private bool finished;
    private RectTransform skipButton;

    // Spawns the intro into the given gameplay scene. Returns null (and logs) when the prefab is missing,
    // so a broken intro never blocks starting a new game.
    public static PrologueSequence Play(Scene scene, Action<Scene> onCompleted = null)
    {
        if (current != null) return current;
        var prefab = Resources.Load<PrologueSequence>(ResourcePath);
        if (prefab == null)
        {
            Debug.LogWarning($"프롤로그 프리팹을 찾을 수 없습니다: Resources/{ResourcePath}");
            return null;
        }
        PrologueSequence instance = Instantiate(prefab);
        instance.name = prefab.name;
        if (scene.IsValid() && scene.isLoaded) SceneManager.MoveGameObjectToScene(instance.gameObject, scene);
        instance.gameplayScene = scene.IsValid() ? scene : instance.gameObject.scene;
        instance.onCompleted = onCompleted;
        current = instance;
        return instance;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        current = null;
        Finished = null;
    }

    private void Awake()
    {
        if (canvas != null) canvas.sortingOrder = SortingOrder;
        cutHomes = new Vector2[cuts.Length];
        for (int i = 0; i < cuts.Length; i++)
        {
            if (cuts[i].target == null) continue;
            cutHomes[i] = cuts[i].target.anchoredPosition;
            cuts[i].target.gameObject.SetActive(false);
        }
        if (dialogueGroup != null)
        {
            dialogueGroup.alpha = 0f;
            dialogueGroup.gameObject.SetActive(false);
        }
        if (nextArrow != null)
        {
            arrowBase = nextArrow.anchoredPosition;
            nextArrow.gameObject.SetActive(false);
        }
        if (comicGroup != null) comicGroup.alpha = 1f;
        if (rootGroup != null) rootGroup.alpha = 1f;
        if (showSkipButton) BuildSkipButton();
    }

    private void Start()
    {
        if (current == null) current = this; // Placed by hand in a scene for testing.
        if (!gameplayScene.IsValid()) gameplayScene = gameObject.scene;
        Lock();
        StartCoroutine(Run());
    }

    private void OnDestroy()
    {
        // Scene unloaded mid-intro (or the run failed): never leave the game paused or locked.
        Unlock();
        if (current == this) current = null;
    }

    private IEnumerator Run()
    {
        // The click that pressed "새 게임" must not also skip the first cut.
        nextInputTime = Time.unscaledTime + inputDebounceSeconds;

        // One press = one cut. Fades/slides run alongside the wait; a press while one is still running snaps
        // it to its end and shows the next cut at once, so no press is ever spent only finishing an animation.
        for (int i = 0; i < cuts.Length; i++)
        {
            if (cuts[i].target == null) continue;
            if (cuts[i].newPage && revealedOnPage.Count > 0) ClearPage();
            Reveal(i);
            yield return WaitForAdvance();
            SnapAnimations();
        }

        yield return Fade(comicGroup, 1f, 0f, pageFadeSeconds);
        if (comicGroup != null) comicGroup.gameObject.SetActive(false);

        if (dialogueGroup != null && lines.Length > 0)
        {
            dialogueGroup.gameObject.SetActive(true);
            ShowLine(0, 0);
            yield return Fade(dialogueGroup, 0f, 1f, pageFadeSeconds);
            for (int i = 0; i < lines.Length; i++)
            {
                yield return TypeLine(i);
                yield return WaitForAdvance(showArrow: true);
            }
        }

        yield return Fade(rootGroup, 1f, 0f, pageFadeSeconds);
        Finish();
    }

    private void Reveal(int index)
    {
        Cut cut = cuts[index];
        RectTransform target = cut.target;
        Vector2 home = cutHomes[index];
        CanvasGroup group = target.GetComponent<CanvasGroup>();
        target.gameObject.SetActive(true);
        revealedOnPage.Add(index);

        float seconds = cut.motion == CutMotion.Fade ? fadeSeconds : slideSeconds;
        Vector2 from = home;
        if (cut.motion == CutMotion.SlideFromLeft) from.x = VisibleLeft() - target.rect.width - 1f;
        else if (cut.motion == CutMotion.SlideFromRight) from.x = VisibleRight() + 1f;

        void Apply(float k)
        {
            if (cut.motion == CutMotion.Fade)
            {
                target.anchoredPosition = home;
                if (group != null) group.alpha = k;
            }
            else
            {
                target.anchoredPosition = Vector2.LerpUnclamped(from, home, Mathf.SmoothStep(0f, 1f, k));
                if (group != null) group.alpha = 1f;
            }
        }
        Apply(0f);
        Animate(seconds, Apply);
    }

    // The previous page fades out while the new page's first cut fades in.
    private void ClearPage()
    {
        var cleared = new List<RectTransform>();
        foreach (int index in revealedOnPage) cleared.Add(cuts[index].target);
        revealedOnPage.Clear();
        Animate(pageFadeSeconds, k =>
        {
            foreach (RectTransform rect in cleared)
            {
                CanvasGroup group = rect.GetComponent<CanvasGroup>();
                if (group != null) group.alpha = 1f - k;
                if (k >= 1f) rect.gameObject.SetActive(false);
            }
        });
    }

    private readonly List<(Coroutine routine, Action<float> apply)> animations = new List<(Coroutine, Action<float>)>();

    private void Animate(float seconds, Action<float> apply)
    {
        animations.Add((StartCoroutine(Tween(seconds, apply)), apply));
    }

    private static IEnumerator Tween(float seconds, Action<float> apply)
    {
        for (float t = 0f; t < seconds; t += Time.unscaledDeltaTime)
        {
            apply(t / seconds);
            yield return null;
        }
        apply(1f);
    }

    private void SnapAnimations()
    {
        foreach (var (routine, apply) in animations)
        {
            if (routine != null) StopCoroutine(routine);
            apply(1f); // Idempotent end state.
        }
        animations.Clear();
    }

    private void ShowLine(int index, int visibleCharacters)
    {
        Line line = lines[index];
        if (illustration != null)
        {
            illustration.enabled = line.illustration != null;
            if (line.illustration != null && illustration.sprite != line.illustration)
            {
                illustration.sprite = line.illustration;
                illustration.SetNativeSize();
                illustration.rectTransform.anchoredPosition = line.illustrationPosition;
            }
        }
        if (dialogueText != null)
        {
            dialogueText.text = KeepWordsTogether(line.text);
            dialogueText.maxVisibleCharacters = visibleCharacters;
        }
    }

    // TMP may break Hangul between any two syllables ("도/왔는걸"); <nobr> per word keeps line breaks at the
    // spaces the writer put in, without changing the text or the project-wide TMP line-breaking settings.
    private static string KeepWordsTogether(string text) =>
        string.IsNullOrEmpty(text) ? text : Regex.Replace(text, @"\S+", "<nobr>$0</nobr>");

    private IEnumerator TypeLine(int index)
    {
        ShowLine(index, 0);
        if (dialogueText == null) yield break;
        dialogueText.ForceMeshUpdate();
        int total = dialogueText.textInfo.characterCount;
        for (float shown = 0f; shown < total; shown += charactersPerSecond * Time.unscaledDeltaTime)
        {
            if (AdvancePressed()) break; // First press completes the line, the next one advances.
            dialogueText.maxVisibleCharacters = Mathf.FloorToInt(shown);
            yield return null;
        }
        dialogueText.maxVisibleCharacters = int.MaxValue;
    }

    private IEnumerator WaitForAdvance(bool showArrow = false)
    {
        if (nextArrow != null) nextArrow.gameObject.SetActive(showArrow);
        float start = Time.unscaledTime;
        while (!AdvancePressed())
        {
            if (showArrow && nextArrow != null)
                nextArrow.anchoredPosition = arrowBase +
                    Vector2.up * (Mathf.Sin((Time.unscaledTime - start) * arrowBobSpeed) * arrowBobPixels);
            yield return null;
        }
        if (nextArrow != null)
        {
            nextArrow.anchoredPosition = arrowBase;
            nextArrow.gameObject.SetActive(false);
        }
    }

    private static IEnumerator Fade(CanvasGroup group, float from, float to, float seconds)
    {
        if (group == null) yield break;
        for (float t = 0f; t < seconds; t += Time.unscaledDeltaTime)
        {
            group.alpha = Mathf.Lerp(from, to, t / seconds);
            yield return null;
        }
        group.alpha = to;
    }

    // Left click / Space / Enter only, and only while this intro runs; debounced so one press = one step.
    private bool AdvancePressed()
    {
        if (Time.unscaledTime < nextInputTime) return false;
        Mouse mouse = Mouse.current;
        Keyboard keyboard = Keyboard.current;
        bool pressed = (mouse != null && mouse.leftButton.wasPressedThisFrame && !PointerOnSkipButton(mouse)) ||
                       (keyboard != null && (keyboard.spaceKey.wasPressedThisFrame ||
                                             keyboard.enterKey.wasPressedThisFrame ||
                                             keyboard.numpadEnterKey.wasPressedThisFrame));
        if (pressed) nextInputTime = Time.unscaledTime + inputDebounceSeconds;
        return pressed;
    }

    // Stage-space x of the visible canvas edges (the canvas is wider than 1920 on wide screens).
    private float VisibleLeft() => -(CanvasWidth() - 1920f) * 0.5f;
    private float VisibleRight() => 1920f + (CanvasWidth() - 1920f) * 0.5f;
    private float CanvasWidth() =>
        canvas != null ? Mathf.Max(1920f, ((RectTransform)canvas.transform).rect.width) : 1920f;

    private void Lock()
    {
        if (locked) return;
        locked = true;
        previousTimeScale = Time.timeScale > 0f ? Time.timeScale : 1f;
        Time.timeScale = 0f;

        // The scene's own input list (movement, build, interaction, quickbar) plus gameplay windows/hotkeys.
        QuestWindow quest = FindInScene<QuestWindow>();
        if (quest != null)
        {
            foreach (Behaviour behaviour in quest.InputComponents) DisableTracked(behaviour);
            if (quest.PlayerBody != null && !quest.PlayerBody.isKinematic)
            {
                quest.PlayerBody.linearVelocity = Vector3.zero;
                quest.PlayerBody.angularVelocity = Vector3.zero;
            }
        }
        DisableAll<QuestWindow>();
        DisableAll<PauseMenu>();
        DisableAll<HabitatJournalUI>();
        DisableAll<TradingPostUI>();
        DisableAll<DesignerInventoryPopup>();

        // HUD, quickbar, gold, energy, mission, menu/DEV buttons, build UI: every other canvas is hidden.
        foreach (Canvas other in FindObjectsByType<Canvas>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (other == null || other == canvas || !other.enabled || !other.isRootCanvas) continue;
            if (other.renderMode != RenderMode.WorldSpace && other.sortingOrder >= SortingOrder) continue; // Travel curtain.
            if (other.transform.IsChildOf(transform)) continue;
            other.enabled = false;
            hiddenCanvases.Add(other);
        }
    }

    private void Unlock()
    {
        if (!locked) return;
        locked = false;
        foreach (Canvas hidden in hiddenCanvases) if (hidden != null) hidden.enabled = true;
        hiddenCanvases.Clear();
        foreach (Behaviour behaviour in disabledBehaviours) if (behaviour != null) behaviour.enabled = true;
        disabledBehaviours.Clear();
        if (Time.timeScale == 0f) Time.timeScale = previousTimeScale;
    }

    // "건너뛰기": ends the comic and the monologue at once, from any cut or line. It runs the same Finish as
    // watching to the end (unlock → Q01 announcement → Finished → destroy), so both leave the same game state.
    // A confirmation dialog, if one is wanted later, goes in OnSkipClicked before calling Skip.
    public void Skip()
    {
        if (finished) return;
        StopAllCoroutines(); // Run, typing and cut tweens: nothing advances after this.
        animations.Clear();
        Finish();
    }

    private void OnSkipClicked() => Skip();

    // Top-right of the canvas (not the 1920x1080 stage), so it stays in the visible corner on any aspect.
    // Uses the dialogue box panel and font already in this prefab; no new art.
    private void BuildSkipButton()
    {
        var go = new GameObject("SkipButton", typeof(RectTransform), typeof(Image), typeof(Button));
        skipButton = (RectTransform)go.transform;
        skipButton.SetParent(canvas != null ? canvas.transform : transform, false);
        skipButton.SetAsLastSibling();
        skipButton.anchorMin = skipButton.anchorMax = skipButton.pivot = new Vector2(1f, 1f);
        skipButton.anchoredPosition = new Vector2(-skipMargin.x, -skipMargin.y);
        skipButton.sizeDelta = skipSize;

        var image = go.GetComponent<Image>();
        Image box = dialogueGroup != null ? dialogueGroup.transform.Find("Stage/Box")?.GetComponent<Image>() : null;
        image.sprite = box != null ? box.sprite : null;
        image.type = image.sprite != null && image.sprite.border != Vector4.zero ? Image.Type.Sliced : Image.Type.Simple;
        // The box border (~55 px each side) is drawn at half size so the corners fit a 72 px tall button.
        if (image.type == Image.Type.Sliced) image.pixelsPerUnitMultiplier = 2f;
        image.color = image.sprite != null ? Color.white : new Color(0.98f, 0.95f, 0.88f, 0.95f);
        image.raycastTarget = true;

        var button = go.GetComponent<Button>();
        button.targetGraphic = image;
        button.navigation = new Navigation { mode = Navigation.Mode.None }; // Space/Enter keep advancing the intro.
        button.onClick.AddListener(OnSkipClicked);

        var labelGo = new GameObject("Label", typeof(RectTransform));
        labelGo.transform.SetParent(skipButton, false);
        var rect = (RectTransform)labelGo.transform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        var label = labelGo.AddComponent<TextMeshProUGUI>();
        if (dialogueText != null)
        {
            label.font = dialogueText.font;
            label.color = dialogueText.color;
        }
        label.text = skipLabel;
        label.fontSize = 34f;
        label.alignment = TextAlignmentOptions.Center;
        label.raycastTarget = false;
    }

    // A press on the skip button belongs to the button, never to "next cut / next line".
    private bool PointerOnSkipButton(Mouse mouse) =>
        skipButton != null && skipButton.gameObject.activeInHierarchy &&
        RectTransformUtility.RectangleContainsScreenPoint(skipButton, mouse.position.ReadValue(), null);

    private void Finish()
    {
        if (finished) return;
        finished = true;
        if (skipButton != null) skipButton.gameObject.SetActive(false);
        Unlock();
        if (current == this) current = null;
        try { AnnounceCurrentQuest(); }
        catch (Exception exception) { Debug.LogException(exception); }
        try { onCompleted?.Invoke(gameplayScene); }
        catch (Exception exception) { Debug.LogException(exception); }
        try { Finished?.Invoke(); }
        catch (Exception exception) { Debug.LogException(exception); }
        Destroy(gameObject);
    }

    // A new game starts Q01 quietly (QuestLog.RestoreState); once the intro is gone the player is told,
    // with the same message and sound QuestLog uses for a newly started quest.
    private void AnnounceCurrentQuest()
    {
        QuestLog log = FindInScene<QuestLog>();
        QuestLog.Entry main = log != null ? log.CurrentMain : null;
        if (main == null) return;
        AudioManager.Play(GameSfx.QuestStart);
        PlayerFeedback.Toast($"새 퀘스트: {main.Definition.Title}");
    }

    private void DisableAll<T>() where T : Behaviour
    {
        if (!gameplayScene.IsValid() || !gameplayScene.isLoaded) return;
        foreach (GameObject root in gameplayScene.GetRootGameObjects())
            foreach (T behaviour in root.GetComponentsInChildren<T>(true))
                DisableTracked(behaviour);
    }

    private void DisableTracked(Behaviour behaviour)
    {
        if (behaviour == null || !behaviour.enabled || disabledBehaviours.Contains(behaviour)) return;
        behaviour.enabled = false;
        disabledBehaviours.Add(behaviour);
    }

    private T FindInScene<T>() where T : Component
    {
        if (!gameplayScene.IsValid() || !gameplayScene.isLoaded) return null;
        foreach (GameObject root in gameplayScene.GetRootGameObjects())
        {
            T found = root.GetComponentInChildren<T>(true);
            if (found != null) return found;
        }
        return null;
    }
}
