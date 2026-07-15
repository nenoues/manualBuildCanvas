using UnityEngine;
using UnityEngine.EventSystems;

public class ModelViewKeyboardController : MonoBehaviour
{
    [Header("引用")]
    public Transform modelRoot;      // ModelContainer
    public Camera modelCamera;       // ModelCamera

    [Header("旋转(方向键)")]
    public float yawDegPerSec = 60f;     // 左右
    public float pitchDegPerSec = 60f;   // 上下
    public bool invertPitch = false;

    [Header("缩放(加号键或减号键)")]
    public float zoomPerSec = 30f;

    [Header("加速和减速")]
    public KeyCode fastKey = KeyCode.LeftShift;
    public KeyCode slowKey = KeyCode.LeftControl;
    public float fastMultiplier = 2f;
    public float slowMultiplier = 0.25f;

    void Update()
    {
        // 避免在 UI 输入框里打字时也触发
        if (InteractionPlacementController.IsTypingInTextInput())
            return;

        float mul = 1f;
        if (Input.GetKey(slowKey)) mul *= slowMultiplier;
        if (Input.GetKey(fastKey)) mul *= fastMultiplier;

        float yaw = 0f;
        float pitch = 0f;

        if (Input.GetKey(KeyCode.LeftArrow))  yaw -= yawDegPerSec * mul * Time.deltaTime;
        if (Input.GetKey(KeyCode.RightArrow)) yaw += yawDegPerSec * mul * Time.deltaTime;

        float pitchSign = invertPitch ? 1f : -1f;
        if (Input.GetKey(KeyCode.UpArrow))    pitch += pitchSign * pitchDegPerSec * mul * Time.deltaTime;
        if (Input.GetKey(KeyCode.DownArrow))  pitch -= pitchSign * pitchDegPerSec * mul * Time.deltaTime;

        if (modelRoot != null)
        {
            if (Mathf.Abs(yaw) > 0.0001f)   modelRoot.Rotate(Vector3.up, yaw, Space.World);
            if (Mathf.Abs(pitch) > 0.0001f) modelRoot.Rotate(Vector3.right, pitch, Space.Self);
        }

        if (modelCamera != null)
        {
            float zoom = 0f;
            if (Input.GetKey(KeyCode.Equals) || Input.GetKey(KeyCode.KeypadPlus))  zoom += zoomPerSec * mul * Time.deltaTime;
            if (Input.GetKey(KeyCode.Minus)  || Input.GetKey(KeyCode.KeypadMinus)) zoom -= zoomPerSec * mul * Time.deltaTime;

            if (Mathf.Abs(zoom) > 0.0001f)
                modelCamera.transform.position += modelCamera.transform.forward * zoom;
        }
    }
}
