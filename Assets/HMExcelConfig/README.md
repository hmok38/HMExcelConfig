# HMExcelConfig

HMExcelConfig 把 Unity 项目中的 Excel 配置表导出为强类型 C# 类、Protobuf 二进制数据和 JSON。策划可以用中文文件名注释整理工作簿，把同一张表拆给多人维护，或按版本提供不同的数据。运行时使用同一套配置类，按整数或字符串 ID 查询。

## 1. 安装与首次导出

1. 在 Unity Package Manager 中选择 **Add package from git URL**，输入 `https://github.com/hmok38/HMExcelConfig.git?path=Assets/HMExcelConfig`。包名为 `com.hm.hmexcelconfig`，声明的最低 Unity 版本为 `2020.3`。
2. 编辑器导出代码使用 Newtonsoft.Json。目标工程需要提供 `com.unity.nuget.newtonsoft-json`，可在 Package Manager 中按包名添加。包内已附带读 Excel 的 EPPlus、生成代码用的 Roslyn 和运行时使用的 protobuf-net。
3. 打开 **HMExcelConfig → OpenConfig**。首次打开时，插件会在 `Assets/HMExcelConfigSetting/` 创建导出设置和 Category 模板。把工作簿放进输入目录，点击“刷新”，勾选文件，再点击“生成选中的代码和数据”。要导出全部工作簿，先点“全选”。
4. 等待 Unity 编译生成的 C# 类。把对应的 `.bytes` 读成字节数组，传给生成的 Category 的 `Init` 方法，即可按 ID 查询。

| 面板设置 | 默认目录 | 内容 |
| --- | --- | --- |
| Excel 表路径 | `Excel/` | 扫描该目录直属的 `.xlsx` 文件，只读取每个工作簿的第一张工作表。跳过以 `~$` 开头或文件名含 `#` 的工作簿。 |
| Protobuf 类输出路径 | `Assets/ConfigCode/` | 每个逻辑表生成一个行类和一个 `表名Category.cs`。 |
| 数据输出路径 | `Assets/Bundles/Config/` | 每个有数据源的版本生成一份 `表名.bytes`，供运行时加载。 |
| Json 数据输出路径 | `ExcelJson/` | 同步输出各版本的 JSON 行数组，以及面板使用的 `HMExcelConfigHashes.json`。 |

## 2. 工作表格式与字段类型

导出器会定位 `Id` 表头。它上面一行是字段说明，下面一行是类型，再往下是数据。第一个有效字段必须写作 `Id`，类型为 `int` 或 `string`。字段名使用有效的 C# 标识符且在同表内唯一。下面是一张可直接照填的工作表。

| A | B | C | D | E |
| --- | --- | --- | --- | --- |
| 说明 | 物品编号 | 名称 | 价格 | 标签 |
| 字段 | Id | Name | Price | Tags |
| 类型 | int | string | int | string[] |
| | 1001 | 药水 | 10 | "消耗品","治疗" |
| #暂缓导出 | 1002 | 解毒剂 | 20 | "消耗品" |

- **标量**支持 `int`、`uint`、`long`、`float`、`double`、`bool`、`string`。数字留空取零，布尔留空取 `false`。填写布尔值时使用 `true` 或 `false`。普通字符串直接填文本。需要保留 `01` 这样的键时，把 ID 列设为 Excel 文本格式再输入。
- **一维数组**支持以上七种类型。数值和布尔数组用英文逗号分隔，如 `1,2,3`、`true,false`。字符串数组的每个元素用英文双引号包住，如 `"药水","武器,近战"`。空单元格导出为空数组。
- **忽略行和列**。生成代码和数据时，空 ID 行会跳过。在 ID 左侧留一列，以 `#` 开头可跳过整行。字段名留空或在字段说明行以 `#` 开头可跳过整列。字段说明会写入生成类的 XML 注释，Protobuf 字段编号按有效字段的顺序分配。调整已发布表的字段顺序会改变编号，旧二进制应与原有类配套使用。

## 3. 文件名注释、分表和变种

命名格式为 `注释_表名(分表名).变种名.xlsx`。注释、分表、变种都可独立省略。

| 文件名 | 导出时如何使用 |
| --- | --- |
| `ItemConfig.xlsx` | 默认版本的主表，逻辑表名为 `ItemConfig`。 |
| `基础道具_ItemConfig.xlsx` | 也是默认主表，面板保留完整文件名。与上一行属于同一主表，两者只能保留一个。 |
| `ItemConfig(武器).xlsx` | 默认版本的武器分表。 |
| `护甲_ItemConfig（防具）.xlsx` | 默认版本的防具分表，同时使用文件名注释和全角括号。 |
| `ItemConfig.Hard_Mode.xlsx` | `Hard_Mode` 变种的主表。 |
| `活动_ItemConfig(武器).Hard_Mode.xlsx` | `Hard_Mode` 变种的武器分表。 |

- **注释**以表名部分的第一个英文下划线分隔，仅在面板、诊断等源文件信息中显示。成功导出的类名、字段、数据和文件名只使用逻辑表名。例如 `物品编号_Sample_KeyConfig(01基础).xlsx` 的表名是 `Sample_KeyConfig`，第二个下划线保留。变种名中的下划线也保留。
- **分表**支持成对的 `()` 或 `（）`。同一版本可有多个分表，主表可省略。分表合并到同一份数据中，业务代码直接用逻辑表名和 ID 查询。
- **变种**用英文句点分隔，每个版本的数据独立导出。默认数据位于输出根目录，命名变种位于 `variant/变种名/`。同一 ID 可以在不同变种中取不同值。只有变种工作簿时，只生成相应变种的数据。

## 4. 选择、合并和变更检测

1. **选择整组。** 面板显示完整工作簿名称，支持刷新、全选、全不选、选择变更。勾选任一主表或分表，就会补齐同一逻辑表的所有成员，包括它的其他变种。勾选多个同组文件仍然只生成一套代码。
2. **结构一致。** 主表、分表和变种必须具有相同的有效字段数量、名称、类型和顺序，字段说明可以不同。生成类采用基准工作簿的字段说明。优先使用默认主表。缺少默认主表时，按变种名和分表名的序数顺序选取第一张工作簿。
3. **合并顺序。** 每个版本先读主表，再按分表名的序数顺序读取分表。各工作簿保留原有行序。只有表头的分表可以参与校验。
4. **变更检测。** 面板用源文件内容的 MD5 与上次成功记录比较。橙色表示需要重新导出，红色表示读取或命名错误。鼠标悬停可查看当前与上次导出的摘要，或查看错误原因。成员改名或移除后，可点击“选择变更”选中同组保留的文件。重新导出该组会更新合并数据，并清理导出记录能确认的已移除版本产物。

### 哪些情况会中断导出

从面板导出时，以下任一错误都会中断本次导出，并在 Unity Console 中显示原因。工作簿校验失败时，上次成功的代码、数据和导出记录会保留。

| 错误 | 中断条件与报错信息 |
| --- | --- |
| ID 重复 | 同一逻辑表的同一版本内，包括主表和所有分表，只要两行的 ID 按声明类型转换后相同就会报错。错误列出逻辑表、版本、ID，以及该 ID 所有冲突行的工作簿、工作表和行号。 |
| 表结构不一致 | 同一逻辑表的主表、分表或变种之间，有效字段的数量、名称、类型或顺序不同。错误指出基准工作簿、出错工作簿和首个不同的字段。字段说明允许不同。 |
| 表头或字段无效 | 第一张工作表为空，缺少有效的 `Id` 表头，字段名无效或重复，字段类型缺失或不支持。报错指出工作簿、工作表，能定位到字段时也会指出单元格。 |
| 数据无法转换 | 有效行的值无法按声明类型读取，例如数值超出范围、布尔值无效或数组元素无法解析。报错指出工作簿、工作表、行号、字段、类型和原始值。 |
| 命名或输出冲突 | 文件名的必填部分为空、括号不匹配或嵌套、表名或变种名无效，同一版本重复声明主表或同名分表，变种目录仅大小写不同，或生成类和输出文件发生重名。 |
| 输入或写入失败 | 输入目录或模板不存在、工作簿无法读取、生成的行类编译失败、序列化或写文件失败。文件替换中途失败时，导出器会尝试恢复已替换的旧文件。脚本接口也会拒绝空选择、扫描范围外的文件和并发导出请求。 |

## 5. 运行时加载、查询与扩展

- **初始化。** `ExcelConfigCategoryBase.GetAllExcelConfigCategoryType()` 会发现并实例化生成的 Category，之后可通过各自的 `Instance` 访问。将 Protobuf 字节传给 `Init(byte[])`，返回 `true` 后再读取。包内运行时只需要字节数组，资源的加载方式由项目决定。
- **查询。** `GetConfig(id)` 的参数类型与表内 `Id` 一致，查不到时返回 `null`。`AllConfigCount` 是当前记录数，`ConfigMap.Values` 可以遍历整表。
- **切换变种。** 无变种的表使用 `dataPath`。有变种时，`dataPath` 是含 `[variantName]` 的路径模板，`VariantNames` 列出命名版本，`VariantDataPath("Demo1")` 返回具体资源路径。若同时有默认表，其文件是数据根目录下的 `表名.bytes`。再次调用同一 Category 的 `Init`，会清空原索引并载入所选版本。
- **扩展生成类。** Category 是 `partial` 类。可在独立的 `.cs` 文件中重写 `BeforeInit()`、`AfterInit()`，例如在加载后建立业务索引。项目也可修改 `Assets/HMExcelConfigSetting/ConfigCategory.cs.template` 定制后续生成的 Category。生成目录中的同名文件会在下次导出时更新。

以下示例假设已按第 2 节导出 `ItemConfig`，并已用项目自己的资源加载器取得 `TextAsset asset`。

```csharp
HMExcelConfig.ExcelConfigCategoryBase.GetAllExcelConfigCategoryType();
var items = ItemConfigCategory.Instance;
if (asset != null && items.Init(asset.bytes))
{
    var potion = items.GetConfig(1001);
    if (potion != null)
        UnityEngine.Debug.Log($"共 {items.AllConfigCount} 条，{potion.Name} 的价格为 {potion.Price}。");
}
```

## 6. 编辑器脚本接口

这些接口位于 `HMExcelConfigEditor.ExcelHelper`，供 Unity Editor 脚本调用。

| 方法 | 用途 |
| --- | --- |
| `ExportSelectedExcelToCode(...)`、`ExportAllExcelToCode(...)` | 按选择或按整个目录生成 C#、Protobuf 和 JSON，支持进度回调。等待返回的任务，成功返回空字符串，失败返回原因。 |
| `GetExcelFiles(...)` | 按导出面板的过滤规则列出输入目录中的工作簿。 |
| `GetExcelData(path, ref configInfo)` | 读取指定工作簿的字段说明、类型和原始列值。 |
| `ExportExcelToJson(path)` | 把指定的一份工作簿转成 JSON 字符串，适用于标量字段。 |
| `ExportExcelToClass<T>(path)` | 用单表 JSON 映射成已有业务类型的 `List<T>`。示例工程菜单 **HMExcelConfig → 导出excel到类演示** 使用 `Excel/PhaseTaskConig.xlsx`。 |

两个单表转换接口仅处理传入的文件，遇到数组字段会报错。要合并分表或导出数组字段的 JSON，请使用面板或批量导出接口。

## 7. 用示例工程查看结果

克隆 [HMExcelConfig 示例仓库](https://github.com/hmok38/HMExcelConfig) 后，打开 `Assets/Scenes/SampleScene.unity` 并点击 Play。场景中的 `Assets/LoadSample.cs` 使用示例工程的 HMAddressable 加载 `TextAsset`。通过 Package Manager 安装的插件包含编辑器和运行时，工作簿与演示场景位于完整仓库中。

| 想演示的功能 | 操作与可观察结果 |
| --- | --- |
| 默认表、整数键和数组 | `DemoExcelConfig.xlsx` 定义标量及数组字段。Console 显示默认表中 ID 1 的名称、数值、布尔值和三种数组的内容。 |
| 切换变种 | 同一场景依次加载 `Demo1`、`Demo2`，打印各自的资源路径和记录数。仓库自带的两个版本数据相同。可修改其中一张的名称字段，重新导出后观察对应版本的查询结果。 |
| 无主表、文件名注释与文本键 | 输入目录内有 `物品编号_Sample_KeyConfig(01基础).xlsx` 和 `物品编号_Sample_KeyConfig（02补充）.xlsx`。任选一张导出，即可在 `ExcelJson/Sample_KeyConfig.json` 看到两条记录。Play 后，查询 `"01"` 得到“前导零”、单价 11，查询 `"1"` 得到“普通文本”、单价 12。 |
