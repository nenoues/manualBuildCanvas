// OverlapTintHighlighter.cs
// 作用:把"预览石件"在检测到重叠时染成红色;未重叠时恢复正常.
// 特点:不改材质资源本身,不影响其它石件;取消/确认后会自动清理.
using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
public class OverlapTintHighlighter : MonoBehaviour
{
    [Header("颜色设置")]
    [SerializeField] private Color overlapColor = Color.red;

    [Tooltip("是否影响子物体上的渲染器.通常石件是多层结构,建议开启.")]
    [SerializeField] private bool includeChildren = true;

    // URP/Lit 常用 _BaseColor;Standard 常用 _Color.我们两个都写,哪个生效由材质决定.
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorId = Shader.PropertyToID("_Color");

    private readonly List<Renderer> _renderers = new();
    private readonly List<MaterialPropertyBlock> _originalBlocks = new();
    private readonly List<MaterialPropertyBlock> _tintedBlocks = new();
    private bool _inited;
    private bool _overlapping;

    public void Initialize(Color? customOverlapColor = null)
    {
        if (_inited && _overlapping)
        {
            for (int i = 0; i < _renderers.Count; i++)
            {
                Renderer renderer = _renderers[i];
                if (renderer != null)
                    renderer.SetPropertyBlock(i < _originalBlocks.Count ? _originalBlocks[i] : null);
            }
            _overlapping = false;
        }

        if (customOverlapColor.HasValue) overlapColor = customOverlapColor.Value;

        _renderers.Clear();
        if (includeChildren)
            _renderers.AddRange(GetComponentsInChildren<Renderer>(true));
        else
        {
            var r = GetComponent<Renderer>();
            if (r != null) _renderers.Add(r);
        }

        _originalBlocks.Clear();
        _tintedBlocks.Clear();
        for (int i = 0; i < _renderers.Count; i++)
        {
            var original = new MaterialPropertyBlock();
            var tinted = new MaterialPropertyBlock();
            Renderer renderer = _renderers[i];
            if (renderer != null)
            {
                renderer.GetPropertyBlock(original);
                renderer.GetPropertyBlock(tinted);
            }
            tinted.SetColor(BaseColorId, overlapColor);
            tinted.SetColor(ColorId, overlapColor);
            _originalBlocks.Add(original);
            _tintedBlocks.Add(tinted);
        }

        _inited = true;

        // 默认先恢复正常
        SetOverlapping(false, true);
    }

    /// <summary>
    /// overlapping=true:染红;false:恢复正常
    /// </summary>
    public void SetOverlapping(bool overlapping, bool force = false)
    {
        if (!_inited) Initialize();
        if (!force && overlapping == _overlapping) return;

        _overlapping = overlapping;

        if (!_overlapping)
        {
            // 恢复启用高亮前的属性块,避免清空模型原有的运行时材质参数.
            for (int i = 0; i < _renderers.Count; i++)
            {
                var r = _renderers[i];
                if (r == null) continue;
                r.SetPropertyBlock(i < _originalBlocks.Count ? _originalBlocks[i] : null);
            }
            return;
        }

        for (int i = 0; i < _renderers.Count; i++)
        {
            var r = _renderers[i];
            if (r == null) continue;
            r.SetPropertyBlock(i < _tintedBlocks.Count ? _tintedBlocks[i] : null);
        }
    }

    private void OnDisable()
    {
        // 组件禁用时也清理,避免残留
        if (_renderers.Count == 0) return;
        for (int i = 0; i < _renderers.Count; i++)
        {
            var r = _renderers[i];
            if (r == null) continue;
            r.SetPropertyBlock(i < _originalBlocks.Count ? _originalBlocks[i] : null);
        }
        _overlapping = false;
    }

    private void OnDestroy() => OnDisable();
}
