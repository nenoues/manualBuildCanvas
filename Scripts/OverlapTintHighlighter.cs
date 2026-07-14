// OverlapTintHighlighter.cs
// 作用：把“预览石件”在检测到重叠时染成红色；未重叠时恢复正常。
// 特点：不改材质资源本身，不影响其它石件；取消/确认后会自动清理。
using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
public class OverlapTintHighlighter : MonoBehaviour
{
    [Header("颜色设置")]
    [SerializeField] private Color overlapColor = Color.red;

    [Tooltip("是否影响子物体上的 Renderer（通常石件是多层结构，建议开启）")]
    [SerializeField] private bool includeChildren = true;

    // URP/Lit 常用 _BaseColor；Standard 常用 _Color。我们两个都写，哪个生效由材质决定。
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorId = Shader.PropertyToID("_Color");

    private readonly List<Renderer> _renderers = new();
    private MaterialPropertyBlock _mpb;
    private bool _inited;
    private bool _overlapping;

    public void Initialize(Color? customOverlapColor = null)
    {
        if (customOverlapColor.HasValue) overlapColor = customOverlapColor.Value;

        _renderers.Clear();
        if (includeChildren)
            _renderers.AddRange(GetComponentsInChildren<Renderer>(true));
        else
        {
            var r = GetComponent<Renderer>();
            if (r != null) _renderers.Add(r);
        }

        _mpb ??= new MaterialPropertyBlock();
        _inited = true;

        // 默认先恢复正常
        SetOverlapping(false, true);
    }

    /// <summary>
    /// overlapping=true：染红；false：恢复正常
    /// </summary>
    public void SetOverlapping(bool overlapping, bool force = false)
    {
        if (!_inited) Initialize();
        if (!force && overlapping == _overlapping) return;

        _overlapping = overlapping;

        if (!_overlapping)
        {
            // 清空覆盖，回到原始材质表现（最稳）
            for (int i = 0; i < _renderers.Count; i++)
            {
                var r = _renderers[i];
                if (r == null) continue;
                r.SetPropertyBlock(null);
            }
            return;
        }

        // 覆盖颜色为红（两个字段都写，材质用哪个就哪个生效）
        _mpb.Clear();
        _mpb.SetColor(BaseColorId, overlapColor);
        _mpb.SetColor(ColorId, overlapColor);

        for (int i = 0; i < _renderers.Count; i++)
        {
            var r = _renderers[i];
            if (r == null) continue;
            r.SetPropertyBlock(_mpb);
        }
    }

    private void OnDisable()
    {
        // 组件禁用时也清理，避免残留
        if (_renderers.Count == 0) return;
        for (int i = 0; i < _renderers.Count; i++)
        {
            var r = _renderers[i];
            if (r == null) continue;
            r.SetPropertyBlock(null);
        }
    }

    private void OnDestroy() => OnDisable();
}
