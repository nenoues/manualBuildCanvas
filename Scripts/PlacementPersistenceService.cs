using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

#if UNITY_EDITOR
using UnityEditor;
#endif

public class PlacementProgressVersionInfo
{
    public string timestamp;
    public string snapshotFileName;
    public string snapshotPath;
    public string recordsFolderName;
    public string recordsPath;
    public string remark;
    public long savedAtUnixMs;
}

public class PlacementPersistenceService : MonoBehaviour
{
    [Header("保存位置")]
    [Tooltip("编辑器运行时:写到 Assets/...(方便在项目内看到文件并提交版本库).")]
    public bool useProjectDataFolderInEditor = false;

    [Tooltip("相对 Assets 的目录,例如:StoneComponentsExtension/RunTime/Data")]
    public string projectDataFolderRelativeToAssets = "StoneComponentsExtension/RunTime/Data";

    [Header("项目外存储(绝对路径)")]
    [Tooltip("勾选后,所有 snapshot/records 都写到下面这个绝对路径(项目外).")]
    public bool useExternalRootDir = true;

    [Tooltip(@"示例:E:\Stone_components\StonePlacement")]
    public string externalRootDir = @"E:\Stone_components\StonePlacement";

    [Header("文件名/子目录")]
    public string recordsFolderName = "records";
    public string snapshotFileName = "snapshot.json";

    public bool prettyJson = true;

    private const string SnapshotPrefix = "snapshot_";
    private const string SnapshotExtension = ".json";
    private const string RecordsPrefix = "records_";
    private const string TimestampFormat = "yyyyMMdd_HHmmss";

    public string GetRootDir()
    {
        if (useExternalRootDir && !string.IsNullOrWhiteSpace(externalRootDir))
            return externalRootDir;

#if UNITY_EDITOR
        if (useProjectDataFolderInEditor)
        {
            string rel = projectDataFolderRelativeToAssets.Replace("\\", "/").Trim('/');
            if (rel.StartsWith("Assets/")) rel = rel.Substring("Assets/".Length);
            return Path.Combine(Application.dataPath, rel);
        }
#endif

        return Path.Combine(Application.persistentDataPath, "StonePlacement");
    }

    public string GetSnapshotPathForDebug() => Path.Combine(GetRootDir(), snapshotFileName);

    public string GetSnapshotFileName(string timestamp) => $"{SnapshotPrefix}{timestamp}{SnapshotExtension}";

    public string GetSnapshotPath(string timestamp) => Path.Combine(GetRootDir(), GetSnapshotFileName(timestamp));

    public string GetRecordsFolderName(string timestamp) => $"{RecordsPrefix}{timestamp}";

    public string GetRecordsFolderPath(string timestamp) => Path.Combine(GetRootDir(), GetRecordsFolderName(timestamp));

    private string GetLegacyRecordsPath() => Path.Combine(GetRootDir(), recordsFolderName);

    private void EnsureRootDir()
    {
        Directory.CreateDirectory(GetRootDir());
    }

    private void EnsureDirs()
    {
        EnsureRootDir();
        Directory.CreateDirectory(GetLegacyRecordsPath());
    }

    public string CreateVersionTimestamp()
    {
        EnsureRootDir();

        DateTime now = DateTime.Now;
        for (int i = 0; i < 120; i++)
        {
            string timestamp = now.AddSeconds(i).ToString(TimestampFormat);
            if (!File.Exists(GetSnapshotPath(timestamp)) && !Directory.Exists(GetRecordsFolderPath(timestamp)))
                return timestamp;
        }

        return now.ToString("yyyyMMdd_HHmmssfff");
    }

    public List<PlacementProgressVersionInfo> GetProgressVersions(bool migrateLegacy = true)
    {
        EnsureRootDir();
        if (migrateLegacy) MigrateLegacySnapshotIfNeeded();

        var versions = new List<PlacementProgressVersionInfo>();
        var files = Directory.GetFiles(GetRootDir(), $"{SnapshotPrefix}*{SnapshotExtension}", SearchOption.TopDirectoryOnly);

        for (int i = 0; i < files.Length; i++)
        {
            string path = files[i];
            if (!TryGetTimestampFromSnapshotPath(path, out var timestamp)) continue;
            if (!TryLoadSnapshotFromPath(path, out var snapshot)) continue;

            bool changed = false;
            if (string.IsNullOrWhiteSpace(snapshot.versionTimestamp))
            {
                snapshot.versionTimestamp = timestamp;
                changed = true;
            }

            if (string.IsNullOrWhiteSpace(snapshot.remark))
            {
                snapshot.remark = $"旧版进度迁移于 {CreateVersionTimestamp()}";
                changed = true;
            }

            if (snapshot.savedAtUnixMs == 0)
            {
                snapshot.savedAtUnixMs = new DateTimeOffset(File.GetLastWriteTime(path)).ToUnixTimeMilliseconds();
                changed = true;
            }

            if (changed)
                WriteSnapshotToPath(path, snapshot);

            string recordsPath = GetRecordsFolderPath(timestamp);
            if (!Directory.Exists(recordsPath) && Directory.Exists(GetLegacyRecordsPath()))
                CopyDirectory(GetLegacyRecordsPath(), recordsPath, overwrite: false);

            versions.Add(new PlacementProgressVersionInfo
            {
                timestamp = timestamp,
                snapshotFileName = Path.GetFileName(path),
                snapshotPath = path,
                recordsFolderName = GetRecordsFolderName(timestamp),
                recordsPath = recordsPath,
                remark = snapshot.remark ?? "",
                savedAtUnixMs = snapshot.savedAtUnixMs
            });
        }

        versions.Sort(CompareVersionDescending);
        return versions;
    }

    public bool TryLoadLatestSnapshot(out PlacementSnapshot snapshot, out PlacementProgressVersionInfo info)
    {
        snapshot = null;
        info = null;

        var versions = GetProgressVersions(migrateLegacy: true);
        if (versions.Count == 0) return false;

        return TryLoadSnapshotVersion(versions[0].timestamp, out snapshot, out info);
    }

    public bool TryLoadSnapshotVersion(string timestamp, out PlacementSnapshot snapshot, out PlacementProgressVersionInfo info)
    {
        snapshot = null;
        info = null;

        if (string.IsNullOrWhiteSpace(timestamp))
            return TryLoadLatestSnapshot(out snapshot, out info);

        EnsureRootDir();
        string path = GetSnapshotPath(timestamp);
        if (!File.Exists(path)) return false;

        if (!TryLoadSnapshotFromPath(path, out snapshot)) return false;

        bool changed = false;
        if (string.IsNullOrWhiteSpace(snapshot.versionTimestamp))
        {
            snapshot.versionTimestamp = timestamp;
            changed = true;
        }

        if (string.IsNullOrWhiteSpace(snapshot.remark))
        {
            snapshot.remark = $"旧版进度迁移于 {CreateVersionTimestamp()}";
            changed = true;
        }

        if (snapshot.savedAtUnixMs == 0)
        {
            snapshot.savedAtUnixMs = new DateTimeOffset(File.GetLastWriteTime(path)).ToUnixTimeMilliseconds();
            changed = true;
        }

        if (changed)
            WriteSnapshotToPath(path, snapshot);

        string recordsPath = GetRecordsFolderPath(timestamp);
        if (!Directory.Exists(recordsPath) && Directory.Exists(GetLegacyRecordsPath()))
            CopyDirectory(GetLegacyRecordsPath(), recordsPath, overwrite: false);

        info = new PlacementProgressVersionInfo
        {
            timestamp = timestamp,
            snapshotFileName = Path.GetFileName(path),
            snapshotPath = path,
            recordsFolderName = GetRecordsFolderName(timestamp),
            recordsPath = recordsPath,
            remark = snapshot.remark ?? "",
            savedAtUnixMs = snapshot.savedAtUnixMs
        };

        return true;
    }

    public PlacementProgressVersionInfo SaveSnapshotVersion(
        PlacementSnapshot snapshot,
        string timestamp,
        string remark,
        string sourceRecordsTimestamp = null,
        string replaceTimestamp = null,
        bool removeReplacedVersion = false)
    {
        EnsureRootDir();

        if (string.IsNullOrWhiteSpace(timestamp))
            timestamp = CreateVersionTimestamp();

        snapshot.versionTimestamp = timestamp;
        snapshot.remark = remark ?? "";
        snapshot.savedAtUnixMs = DateTimeOffset.Now.ToUnixTimeMilliseconds();

        string snapshotPath = GetSnapshotPath(timestamp);
        WriteSnapshotToPath(snapshotPath, snapshot);

        SyncRecordsFolder(timestamp, sourceRecordsTimestamp);

        if (removeReplacedVersion && !string.IsNullOrWhiteSpace(replaceTimestamp) && replaceTimestamp != timestamp)
            RemoveVersionFiles(replaceTimestamp);

        RefreshAssetDatabaseIfNeeded();

        return new PlacementProgressVersionInfo
        {
            timestamp = timestamp,
            snapshotFileName = GetSnapshotFileName(timestamp),
            snapshotPath = snapshotPath,
            recordsFolderName = GetRecordsFolderName(timestamp),
            recordsPath = GetRecordsFolderPath(timestamp),
            remark = snapshot.remark,
            savedAtUnixMs = snapshot.savedAtUnixMs
        };
    }

    public void SaveSnapshot(PlacementSnapshot snapshot)
    {
        string timestamp = string.IsNullOrWhiteSpace(snapshot.versionTimestamp)
            ? CreateVersionTimestamp()
            : snapshot.versionTimestamp;

        SaveSnapshotVersion(snapshot, timestamp, snapshot.remark ?? "");
    }

    public bool TryLoadSnapshot(out PlacementSnapshot snapshot)
    {
        return TryLoadLatestSnapshot(out snapshot, out _);
    }

    public void SaveRecord(PlacementItemData data)
    {
        SaveRecord(data, null);
    }

    public void SaveRecord(PlacementItemData data, string versionTimestamp)
    {
        EnsureRootDir();

        string targetDir = string.IsNullOrWhiteSpace(versionTimestamp)
            ? GetLegacyRecordsPath()
            : GetRecordsFolderPath(versionTimestamp);

        Directory.CreateDirectory(targetDir);

        string safeId = string.IsNullOrEmpty(data.guid) ? Guid.NewGuid().ToString("N") : data.guid;
        string path = Path.Combine(targetDir, $"record_{safeId}.json");

        string json = JsonUtility.ToJson(data, prettyJson);
        File.WriteAllText(path, json);

        RefreshAssetDatabaseIfNeeded();
    }

    private void MigrateLegacySnapshotIfNeeded()
    {
        string legacyPath = Path.Combine(GetRootDir(), snapshotFileName);
        if (!File.Exists(legacyPath)) return;
        if (!TryLoadSnapshotFromPath(legacyPath, out var snapshot)) return;

        string timestamp = CreateVersionTimestamp();
        snapshot.versionTimestamp = timestamp;
        snapshot.remark = $"旧版进度迁移于 {timestamp}";
        if (snapshot.savedAtUnixMs == 0)
            snapshot.savedAtUnixMs = DateTimeOffset.Now.ToUnixTimeMilliseconds();

        WriteSnapshotToPath(GetSnapshotPath(timestamp), snapshot);

        if (Directory.Exists(GetLegacyRecordsPath()))
            CopyDirectory(GetLegacyRecordsPath(), GetRecordsFolderPath(timestamp), overwrite: false);

        try
        {
            File.Delete(legacyPath);
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[PlacementPersistence] Delete legacy snapshot failed: {ex.Message}");
        }

        RefreshAssetDatabaseIfNeeded();
    }

    private void SyncRecordsFolder(string targetTimestamp, string sourceRecordsTimestamp)
    {
        string targetPath = GetRecordsFolderPath(targetTimestamp);
        string sourcePath = null;

        if (string.IsNullOrWhiteSpace(sourceRecordsTimestamp) && Directory.Exists(targetPath))
            return;

        if (!string.IsNullOrWhiteSpace(sourceRecordsTimestamp))
            sourcePath = GetRecordsFolderPath(sourceRecordsTimestamp);

        if (string.IsNullOrWhiteSpace(sourcePath) || !Directory.Exists(sourcePath))
            sourcePath = GetLegacyRecordsPath();

        if (Directory.Exists(sourcePath))
        {
            CopyDirectory(sourcePath, targetPath, overwrite: true);
        }
        else
        {
            Directory.CreateDirectory(targetPath);
        }
    }

    private void RemoveVersionFiles(string timestamp)
    {
        string snapshotPath = GetSnapshotPath(timestamp);
        if (File.Exists(snapshotPath))
        {
            try { File.Delete(snapshotPath); }
            catch (Exception ex) { Debug.LogWarning($"[PlacementPersistence] Delete old snapshot failed: {ex.Message}"); }
        }

        string recordsPath = GetRecordsFolderPath(timestamp);
        if (Directory.Exists(recordsPath))
        {
            try { Directory.Delete(recordsPath, recursive: true); }
            catch (Exception ex) { Debug.LogWarning($"[PlacementPersistence] Delete old records failed: {ex.Message}"); }
        }
    }

    private bool TryGetTimestampFromSnapshotPath(string path, out string timestamp)
    {
        timestamp = null;
        string name = Path.GetFileName(path);
        if (string.IsNullOrEmpty(name)) return false;
        if (!name.StartsWith(SnapshotPrefix, StringComparison.OrdinalIgnoreCase)) return false;
        if (!name.EndsWith(SnapshotExtension, StringComparison.OrdinalIgnoreCase)) return false;

        timestamp = name.Substring(SnapshotPrefix.Length, name.Length - SnapshotPrefix.Length - SnapshotExtension.Length);
        return !string.IsNullOrWhiteSpace(timestamp);
    }

    private bool TryLoadSnapshotFromPath(string path, out PlacementSnapshot snapshot)
    {
        snapshot = null;
        try
        {
            string json = File.ReadAllText(path);
            snapshot = JsonUtility.FromJson<PlacementSnapshot>(json);
            return snapshot != null;
        }
        catch (Exception e)
        {
            Debug.LogError($"[PlacementPersistence] Load snapshot failed: {e}");
            return false;
        }
    }

    private void WriteSnapshotToPath(string path, PlacementSnapshot snapshot)
    {
        string dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        string json = JsonUtility.ToJson(snapshot, prettyJson);
        File.WriteAllText(path, json);
    }

    private void CopyDirectory(string sourceDir, string targetDir, bool overwrite)
    {
        if (string.Equals(
                Path.GetFullPath(sourceDir).TrimEnd(Path.DirectorySeparatorChar),
                Path.GetFullPath(targetDir).TrimEnd(Path.DirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (!Directory.Exists(sourceDir)) return;

        if (Directory.Exists(targetDir) && overwrite)
            Directory.Delete(targetDir, recursive: true);

        Directory.CreateDirectory(targetDir);

        foreach (string file in Directory.GetFiles(sourceDir))
        {
            string targetFile = Path.Combine(targetDir, Path.GetFileName(file));
            File.Copy(file, targetFile, overwrite: true);
        }

        foreach (string dir in Directory.GetDirectories(sourceDir))
        {
            string targetSubDir = Path.Combine(targetDir, Path.GetFileName(dir));
            CopyDirectory(dir, targetSubDir, overwrite: overwrite);
        }
    }

    private int CompareVersionDescending(PlacementProgressVersionInfo a, PlacementProgressVersionInfo b)
    {
        DateTime ad = ParseTimestampOrMin(a);
        DateTime bd = ParseTimestampOrMin(b);
        int cmp = bd.CompareTo(ad);
        if (cmp != 0) return cmp;
        return string.Compare(b.snapshotFileName, a.snapshotFileName, StringComparison.OrdinalIgnoreCase);
    }

    private DateTime ParseTimestampOrMin(PlacementProgressVersionInfo info)
    {
        if (info != null &&
            !string.IsNullOrWhiteSpace(info.timestamp) &&
            DateTime.TryParseExact(info.timestamp, TimestampFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
        {
            return dt;
        }

        if (info != null && info.savedAtUnixMs > 0)
            return DateTimeOffset.FromUnixTimeMilliseconds(info.savedAtUnixMs).LocalDateTime;

        return DateTime.MinValue;
    }

    private void RefreshAssetDatabaseIfNeeded()
    {
#if UNITY_EDITOR
        if (useProjectDataFolderInEditor) AssetDatabase.Refresh();
#endif
    }
}
