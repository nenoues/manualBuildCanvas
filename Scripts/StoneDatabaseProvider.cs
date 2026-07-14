using System;
using System.Collections;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;

public class StoneDatabaseProvider : MonoBehaviour
{
    [Header("SQL Server 连接")]
    public string dataSource = "localhost";
    public string initialCatalog = "Stone_component_DB";
    public bool integratedSecurity = true;
    public string userId = "";
    public string password = "";
    public bool trustServerCertificate = true;

    [Header("Prefab 映射")]
    [Tooltip("Resources 下的根目录。例如 Resources/StonePrefabs，则这里填 StonePrefabs")]
    public string resourcesRoot = "StonePrefabs";

    [Serializable]
    public class StoneRow
    {
        public int id;
        public string name;
        public string prefabKey;
    }

    public IEnumerator LoadStoneRows(Action<List<StoneRow>> onDone, Action<Exception> onError = null)
    {
        var task = Task.Run(QueryStoneRows);
        yield return new WaitUntil(() => task.IsCompleted);

        if (task.IsFaulted)
        {
            onError?.Invoke(task.Exception);
            onDone?.Invoke(new List<StoneRow>());
        }
        else
        {
            onDone?.Invoke(task.Result);
        }
    }

    private List<StoneRow> QueryStoneRows()
    {
        var list = new List<StoneRow>();

        var builder = new SqlConnectionStringBuilder
        {
            DataSource = dataSource,
            InitialCatalog = initialCatalog,
            IntegratedSecurity = integratedSecurity,
            TrustServerCertificate = trustServerCertificate
        };

        if (!integratedSecurity)
        {
            builder.UserID = userId;
            builder.Password = password;
        }

        using var conn = new SqlConnection(builder.ToString());
        conn.Open();

        // ✅ 你当前 DB 表在另一个脚本里用过 Stone_Components + ComponentID/OriginalLocation...
        // 这里先用 ComponentID + OriginalLocation。
        // prefabKey：先用“OriginalLocation 去掉扩展名”当作 prefab 名（你也可以换成 DB 的某个字段）
        var sql = @"
SELECT ComponentID, OriginalLocation
FROM Stone_Components
ORDER BY ComponentID;";

        using var cmd = new SqlCommand(sql, conn);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            int id = reader.GetInt32(reader.GetOrdinal("ComponentID"));

            string original = reader.IsDBNull(reader.GetOrdinal("OriginalLocation"))
                ? ""
                : reader.GetString(reader.GetOrdinal("OriginalLocation"));

            // 用文件名作为默认显示名/PrefabKey（你可改成 DB 里真正的名称字段）
            string fileNameNoExt = string.IsNullOrEmpty(original)
                ? $"Stone_{id}"
                : Path.GetFileNameWithoutExtension(original);

            list.Add(new StoneRow
            {
                id = id,
                name = fileNameNoExt,
                prefabKey = fileNameNoExt
            });
        }

        return list;
    }

    public GameObject LoadPrefabByKey(string prefabKey)
    {
        if (string.IsNullOrEmpty(prefabKey)) return null;
        return Resources.Load<GameObject>($"{resourcesRoot}/{prefabKey}");
    }
}
