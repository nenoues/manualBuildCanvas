// StoneManipulator.cs (UPDATED / 保持与你现有注入接口一致)
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

public class StoneManipulator : MonoBehaviour
{
    public enum SpaceMode
    {
        ModelRoot, // 推荐：沿模型自身坐标系
        World,     // 沿 Base World 坐标系（稳定外层世界）
        Camera     // 沿相机坐标系（会随相机变化）
    }

    [Header("参考（控制器注入）")]
    public Transform modelRoot;
    public Camera cameraRef;

    [Header("Base World -> Local 换算（控制器注入）")]
    public Matrix4x4 baseWorldToLocal = Matrix4x4.identity;

    [Header("操控坐标系")]
    public SpaceMode translateSpace = SpaceMode.ModelRoot;
    public SpaceMode rotateSpace = SpaceMode.ModelRoot;

    [Header("基础速度(单位/秒)")]
    [Tooltip("不按修饰键时的平移速度，单位: local单位/秒")]
    public float baseMoveSpeed = 0.05f;

    [Tooltip("不按修饰键时的旋转速度，单位: 度/秒")]
    public float baseRotateSpeedDeg = 10f;

    [Header("加/减速倍率(Shift/Ctrl)")]
    [Range(1.25f, 2.0f)]
    public float accelRatio = 1.5f;

    [Range(0.01f, 0.75f)]
    public float decelRatio = 0.25f;

    [Header("速度修饰键")]
    public KeyCode fastKey = KeyCode.LeftShift;

    [Tooltip("按住该键会让平移/旋转一起减速。默认 Ctrl。")]
    public KeyCode slowKey = KeyCode.LeftControl;

    [Header("键位（避免与 SceneCameraController 冲突）")]
    [Tooltip("默认：方向键控制前后左右；PageUp/PageDown 控制上/下；也支持小键盘 8/2/4/6/9/7。")]
    public KeyCode keyForward = KeyCode.UpArrow;
    public KeyCode keyBack = KeyCode.DownArrow;
    public KeyCode keyLeft = KeyCode.LeftArrow;
    public KeyCode keyRight = KeyCode.RightArrow;
    public KeyCode keyUp = KeyCode.PageUp;
    public KeyCode keyDown = KeyCode.PageDown;

    [Header("旋转键")]
    public KeyCode keyRotXPos = KeyCode.U;
    public KeyCode keyRotXNeg = KeyCode.H;
    public KeyCode keyRotYPos = KeyCode.I;
    public KeyCode keyRotYNeg = KeyCode.J;
    public KeyCode keyRotZPos = KeyCode.O;
    public KeyCode keyRotZNeg = KeyCode.K;

    private bool _active;

    public void SetActive(bool active)
    {
        _active = active;
        enabled = active;
    }

    // 与 Controller 调用保持一致
    public void Configure(Transform root, Camera cam, SpaceMode space, Matrix4x4 baseLocalToWorld)
    {
        modelRoot = root;
        cameraRef = cam;
        translateSpace = space;
        rotateSpace = space;
        baseWorldToLocal = baseLocalToWorld.inverse;
    }

    /// <summary>
    /// 由控制器在运行时注入速度设置（检查器统一配置）。
    /// </summary>
    public void ApplySpeedSettings(float baseMovePerSec, float baseRotateDegPerSec, float accelRatioValue, float decelRatioValue)
    {
        baseMoveSpeed = Mathf.Max(0f, baseMovePerSec);
        baseRotateSpeedDeg = Mathf.Max(0f, baseRotateDegPerSec);

        accelRatio = Mathf.Clamp(accelRatioValue, 1.25f, 2.0f);
        decelRatio = Mathf.Clamp(decelRatioValue, 0.01f, 0.75f);
    }

    private void Reset()
    {
        _active = false;
        enabled = false;
    }

    private static bool AnyKey(params KeyCode[] keys)
    {
        for (int i = 0; i < keys.Length; i++)
            if (Input.GetKey(keys[i])) return true;
        return false;
    }

    private static bool IsTypingInInputField()
    {
        if (EventSystem.current == null) return false;

        var go = EventSystem.current.currentSelectedGameObject;
        if (go == null) return false;

        if (go.GetComponentInParent<TMP_InputField>() != null) return true;
        if (go.GetComponentInParent<InputField>() != null) return true;

        return false;
    }

    private void Update()
    {
        if (!_active) return;

        // 仅在“正在输入文字”时才禁用（点击按钮导致的 Selected 不应阻止操控）
        if (IsTypingInInputField())
            return;

        bool fast = Input.GetKey(fastKey) || (fastKey == KeyCode.LeftShift && Input.GetKey(KeyCode.RightShift));
        bool slow = Input.GetKey(slowKey) || (slowKey == KeyCode.LeftControl && Input.GetKey(KeyCode.RightControl));

        // 规则：减速优先于加速
        float mul = slow ? decelRatio : (fast ? accelRatio : 1f);

        float move = baseMoveSpeed * mul * Time.deltaTime;
        float rot = baseRotateSpeedDeg * mul * Time.deltaTime;

        GetLocalBasis(translateSpace, out var rightL, out var upL, out var forwardL);

        // ---- 平移（方向键 / PageUp / PageDown；兼容小键盘）----
        Vector3 deltaL = Vector3.zero;

        if (AnyKey(keyLeft, KeyCode.Keypad4)) deltaL -= rightL;
        if (AnyKey(keyRight, KeyCode.Keypad6)) deltaL += rightL;

        if (AnyKey(keyForward, KeyCode.Keypad8)) deltaL += forwardL;
        if (AnyKey(keyBack, KeyCode.Keypad2)) deltaL -= forwardL;

        if (AnyKey(keyUp, KeyCode.Keypad9)) deltaL += upL;
        if (AnyKey(keyDown, KeyCode.Keypad7)) deltaL -= upL;

        if (deltaL.sqrMagnitude > 0.0001f)
            transform.localPosition += deltaL.normalized * move;

        // ---- 旋转（U/H X轴, I/J Y轴, O/K Z轴）----
        GetLocalBasis(rotateSpace, out var rL, out var uL, out var fL);

        float rotX = 0f, rotY = 0f, rotZ = 0f;

        if (Input.GetKey(keyRotXPos)) rotX += rot;
        if (Input.GetKey(keyRotXNeg)) rotX -= rot;

        if (Input.GetKey(keyRotYPos)) rotY += rot;
        if (Input.GetKey(keyRotYNeg)) rotY -= rot;

        if (Input.GetKey(keyRotZPos)) rotZ += rot;
        if (Input.GetKey(keyRotZNeg)) rotZ -= rot;

        if (rotX != 0f) transform.localRotation = Quaternion.AngleAxis(rotX, rL) * transform.localRotation;
        if (rotY != 0f) transform.localRotation = Quaternion.AngleAxis(rotY, uL) * transform.localRotation;
        if (rotZ != 0f) transform.localRotation = Quaternion.AngleAxis(rotZ, fL) * transform.localRotation;
    }

    private void GetLocalBasis(SpaceMode mode, out Vector3 rightL, out Vector3 upL, out Vector3 forwardL)
    {
        switch (mode)
        {
            case SpaceMode.ModelRoot:
                rightL = Vector3.right;
                upL = Vector3.up;
                forwardL = Vector3.forward;
                return;

            case SpaceMode.World:
                rightL = baseWorldToLocal.MultiplyVector(Vector3.right).normalized;
                upL = baseWorldToLocal.MultiplyVector(Vector3.up).normalized;
                forwardL = baseWorldToLocal.MultiplyVector(Vector3.forward).normalized;
                return;

            case SpaceMode.Camera:
                {
                    var camT = cameraRef != null ? cameraRef.transform : (Camera.main != null ? Camera.main.transform : null);
                    if (camT == null)
                    {
                        rightL = Vector3.right;
                        upL = Vector3.up;
                        forwardL = Vector3.forward;
                        return;
                    }

                    if (modelRoot != null)
                    {
                        rightL = modelRoot.InverseTransformDirection(camT.right).normalized;
                        upL = modelRoot.InverseTransformDirection(camT.up).normalized;
                        forwardL = modelRoot.InverseTransformDirection(camT.forward).normalized;
                    }
                    else
                    {
                        rightL = camT.right.normalized;
                        upL = camT.up.normalized;
                        forwardL = camT.forward.normalized;
                    }
                    return;
                }

            default:
                rightL = Vector3.right;
                upL = Vector3.up;
                forwardL = Vector3.forward;
                return;
        }
    }
}
