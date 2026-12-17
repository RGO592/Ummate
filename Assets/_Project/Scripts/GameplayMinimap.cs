using System;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.InputSystem;

// Owned by the local HUD so suspending a gameplay scene also suspends its map camera.
public sealed class GameplayMinimap : MonoBehaviour
{
    private TutorialHud tutorial;
    private VillageBuildModeController villageBuild;
    private bool village;
    private RectTransform regionPlayer;
    private Action<bool> selectRegion;
    private Camera mapCamera;
    private RenderTexture texture;
    private Rigidbody player;
    private readonly System.Collections.Generic.List<RectTransform> headingDots = new();
    private GameObject popup;
    private Func<bool> canOpen;
    private Func<IDisposable> lockInput;
    private IDisposable inputLease;
    public bool IsOpen => inputLease != null;

    public void Bind(Rigidbody body, Transform map, Sprite marker, Sprite villageMap, Sprite forestPathMap, Transform closeTemplate,
        Func<bool> available, Func<IDisposable> acquire)
    {
        tutorial = GameplayUI.Local<TutorialHud>(gameObject.scene);
        village = gameObject.scene.name == "FarmLayout_WorkScene";
        if (village) villageBuild = GameplayUI.Local<VillageBuildModeController>(gameObject.scene);
        player = body;
        popup = map.gameObject;
        popup.SetActive(false);
        canOpen = available;
        lockInput = acquire;
        var cameraObject = new GameObject("Minimap Camera");
        SceneManager.MoveGameObjectToScene(cameraObject, gameObject.scene);
        mapCamera = cameraObject.AddComponent<Camera>();
        mapCamera.orthographic = true;
        mapCamera.orthographicSize = 16;
        mapCamera.transform.rotation = Quaternion.Euler(90, 0, 0);
        mapCamera.nearClipPlane = .1f;
        mapCamera.farClipPlane = 180;
        mapCamera.clearFlags = CameraClearFlags.SolidColor;
        mapCamera.backgroundColor = new Color32(75, 86, 68, 255);
        mapCamera.cullingMask = ~(LayerMask.GetMask("UI", "Ignore Raycast"));
        mapCamera.allowHDR = mapCamera.allowMSAA = false;
        texture = new RenderTexture(256, 256, 16, RenderTextureFormat.ARGB32) { name = "Local minimap" };
        mapCamera.targetTexture = texture;
        mapCamera.aspect = 1;
        var frame = Rect("Minimap", transform);
        frame.anchorMin = frame.anchorMax = frame.pivot = Vector2.one;
        frame.sizeDelta = new Vector2(136, 136);
        frame.anchoredPosition = new Vector2(-14, -143);
        var border = frame.gameObject.AddComponent<Image>();
        border.color = new Color32(123, 89, 61, 255);
        var button = frame.gameObject.AddComponent<Button>();
        button.targetGraphic = border;
        button.onClick.AddListener(Open);
        DrawMap(frame, 130, marker);
        var area = map.Find("Popup_Background/Map Image");
        if (!village && !tutorial) DrawMap(area, 545, marker);
        var canvas = map.GetComponent<Canvas>();
        canvas.overrideSorting = true;
        canvas.sortingOrder = 250;
        var blocker = Rect("ModalInputBlocker", map);
        blocker.anchorMin = Vector2.zero;
        blocker.anchorMax = Vector2.one;
        blocker.offsetMax = blocker.offsetMin = Vector2.zero;
        blocker.SetAsFirstSibling();
        blocker.gameObject.AddComponent<Image>().color = Color.clear;
        var close = Instantiate(closeTemplate, map, false);
        var closeButton = close.GetComponent<Button>() ?? close.gameObject.AddComponent<Button>();
        closeButton.targetGraphic = close.GetComponentInChildren<Image>(true);
        closeButton.targetGraphic.raycastTarget = true;
        closeButton.onClick.AddListener(Close);
        if (tutorial || village)
        {
            var selected = map.Find("L_button/Select");
            selected.Find("Text (TMP)").GetComponent<TMPro.TMP_Text>().text = "숲길";
            var goal = map.Find("L_button/N_Select");
            goal.Find("Text (TMP)").GetComponent<TMPro.TMP_Text>().text = "마을";
            var icon = goal.Find("icon").GetComponent<Image>();
            var forestIcon = selected.Find("icon").GetComponent<Image>();
            (forestIcon.sprite, icon.sprite) = (icon.sprite, forestIcon.sprite);
            BindRegions(area, selected, goal, tutorial ? tutorial.VillageMap : villageMap, forestPathMap, marker);
        }
        else if (gameObject.scene.name == "SpiritGridScene")
        {
            Transform selected = map.Find("L_button/Select"), other = map.Find("L_button/N_Select");
            var a = selected.Find("Text (TMP)").GetComponent<TMPro.TMP_Text>();
            var b = other.Find("Text (TMP)").GetComponent<TMPro.TMP_Text>();
            (a.text, b.text) = (b.text, a.text);
            var left = selected.Find("icon").GetComponent<Image>();
            var right = other.Find("icon").GetComponent<Image>();
            (left.sprite, right.sprite) = (right.sprite, left.sprite);
        }
        Follow();
    }

    private static RectTransform MapPin(string name, Transform parent, Sprite sprite)
    {
        var pin = Rect(name, parent);
        pin.sizeDelta = Vector2.one * 44;
        var image = pin.gameObject.AddComponent<Image>();
        image.sprite = sprite;
        image.preserveAspect = true;
        image.raycastTarget = false;
        return pin;
    }

    private void BindRegions(Transform area, Transform forest, Transform villageRow, Sprite villageArt, Sprite forestArt, Sprite marker)
    {
        var decorations = popup.transform.Find("Decoration");
        if (decorations)
            foreach (var graphic in decorations.GetComponentsInChildren<Graphic>(true))
                graphic.raycastTarget = false;
        area.GetComponent<Image>().enabled = false;
        var sheet = Rect("RegionMap", area);
        var size = ((RectTransform)area).rect.size;
        var illustration = sheet.gameObject.AddComponent<Image>();
        illustration.raycastTarget = false;
        regionPlayer = MapPin("Player", sheet, marker);
        regionPlayer.pivot = new Vector2(.5f, 0);

        Button RegionButton(Transform row)
        {
            var background = row.Find("Background").GetComponent<Image>();
            background.raycastTarget = true;
            var button = row.gameObject.AddComponent<Button>();
            button.targetGraphic = background;
            return button;
        }

        var forestButton = RegionButton(forest);
        var villageButton = RegionButton(villageRow);
        var active = forestButton.image.sprite;
        var idle = villageButton.image.sprite;
        var forestLabel = forest.Find("Text (TMP)").GetComponent<TMPro.TMP_Text>();
        var villageLabel = villageRow.Find("Text (TMP)").GetComponent<TMPro.TMP_Text>();
        float activeSize = forestLabel.fontSize, idleSize = villageLabel.fontSize;

        void SelectRegion(bool showVillage)
        {
            Sprite art = showVillage ? villageArt : forestArt;
            illustration.sprite = art;
            sheet.sizeDelta = art.rect.size * Mathf.Min(size.x / art.rect.width, size.y / art.rect.height);
            regionPlayer.gameObject.SetActive(showVillage == village);
            forestButton.image.sprite = showVillage ? idle : active;
            villageButton.image.sprite = showVillage ? active : idle;
            forest.Find("icon (1)").gameObject.SetActive(!showVillage);
            villageRow.Find("icon (1)").gameObject.SetActive(showVillage);
            forestLabel.fontSize = showVillage ? idleSize : activeSize;
            villageLabel.fontSize = showVillage ? activeSize : idleSize;
        }

        forestButton.onClick.AddListener(() => SelectRegion(false));
        villageButton.onClick.AddListener(() => SelectRegion(true));
        selectRegion = SelectRegion;
    }

    private static RectTransform Rect(string name, Transform parent)
    {
        var r = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        r.SetParent(parent, false);
        r.gameObject.layer = LayerMask.NameToLayer("UI");
        return r;
    }

    private void DrawMap(Transform parent, float size, Sprite marker)
    {
        var r = Rect("Terrain", parent);
        r.sizeDelta = Vector2.one * size;
        var raw = r.gameObject.AddComponent<RawImage>();
        raw.texture = texture;
        raw.raycastTarget = false;
        var dot = Rect("Player", r);
        dot.sizeDelta = Vector2.one * (size * .095f);
        var image = dot.gameObject.AddComponent<Image>();
        image.sprite = marker;
        image.preserveAspect = true;
        image.raycastTarget = false;
        var heading = Rect("Heading", dot);
        heading.sizeDelta = Vector2.one * (size * .023f);
        heading.localRotation = Quaternion.Euler(0, 0, 45);
        var pip = heading.gameObject.AddComponent<Image>();
        pip.color = new Color32(255, 222, 121, 255);
        pip.raycastTarget = false;
        heading.anchoredPosition = Vector2.up * dot.sizeDelta.y * .68f;
        headingDots.Add(heading);
    }

    private void Open()
    {
        if (!isActiveAndEnabled || !player || IsOpen || !canOpen()) return;
        if (village && (PrologueSequence.IsPlaying || StoryDialogue.IsOpen ||
            PlayerFeedback.CurrentUntilClick != null || (villageBuild && villageBuild.IsBuildMode))) return;
        inputLease = lockInput();
        selectRegion?.Invoke(true);
        popup.SetActive(true);
    }

    internal void Close()
    {
        if (!IsOpen) return;
        popup.SetActive(false);
        inputLease.Dispose();
        inputLease = null;
    }

    private void LateUpdate()
    {
        Follow();
        if ((tutorial || village) && !SceneTransitionService.IsTraveling && !StoryDialogue.IsOpen &&
            Application.isFocused && Keyboard.current != null && Keyboard.current.mKey.wasPressedThisFrame)
        {
            if (IsOpen) Close(); else Open();
        }
        if (IsOpen && UIEscape.WasPressed) { UIEscape.Consume(); Close(); }
    }

    private void Follow()
    {
        if (!player || !mapCamera) return;
        mapCamera.transform.position = new Vector3(player.position.x, 80, player.position.z);
        if (regionPlayer && IsOpen && regionPlayer.gameObject.activeSelf)
        {
            // Illustration pixels measured from the top left. Calibrate to the
            // fountain and west, east and south bridges in FarmLayout_WorkScene.
            Vector3 p = player.position;
            float across = p.x / (p.x < 0 ? 41.26f : 32.88f);
            float x = 848f + across * (p.x < 0 ? 442f : 362f);
            float y = 450f - p.z * (210f / 21.81f)
                - Mathf.Clamp01(Mathf.Abs(across)) * (p.x < 0 ? 32.6f : 23.7f);
            // Forest clearing (x=8), bridge (x=60) and eastern exit (x=67).
            var uv = village ? new Vector2(x / 1740f, 1f - y / 904f)
                : new Vector2(.06f + (p.x - 8f) * (.756f / 52f), .5f + p.z * .029f);
            var bounds = ((RectTransform)regionPlayer.parent).rect;
            var pin = regionPlayer.sizeDelta;
            regionPlayer.anchoredPosition = new Vector2(
                Mathf.Clamp((uv.x - .5f) * bounds.width, bounds.xMin + pin.x / 2, bounds.xMax - pin.x / 2),
                Mathf.Clamp((uv.y - .5f) * bounds.height, bounds.yMin, bounds.yMax - pin.y));
        }
        var direction = new Vector2(player.linearVelocity.x, player.linearVelocity.z);
        if (direction.sqrMagnitude < .01f) return;
        foreach (var dot in headingDots)
            dot.anchoredPosition = direction.normalized * ((RectTransform)dot.parent).sizeDelta.y * .68f;
    }

    private void OnEnable() { if (mapCamera) mapCamera.enabled = true; }
    private void OnDisable() { Close(); if (mapCamera) mapCamera.enabled = false; }
    private void OnDestroy()
    {
        if (mapCamera) { mapCamera.targetTexture = null; Destroy(mapCamera.gameObject); }
        if (texture) { texture.Release(); Destroy(texture); }
    }
}
