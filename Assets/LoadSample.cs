using System;
using System.Threading.Tasks;
using HM;
using HMExcelConfig;
using UnityEngine;

/// <summary>在示例场景中加载导出的 Protobuf，并演示分表查询、数组字段和变种切换。</summary>
public class LoadSample : MonoBehaviour
{
    private async void Start()
    {
        // 发现生成的 Category 并创建实例。业务代码随后可以通过对应的 Category.Instance 查询。
        var categories = ExcelConfigCategoryBase.GetAllExcelConfigCategoryType();
        Debug.Log($"[LoadSample] 发现 {categories.Count} 个配置表。每个逻辑表共用一个 Category。");
        foreach (var category in categories)
        {
            if (category is DemoExcelConfigCategory demo)
            {
                // 这个样例同时提供默认工作簿和命名变种。默认文件位于数据根目录。
                var defaultPath = demo.dataPath.Replace("/variant/[variantName]/", "/");
                if (await InitConfig(demo, defaultPath))
                {
                    ShowFields(demo);
                }

                // 每次 Init 都会重建同一个 ConfigMap。切换后，GetConfig 读取刚加载的版本。
                foreach (var variant in demo.VariantNames)
                {
                    var path = demo.VariantDataPath(variant);
                    if (await InitConfig(demo, path))
                    {
                        var row = demo.GetConfig(1);
                        Debug.Log($"[LoadSample] 已切换到 {variant}（{path}），共有 {demo.AllConfigCount} 条，" +
                            $"整数 ID 1 的名称为“{row?.Name ?? "未找到"}”。");
                    }
                }
                continue;
            }

            // 普通表使用 dataPath。工程另外导出的变种表沿用示例原有行为，加载其第一个变种。
            var dataPath = category.haveVariant ? category.VariantDataPath(category.VariantNames[0]) : category.dataPath;
            if (!await InitConfig(category, dataPath))
            {
                continue;
            }

            if (category is Sample_KeyConfigCategory keys)
            {
                // 两张 Excel 都是分表。导出后只有一份数据，调用方直接按字符串键查询。
                Debug.Log($"[LoadSample] 两张物品编号分表合并到 {dataPath}，共 {keys.AllConfigCount} 条。");
                foreach (var id in new[] { "01", "1" })
                {
                    var item = keys.GetConfig(id);
                    Debug.Log(item == null
                        ? $"[LoadSample] 未找到文本 ID “{id}”。"
                        : $"[LoadSample] 文本 ID “{id}” → {item.Name}，单价 {item.Price}。");
                }
            }
            else
            {
                Debug.Log($"[LoadSample] 已加载 {category.GetType().Name}（{dataPath}）。");
            }
        }
    }

    private static void ShowFields(DemoExcelConfigCategory demo)
    {
        // GetConfig 按声明的 Id 类型查询。需要遍历全表时可使用 demo.ConfigMap.Values。
        var row = demo.GetConfig(1);
        if (row == null)
        {
            Debug.LogWarning("[LoadSample] 默认表中没有整数 ID 1，跳过字段演示。");
            return;
        }

        Debug.Log($"[LoadSample] 默认表共 {demo.AllConfigCount} 条。ID {row.Id} 的名称为“{row.Name}”，" +
            $"数值为 {row.ValueType}，布尔值为 {row.ValueBool}。");
        Debug.Log($"[LoadSample] 整数数组 [{string.Join(", ", row.ValueTypeList ?? Array.Empty<int>())}]，" +
            $"字符串数组 [{string.Join(" | ", row.NameList ?? Array.Empty<string>())}]，" +
            $"布尔数组 [{string.Join(", ", row.ValueBoolList ?? Array.Empty<bool>())}]。");
    }

    private static async Task<bool> InitConfig(ExcelConfigCategoryBase category, string path)
    {
        // 示例用 HMAddressable 取得 TextAsset。只要能提供相同的字节，项目也可以使用自己的资源加载方式。
        TextAsset asset = null;
        try
        {
            asset = await HMAddressableManager.LoadAsync<TextAsset>(path);
            if (asset != null && category.Init(asset.bytes))
            {
                return true;
            }

            Debug.LogError($"[LoadSample] {category.GetType().Name} 加载失败，请检查导出的资源 {path}。");
        }
        catch (Exception error)
        {
            Debug.LogError($"[LoadSample] 加载 {path} 时发生错误。{error}");
        }
        finally
        {
            // Init 已将数据读入 Category，后续按 ID 查询只访问内存中的配置对象。
            if (asset != null)
            {
                HMAddressableManager.ReleaseRes(path);
            }
        }
        return false;
    }
}
