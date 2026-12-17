using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

// Builds the new-game intro from the designer source art (자료/프롤로그, 자료/대화일러스트):
//  1. crops every transparent 1920x1080 page layer to its opaque bounds (Art/Prologue/...), remembering where
//     the crop sat on the page, and imports the crops as uncompressed-quality sprites without mipmaps;
//  2. builds Resources/Prologue/PrologueSequence.prefab: overlay Canvas (1920x1080, Expand), full-screen
//     0-기본배경 (envelope, never stretched), a centered 1920x1080 Stage with every cut at its authored pixel
//     position, and the monologue (Quest_진행전 box, omyu pretty SDF text, down arrow, expression art).
// Re-run from Tools/Prologue/Rebuild Prologue Prefab after the art changes. Cut order and lines live below.
public static class PrologueAssetBuilder
{
    private const string SourceRoot = "자료";
    private const string ArtRoot = "Assets/_Project/Art/Prologue";
    private const string PrefabPath = "Assets/_Project/Resources/Prologue/PrologueSequence.prefab";
    private const string DialogueBoxPath = "Assets/_Project/UI/ver.3/Quest_진행전.png";
    private const string ArrowPath = "Assets/_Project/UI/ver.3/down.png";
    private const string FontPath = "Assets/_Project/Fonts/omyu pretty SDF.asset";
    private const float W = 1920f, H = 1080f;

    private enum Place { Page, LeftEdge, RightEdge, Center }

    private struct CutSpec
    {
        public string file; public bool newPage; public PrologueSequence.CutMotion motion; public Place place;
        public CutSpec(string file, bool newPage = false,
            PrologueSequence.CutMotion motion = PrologueSequence.CutMotion.Fade, Place place = Place.Page)
        { this.file = file; this.newPage = newPage; this.motion = motion; this.place = place; }
    }

    // One click = one entry. Pages clear on newPage. Speech/caption layers follow their panel in reading order.
    private static readonly CutSpec[] Cuts =
    {
        new CutSpec("1/1", newPage: true), new CutSpec("1/1-2"), new CutSpec("1/1-1"),
        new CutSpec("1/2"), new CutSpec("1/3"), new CutSpec("1/4"),
        new CutSpec("2/1", newPage: true), new CutSpec("2/1-1"), new CutSpec("2/2"), new CutSpec("2/3"),
        new CutSpec("3/1", newPage: true), new CutSpec("3/2"), new CutSpec("3/3"), new CutSpec("3/3-1"),
        new CutSpec("4/1", newPage: true), new CutSpec("4/2"), new CutSpec("4/3"), new CutSpec("4/4"),
        new CutSpec("5/1", newPage: true), new CutSpec("5/2"), new CutSpec("5/3"), new CutSpec("5/4"),
        // 2507px-wide cloud layers close over the page from both sides, then "그로부터 몇백년후..." on top.
        new CutSpec("5/5-1", motion: PrologueSequence.CutMotion.SlideFromLeft, place: Place.LeftEdge),
        new CutSpec("5/5-2", motion: PrologueSequence.CutMotion.SlideFromRight, place: Place.RightEdge),
        new CutSpec("5/6", place: Place.Center),
    };

    // Text exactly as written by the designer; the box wraps it by width only.
    private static readonly (string text, string art)[] Lines =
    {
        ("드디어 도착! 여기가 승급시험을 볼 땅이구나!", "exp_1"),
        ("고향에서 이렇게 멀리 와 본 건 처음인데...", "exp_2-1"),
        ("헤헤, 진짜 마녀가 된 기분이야.", "exp_2-2"),
        ("어디보자... 이 작은 땅이 내가 관리할 구역이고...", "exp_3-1"),
        ("근처에 고대 석도 있구나!", "exp_3-2"),
        ("땅을 가꾸는 거라면 자신 있지! 고향에서 매일 밭일을 도왔는걸.", "exp_4"),
        ("좋아, 첫 승급시험 꼭 통과하는 거야! 우선 내가 지낼 곳부터 한번 둘러볼까?", "exp_5"),
    };

    // Monologue layout on the 1920x1080 stage (top-left origin, y down). Box style/colour/size follow the
    // ChatWindowCanvas mock in GameplayUI.prefab (Quest_진행전 sliced, ~1085x312 at 1080p), widened so the
    // text clears the bust on the left (exp art occupies x 20-788).
    private static readonly Rect BoxRect = new Rect(540f, 742f, 1320f, 308f);
    private static readonly Rect TextRect = new Rect(822f, 794f, 950f, 212f);
    private static readonly Rect ArrowRect = new Rect(1774f, 984f, 60f, 36f);
    private static readonly Color TextColor = new Color(0.290f, 0.224f, 0.173f, 1f);
    private const float FontSize = 50f;

    private struct Crop { public string assetPath; public Vector2 offset; public Vector2Int size; public Vector2Int source; }

    [MenuItem("Tools/Prologue/Rebuild Prologue Prefab")]
    public static void Build()
    {
        string projectRoot = Path.GetDirectoryName(Application.dataPath);
        string prologueSrc = Path.Combine(projectRoot, SourceRoot, "프롤로그");
        string dialogueSrc = Path.Combine(projectRoot, SourceRoot, "대화일러스트");

        var crops = new Dictionary<string, Crop>();
        Crop background = CopyWhole(Path.Combine(prologueSrc, "0-기본배경.png"), $"{ArtRoot}/Background.png");
        foreach (CutSpec spec in Cuts)
            crops[spec.file] = CropToBounds(Path.Combine(prologueSrc, spec.file.Replace('/', Path.DirectorySeparatorChar) + ".png"),
                $"{ArtRoot}/Cuts/P{spec.file.Replace('/', '_')}.png");
        var lineArt = new Dictionary<string, Crop>();
        foreach (var line in Lines)
            if (!lineArt.ContainsKey(line.art))
                lineArt[line.art] = CropToBounds(Path.Combine(dialogueSrc, line.art + ".png"), $"{ArtRoot}/Dialogue/{line.art}.png");

        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        ConfigureSprite(background.assetPath);
        foreach (Crop crop in crops.Values) ConfigureSprite(crop.assetPath);
        foreach (Crop crop in lineArt.Values) ConfigureSprite(crop.assetPath);

        BuildPrefab(background, crops, lineArt);
        Debug.Log($"[PrologueAssetBuilder] {Cuts.Length} cuts, {Lines.Length} lines → {PrefabPath}");
    }

    private static Crop CopyWhole(string source, string assetPath)
    {
        Texture2D texture = Load(source);
        WritePng(texture, assetPath);
        var crop = new Crop { assetPath = assetPath, offset = Vector2.zero, size = new Vector2Int(texture.width, texture.height),
            source = new Vector2Int(texture.width, texture.height) };
        Object.DestroyImmediate(texture);
        return crop;
    }

    private static Crop CropToBounds(string source, string assetPath)
    {
        Texture2D texture = Load(source);
        int w = texture.width, h = texture.height;
        Color32[] pixels = texture.GetPixels32();
        int minX = w, maxX = -1, minRow = h, maxRow = -1;
        for (int row = 0; row < h; row++)
            for (int x = 0; x < w; x++)
                if (pixels[row * w + x].a > 0)
                {
                    if (x < minX) minX = x; if (x > maxX) maxX = x;
                    if (row < minRow) minRow = row; if (row > maxRow) maxRow = row;
                }
        if (maxX < 0) throw new System.InvalidOperationException($"완전히 투명한 이미지입니다: {source}");
        int cw = maxX - minX + 1, ch = maxRow - minRow + 1;
        var cropped = new Texture2D(cw, ch, TextureFormat.RGBA32, false);
        cropped.SetPixels32(CopyBlock(pixels, w, minX, minRow, cw, ch));
        cropped.Apply();
        WritePng(cropped, assetPath);
        // Texture rows run bottom-up; page coordinates run top-down.
        var crop = new Crop { assetPath = assetPath, offset = new Vector2(minX, h - 1 - maxRow),
            size = new Vector2Int(cw, ch), source = new Vector2Int(w, h) };
        Object.DestroyImmediate(texture);
        Object.DestroyImmediate(cropped);
        return crop;
    }

    private static Color32[] CopyBlock(Color32[] pixels, int width, int x0, int row0, int cw, int ch)
    {
        var block = new Color32[cw * ch];
        for (int r = 0; r < ch; r++) System.Array.Copy(pixels, (row0 + r) * width + x0, block, r * cw, cw);
        return block;
    }

    private static Texture2D Load(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException($"원본 이미지를 찾을 수 없습니다: {path}");
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        if (!texture.LoadImage(File.ReadAllBytes(path))) throw new IOException($"PNG를 읽을 수 없습니다: {path}");
        return texture;
    }

    private static void WritePng(Texture2D texture, string assetPath)
    {
        string full = Path.Combine(Path.GetDirectoryName(Application.dataPath), assetPath);
        Directory.CreateDirectory(Path.GetDirectoryName(full));
        File.WriteAllBytes(full, texture.EncodeToPNG());
    }

    private static void ConfigureSprite(string assetPath)
    {
        var importer = (TextureImporter)AssetImporter.GetAtPath(assetPath);
        if (importer == null) throw new IOException($"텍스처 임포터가 없습니다: {assetPath}");
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.spritePixelsPerUnit = 100f;
        importer.mipmapEnabled = false;
        importer.alphaIsTransparency = true;
        importer.npotScale = TextureImporterNPOTScale.None;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.filterMode = FilterMode.Bilinear;
        importer.maxTextureSize = 4096; // 5-5 cloud layers are 2507px wide.
        importer.textureCompression = TextureImporterCompression.CompressedHQ;
        var settings = new TextureImporterSettings();
        importer.ReadTextureSettings(settings);
        settings.spriteMeshType = SpriteMeshType.FullRect;
        settings.spriteAlignment = (int)SpriteAlignment.Center;
        importer.SetTextureSettings(settings);
        importer.SaveAndReimport();
    }

    private static void BuildPrefab(Crop background, Dictionary<string, Crop> crops, Dictionary<string, Crop> lineArt)
    {
        var root = new GameObject("PrologueSequence", typeof(RectTransform));
        try
        {
            var canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = PrologueSequence.SortingOrder;
            var scaler = root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(W, H);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            scaler.referencePixelsPerUnit = 100f;
            root.AddComponent<GraphicRaycaster>();
            var rootGroup = root.AddComponent<CanvasGroup>();
            var sequence = root.AddComponent<PrologueSequence>();

            // Full-screen paper background: covers any aspect without distorting (envelope + center crop).
            var bg = NewImage("Background", root.transform, Sprite(background.assetPath));
            Center(bg.rectTransform, new Vector2(background.size.x, background.size.y));
            var fitter = bg.gameObject.AddComponent<AspectRatioFitter>();
            fitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
            fitter.aspectRatio = (float)background.size.x / background.size.y;
            bg.raycastTarget = true; // Swallows clicks meant for the hidden gameplay UI underneath.

            var comic = NewChild("Comic", root.transform);
            Stretch(comic);
            var comicGroup = comic.gameObject.AddComponent<CanvasGroup>();
            comicGroup.blocksRaycasts = false;
            var stage = NewChild("Stage", comic);
            Center(stage, new Vector2(W, H));

            var cutEntries = new List<(RectTransform rect, CutSpec spec)>();
            for (int i = 0; i < Cuts.Length; i++)
            {
                CutSpec spec = Cuts[i];
                Crop crop = crops[spec.file];
                var image = NewImage($"Cut{i + 1:00}_{spec.file.Replace('/', '_')}", stage, Sprite(crop.assetPath));
                image.raycastTarget = false;
                image.gameObject.AddComponent<CanvasGroup>();
                Vector2 pageOrigin = spec.place switch
                {
                    Place.LeftEdge => Vector2.zero,
                    Place.RightEdge => new Vector2(W - crop.source.x, 0f),
                    Place.Center => new Vector2((W - crop.source.x) * 0.5f, (H - crop.source.y) * 0.5f),
                    _ => Vector2.zero,
                };
                // Separate the sloping borders of the hand and forest on page three.
                if (spec.file == "3/2") pageOrigin.x -= 60f;
                if (spec.file == "3/3") pageOrigin.x += 30f;
                PlaceTopLeft(image.rectTransform, pageOrigin + crop.offset, crop.size);
                cutEntries.Add((image.rectTransform, spec));
            }

            var dialogue = NewChild("Dialogue", root.transform);
            Stretch(dialogue);
            var dialogueGroup = dialogue.gameObject.AddComponent<CanvasGroup>();
            dialogueGroup.blocksRaycasts = false;
            var dStage = NewChild("Stage", dialogue);
            Center(dStage, new Vector2(W, H));

            var box = NewImage("Box", dStage, Sprite(DialogueBoxPath));
            box.type = Image.Type.Sliced;
            box.raycastTarget = false;
            PlaceTopLeft(box.rectTransform, BoxRect.position, BoxRect.size);

            Crop firstArt = lineArt[Lines[0].art];
            var portrait = NewImage("Illustration", dStage, Sprite(firstArt.assetPath));
            portrait.raycastTarget = false;
            PlaceTopLeft(portrait.rectTransform, firstArt.offset, firstArt.size);

            var textGo = new GameObject("Text", typeof(RectTransform));
            textGo.transform.SetParent(dStage, false);
            var text = textGo.AddComponent<TextMeshProUGUI>();
            text.font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
            if (text.font == null) throw new IOException($"폰트 에셋이 없습니다: {FontPath}");
            text.fontSize = FontSize;
            text.color = TextColor;
            text.alignment = TextAlignmentOptions.Left; // Vertically centred in the box, left-aligned.
            text.textWrappingMode = TextWrappingModes.Normal;
            text.overflowMode = TextOverflowModes.Overflow;
            text.lineSpacing = 8f;
            text.raycastTarget = false;
            text.text = Lines[0].text;
            PlaceTopLeft(text.rectTransform, TextRect.position, TextRect.size);

            var arrow = NewImage("NextArrow", dStage, Sprite(ArrowPath));
            arrow.raycastTarget = false;
            arrow.preserveAspect = true;
            PlaceTopLeft(arrow.rectTransform, ArrowRect.position, ArrowRect.size);

            var so = new SerializedObject(sequence);
            so.FindProperty("canvas").objectReferenceValue = canvas;
            so.FindProperty("rootGroup").objectReferenceValue = rootGroup;
            so.FindProperty("comicGroup").objectReferenceValue = comicGroup;
            so.FindProperty("dialogueGroup").objectReferenceValue = dialogueGroup;
            so.FindProperty("illustration").objectReferenceValue = portrait;
            so.FindProperty("dialogueText").objectReferenceValue = text;
            so.FindProperty("nextArrow").objectReferenceValue = arrow.rectTransform;
            SerializedProperty cutsProp = so.FindProperty("cuts");
            cutsProp.arraySize = cutEntries.Count;
            for (int i = 0; i < cutEntries.Count; i++)
            {
                SerializedProperty element = cutsProp.GetArrayElementAtIndex(i);
                element.FindPropertyRelative("target").objectReferenceValue = cutEntries[i].rect;
                element.FindPropertyRelative("newPage").boolValue = cutEntries[i].spec.newPage;
                element.FindPropertyRelative("motion").enumValueIndex = (int)cutEntries[i].spec.motion;
            }
            SerializedProperty linesProp = so.FindProperty("lines");
            linesProp.arraySize = Lines.Length;
            for (int i = 0; i < Lines.Length; i++)
            {
                Crop art = lineArt[Lines[i].art];
                SerializedProperty element = linesProp.GetArrayElementAtIndex(i);
                element.FindPropertyRelative("text").stringValue = Lines[i].text;
                element.FindPropertyRelative("illustration").objectReferenceValue = Sprite(art.assetPath);
                element.FindPropertyRelative("illustrationPosition").vector2Value = new Vector2(art.offset.x, -art.offset.y);
            }
            so.ApplyModifiedPropertiesWithoutUndo();

            string full = Path.Combine(Path.GetDirectoryName(Application.dataPath), PrefabPath);
            Directory.CreateDirectory(Path.GetDirectoryName(full));
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath, out bool saved);
            if (!saved) throw new IOException($"프리팹 저장 실패: {PrefabPath}");
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
        AssetDatabase.SaveAssets();
    }

    private static Sprite Sprite(string assetPath)
    {
        var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(assetPath);
        if (sprite == null) throw new IOException($"스프라이트를 불러올 수 없습니다: {assetPath}");
        return sprite;
    }

    private static RectTransform NewChild(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    private static Image NewImage(string name, Transform parent, Sprite sprite)
    {
        var rect = NewChild(name, parent);
        var image = rect.gameObject.AddComponent<Image>();
        image.sprite = sprite;
        return image;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.offsetMin = Vector2.zero; rect.offsetMax = Vector2.zero;
    }

    private static void Center(RectTransform rect, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = size;
    }

    // Stage pixel rect (top-left origin, y down) → RectTransform anchored to the stage's top-left corner.
    private static void PlaceTopLeft(RectTransform rect, Vector2 topLeft, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(topLeft.x, -topLeft.y);
        rect.sizeDelta = size;
    }
}
