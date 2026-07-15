using UnityEngine;

[DisallowMultipleComponent]
public class PagePlacementItemMarker : MonoBehaviour
{
    [HideInInspector] public string guid;
    [HideInInspector] public string runtimeId;
    [HideInInspector] public string stoneId;
    [HideInInspector] public string modelFileName;

    public void Bind(string itemGuid, string itemRuntimeId, string itemStoneId, string itemModelFileName)
    {
        guid = itemGuid ?? "";
        runtimeId = itemRuntimeId ?? "";
        stoneId = itemStoneId ?? "";
        modelFileName = itemModelFileName ?? "";
    }
}
