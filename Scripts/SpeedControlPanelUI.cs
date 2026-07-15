using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 速度控制面板(独立脚本)
/// 挂在:SpeedControlPanel 根物体上
///
/// 功能:
/// 1) Slider(0~1) -> 显示百分比文本(中文界面)
/// 2) 保存/读取 PlayerPrefs(记住上次速度)
/// 3) 对外提供"倍率"与事件,归安逻辑可直接读取/订阅
///
/// UI要求(建议命名):
/// - Slider:SpeedSlider(不强制)
/// - 百分比 TMP_Text:SpeedPercentText(强烈建议)
/// - 标题 TMP_Text:TitleText(可选)
/// </summary>
public class SpeedControlPanelUI : MonoBehaviour
{
    [Header("界面引用")]
    [SerializeField] private Slider speedSlider;              // 拖入 Slider
    [SerializeField] private TMP_Text percentText;            // 拖入显示百分比的文本(SpeedPercentText)
    [SerializeField] private TMP_Text titleText;              // 可选:标题文本(TitleText)

    [Header("中文界面文字")]
    [SerializeField] private string titleChinese = "速度控制";
    [InspectorName("百分比后缀(保留兼容)")]
    [SerializeField] private string percentSuffixChinese = "%";

    [Header("速度映射")]
    [Tooltip("倍率最小值(滑动条位于最小位置时).")]
    [SerializeField] private float minMultiplier = 0.1f;

    [Tooltip("倍率最大值(滑动条位于最大位置时).")]
    [SerializeField] private float maxMultiplier = 2.0f;

    [Tooltip("滑动条数值到速度倍率的映射曲线,留空时使用线性曲线.")]
    [SerializeField] private AnimationCurve multiplierCurve;

    [Header("设置保存")]
    [SerializeField] private bool usePlayerPrefs = true;
    [SerializeField] private string playerPrefsKey = "PlacementSpeed01";
    [SerializeField] private float defaultSlider01 = 0.5f;

    /// <summary>当前 Slider 值(0~1)</summary>
    public float Speed01 { get; private set; } = 0.5f;

    /// <summary>当前倍率(min~max)</summary>
    public float Multiplier { get; private set; } = 1.0f;

    /// <summary>速度变化事件:参数 (speed01, multiplier)</summary>
    public event Action<float, float> OnSpeedChanged;

    private bool _wired;
    private bool _initialized;

    private void Reset()
    {
        // 尽量自动找引用,减少手动拖拽
        if (speedSlider == null) speedSlider = GetComponentInChildren<Slider>(true);

        if (percentText == null)
        {
            // 优先找名字叫 SpeedPercentText 的
            var t = transform.Find("LayoutRoot/SpeedPercentText") ?? transform.Find("SpeedPercentText");
            if (t != null) percentText = t.GetComponent<TMP_Text>();
            if (percentText == null) percentText = GetComponentInChildren<TMP_Text>(true);
        }

        if (titleText == null)
        {
            var t = transform.Find("LayoutRoot/TitleText") ?? transform.Find("TitleText");
            if (t != null) titleText = t.GetComponent<TMP_Text>();
        }
    }

    private void Awake()
    {
        EnsureInitialized();
    }

    public void EnsureInitialized()
    {
        if (_initialized) return;

        // 标题中文
        if (titleText != null && !string.IsNullOrEmpty(titleChinese))
            titleText.text = titleChinese;

        // 初始化曲线:未设置则默认线性
        if (multiplierCurve == null || multiplierCurve.length == 0)
        {
            multiplierCurve = AnimationCurve.Linear(0f, 0f, 1f, 1f);
        }

        InitValueFromPrefs();
        WireSliderOnce();
        Apply(speedSlider != null ? speedSlider.value : Speed01, invokeEvent: false);
        _initialized = true;
    }

    private void OnEnable()
    {
        EnsureInitialized();

        // 面板每次显示时,确保 UI 与数据一致
        if (speedSlider != null)
        {
            speedSlider.SetValueWithoutNotify(Speed01);
            UpdatePercentText(Speed01);
        }
    }

    /// <summary>
    /// 外部可以调用:设置速度(0~1),比如你想进入归安时强制设为 0.3
    /// </summary>
    public void SetSpeed01(float v01, bool save = true, bool notify = true)
    {
        v01 = Mathf.Clamp01(v01);

        Speed01 = v01;
        if (speedSlider != null) speedSlider.SetValueWithoutNotify(v01);

        Apply(v01, invokeEvent: notify);

        if (save) SaveToPrefs(v01);
    }

    private void InitValueFromPrefs()
    {
        float v01 = defaultSlider01;

        if (usePlayerPrefs)
            v01 = PlayerPrefs.GetFloat(playerPrefsKey, defaultSlider01);

        v01 = Mathf.Clamp01(v01);

        Speed01 = v01;

        if (speedSlider != null)
        {
            speedSlider.minValue = 0f;
            speedSlider.maxValue = 1f;
            speedSlider.wholeNumbers = false;
            speedSlider.SetValueWithoutNotify(v01);
        }

        UpdatePercentText(v01);
        Multiplier = EvaluateMultiplier(v01);
    }

    private void WireSliderOnce()
    {
        if (_wired) return;
        if (speedSlider == null) return;

        _wired = true;
        speedSlider.onValueChanged.AddListener(v =>
        {
            v = Mathf.Clamp01(v);
            Speed01 = v;

            Apply(v, invokeEvent: true);

            if (usePlayerPrefs)
                SaveToPrefs(v);
        });
    }

    private void Apply(float v01, bool invokeEvent)
    {
        Multiplier = EvaluateMultiplier(v01);
        UpdatePercentText(v01);

        if (invokeEvent)
            OnSpeedChanged?.Invoke(Speed01, Multiplier);
    }

    private float EvaluateMultiplier(float v01)
    {
        v01 = Mathf.Clamp01(v01);
        float t = multiplierCurve != null ? multiplierCurve.Evaluate(v01) : v01;
        t = Mathf.Clamp01(t);

        return Mathf.Lerp(minMultiplier, maxMultiplier, t);
    }

    private void UpdatePercentText(float v01)
    {
        if (percentText == null) return;

        int pct = Mathf.RoundToInt(Mathf.Clamp01(v01) * 100f);
        string suffix = string.IsNullOrEmpty(percentSuffixChinese) ? "%" : percentSuffixChinese;
        percentText.text = $"{pct}{suffix}";
    }

    private void SaveToPrefs(float v01)
    {
        PlayerPrefs.SetFloat(playerPrefsKey, Mathf.Clamp01(v01));
        PlayerPrefs.Save();
    }
}
