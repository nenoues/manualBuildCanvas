using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

public partial class InteractionPlacementController
{
    private RectTransform GetDynamicUiRoot()
    {
        Canvas canvas = rootCanvas != null ? rootCanvas : GetComponentInParent<Canvas>(true);
        if (canvas == null) return transform as RectTransform;
        return canvas.transform as RectTransform;
    }

    private RectTransform CreateRuntimePanel(string name, RectTransform root, Vector2 size, Button anchorButton)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(root, false);

        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0.5f, 0.5f);
        rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0f, 1f);
        rt.sizeDelta = size;

        var img = go.GetComponent<Image>();
        img.color = new Color(0.08f, 0.08f, 0.08f, 0.94f);

        PlacePanelNearButton(rt, anchorButton, size);
        return rt;
    }

    private TMP_Text CreateRuntimeText(RectTransform parent, string name, string text, int fontSize, TextAlignmentOptions alignment, Rect rect)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);

        var rt = go.GetComponent<RectTransform>();
        ApplyTopLeftRect(rt, rect);

        var tmp = go.GetComponent<TextMeshProUGUI>();
        tmp.text = text ?? "";
        tmp.fontSize = fontSize;
        tmp.alignment = alignment;
        tmp.color = Color.white;
        tmp.enableWordWrapping = false;
        tmp.overflowMode = TextOverflowModes.Ellipsis;

        var font = ResolveRuntimeGeneratedUiFont();
        if (font != null) tmp.font = font;

        return tmp;
    }

    private TMP_FontAsset ResolveRuntimeGeneratedUiFont()
    {
        if (runtimeGeneratedUiFont != null) return runtimeGeneratedUiFont;

#if UNITY_EDITOR
        string path = UnityEditor.AssetDatabase.GUIDToAssetPath(RuntimeGeneratedUiFontGuid);
        if (!string.IsNullOrEmpty(path))
            runtimeGeneratedUiFont = UnityEditor.AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(path);
#endif

        return runtimeGeneratedUiFont;
    }

    public static bool IsTypingInTextInput()
    {
        if (EventSystem.current == null) return false;

        var go = EventSystem.current.currentSelectedGameObject;
        if (go == null) return false;

        var tmpInput = go.GetComponentInParent<TMP_InputField>();
        if (tmpInput != null) return tmpInput.isFocused || tmpInput.isActiveAndEnabled;

        var legacyInput = go.GetComponentInParent<InputField>();
        if (legacyInput != null) return legacyInput.isFocused || legacyInput.isActiveAndEnabled;

        return false;
    }

    private Button CreateRuntimeButton(RectTransform parent, string name, string text, Rect rect, Action onClick)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);

        var rt = go.GetComponent<RectTransform>();
        ApplyTopLeftRect(rt, rect);

        var image = go.GetComponent<Image>();
        image.color = new Color(0.22f, 0.22f, 0.22f, 1f);

        var button = go.GetComponent<Button>();
        button.targetGraphic = image;
        if (onClick != null) button.onClick.AddListener(() => onClick());

        CreateRuntimeText(rt, "Text", text, 18, TextAlignmentOptions.Center, new Rect(0, 0, rect.width, rect.height));
        return button;
    }

    private TMP_InputField CreateRemarkInput(RectTransform parent, Rect rect)
    {
        var go = new GameObject("RemarkInput", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Outline), typeof(TMP_InputField));
        go.transform.SetParent(parent, false);

        var rt = go.GetComponent<RectTransform>();
        ApplyTopLeftRect(rt, rect);

        var image = go.GetComponent<Image>();
        image.color = new Color(0.96f, 0.97f, 0.98f, 1f);

        var outline = go.GetComponent<Outline>();
        outline.effectColor = new Color(0.28f, 0.34f, 0.40f, 0.9f);
        outline.effectDistance = new Vector2(1f, -1f);

        var viewportGo = new GameObject("TextArea", typeof(RectTransform), typeof(RectMask2D));
        viewportGo.transform.SetParent(go.transform, false);
        var viewport = viewportGo.GetComponent<RectTransform>();
        viewport.anchorMin = Vector2.zero;
        viewport.anchorMax = Vector2.one;
        viewport.offsetMin = new Vector2(12f, 6f);
        viewport.offsetMax = new Vector2(-12f, -6f);

        float textWidth = Mathf.Max(0f, rect.width - 24f);
        float textHeight = Mathf.Max(0f, rect.height - 12f);

        var placeholder = CreateRuntimeText(viewport, "Placeholder", "请输入备注说明", 18, TextAlignmentOptions.MidlineLeft, new Rect(0, 0, textWidth, textHeight));
        StretchToParent(placeholder.rectTransform);
        placeholder.color = new Color(0.34f, 0.38f, 0.42f, 0.72f);
        placeholder.overflowMode = TextOverflowModes.Masking;

        var text = CreateRuntimeText(viewport, "Text", "", 18, TextAlignmentOptions.MidlineLeft, new Rect(0, 0, textWidth, textHeight));
        StretchToParent(text.rectTransform);
        text.color = new Color(0.08f, 0.09f, 0.10f, 1f);
        text.overflowMode = TextOverflowModes.Masking;

        var input = go.GetComponent<TMP_InputField>();
        input.targetGraphic = image;
        input.textViewport = viewport;
        input.textComponent = text;
        input.placeholder = placeholder;
        input.contentType = TMP_InputField.ContentType.Standard;
        input.inputType = TMP_InputField.InputType.Standard;
        input.keyboardType = TouchScreenKeyboardType.Default;
        input.lineType = TMP_InputField.LineType.SingleLine;
        input.characterLimit = 80;
        input.richText = false;
        input.resetOnDeActivation = false;
        input.restoreOriginalTextOnEscape = false;
        input.shouldHideMobileInput = true;
        input.customCaretColor = true;
        input.caretColor = new Color(0.05f, 0.10f, 0.18f, 1f);
        input.selectionColor = new Color(0.20f, 0.45f, 0.85f, 0.35f);
        input.caretWidth = 2;

        input.transition = Selectable.Transition.ColorTint;
        var colors = input.colors;
        colors.normalColor = new Color(0.96f, 0.97f, 0.98f, 1f);
        colors.highlightedColor = Color.white;
        colors.selectedColor = Color.white;
        colors.pressedColor = new Color(0.92f, 0.95f, 1f, 1f);
        colors.disabledColor = new Color(0.72f, 0.72f, 0.72f, 1f);
        input.colors = colors;
        return input;
    }

    private void StretchToParent(RectTransform rt)
    {
        if (rt == null) return;

        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0f, 0.5f);
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

    private void CreateVersionScrollList(RectTransform panel, Rect rect, List<PlacementProgressVersionInfo> versions)
    {
        var scrollGo = new GameObject("VersionScroll", typeof(RectTransform), typeof(ScrollRect));
        scrollGo.transform.SetParent(panel, false);
        var scrollRt = scrollGo.GetComponent<RectTransform>();
        ApplyTopLeftRect(scrollRt, rect);

        var viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Mask));
        viewportGo.transform.SetParent(scrollGo.transform, false);
        var viewport = viewportGo.GetComponent<RectTransform>();
        viewport.anchorMin = Vector2.zero;
        viewport.anchorMax = Vector2.one;
        viewport.offsetMin = Vector2.zero;
        viewport.offsetMax = Vector2.zero;
        viewportGo.GetComponent<Image>().color = new Color(0.04f, 0.04f, 0.04f, 0.85f);
        viewportGo.GetComponent<Mask>().showMaskGraphic = true;

        var contentGo = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        contentGo.transform.SetParent(viewportGo.transform, false);
        var content = contentGo.GetComponent<RectTransform>();
        content.anchorMin = new Vector2(0f, 1f);
        content.anchorMax = new Vector2(1f, 1f);
        content.pivot = new Vector2(0.5f, 1f);
        content.anchoredPosition = Vector2.zero;
        content.sizeDelta = new Vector2(0f, versions.Count * 54f);

        var layout = contentGo.GetComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(6, 6, 6, 6);
        layout.spacing = 6f;
        layout.childControlHeight = true;
        layout.childControlWidth = true;
        layout.childForceExpandHeight = false;
        layout.childForceExpandWidth = true;

        var fitter = contentGo.GetComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        var scroll = scrollGo.GetComponent<ScrollRect>();
        scroll.viewport = viewport;
        scroll.content = content;
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped;

        for (int i = 0; i < versions.Count; i++)
        {
            var version = versions[i];
            var itemGo = new GameObject("VersionItem", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button), typeof(LayoutElement));
            itemGo.transform.SetParent(content, false);

            var itemRt = itemGo.GetComponent<RectTransform>();
            itemRt.sizeDelta = new Vector2(0f, 52f);

            var layoutElement = itemGo.GetComponent<LayoutElement>();
            layoutElement.preferredHeight = 52f;
            layoutElement.minHeight = 52f;

            var image = itemGo.GetComponent<Image>();
            image.color = (version.timestamp == _activeProgressVersionTimestamp)
                ? new Color(0.18f, 0.28f, 0.32f, 1f)
                : new Color(0.13f, 0.13f, 0.13f, 1f);

            var button = itemGo.GetComponent<Button>();
            button.targetGraphic = image;

            string ts = version.timestamp;
            button.onClick.AddListener(() => LoadSnapshotNow(ts));

            string label = $"{version.snapshotFileName}\n备注:{version.remark}";
            var text = CreateRuntimeText(itemRt, "Text", label, 16, TextAlignmentOptions.Left, new Rect(10, -6, progressVersionPanelSize.x - 52, 44));
            text.enableWordWrapping = false;
            text.overflowMode = TextOverflowModes.Ellipsis;
        }
    }

    private void ApplyTopLeftRect(RectTransform rt, Rect rect)
    {
        rt.anchorMin = new Vector2(0f, 1f);
        rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = new Vector2(rect.x, rect.y);
        rt.sizeDelta = new Vector2(rect.width, rect.height);
    }

    private void PlacePanelNearButton(RectTransform panel, Button anchorButton, Vector2 size)
    {
        RectTransform root = panel.parent as RectTransform;
        if (root == null)
        {
            panel.anchoredPosition = Vector2.zero;
            return;
        }

        Rect rootRect = root.rect;
        float x = rootRect.xMin + progressPanelMargin;
        float y = rootRect.yMax - progressPanelMargin;

        if (anchorButton != null)
        {
            RectTransform anchorRt = anchorButton.GetComponent<RectTransform>();
            if (anchorRt != null && TryGetRectInRoot(root, anchorRt, out var anchorRect))
            {
                x = anchorRect.xMax + progressPanelMargin;
                y = anchorRect.yMax;

                if (x + size.x > rootRect.xMax - progressPanelMargin)
                    x = anchorRect.xMin - size.x - progressPanelMargin;
            }
        }

        x = Mathf.Clamp(x, rootRect.xMin + progressPanelMargin, rootRect.xMax - size.x - progressPanelMargin);
        y = Mathf.Clamp(y, rootRect.yMin + size.y + progressPanelMargin, rootRect.yMax - progressPanelMargin);
        panel.anchoredPosition = new Vector2(x, y);
    }

    private bool TryGetRectInRoot(RectTransform root, RectTransform target, out Rect rect)
    {
        rect = default;
        if (root == null || target == null) return false;

        Camera eventCam = GetCanvasEventCamera();
        Vector3[] corners = new Vector3[4];
        target.GetWorldCorners(corners);

        if (!TryWorldToRootLocal(root, corners[0], eventCam, out var bl)) return false;
        if (!TryWorldToRootLocal(root, corners[2], eventCam, out var tr)) return false;

        rect = Rect.MinMaxRect(bl.x, bl.y, tr.x, tr.y);
        return true;
    }

    private bool TryWorldToRootLocal(RectTransform root, Vector3 world, Camera eventCam, out Vector2 local)
    {
        Vector2 screen = RectTransformUtility.WorldToScreenPoint(eventCam, world);
        return RectTransformUtility.ScreenPointToLocalPointInRectangle(root, screen, eventCam, out local);
    }

    private Camera GetCanvasEventCamera()
    {
        Canvas canvas = rootCanvas != null ? rootCanvas : GetComponentInParent<Canvas>(true);
        if (canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay) return null;
        return canvas.worldCamera != null ? canvas.worldCamera : Camera.main;
    }


    // =========================
    // UI 自动绑定（防止替换脚本后 Inspector 引用丢失）
}
