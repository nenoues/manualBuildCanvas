using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

public sealed class PagePlacementProgressStorage
{
    private const string VersionPrefix = "version_";
    private const string SnapshotFileName = "snapshot.json";
    private const string RecordsFolderName = "records";
    private const string TimestampFormat = "yyyyMMdd_HHmmss";

    private readonly string rootDir;
    private readonly bool prettyJson;

    public PagePlacementProgressStorage(string rootDirectory, bool pretty)
    {
        rootDir = string.IsNullOrWhiteSpace(rootDirectory)
            ? @"E:\Stone_components\StonePlacementRecords"
            : Path.GetFullPath(rootDirectory.Trim());
        prettyJson = pretty;
    }

    public string RootDir => rootDir;

    public string CreateTimestamp(int pageIndex)
    {
        DateTime now = DateTime.Now;
        for (int i = 0; i < 120; i++)
        {
            string value = now.AddSeconds(i).ToString(TimestampFormat, CultureInfo.InvariantCulture);
            if (!Directory.Exists(GetVersionFolder(pageIndex, value))) return value;
        }

        return now.ToString("yyyyMMdd_HHmmssfff", CultureInfo.InvariantCulture);
    }

    public PagePlacementVersionInfo Save(
        PagePlacementSnapshot snapshot,
        IReadOnlyList<PlacementItemData> records)
    {
        if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));

        string versionFolder = GetVersionFolder(snapshot.pageIndex, snapshot.versionTimestamp);
        Directory.CreateDirectory(versionFolder);

        string recordsPath = Path.Combine(versionFolder, RecordsFolderName);
        int recordCount = WriteRecords(recordsPath, records);
        snapshot.hasRecords = recordCount > 0;

        string snapshotPath = Path.Combine(versionFolder, SnapshotFileName);
        File.WriteAllText(snapshotPath, JsonUtility.ToJson(snapshot, prettyJson));
        return ToInfo(snapshot, versionFolder, snapshotPath);
    }

    public List<PagePlacementVersionInfo> GetVersions(int pageIndex)
    {
        var result = new List<PagePlacementVersionInfo>();
        string pageFolder = GetPageFolder(pageIndex);
        if (!Directory.Exists(pageFolder)) return result;

        string[] folders = Directory.GetDirectories(
            pageFolder,
            VersionPrefix + "*",
            SearchOption.TopDirectoryOnly);

        for (int i = 0; i < folders.Length; i++)
        {
            string folder = folders[i];
            string snapshotPath = Path.Combine(folder, SnapshotFileName);
            if (!TryLoadPath(snapshotPath, out PagePlacementSnapshot snapshot)) continue;

            string folderName = Path.GetFileName(folder);
            string timestamp = folderName.StartsWith(VersionPrefix, StringComparison.OrdinalIgnoreCase)
                ? folderName.Substring(VersionPrefix.Length)
                : snapshot.versionTimestamp;

            if (string.IsNullOrWhiteSpace(snapshot.versionTimestamp))
                snapshot.versionTimestamp = timestamp;
            if (snapshot.savedAtUnixMs == 0)
                snapshot.savedAtUnixMs = new DateTimeOffset(File.GetLastWriteTime(snapshotPath))
                    .ToUnixTimeMilliseconds();

            result.Add(ToInfo(snapshot, folder, snapshotPath));
        }

        result.Sort((a, b) =>
        {
            DateTime ad = ParseDate(a);
            DateTime bd = ParseDate(b);
            int compare = bd.CompareTo(ad);
            return compare != 0
                ? compare
                : string.Compare(b.timestamp, a.timestamp, StringComparison.OrdinalIgnoreCase);
        });
        return result;
    }

    public bool TryLoad(int pageIndex, string timestamp, out PagePlacementSnapshot snapshot)
    {
        if (string.IsNullOrWhiteSpace(timestamp))
        {
            List<PagePlacementVersionInfo> versions = GetVersions(pageIndex);
            if (versions.Count == 0)
            {
                snapshot = null;
                return false;
            }
            timestamp = versions[0].timestamp;
        }

        return TryLoadPath(
            Path.Combine(GetVersionFolder(pageIndex, timestamp), SnapshotFileName),
            out snapshot);
    }

    public List<PlacementItemData> LoadRecords(int pageIndex, string timestamp)
    {
        var result = new List<PlacementItemData>();
        string folder = Path.Combine(GetVersionFolder(pageIndex, timestamp), RecordsFolderName);
        if (!Directory.Exists(folder)) return result;

        string[] files = Directory.GetFiles(folder, "record_*.json", SearchOption.TopDirectoryOnly);
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < files.Length; i++)
        {
            try
            {
                PlacementItemData data = JsonUtility.FromJson<PlacementItemData>(File.ReadAllText(files[i]));
                if (data != null) result.Add(data);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[页面归安进度]记录文件读取失败,文件:" + files[i] + ",异常信息:" + ex.Message);
            }
        }
        return result;
    }

    private int WriteRecords(string recordsPath, IReadOnlyList<PlacementItemData> records)
    {
        if (records == null || records.Count == 0) return 0;
        Directory.CreateDirectory(recordsPath);

        int written = 0;
        for (int i = 0; i < records.Count; i++)
        {
            PlacementItemData data = records[i];
            if (data == null) continue;
            string key = !string.IsNullOrWhiteSpace(data.guid)
                ? data.guid
                : (!string.IsNullOrWhiteSpace(data.id) ? data.id : i.ToString(CultureInfo.InvariantCulture));
            foreach (char invalid in Path.GetInvalidFileNameChars()) key = key.Replace(invalid, '_');
            File.WriteAllText(
                Path.Combine(recordsPath, "record_" + key + ".json"),
                JsonUtility.ToJson(data, prettyJson));
            written++;
        }
        return written;
    }

    private string GetPageFolder(int pageIndex)
    {
        return Path.Combine(rootDir, pageIndex.ToString(CultureInfo.InvariantCulture));
    }

    private string GetVersionFolder(int pageIndex, string timestamp)
    {
        return Path.Combine(GetPageFolder(pageIndex), VersionPrefix + timestamp);
    }

    private static bool TryLoadPath(string path, out PagePlacementSnapshot snapshot)
    {
        snapshot = null;
        if (!File.Exists(path)) return false;
        try
        {
            snapshot = JsonUtility.FromJson<PagePlacementSnapshot>(File.ReadAllText(path));
            return snapshot != null;
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[页面归安进度]快照读取失败,文件:" + path + ",异常信息:" + ex.Message);
            return false;
        }
    }

    private static PagePlacementVersionInfo ToInfo(
        PagePlacementSnapshot snapshot,
        string folder,
        string snapshotPath)
    {
        return new PagePlacementVersionInfo
        {
            pageIndex = snapshot.pageIndex,
            pageName = snapshot.pageName,
            timestamp = snapshot.versionTimestamp,
            versionFolderName = Path.GetFileName(folder),
            versionFolderPath = folder,
            snapshotPath = snapshotPath,
            recordsPath = Path.Combine(folder, RecordsFolderName),
            remark = snapshot.remark ?? "",
            saveType = snapshot.saveType ?? "",
            savedAtUnixMs = snapshot.savedAtUnixMs
        };
    }

    private static DateTime ParseDate(PagePlacementVersionInfo info)
    {
        if (DateTime.TryParseExact(
            info.timestamp,
            TimestampFormat,
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out DateTime timestamp))
        {
            return timestamp;
        }

        return info.savedAtUnixMs > 0
            ? DateTimeOffset.FromUnixTimeMilliseconds(info.savedAtUnixMs).LocalDateTime
            : DateTime.MinValue;
    }
}
