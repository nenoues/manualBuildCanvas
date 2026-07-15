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
        float gap = 8f;
        float indexWidth = Mathf.Min(170f, position.width * 0.38f);
        var indexRect = new Rect(position.x, position.y, indexWidth, EditorGUIUtility.singleLineHeight);
        var rootRect = new Rect(
            indexRect.xMax + gap,
            position.y,
            Mathf.Max(0f, position.width - indexWidth - gap),
            EditorGUIUtility.singleLineHeight);

        EditorGUI.PropertyField(indexRect, pageIndex, new GUIContent("页面序号"));
        EditorGUI.PropertyField(rootRect, scanRoot, new GUIContent("层级"));
        EditorGUI.EndProperty();
    }

    public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
    {
        return EditorGUIUtility.singleLineHeight + 2f;
    }
}
#endif
