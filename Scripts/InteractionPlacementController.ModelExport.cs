using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

public partial class InteractionPlacementController
{
    private const string PlacementObjExportFolderName = "ObjExport";

    private void ExportPageVersion(int pageIndex, string timestamp, bool includeMainModel)
    {
        PagePlacementProgressStorage storage = GetPageProgressStorage();
        if (!storage.TryLoad(pageIndex, timestamp, out PagePlacementSnapshot snapshot) || snapshot == null)
        {
            SetStatusBase("导出失败:找不到选中的归安记录.");
            return;
        }

        List<PlacementItemData> records = storage.LoadRecords(pageIndex, snapshot.versionTimestamp);
        if (records == null || records.Count == 0)
        {
            SetStatusBase("导出失败:当前归安记录中没有石件.");
            return;
        }

        string versionFolder = Path.Combine(
            storage.RootDir,
            pageIndex.ToString(),
            "version_" + (string.IsNullOrWhiteSpace(snapshot.versionTimestamp) ? timestamp : snapshot.versionTimestamp));
        string exportFolder = Path.Combine(versionFolder, PlacementObjExportFolderName);
        if (Directory.Exists(exportFolder))
        {
            string existingObj = Path.Combine(exportFolder, "page" + pageIndex + "_" + SanitizeExportName(snapshot.versionTimestamp) + ".obj");
            string existingMtl = Path.Combine(exportFolder, "page" + pageIndex + "_" + SanitizeExportName(snapshot.versionTimestamp) + ".mtl");
            RemoveUtf8Bom(existingObj);
            RemoveUtf8Bom(existingMtl);
            if (Directory.GetFiles(exportFolder, "*", SearchOption.TopDirectoryOnly).Length > 0)
            {
                SetStatusBase("当前归安记录已经存在导出记录:" + exportFolder);
                return;
            }
        }

        var temporaryObjects = new List<GameObject>();
        GameObject temporaryRoot = new GameObject("PlacementObjExportTemp");
        temporaryObjects.Add(temporaryRoot);
        var selection = new List<GameObject>();

        try
        {
            for (int i = 0; i < records.Count; i++)
            {
                PlacementItemData record = records[i];
                if (record == null) continue;

                GameObject source = FindCurrentRecordedObject(record.guid);
                StoneInfo stone = Stones != null
                    ? Stones.Find(value => value != null && value.Id == record.stoneId)
                    : null;
                if (source == null && stone != null && stone.Prefab == null)
                {
                    StoneLoader loader = GetStoneLoader();
                    if (loader != null) source = loader.EnsurePrefabLoaded(stone);
                }
                if (source == null && stone != null && stone.Prefab != null)
                    source = stone.Prefab;
                if (source == null)
                {
                    Debug.LogWarning("[归安模型导出]找不到石件模型:" + record.stoneId);
                    continue;
                }

                GameObject copy = UnityEngine.Object.Instantiate(source);
                copy.name = string.IsNullOrWhiteSpace(record.stoneName) ? source.name : record.stoneName;
                copy.transform.SetParent(temporaryRoot.transform, true);
                copy.transform.position = record.worldPosition;
                copy.transform.rotation = Quaternion.Euler(record.worldRotationEuler);
                copy.transform.localScale = record.localScale == Vector3.zero ? Vector3.one : record.localScale;
                temporaryObjects.Add(copy);
                selection.Add(copy);
            }

            if (includeMainModel)
            {
                Transform mainModel = FindUniqueExportMainModel();
                if (mainModel != null)
                {
                    GameObject mainCopy = UnityEngine.Object.Instantiate(mainModel.gameObject);
                    mainCopy.name = mainModel.name;
                    mainCopy.transform.SetParent(temporaryRoot.transform, true);
                    mainCopy.transform.position = mainModel.position;
                    mainCopy.transform.rotation = mainModel.rotation;
                    mainCopy.transform.localScale = mainModel.lossyScale;
                    temporaryObjects.Add(mainCopy);
                    selection.Add(mainCopy);
                }
                else
                {
                    SetStatusBase("未找到唯一主模型,本次仅导出归安石件.");
                }
            }

            if (selection.Count == 0)
            {
                SetStatusBase("导出失败:没有可导出的模型.");
                return;
            }

            Directory.CreateDirectory(exportFolder);
            string baseName = "page" + pageIndex + "_" + SanitizeExportName(snapshot.versionTimestamp);
            string result = PlacementRecordObjExporter.Export(
                selection.ToArray(), exportFolder, baseName, 2048, 2, 8192);
            SetStatusBase("归安模型导出完成:" + exportFolder);
            Debug.Log("[归安模型导出]" + result);
        }
        catch (Exception ex)
        {
            SetStatusBase("归安模型导出失败:" + ex.Message);
            Debug.LogError("[归安模型导出]" + ex);
        }
        finally
        {
            for (int i = 0; i < temporaryObjects.Count; i++)
                if (temporaryObjects[i] != null) UnityEngine.Object.Destroy(temporaryObjects[i]);
            _progressPanelExportMode = false;
        }
    }

    private GameObject FindCurrentRecordedObject(string guid)
    {
        if (string.IsNullOrWhiteSpace(guid)) return null;
        PagePlacementItemMarker[] markers = Resources.FindObjectsOfTypeAll<PagePlacementItemMarker>();
        for (int i = 0; i < markers.Length; i++)
        {
            PagePlacementItemMarker marker = markers[i];
            if (marker == null || !marker.gameObject.scene.IsValid()) continue;
            if (string.Equals(marker.guid, guid, StringComparison.OrdinalIgnoreCase))
                return marker.gameObject;
        }
        return null;
    }

    private Transform FindUniqueExportMainModel()
    {
        if (modelRootObject == null) return null;

        var candidates = new List<Transform>();
        foreach (Transform child in modelRootObject)
        {
            if (child == null || !HasRendererInHierarchy(child)) continue;
            if (HasPlacementMarkerInHierarchy(child)) continue;
            candidates.Add(child);
        }

        if (candidates.Count == 1) return candidates[0];
        if (candidates.Count == 0 && HasRendererInHierarchy(modelRootObject) &&
            !HasPlacementMarkerInHierarchy(modelRootObject))
            return modelRootObject;
        return null;
    }

    private static bool HasRendererInHierarchy(Transform root)
    {
        return root.GetComponentInChildren<Renderer>(true) != null;
    }

    private static bool HasPlacementMarkerInHierarchy(Transform root)
    {
        return root.GetComponentInChildren<PagePlacementItemMarker>(true) != null;
    }

    private static string SanitizeExportName(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "record";
        foreach (char invalid in Path.GetInvalidFileNameChars()) value = value.Replace(invalid, '_');
        return value.Trim();
    }

    private static void RemoveUtf8Bom(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;

        string tempPath = path + ".nobom.tmp";
        try
        {
            using (var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (input.Length < 3) return;

                int b0 = input.ReadByte();
                int b1 = input.ReadByte();
                int b2 = input.ReadByte();
                bool hasBom = b0 == 0xEF && b1 == 0xBB && b2 == 0xBF;
                if (!hasBom) return;

                using (var output = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    byte[] buffer = new byte[1024 * 1024];
                    int read;
                    while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                        output.Write(buffer, 0, read);
                }
            }

            File.Delete(path);
            File.Move(tempPath, path);
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }
}
