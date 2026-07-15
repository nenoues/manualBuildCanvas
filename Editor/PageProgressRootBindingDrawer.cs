#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

[CustomPropertyDrawer(typeof(PageProgressRootBinding))]
public sealed class PageProgressRootBindingDrawer : PropertyDrawer
{
    public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
    {
        EditorGUI.BeginProperty(position, label, property);

        SerializedProperty pageIndex = property.FindPropertyRelative("pageIndex");
        SerializedProperty scanRoot = property.FindPropertyRelative("scanRoot");
        const float gap = 4f;
        const float indexValueWidth = 46f;
        const float indexSuffixWidth = 78f;
        const float rootSuffixWidth = 48f;
        float lineHeight = EditorGUIUtility.singleLineHeight;

        var indexValueRect = new Rect(position.x, position.y, indexValueWidth, lineHeight);
        var indexSuffixRect = new Rect(indexValueRect.xMax + gap, position.y, indexSuffixWidth, lineHeight);
        float rootValueWidth = Mathf.Max(
            0f,
            position.width - indexValueWidth - indexSuffixWidth - rootSuffixWidth - gap * 3f);
        var rootValueRect = new Rect(indexSuffixRect.xMax + gap, position.y, rootValueWidth, lineHeight);
        var rootSuffixRect = new Rect(rootValueRect.xMax + gap, position.y, rootSuffixWidth, lineHeight);

        DrawPageIndexPopup(indexValueRect, property, pageIndex);
        EditorGUI.LabelField(indexSuffixRect, new GUIContent("(页面序号)", "对应 UIPageManager 页面列表中的页面序号."));
        EditorGUI.PropertyField(rootValueRect, scanRoot, GUIContent.none);
        EditorGUI.LabelField(rootSuffixRect, new GUIContent("(层级)", "该页面用于保存和恢复归安记录的扫描根节点."));
        EditorGUI.EndProperty();
    }

    private static void DrawPageIndexPopup(
        Rect position,
        SerializedProperty bindingProperty,
        SerializedProperty pageIndexProperty)
    {
        UIPageManager manager = ResolvePageManager(bindingProperty);
        if (manager == null || manager.pages == null || manager.pages.Count == 0)
        {
            EditorGUI.PropertyField(position, pageIndexProperty, GUIContent.none);
            return;
        }

        int pageCount = manager.pages.Count;
        int currentIndex = pageIndexProperty.intValue;
        bool currentIsValid = currentIndex >= 0 && currentIndex < pageCount;
        int optionOffset = currentIsValid ? 0 : 1;
        var options = new string[pageCount + optionOffset];

        if (!currentIsValid)
            options[0] = currentIndex + "(无效)";

        for (int i = 0; i < pageCount; i++)
            options[i + optionOffset] = i.ToString();

        int selectedOption = currentIsValid ? currentIndex : 0;
        EditorGUI.BeginChangeCheck();
        selectedOption = EditorGUI.Popup(position, selectedOption, options);
        if (EditorGUI.EndChangeCheck())
            pageIndexProperty.intValue = selectedOption - optionOffset;
    }

    private static UIPageManager ResolvePageManager(SerializedProperty property)
    {
        SerializedProperty managerProperty = property.serializedObject.FindProperty("pageManager");
        if (managerProperty != null && managerProperty.objectReferenceValue is UIPageManager configuredManager)
            return configuredManager;

        return Object.FindObjectOfType<UIPageManager>(true);
    }

    public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
    {
        return EditorGUIUtility.singleLineHeight + 2f;
    }
}
#endif
