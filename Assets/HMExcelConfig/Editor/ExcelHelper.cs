using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using OfficeOpenXml;
using UnityEngine;
using UnityEngine.Events;
using SymbolDisplay = Microsoft.CodeAnalysis.CSharp.SymbolDisplay;


namespace HMExcelConfigEditor
{
    /// <summary>读取配置工作簿并生成配置类、Protobuf 数据和 JSON 数据。</summary>
    public class ExcelHelper
    {
        /// <summary>导出记录在 JSON 输出目录中的文件名。</summary>
        public const string ExcelHashRecordFileName = "HMExcelConfigHashes.json";

        /// <summary>配置类模板，其中来源占位符填写逻辑表名。</summary>
        public static string DataClassTemplate = @"using System.Collections.Generic;
using ProtoBuf;
using HMExcelConfig;

/// <summary> 数据来源:[filepath] </summary>
[ProtoContract]
public class [classname]:IExcelConfig
{";

        /// <summary>带字段说明及 Protobuf 编号的属性模板。</summary>
        public static string DataFieldTemplate = @"
    /// <summary>[description]</summary>
    [ProtoMember([tag])]
    public [type] [name] { get; set; }";


        private static int _exportInProgress;

        /// <summary>导出配置目录直属的所有有效工作簿，返回空字符串表示成功。</summary>
        public static async Task<string> ExportAllExcelToCode(string excelDir, string codeFileDir,
            string categoryCodeTemplatePath, string protoDataDir, string jsonDataDir,
            UnityAction<float, string> progressCB = null)
        {
            if (!Directory.Exists(excelDir))
            {
                return "不存在目录:" + excelDir;
            }

            return await ExportSelectedExcelToCode(excelDir, GetExcelFiles(excelDir).Select(file => file.FullName),
                codeFileDir, categoryCodeTemplatePath, protoDataDir, jsonDataDir, progressCB);
        }

        /// <summary>勾选任一工作簿即导出整个逻辑表，各变种分别合并数据。成功返回空字符串。</summary>
        public static async Task<string> ExportSelectedExcelToCode(string excelDir,
            IEnumerable<string> selectedExcelFilePaths, string codeFileDir, string categoryCodeTemplatePath,
            string protoDataDir, string jsonDataDir, UnityAction<float, string> progressCB = null)
        {
            if (System.Threading.Interlocked.Exchange(ref _exportInProgress, 1) != 0)
            {
                return "已有 Excel 导出正在进行。";
            }

            try
            {
                if (!Directory.Exists(excelDir))
                {
                    return "不存在目录:" + excelDir;
                }

                // 以物理路径接收勾选，以逻辑表名补齐组内文件。排序只使用变种名和分表名。
                var paths = new HashSet<string>((selectedExcelFilePaths ?? Enumerable.Empty<string>())
                    .Where(path => !string.IsNullOrWhiteSpace(path)).Select(Path.GetFullPath),
                    StringComparer.OrdinalIgnoreCase);
                if (paths.Count == 0)
                {
                    return "没有选择需要导出的Excel文件";
                }

                var catalog = GetExcelFiles(excelDir).Select(file => new ExcelWorkbookSource(file.FullName)).ToArray();
                var selected = catalog.Where(file => paths.Contains(file.PathName)).ToArray();
                paths.ExceptWith(selected.Select(file => file.PathName));
                if (paths.Count > 0)
                {
                    return "选择的Excel文件不在配置目录中或文件类型不正确:" + paths.First();
                }

                var names = new HashSet<string>(selected.Select(file => file.ClassName), StringComparer.OrdinalIgnoreCase);
                var groups = catalog.Where(file => names.Contains(file.ClassName))
                    .OrderBy(file => file.Variant, StringComparer.Ordinal)
                    .ThenBy(file => file.Part, StringComparer.Ordinal)
                    .GroupBy(file => file.ClassName, StringComparer.OrdinalIgnoreCase).ToArray();
                var nameError = CheckOutputNames(catalog, names);
                if (nameError != null)
                {
                    return nameError;
                }

                if (!File.Exists(categoryCodeTemplatePath))
                {
                    return "不存在代码模版路径:" + categoryCodeTemplatePath;
                }

                var template = File.ReadAllText(categoryCodeTemplatePath);
                var records = LoadExcelHashRecord(jsonDataDir, out var error);
                if (!string.IsNullOrEmpty(error))
                {
                    // 摘要只是增量缓存。沿用原有恢复方式，成功导出后再重建记录。
                    Debug.LogWarning(error);
                }

                var oldRecordKeys = records.Keys.ToLookup(key => key.Split('/')[1], StringComparer.OrdinalIgnoreCase);
                var dataCode = new Dictionary<string, string>();
                var categoryCode = new Dictionary<string, string>();
                var completed = 0;
                var total = groups.Sum(group => group.Count());
                foreach (var group in groups)
                {
                    var baseline = group.First();
                    foreach (var file in group)
                    {
                        progressCB?.Invoke(0.9f * ++completed / total, $"正在读取 {file.FileName}");
                        ReadWorkbook(file, true);
                        if (file != baseline)
                        {
                            CheckSchema(baseline, file);
                        }
                        await Task.Delay(10);
                    }

                    var variants = group.Select(file => file.Variant).Where(name => name.Length > 0)
                        .Distinct(StringComparer.Ordinal);
                    ExportExcelToCode(baseline, variants, template, protoDataDir, out var code, out var category);
                    dataCode.Add(group.Key, code);
                    categoryCode.Add(group.Key, category);
                }

                // 校验和序列化均在替换旧文件前完成。成功记录和业务产物一同提交。
                progressCB?.Invoke(0.9f, "正在校验并生成数据");
                var assembly = CompileAndRunCode(dataCode.Values.ToArray(), out error);
                if (!string.IsNullOrEmpty(error))
                {
                    return $"动态生成代码发生错误: {error}";
                }

                using (var output = new ExcelExportFiles())
                {
                    foreach (var group in groups)
                    {
                        var name = group.Key;
                        output.WriteText(Path.Combine(codeFileDir, name + ".cs"), dataCode[name], new UTF8Encoding(false));
                        output.WriteText(Path.Combine(codeFileDir, name + "Category.cs"), categoryCode[name],
                            new UTF8Encoding(false));
                        StageGroup(group, assembly.GetType(name, true), protoDataDir, jsonDataDir,
                            oldRecordKeys[name], records, output);
                    }

                    var sorted = new SortedDictionary<string, string>(records, StringComparer.Ordinal);
                    output.WriteText(GetExcelHashRecordPath(jsonDataDir),
                        Newtonsoft.Json.JsonConvert.SerializeObject(sorted, Newtonsoft.Json.Formatting.Indented),
                        new UTF8Encoding(false));
                    output.Commit();
                }

                return "";
            }
            catch (Exception e)
            {
                return e is InvalidDataException ? e.Message : e.ToString();
            }
            finally
            {
                System.Threading.Interlocked.Exchange(ref _exportInProgress, 0);
            }
        }

        private static string CheckOutputNames(ExcelWorkbookSource[] catalog, HashSet<string> selectedNames)
        {
            var selectedFiles = catalog.Where(file => selectedNames.Contains(file.ClassName)).ToArray();
            var invalid = selectedFiles.FirstOrDefault(file => file.NameError != null);
            if (invalid != null)
            {
                return invalid.NameError;
            }

            // 即使另一个表未勾选，也不能覆盖它的 Category 或大小写冲突的输出。
            var owners = new Dictionary<string, ExcelWorkbookSource>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in catalog.Where(source => source.NameError == null)
                         .GroupBy(source => source.ClassName, StringComparer.Ordinal).Select(group => group.First()))
            {
                foreach (var typeName in new[] { file.ClassName, file.ClassName + "Category" })
                {
                    if (owners.TryGetValue(typeName, out var prior))
                    {
                        if (selectedNames.Contains(file.ClassName) || selectedNames.Contains(prior.ClassName))
                        {
                            return $"{prior.FileName} 与 {file.FileName} 的生成文件 {typeName}.cs 冲突。";
                        }
                    }
                    else
                    {
                        owners.Add(typeName, file);
                    }
                }
            }

            foreach (var table in selectedFiles.GroupBy(file => file.ClassName))
            {
                foreach (var version in table.GroupBy(file => file.Variant, StringComparer.OrdinalIgnoreCase))
                {
                    var first = version.First();
                    if (first.Variant.Length == 0 && string.Equals(table.Key + ".json", ExcelHashRecordFileName,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        return $"{first.FileName} 的默认 JSON 与导出记录 {ExcelHashRecordFileName} 同名。";
                    }

                    var differentCase = version.FirstOrDefault(file => file.Variant != first.Variant);
                    if (differentCase != null)
                    {
                        return $"{first.FileName} 与 {differentCase.FileName} 的变种目录仅大小写不同。";
                    }

                    var duplicate = version.GroupBy(file => file.Part, StringComparer.OrdinalIgnoreCase)
                        .FirstOrDefault(parts => parts.Count() > 1);
                    if (duplicate != null)
                    {
                        var kind = duplicate.Key.Length == 0 ? "主表" : $"分表（{duplicate.Key}）";
                        return $"{table.Key} 的同一版本重复声明{kind}：{string.Join("、", duplicate.Select(f => f.FileName))}";
                    }
                }
            }

            return null;
        }

        private static void CheckSchema(ExcelWorkbookSource baseline, ExcelWorkbookSource source)
        {
            for (var i = 0; i < Math.Max(baseline.Fields.Count, source.Fields.Count); i++)
            {
                var expected = i < baseline.Fields.Count ? baseline.Fields[i] : null;
                var actual = i < source.Fields.Count ? source.Fields[i] : null;
                if (expected?.name != actual?.name || expected?.typeStr != actual?.typeStr)
                {
                    throw new InvalidDataException($"{source.ClassName} 第 {i + 1} 个有效字段不同。" +
                        $"基准 {baseline.FileName} / {baseline.SheetName} 为 {DescribeField(expected)}，" +
                        $"{source.FileName} / {source.SheetName} 为 {DescribeField(actual)}。");
                }
            }
        }

        private static string DescribeField(FieldInfo field)
        {
            return field == null ? "缺少字段" : $"{field.name} ({field.typeStr})";
        }

        /// <summary>
        /// 获取配置目录下会参与导出的Excel文件。与原导出逻辑一致，只读取当前目录。
        /// </summary>
        public static FileInfo[] GetExcelFiles(string excelDir)
        {
            if (!Directory.Exists(excelDir)) return Array.Empty<FileInfo>();

            return new DirectoryInfo(excelDir).GetFiles()
                .Where(file => IsExcelConfigFile(file.Name))
                .OrderBy(file => file.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        /// <summary>取得当前 JSON 输出目录中的导出记录路径。</summary>
        public static string GetExcelHashRecordPath(string jsonDataDir)
        {
            return Path.Combine(jsonDataDir, ExcelHashRecordFileName);
        }

        /// <summary>取得配置目录直属工作簿的变更记录键，文件名只以摘要保存。</summary>
        public static string GetExcelHashRecordKey(string excelDir, string excelFilePath)
        {
            return new ExcelWorkbookSource(excelFilePath).RecordKey();
        }

        /// <summary>读取源文件并计算用于比较导出内容的 MD5。</summary>
        public static string CalculateExcelFileHash(string excelFilePath)
        {
            using (var stream = new FileStream(excelFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                return CalculateStreamHash(stream);
            }
        }

        private static string CalculateStreamHash(Stream stream)
        {
            using (var md5 = MD5.Create())
            {
                return BitConverter.ToString(md5.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
            }
        }

        /// <summary>读取本版成功导出记录。旧版文件名键在首次重新导出时失效。</summary>
        public static Dictionary<string, string> LoadExcelHashRecord(string jsonDataDir, out string error)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var recordPath = GetExcelHashRecordPath(jsonDataDir);
            if (!File.Exists(recordPath))
            {
                error = "";
                return result;
            }

            try
            {
                var json = File.ReadAllText(recordPath, Encoding.UTF8);
                var records = Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<string, string>>(json);
                if (records != null)
                {
                    foreach (var record in records)
                    {
                        if (record.Key.StartsWith("v2/", StringComparison.Ordinal) ||
                            record.Key.StartsWith("out2/", StringComparison.Ordinal))
                        {
                            result[record.Key] = record.Value;
                        }
                    }
                }

                error = "";
            }
            catch (Exception e)
            {
                error = $"读取Hash记录失败:{recordPath}\n{e.Message}";
            }

            return result;
        }

        private static bool IsExcelConfigFile(string fileName)
        {
            return fileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)
                   && !fileName.StartsWith("~$", StringComparison.Ordinal)
                   && !fileName.Contains("#");
        }

        private static void StageGroup(IGrouping<string, ExcelWorkbookSource> group, Type type,
            string protoDir, string jsonDir, IEnumerable<string> oldRecordKeys,
            Dictionary<string, string> records, ExcelExportFiles output)
        {
            // 记录 Protobuf 目录相对 JSON 记录的位置。整个工程搬家后仍能辨认上次导出的数据。
            var separator = Path.DirectorySeparatorChar;
            var jsonRoot = new Uri(Path.GetFullPath(jsonDir).TrimEnd(separator) + separator);
            var protoRoot = new Uri(Path.GetFullPath(protoDir).TrimEnd(separator) + separator);
            var destination = ExcelWorkbookSource.Digest(jsonRoot.MakeRelativeUri(protoRoot).ToString());
            var versions = group.GroupBy(file => file.Variant, StringComparer.Ordinal).ToArray();
            var current = new HashSet<string>(versions.Select(version => version.Key), StringComparer.OrdinalIgnoreCase);
            foreach (var key in oldRecordKeys)
            {
                var segments = key.Split('/');
                if (segments.Length == 3 && segments[0] == "out2" && !current.Contains(segments[2]) &&
                    (segments[2].Length == 0 || ExcelWorkbookSource.IsOutputName(segments[2])))
                {
                    // JSON 记录与 JSON 数据共用根目录。只清理能确认归属的上一版产物。
                    output.RemoveAsset(DataPath(jsonDir, group.Key, segments[2], ".json"));
                    if (records[key] == destination)
                    {
                        output.RemoveAsset(DataPath(protoDir, group.Key, segments[2], ".bytes"));
                    }
                }

                records.Remove(key);
            }

            foreach (var version in versions)
            {
                var rows = ReadVersionRows(type, version);
                output.Write(DataPath(protoDir, group.Key, version.Key, ".bytes"),
                    stream => ProtoBuf.Serializer.Serialize(stream, rows));
                output.WriteText(DataPath(jsonDir, group.Key, version.Key, ".json"),
                    Newtonsoft.Json.JsonConvert.SerializeObject(rows, Newtonsoft.Json.Formatting.Indented), Encoding.UTF8);
                records["out2/" + group.Key + "/" + version.Key] = destination;
                foreach (var file in version)
                {
                    records[file.RecordKey()] = file.ContentHash;
                }
            }
        }

        private static string DataPath(string directory, string className, string variant, string extension)
        {
            if (variant.Length > 0)
            {
                directory = Path.Combine(directory, "variant", variant);
            }

            return Path.Combine(directory, className + extension);
        }

        private static Array ReadVersionRows(Type type, IGrouping<string, ExcelWorkbookSource> version)
        {
            var fields = version.First().Fields;
            var properties = fields.Select(field => type.GetProperty(field.name, BindingFlags.Instance | BindingFlags.Public))
                .ToArray();
            for (var i = 0; i < fields.Count; i++)
            {
                if (properties[i] == null || !properties[i].CanWrite)
                {
                    throw new InvalidDataException($"{version.First().FileName} 的字段 {fields[i].name} 在生成类 {type.Name} 中没有可写属性。");
                }
            }

            var rows = new List<object>();
            var firstRows = new Dictionary<object, (ExcelWorkbookSource File, int Row)>();
            var duplicates = new Dictionary<object, List<string>>();
            foreach (var source in version)
            {
                // 数据行按工作簿原顺序处理。使用导出后的 Id 值记录第一次出现的实际行号。
                var ids = source.Fields[0].datas;
                for (var i = 0; i < ids.Length; i++)
                {
                    if (ids[i] == null || string.IsNullOrEmpty(ids[i].Replace(" ", "")))
                    {
                        continue;
                    }

                    var row = Activator.CreateInstance(type);
                    var rowNumber = source.DataStartRow + i;
                    for (var column = 0; column < fields.Count; column++)
                    {
                        var field = source.Fields[column];
                        var value = GetObjectByValue(field.typeStr, field.datas[i], out var error);
                        if (!string.IsNullOrEmpty(error))
                        {
                            throw new InvalidDataException($"{source.FileName} / {source.SheetName} 第 {rowNumber} 行，" +
                                $"字段 {field.name} ({field.typeStr})，原值“{field.datas[i]}”：{error}");
                        }

                        properties[column].SetValue(row, value);
                    }

                    var id = properties[0].GetValue(row);
                    if (firstRows.TryGetValue(id, out var first))
                    {
                        if (!duplicates.TryGetValue(id, out var locations))
                        {
                            locations = new List<string> { $"{first.File.FileName} / {first.File.SheetName} 第 {first.Row} 行" };
                            duplicates.Add(id, locations);
                        }

                        locations.Add($"{source.FileName} / {source.SheetName} 第 {rowNumber} 行");
                    }
                    else
                    {
                        firstRows.Add(id, (source, rowNumber));
                    }

                    rows.Add(row);
                }
            }

            if (duplicates.Count > 0)
            {
                var label = version.Key.Length == 0 ? "默认数据" : $"变种 {version.Key}";
                throw new InvalidDataException(string.Join("\n", duplicates.Select(pair =>
                    $"{type.Name} {label}中 {fields[0].typeStr} Id = {pair.Key} 重复：{string.Join("、", pair.Value)}")));
            }

            var array = Array.CreateInstance(type, rows.Count);
            rows.CopyTo((object[])array);
            return array;
        }

        private static object GetObjectByValue(string typeStr, string valueStr, out string error)
        {
            if (string.IsNullOrEmpty(typeStr))
            {
                error = "类型值不能为空";
                return null;
            }

            try
            {
                error = "";
                switch (typeStr)
                {
                    case "string": return valueStr;
                    case "int": return int.Parse(string.IsNullOrWhiteSpace(valueStr) ? "0" : valueStr);
                    case "uint": return uint.Parse(string.IsNullOrWhiteSpace(valueStr) ? "0" : valueStr);
                    case "bool": return bool.Parse(string.IsNullOrWhiteSpace(valueStr) ? "false" : valueStr);
                    case "long": return long.Parse(string.IsNullOrWhiteSpace(valueStr) ? "0" : valueStr);
                    case "float": return float.Parse(string.IsNullOrWhiteSpace(valueStr) ? "0" : valueStr);
                    case "double": return double.Parse(string.IsNullOrWhiteSpace(valueStr) ? "0" : valueStr);
                    case "int[]":
                    case "uint[]":
                    case "bool[]":
                    case "long[]":
                    case "float[]":
                    case "double[]":
                    case "string[]":
                    {
                        string baseType = typeStr.Replace("[", "").Replace("]", "");
                        var strs = valueStr.Split(',');
                        if (typeStr.Equals("string[]"))
                        {
                            if (valueStr.Length > 0 && (!valueStr.StartsWith("\"") || !valueStr.EndsWith("\"")))
                            {
                                error =
                                    ($"字符串数组中的值必须前后有冒号,值: {(string.IsNullOrWhiteSpace(valueStr) ? "空白符" : valueStr)}");
                                return null;
                            }

                            var regex = new Regex("\",");
                            strs = regex.Split(valueStr);

                            for (int i = 0; i < strs.Length; i++)
                            {
                                //如果前后是"就移除前后的"
                                if (strs[i].StartsWith("\""))
                                {
                                    var old = strs[i];
                                    strs[i] = old.Substring(1, old.Length - 1);

                                    //最后一个的话,要把结尾的"去掉
                                    if (i == strs.Length - 1 && strs[i].EndsWith("\""))
                                    {
                                        old = strs[i];
                                        strs[i] = old.Substring(0, old.Length - 1);
                                    }
                                }
                            }
                        }

                        Type type = GetBaseType(baseType, out string typeResult);
                        if (type == null)
                        {
                            error = $"类型{typeStr}的基础类型错误:" + typeResult;
                            return null;
                        }

                        if (string.IsNullOrWhiteSpace(valueStr))
                        {
                            return Array.CreateInstance(type, 0);
                        }

                        var array = Array.CreateInstance(type, strs.Length);
                        for (int i = 0; i < array.Length; i++)
                        {
                            var obj = GetObjectByValue(baseType, strs[i], out string thisError);
                            if (!string.IsNullOrEmpty(thisError))
                            {
                                error = $"类型 {typeStr} 的值 ({valueStr}) 转数据错误:" + thisError;
                                return null;
                            }

                            array.SetValue(obj, i);
                        }

                        return array;
                    }
                }

                error = $"不支持此类型{typeStr}";
                return null;
            }
            catch (Exception e)
            {
                Debug.LogError($"类型 {typeStr} 的值 ({valueStr}) 转数据错误 {e.ToString()}");
                error = $"类型 {typeStr} 的值 ({valueStr}) 转数据错误 {e.ToString()}";
                return null;
            }
        }

        private static Type GetBaseType(string typeStr, out string result)
        {
            result = "";
            switch (typeStr)
            {
                case "string": return typeof(string);
                case "int": return typeof(int);
                case "uint": return typeof(uint);
                case "bool": return typeof(bool);
                case "long": return typeof(long);
                case "float": return typeof(float);
                case "double": return typeof(double);
            }

            result = $"数组基础类型不支持此种类型:{typeStr}";
            return null;
        }


        // private static Assembly GetAssembly(string[] code, out string error)
        // {
        //     SyntaxTree syntaxTree = CSharpSyntaxTree.ParseText(code);
        //     //var codeProvider = new CSharpCodeProvider();
        //
        //     var icc = codeProvider.CreateCompiler();
        //
        //     System.CodeDom.Compiler.CompilerParameters parameters = new CompilerParameters();
        //     parameters.GenerateExecutable = false;
        //     parameters.GenerateInMemory = true;
        //
        //     var assems = AppDomain.CurrentDomain.GetAssemblies();
        //     for (int i = 0; i < assems.Length; i++)
        //     {
        //         if (assems[i].IsDynamic || string.IsNullOrEmpty(assems[i].Location)) continue;
        //         parameters.ReferencedAssemblies.Add(assems[i].Location);
        //     }
        //
        //
        //     CompilerResults results = icc.CompileAssemblyFromSourceBatch(parameters, code);
        //     error = "";
        //     if (results.CompiledAssembly == null)
        //     {
        //         error = results.Errors.HasErrors ? results.Errors[0].ErrorText : "未知错误";
        //     }
        //
        //     return results.CompiledAssembly;
        // }


        static Assembly CompileAndRunCode(string[] codes, out string error)
        {
            SyntaxTree[] trees = new SyntaxTree[codes.Length];
            for (int i = 0; i < codes.Length; i++)
            {
                trees[i] = CSharpSyntaxTree.ParseText(codes[i]);
            }

            var compilation =
                CSharpCompilation.Create("DynamicAssembly").AddReferences(AppDomain.CurrentDomain.GetAssemblies()
                        .Where(x => !x.IsDynamic && !string.IsNullOrWhiteSpace(x.Location))
                        .Select(x => MetadataReference.CreateFromFile(x.Location)))
                    .WithOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
                    .AddSyntaxTrees(trees);


            EmitResult result = null;
            byte[] dllBytes;

            using (var ms = new System.IO.MemoryStream())
            {
                result = compilation.Emit(ms);
                dllBytes = ms.ToArray();
            }

            if (!result.Success)
            {
                var failures = result.Diagnostics.Where(diagnostic =>
                    diagnostic.IsWarningAsError || diagnostic.Severity == DiagnosticSeverity.Error);
                error = "动态编译错误: ";
                foreach (var diagnostic in failures)
                {
                    error += $"{diagnostic.Id}: {diagnostic.GetMessage()}";
                }

                return null;
            }
            else
            {
                error = "";
                return Assembly.Load(dllBytes);
            }
        }


        /// <summary>读取单个工作簿，按原有接口将字段放入默认表或指定变种。</summary>
        public static string GetExcelData(string excelFilePath, ref ConfigInfo configInfo)
        {
            try
            {
                var file = new ExcelWorkbookSource(excelFilePath);
                if (!IsExcelConfigFile(file.FileName))
                {
                    return "文件类型不正确:" + excelFilePath;
                }

                if (file.NameError != null)
                {
                    return file.NameError;
                }

                ReadWorkbook(file);
                configInfo.className = file.ClassName;
                if (file.Variant.Length == 0)
                {
                    configInfo.classFieldInfos = file.Fields;
                }
                else
                {
                    if (configInfo.variantDataMap == null)
                    {
                        configInfo.variantDataMap = new Dictionary<string, List<FieldInfo>>();
                    }

                    configInfo.variantDataMap.Add(file.Variant, file.Fields);
                }

                return "";
            }
            catch (Exception e)
            {
                return $"{excelFilePath}：{e.Message}";
            }
        }

        private static void ReadWorkbook(ExcelWorkbookSource file, bool forCodeExport = false)
        {
            try
            {
                // 哈希与表格解析共用本次读取的字节，导出期间重新保存工作簿会在下次刷新时显示为变更。
                using (var snapshot = new MemoryStream())
                {
                    using (var input = new FileStream(file.PathName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    {
                        input.CopyTo(snapshot);
                    }

                    snapshot.Position = 0;
                    if (forCodeExport)
                    {
                        file.ContentHash = CalculateStreamHash(snapshot);
                        snapshot.Position = 0;
                    }
                    ExcelPackage.LicenseContext = LicenseContext.NonCommercial;
                    using (var package = new ExcelPackage(snapshot))
                    {
                        var sheet = package.Workbook.Worksheets.FirstOrDefault();
                        if (sheet == null || sheet.Dimension == null)
                        {
                            throw new InvalidDataException(sheet == null ? "没有工作表。" : $"工作表 {sheet.Name} 为空。");
                        }

                        file.SheetName = sheet.Name;
                        file.Fields = ReadFields(file, sheet, forCodeExport);
                    }
                }
            }
            catch (Exception e)
            {
                throw new InvalidDataException($"{file.FileName}：{e.Message}", e);
            }
        }

        private static List<FieldInfo> ReadFields(ExcelWorkbookSource file, ExcelWorksheet sheet, bool forCodeExport)
        {
            var start = sheet.Dimension.Start;
            var end = sheet.Dimension.End;
            var idRow = -1;
            var idColumn = -1;
            var possibleId = "";
            // 沿用从左到右定位 Id、从上到下读行的规则。记录 Excel 行号用于报告原位置。
            for (var col = start.Column; col <= end.Column && idRow < 0; col++)
            {
                for (var row = start.Row; row <= end.Row; row++)
                {
                    if (!string.Equals(sheet.Cells[row, col].Value?.ToString(), "Id", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var idType = row < end.Row ? sheet.Cells[row + 1, col].Value?.ToString() : null;
                    if (string.Equals(idType, "int", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(idType, "string", StringComparison.OrdinalIgnoreCase))
                    {
                        idRow = row;
                        idColumn = col;
                        break;
                    }

                    possibleId = $"，{sheet.Cells[row, col].Address} 下方的类型为“{idType}”";
                }
            }

            if (idRow < 0)
            {
                throw new InvalidDataException($"{sheet.Name} 缺少类型为 int 或 string 的 Id 表头{possibleId}。");
            }

            var fields = new List<FieldInfo>();
            var names = new HashSet<string>(StringComparer.Ordinal);
            var descriptionRow = idRow - 1;
            file.DataStartRow = idRow + 2;
            for (var col = idColumn; col <= end.Column; col++)
            {
                var cell = sheet.Cells[idRow, col];
                if (cell.Value == null ||
                    sheet.Cells[Math.Max(descriptionRow - 1, start.Row), col].Value?.ToString().StartsWith("#") == true ||
                    sheet.Cells[Math.Max(descriptionRow, start.Row), col].Value?.ToString().StartsWith("#") == true ||
                    sheet.Cells[Math.Max(descriptionRow - 10, start.Row), col].Value?.ToString().StartsWith("#") == true)
                {
                    continue;
                }

                var field = new FieldInfo
                {
                    name = cell.Value.ToString(),
                    typeStr = sheet.Cells[idRow + 1, col].Value?.ToString(),
                    dec = descriptionRow >= start.Row ? sheet.Cells[descriptionRow, col].Value?.ToString().Replace("\n", "") : null,
                    datas = new string[end.Row + 1 - file.DataStartRow]
                };
                if (string.IsNullOrEmpty(field.typeStr))
                {
                    throw new InvalidDataException($"{sheet.Name} / {sheet.Cells[idRow + 1, col].Address} 的字段 {field.name} 未设定类型。");
                }

                // 单表转 JSON 允许使用非 C# 属性名。只有生成配置代码时才检查属性和序列化契约。
                if (forCodeExport)
                {
                    if (!ExcelWorkbookSource.IsIdentifier(field.name) || !names.Add(field.name))
                    {
                        throw new InvalidDataException($"{sheet.Name} / {cell.Address} 的字段名“{field.name}”无效或重复。");
                    }

                    var typeName = field.typeStr.EndsWith("[]", StringComparison.Ordinal)
                        ? field.typeStr.Substring(0, field.typeStr.Length - 2) : field.typeStr;
                    if (GetBaseType(typeName, out _) == null)
                    {
                        throw new InvalidDataException($"{sheet.Name} / {sheet.Cells[idRow + 1, col].Address} " +
                            $"的字段 {field.name} 不支持类型“{field.typeStr}”。");
                    }
                }

                for (var row = file.DataStartRow; row <= end.Row; row++)
                {
                    if (sheet.Cells[row, Math.Max(idColumn - 1, 1)].Value?.ToString().StartsWith("#") == true)
                    {
                        continue;
                    }

                    field.datas[row - file.DataStartRow] = sheet.Cells[row, col].Value?.ToString() ?? "";
                }

                fields.Add(field);
            }

            if (fields.Count == 0 || (forCodeExport && (fields[0].name != "Id" ||
                (fields[0].typeStr != "int" && fields[0].typeStr != "string"))))
            {
                throw new InvalidDataException($"{sheet.Name} / {sheet.Cells[idRow, idColumn].Address} 的首个有效字段须为 Id（int 或 string）。");
            }

            return fields;
        }

        private static void ExportExcelToCode(ExcelWorkbookSource baseline, IEnumerable<string> variants,
            string categoryCodeTemplate, string protoDataDir, out string code, out string categoryCode)
        {
            // 来源仅写逻辑表名。协议编号由基准表的有效字段顺序决定。
            var className = baseline.ClassName;
            var builder = new StringBuilder(DataClassTemplate.Replace("[classname]", className).Replace("[filepath]", className));
            for (var i = 0; i < baseline.Fields.Count; i++)
            {
                var field = baseline.Fields[i];
                var description = Regex.Replace(field.dec ?? "", @"[\r\n\u0085\u2028\u2029]", "");
                builder.Append(DataFieldTemplate.Replace("[tag]", (i + 1).ToString()).Replace("[type]", field.typeStr)
                    .Replace("[name]", field.name).Replace("[description]", System.Security.SecurityElement.Escape(description)));
            }

            code = builder.Append("\n}").ToString();
            var variantNames = variants.ToArray();
            var haveVariant = variantNames.Length > 0;
            var dataUrl = haveVariant ? protoDataDir + "/variant/[variantName]/" + className + ".bytes"
                : protoDataDir + "/" + className + ".bytes";
            var variantLiterals = variantNames.Select(name => SymbolDisplay.FormatLiteral(name, true));
            categoryCode = categoryCodeTemplate.Replace("[classname]", className)
                .Replace("[idtype]", baseline.Fields[0].typeStr)
                .Replace("[dataUrl]", SymbolDisplay.FormatLiteral(dataUrl, false))
                .Replace("[haveVariant]", haveVariant ? "true" : "false")
                .Replace("[VariantNames]", string.Join(",", variantLiterals));
        }

        private static bool ConvertType(string type, string value, out string result)
        {
            switch (type)
            {
                case "string":

                    result = $"\"{value}\"";
                    break;
                case "bool":
                    result = $"{value.ToLower()}";
                    break;
                case "int":
                case "uint":
                case "int32":
                case "int64":
                case "long":
                case "float":
                case "double":
                {
                    value = value.Replace("{", "").Replace("}", "");
                    if (value == "")
                    {
                        result = "0";
                        return true;
                    }

                    result = value;
                    break;
                }

                case "uint[]":
                case "int[]":
                case "int32[]":
                case "long[]":
                case "string[]":
                case "float[]":
                case "double[]":
                {
                    value = value.Replace("{", "").Replace("}", "");
                    if (!value.StartsWith("[")) value = $"[{value}";
                    if (!value.StartsWith("]")) value = $"{value}]";
                    result = value;
                    break;
                }

                // case "int[][]":
                //     return $"[{value}]";

                // case "AttrConfig":
                //     string[] ss = value.Split(':');
                //     return "{\"_t\":\"AttrConfig\"," + "\"Ks\":" + ss[0] + ",\"Vs\":" + ss[1] + "}";
                default:
                    result = $"不支持此类型: {type}";
                    return false;
            }

            return true;
        }

        /// <summary>保存一个有效字段的名称、类型、说明和各行的原始值。</summary>
        public class FieldInfo
        {
            /// <summary>表头中声明的字段名。</summary>
            public string name;
            /// <summary>表头中声明的字段类型。</summary>
            public string typeStr;
            /// <summary>字段说明行中的文字。</summary>
            public string dec;
            /// <summary>从数据起始行开始的单元格值，注释行保留空位。</summary>
            public string[] datas;
        }

        /// <summary>供单工作簿读取接口返回配置类名称及默认表、变种表字段。</summary>
        public class ConfigInfo
        {
            /// <summary>从工作簿文件名解析出的逻辑表名。</summary>
            public string className;
            /// <summary>默认工作簿的字段。</summary>
            public List<FieldInfo> classFieldInfos;

            /// <summary>
            /// 表格数据,key为变种名 即excel文件名中如 Language.chinese.xls,Language为类名,chinese为变种名
            /// 如果此配置表没有变种,则数量为0
            /// </summary>
            public Dictionary<string, List<FieldInfo>> variantDataMap;

            /// <summary>调用方保存的配置类代码。</summary>
            public string dataCode;

            /// <summary>调用方保存的配置类类型。</summary>
            public Type dataClassType;

            /// <summary>调用方保存的 Category 类代码。</summary>
            public string categoryCode;
        }

        /// <summary>
        /// 导出excel表到json,一定是数组
        /// </summary>
        /// <param name="excelPath"></param>
        /// <returns></returns>
        public static string ExportExcelToJson(string excelPath)
        {
            if (!File.Exists(excelPath))
            {
                Debug.LogError("不存在Excel文件:" + excelPath);
                return null;
            }

            UnityEditor.EditorUtility.DisplayProgressBar("正在读取excel", "正在读取Excel文件:" + excelPath, 0.1f);
            var source = new ExcelWorkbookSource(excelPath);
            try
            {
                if (!IsExcelConfigFile(source.FileName))
                {
                    throw new InvalidDataException("文件类型不正确:" + excelPath);
                }

                // 此 API 仅读取指定工作簿，不因分表或变种名隐式加载其他文件。
                ReadWorkbook(source);
            }
            catch (Exception e)
            {
                UnityEditor.EditorUtility.ClearProgressBar();
                Debug.LogError(e.Message);
                return null;
            }

            int dataCount = source.Fields[0].datas.Length;
            UnityEditor.EditorUtility.DisplayProgressBar("正在读取excel", "转换数据", 0.5f);
            List<Dictionary<string, object>> datas = new List<Dictionary<string, object>>();
            for (int i = 0; i < dataCount; i++)
            {
                Dictionary<string, object> map = new Dictionary<string, object>();
                for (int fieldIndex = 0; fieldIndex < source.Fields.Count; fieldIndex++)
                {
                    var sFieldInfo = source.Fields[fieldIndex];
                    if (sFieldInfo.typeStr.Contains('[') || sFieldInfo.typeStr.Contains(']'))
                    {
                        Debug.LogError($"不支持数组类型导出到Json 字段名:{sFieldInfo.name} 类型:{sFieldInfo.typeStr}");
                        UnityEditor.EditorUtility.ClearProgressBar();
                        return null;
                    }

                    var obj = GetObjectByValue(sFieldInfo.typeStr, sFieldInfo.datas[i], out string error);
                    map.Add(sFieldInfo.name, obj);
                }

                datas.Add(map);
            }

            UnityEditor.EditorUtility.DisplayProgressBar("正在读取excel", "正在转换json", 0.6f);
            try
            {
                var a = Newtonsoft.Json.JsonConvert.SerializeObject(datas);
                UnityEditor.EditorUtility.ClearProgressBar();
                return a;
            }
            catch (Exception e)
            {
                Debug.LogError($"导出Json失败,错误信息:{e.ToString()}");
                UnityEditor.EditorUtility.ClearProgressBar();
                return "";
            }
        }

        /// <summary>
        /// 导出excel数据到类,一定是传入类的List
        /// </summary>
        /// <param name="excelPath"></param>
        /// <typeparam name="T"></typeparam>
        /// <returns></returns>
        public static List<T> ExportExcelToClass<T>(string excelPath) where T : class
        {
            var json = ExportExcelToJson(excelPath);
            if (string.IsNullOrEmpty(json)) return null;
            try
            {
                var list = Newtonsoft.Json.JsonConvert.DeserializeObject<List<T>>(json);
                Debug.Log($"list : {(list != null ? ("数据量 " + list.Count.ToString()) : "为空")}");
                return list;
            }
            catch (Exception e)
            {
                Debug.LogError($"导出Excel数据到类失败,错误信息:{e.ToString()}");
                return null;
            }
        }
    }
}
