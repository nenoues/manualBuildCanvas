using System;
using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
[AddComponentMenu("交互归安/相机控制切换")]
public class InteractionCameraControlOverride : MonoBehaviour
{
    [Header("目标相机")]
    [SerializeField] private Camera targetCamera;

    [Header("手动相机控制器")]
    [Tooltip("建议挂在交互归安控制器对象上.留空时会自动在当前对象上查找或创建.")]
    [SerializeField] private SceneCameraController_Manual manualController;

    [Header("临时替换设置")]
    [Tooltip("进入交互归安页面时,需要暂时禁用的公共相机控制脚本类型名.")]
    [SerializeField] private string[] publicControllerTypeNames =
    {
        "SceneCameraController",
        "ModelViewKeyboardController"
    };

    private readonly List<MonoBehaviour> _disabledControllers = new();
    private SceneCameraController_Manual _manualController;
    private Camera _activeCamera;
    private bool _isActive;

    public void Activate(Camera cameraOverride = null)
    {
        var cam = cameraOverride != null ? cameraOverride : targetCamera;
        if (cam == null) return;

        if (_isActive && _activeCamera == cam && _manualController != null && _manualController.enabled)
            return;

        if (_isActive)
            Deactivate();

        _activeCamera = cam;
        targetCamera = cam;
        _manualController = manualController != null ? manualController : GetComponent<SceneCameraController_Manual>();
        if (_manualController == null)
            _manualController = gameObject.AddComponent<SceneCameraController_Manual>();
        manualController = _manualController;

        _disabledControllers.Clear();

        // 冲突控制器不一定与目标相机挂在同一个物体上.
        // 这里也要处理暂时处于未激活层级中的控制器,否则它们稍后随页面或相机
        // 激活时仍会写入相机旋转,覆盖交互归安速度条产生的结果.
        var behaviours = FindObjectsOfType<MonoBehaviour>(true);
        for (int i = 0; i < behaviours.Length; i++)
        {
            var behaviour = behaviours[i];
            if (behaviour == null) continue;
            if (ReferenceEquals(behaviour, _manualController)) continue;
            if (!behaviour.enabled) continue;
            if (!ShouldDisable(behaviour)) continue;

            behaviour.enabled = false;
            _disabledControllers.Add(behaviour);
        }

        _manualController.enabled = true;
        _isActive = true;
    }

    public void Deactivate()
    {
        if (_manualController != null)
            _manualController.enabled = false;

        for (int i = 0; i < _disabledControllers.Count; i++)
        {
            var behaviour = _disabledControllers[i];
            if (behaviour == null) continue;
            behaviour.enabled = true;
        }

        _disabledControllers.Clear();
        _activeCamera = null;
        _isActive = false;
    }

    private bool ShouldDisable(MonoBehaviour behaviour)
    {
        var typeName = behaviour.GetType().Name;
        if (string.IsNullOrWhiteSpace(typeName)) return false;

        for (int i = 0; i < publicControllerTypeNames.Length; i++)
        {
            var expected = publicControllerTypeNames[i];
            if (string.IsNullOrWhiteSpace(expected)) continue;
            if (string.Equals(typeName, expected, StringComparison.Ordinal))
                return true;
        }

        return false;
    }
}
