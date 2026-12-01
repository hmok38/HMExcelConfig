# HMExcelConfig

<!-- MyAICoding-project:begin -->
处理本项目 Unity 任务前，必须完整读取并遵循 [MyAiCoding 项目协作规则](docs/MyAiCodingProject.md)；当前聊天已完整读取且文件未变时无需重复加载。
<!-- MyAICoding-project:end -->

## 工程入口

- 仓库根目录也是 Unity 工程根目录。[ProjectVersion.txt](ProjectSettings/ProjectVersion.txt) 记录的编辑器版本为 `2020.3.47f1`。
- Unity 菜单 `HMExcelConfig/OpenConfig` 通过 [HMExcelConfigEditor.OpenConfig](Assets/HMExcelConfig/Editor/HMExcelConfigEditor.cs) 打开导出窗口。窗口调用 [ExcelHelper.ExportSelectedExcelToCode](Assets/HMExcelConfig/Editor/ExcelHelper.cs) 导出选中的表。
- [导出设置](Assets/HMExcelConfigSetting/HMExcelConfigSetting.asset) 指定从 `Excel/` 读取工作簿，将配置类写入 `Assets/ConfigCode/`，将 Protobuf 数据写入 `Assets/Bundles/Config/`。可再生的 C# 文件位于 `Assets/ConfigCode/` 直属层级。
- 运行时示例 [LoadSample.InitConfig](Assets/LoadSample.cs) 调用 `HMAddressableManager.LoadAsync<TextAsset>` 加载配置数据，再将字节传给对应配置的 `Init` 方法。
