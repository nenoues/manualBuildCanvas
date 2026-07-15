using UnityEngine;
using UnityEngine.EventSystems;

[DisallowMultipleComponent]
[AddComponentMenu("交互归安/手动场景相机控制器")]
public class SceneCameraController_Manual : MonoBehaviour
{
    private const string DefaultControlHint = "[交互归安相机控制已生效]\nW/A/S/D: 前后左右移动\nQ/E: 上下移动\n右键拖动: 旋转视角\n中键拖动: 平移视角\nShift: 加速移动\nP: 选择旋转中心(双击模型)";

    [Header("移动设置")]
    public float moveSpeed = 10f;
    public float shiftMoveSpeed = 20f;
    public float panSpeed = 0.5f;

    [Header("旋转设置")]
    public float rotationSpeed = 2f;
    public float minXRotation = -90f;
    public float maxXRotation = 90f;
    public float defaultOrbitDistance = 10f;

    [Header("旋转中心选取")]
    public KeyCode pivotPickKey = KeyCode.P;
    public KeyCode clearPivotKey = KeyCode.C;
    public float doubleClickInterval = 0.3f;
    public float doubleClickMaxMovePixels = 12f;

    [Header("旋转中心标记")]
    public bool showPivotMarker = true;
    public float pivotMarkerScale = 0.15f;
    public Color pivotMarkerColor = new Color(1f, 0.4f, 0.1f, 1f);

    [Header("操作提示")]
    public bool showControlHint = true;
    [TextArea(2, 8)]
    public string controlHintText = DefaultControlHint;
    public Vector2 hintOffset = new Vector2(1660f, 20f);
    public Vector2 hintSize = new Vector2(360f, 160f);

    private InteractionPlacementController _controller;
    private GUIStyle _hintStyle;
    private Vector3 _lastMousePosition;
    private float _pitch;
    private float _yaw;

    private bool _isChoosingPivot;
    private bool _hasCustomPivot;
    private Vector3 _rotationPivot;
    private float _orbitDistance;
    private float _lastLeftClickTime = -10f;
    private Vector2 _lastLeftClickPosition;
    private string _runtimeHint = "当前为默认旋转模式:绕相机自身旋转.";
    private GameObject _pivotMarker;

    private Camera ActiveCamera => _controller != null ? _controller.modelCamera : null;

    private void Awake()
    {
        if (string.IsNullOrWhiteSpace(controlHintText) ||
            controlHintText.Contains("移动键:") ||
            controlHintText.Contains("升降键:") ||
            controlHintText.Contains("旋转中心选择键:"))
        {
            controlHintText = DefaultControlHint;
        }

        _controller = GetComponent<InteractionPlacementController>();
        if (_controller == null)
            _controller = FindObjectOfType<InteractionPlacementController>(true);
    }

    private void Start()
    {
        SyncRotationStateFromCamera();
        UpdateRuntimeHint();
    }

    private void OnEnable()
    {
        _isChoosingPivot = false;
        SyncRotationStateFromCamera();
        UpdateRuntimeHint();
        UpdatePivotMarker();
    }

    private void OnDisable()
    {
        _isChoosingPivot = false;
        SetPivotMarkerVisible(false);
    }

    private void OnDestroy()
    {
        if (_pivotMarker != null)
            Destroy(_pivotMarker);
    }

    private void Update()
    {
        if (ActiveCamera == null) return;

        if (InteractionPlacementController.IsTypingInTextInput())
        {
            _lastMousePosition = Input.mousePosition;
            return;
        }

        HandlePivotClear();
        HandlePivotPickToggle();

        if (_isChoosingPivot)
            HandlePivotPickInput();

        HandleKeyboardMovement();
        HandleMouseControls();
    }

    private void HandlePivotPickToggle()
    {
        if (!Input.GetKeyDown(pivotPickKey)) return;

        if (_isChoosingPivot)
        {
            _isChoosingPivot = false;
            UpdateRuntimeHint("已退出旋转中心选择状态.");
            return;
        }

        if (_controller != null && !_controller.CanChooseCameraPivot())
        {
            UpdateRuntimeHint("当前正在归安流程中,无法选择旋转中心.");
            return;
        }

        _isChoosingPivot = true;
        _lastLeftClickTime = -10f;
        UpdateRuntimeHint("旋转中心选择中:请在模型上双击确定旋转中心,按 P 可取消.");
    }

    private void HandlePivotClear()
    {
        if (!Input.GetKeyDown(clearPivotKey)) return;

        if (_isChoosingPivot)
            _isChoosingPivot = false;

        if (!_hasCustomPivot)
        {
            UpdateRuntimeHint("当前没有自定义旋转中心.");
            return;
        }

        _hasCustomPivot = false;
        SetPivotMarkerVisible(false);
        SyncRotationStateFromCamera();
        UpdateRuntimeHint("已清除旋转中心,恢复绕相机自身旋转.");
    }

    private void HandlePivotPickInput()
    {
        if (!Input.GetMouseButtonDown(0)) return;

        if (_controller != null &&
            _controller.ignorePointerOverUI &&
            EventSystem.current != null &&
            EventSystem.current.IsPointerOverGameObject())
        {
            return;
        }

        Vector2 currentPos = Input.mousePosition;
        float timeSinceLast = Time.unscaledTime - _lastLeftClickTime;
        bool withinTime = timeSinceLast <= doubleClickInterval;
        bool withinDistance = (currentPos - _lastLeftClickPosition).sqrMagnitude <=
                              doubleClickMaxMovePixels * doubleClickMaxMovePixels;

        _lastLeftClickTime = Time.unscaledTime;
        _lastLeftClickPosition = currentPos;

        if (!withinTime || !withinDistance) return;

        if (TryPickRotationPivot(currentPos, out var hitPoint))
        {
            _rotationPivot = hitPoint;
            _hasCustomPivot = true;
            _isChoosingPivot = false;
            SyncOrbitStateFromCurrentPose();
            UpdatePivotMarker();
            UpdateRuntimeHint($"旋转中心已设置:({_rotationPivot.x:F2},{_rotationPivot.y:F2},{_rotationPivot.z:F2})");
        }
        else
        {
            UpdateRuntimeHint("双击未命中主模型,请重新选择旋转中心.");
        }
    }

    private void HandleKeyboardMovement()
    {
        var cam = ActiveCamera;
        if (cam == null) return;

        float currentSpeed = Input.GetKey(KeyCode.LeftShift) ? shiftMoveSpeed : moveSpeed;
        currentSpeed *= Time.deltaTime;

        Vector3 moveDirection = Vector3.zero;
        if (Input.GetKey(KeyCode.W)) moveDirection += Vector3.forward;
        if (Input.GetKey(KeyCode.S)) moveDirection += Vector3.back;
        if (Input.GetKey(KeyCode.A)) moveDirection += Vector3.left;
        if (Input.GetKey(KeyCode.D)) moveDirection += Vector3.right;
        if (Input.GetKey(KeyCode.Q)) moveDirection += Vector3.down;
        if (Input.GetKey(KeyCode.E)) moveDirection += Vector3.up;

        if (moveDirection == Vector3.zero) return;

        cam.transform.position += cam.transform.rotation * moveDirection.normalized * currentSpeed;

        if (_hasCustomPivot)
            SyncOrbitStateFromCurrentPose();
        else
            SyncRotationStateFromCamera();
    }

    private void HandleMouseControls()
    {
        var cam = ActiveCamera;
        if (cam == null) return;

        if (Input.GetMouseButton(2))
        {
            Vector3 mouseDelta = Input.mousePosition - _lastMousePosition;
            Vector3 panDirection = new Vector3(-mouseDelta.x, -mouseDelta.y, 0f) * panSpeed * Time.deltaTime;
            cam.transform.position += cam.transform.rotation * panDirection;

            if (_hasCustomPivot)
                SyncOrbitStateFromCurrentPose();
            else
                SyncRotationStateFromCamera();
        }

        if (Input.GetMouseButton(1))
        {
            Vector3 mouseDelta = Input.mousePosition - _lastMousePosition;

            if (_hasCustomPivot)
            {
                float yawDelta = mouseDelta.x * rotationSpeed;
                float nextPitch = Mathf.Clamp(_pitch - mouseDelta.y * rotationSpeed, minXRotation, maxXRotation);
                float pitchDelta = nextPitch - _pitch;

                Quaternion yawRot = Quaternion.AngleAxis(yawDelta, Vector3.up);
                Vector3 pitchAxis = yawRot * cam.transform.right;
                Quaternion pitchRot = Quaternion.AngleAxis(pitchDelta, pitchAxis);
                Quaternion deltaRotation = pitchRot * yawRot;

                Vector3 offset = cam.transform.position - _rotationPivot;
                cam.transform.position = _rotationPivot + deltaRotation * offset;
                cam.transform.rotation = deltaRotation * cam.transform.rotation;

                _pitch = nextPitch;
                _yaw = NormalizeAngle(_yaw + yawDelta);
            }
            else
            {
                _yaw += mouseDelta.x * rotationSpeed;
                _pitch -= mouseDelta.y * rotationSpeed;
                _pitch = Mathf.Clamp(_pitch, minXRotation, maxXRotation);

                Quaternion rotation = Quaternion.Euler(_pitch, _yaw, 0f);
                cam.transform.rotation = rotation;
            }
        }

        _lastMousePosition = Input.mousePosition;
    }

    private void SyncRotationStateFromCamera()
    {
        var cam = ActiveCamera;
        if (cam == null) return;

        Vector3 euler = cam.transform.eulerAngles;
        _pitch = NormalizeAngle(euler.x);
        _yaw = NormalizeAngle(euler.y);

        if (!_hasCustomPivot)
        {
            _orbitDistance = defaultOrbitDistance;
            _rotationPivot = cam.transform.position + cam.transform.forward * _orbitDistance;
        }
    }

    private void SyncOrbitStateFromCurrentPose()
    {
        var cam = ActiveCamera;
        if (cam == null || !_hasCustomPivot) return;

        Vector3 pivotToCamera = cam.transform.position - _rotationPivot;
        _orbitDistance = pivotToCamera.magnitude;
        if (_orbitDistance <= 0.0001f)
            _orbitDistance = defaultOrbitDistance;

        Vector3 euler = cam.transform.eulerAngles;
        _pitch = Mathf.Clamp(NormalizeAngle(euler.x), minXRotation, maxXRotation);
        _yaw = NormalizeAngle(euler.y);
        UpdatePivotMarker();
    }

    private bool TryPickRotationPivot(Vector2 screenPos, out Vector3 hitPoint)
    {
        hitPoint = default;

        if (_controller == null || _controller.modelCamera == null)
            return false;

        if (!TryGetRayFromModelView(screenPos, out var ray))
            return false;

        var hits = Physics.RaycastAll(ray, 100000f, _controller.modelRaycastMask, QueryTriggerInteraction.Ignore);
        if (hits == null || hits.Length == 0)
            return false;

        System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

        for (int i = 0; i < hits.Length; i++)
        {
            var hit = hits[i];
            if (_controller.modelRootObject != null && !hit.transform.IsChildOf(_controller.modelRootObject))
                continue;

            hitPoint = hit.point;
            return true;
        }

        return false;
    }

    private bool TryGetRayFromModelView(Vector2 screenPos, out Ray ray)
    {
        ray = default;

        if (_controller == null || _controller.modelCamera == null)
            return false;

        if (_controller.modelDisplayRect != null)
            return TryGetRayFromModelDisplay(screenPos, out ray);

        Rect pixelRect = _controller.modelCamera.pixelRect;
        if (!pixelRect.Contains(screenPos))
            return false;

        ray = _controller.modelCamera.ScreenPointToRay(screenPos);
        return true;
    }

    private bool TryGetRayFromModelDisplay(Vector2 screenPos, out Ray ray)
    {
        ray = default;

        if (_controller == null || _controller.modelDisplayRect == null || _controller.modelCamera == null)
            return false;

        Camera eventCam = null;
        if (_controller.rootCanvas != null && _controller.rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay)
        {
            eventCam = _controller.rootCanvas.worldCamera;
            if (eventCam == null) eventCam = Camera.main;
        }

        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_controller.modelDisplayRect, screenPos, eventCam, out var local))
            return false;

        var rect = _controller.modelDisplayRect.rect;
        float u = (local.x - rect.xMin) / rect.width;
        float v = (local.y - rect.yMin) / rect.height;
        if (u < 0f || u > 1f || v < 0f || v > 1f)
            return false;

        ray = _controller.modelCamera.ViewportPointToRay(new Vector3(u, v, 0f));
        return true;
    }

    private void OnGUI()
    {
        if (!showControlHint || !enabled) return;

        _hintStyle ??= CreateHintStyle();
        var rect = new Rect(hintOffset.x, hintOffset.y, hintSize.x, hintSize.y);
        GUI.Box(rect, GUIContent.none);
        GUI.Label(rect, GetHintText(), _hintStyle);
    }

    private string GetHintText()
    {
        return $"{controlHintText}\n\n{_runtimeHint}";
    }

    private void UpdatePivotMarker()
    {
        if (!_hasCustomPivot || !showPivotMarker)
        {
            SetPivotMarkerVisible(false);
            return;
        }

        EnsurePivotMarker();
        if (_pivotMarker == null) return;

        _pivotMarker.transform.position = _rotationPivot;
        _pivotMarker.transform.localScale = Vector3.one * pivotMarkerScale;
        _pivotMarker.SetActive(true);
    }

    private void EnsurePivotMarker()
    {
        if (_pivotMarker != null) return;

        _pivotMarker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        _pivotMarker.name = "InteractionCameraPivotMarker";
        _pivotMarker.hideFlags = HideFlags.DontSave;

        var collider = _pivotMarker.GetComponent<Collider>();
        if (collider != null) Destroy(collider);

        var renderer = _pivotMarker.GetComponent<Renderer>();
        if (renderer != null)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");

            if (shader != null)
            {
                var mat = new Material(shader);
                if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", pivotMarkerColor);
                if (mat.HasProperty("_Color")) mat.SetColor("_Color", pivotMarkerColor);
                renderer.sharedMaterial = mat;
            }
        }
    }

    private void SetPivotMarkerVisible(bool visible)
    {
        if (_pivotMarker == null) return;
        _pivotMarker.SetActive(visible);
    }

    private void UpdateRuntimeHint(string overrideStatus = null)
    {
        string pivotMode = _hasCustomPivot
            ? $"当前旋转模式:绕自定义中心旋转({_rotationPivot.x:F2},{_rotationPivot.y:F2},{_rotationPivot.z:F2})"
            : "当前旋转模式:绕相机自身旋转.";

        _runtimeHint = string.IsNullOrWhiteSpace(overrideStatus)
            ? pivotMode
            : $"{overrideStatus}\n{pivotMode}";
    }

    private static float NormalizeAngle(float angle)
    {
        if (angle > 180f) angle -= 360f;
        return angle;
    }

    private static GUIStyle CreateHintStyle()
    {
        return new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.UpperLeft,
            wordWrap = true,
            richText = true,
            fontSize = 16,
            normal =
            {
                textColor = Color.white
            },
            padding = new RectOffset(12, 12, 10, 10)
        };
    }
}
