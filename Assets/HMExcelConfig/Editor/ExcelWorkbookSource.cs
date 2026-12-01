using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;

namespace HMExcelConfigEditor
{
    /// <summary>保存源工作簿的逻辑名称、第一张工作表和数据的实际位置。</summary>
    internal sealed class ExcelWorkbookSource
    {
        private static readonly Regex NamePattern = new Regex(
            @"\A(?<name>[^.()（）]+)(?:\((?<part>[^()（）]+)\)|（(?<part>[^()（）]+)）)?(?:\.(?<variant>[^.()（）]+))?\z");

        internal readonly string PathName;
        internal readonly string FileName;
        internal readonly string ClassName;
        internal readonly string Variant;
        internal readonly string Part;
        internal readonly string NameError;
        internal List<ExcelHelper.FieldInfo> Fields;
        internal string SheetName;
        internal string ContentHash;
        internal int DataStartRow;

        internal ExcelWorkbookSource(string path)
        {
            PathName = path;
            FileName = Path.GetFileName(path);
            var stem = Path.GetFileNameWithoutExtension(FileName);
            var match = NamePattern.Match(stem);
            // 保留可识别的表名。勾选同组其他文件时，也能报告这个损坏的分表名。
            var baseName = match.Success ? match.Groups["name"].Value : stem.Split('.', '(', ')', '（', '）')[0];
            var separator = baseName.IndexOf('_');
            ClassName = baseName.Substring(separator + 1);
            Part = match.Groups["part"].Value;
            Variant = match.Groups["variant"].Value;
            if (!match.Success || (separator >= 0 && string.IsNullOrWhiteSpace(baseName.Substring(0, separator)))
                || (Part.Length > 0 && string.IsNullOrWhiteSpace(Part)))
            {
                NameError = $"{FileName} 的文件名无效。请使用 注释_表名(分表名).变种名.xlsx，括号须成对，各段不能为空。";
            }
            else if (!IsIdentifier(ClassName) || !IsOutputName(ClassName))
            {
                NameError = $"{FileName} 的表名“{ClassName}”无法作为 C# 类名或输出文件名。";
            }
            else if (Variant.Length > 0 && !IsOutputName(Variant))
            {
                NameError = $"{FileName} 的变种名“{Variant}”无法作为输出目录名。";
            }
        }

        internal static bool IsIdentifier(string name)
        {
            return SyntaxFacts.IsValidIdentifier(name) && SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None
                && !name.StartsWith("@", StringComparison.Ordinal) && SyntaxFactory.ParseToken(name).ValueText == name;
        }

        internal static bool IsOutputName(string name)
        {
            return !string.IsNullOrWhiteSpace(name) && name == name.TrimEnd(' ', '.')
                && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && name.IndexOfAny("/\\:\"<>|?*".ToCharArray()) < 0
                && !Regex.IsMatch(name, @"\A(?:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|\z)", RegexOptions.IgnoreCase);
        }

        internal string RecordKey()
        {
            // 组名和变种用于检测成员移除。最后一段只存文件名摘要，避免在 JSON 中暴露注释和分表名。
            return $"v2/{ClassName}/{Variant}/{Digest(FileName)}";
        }

        internal static string Digest(string value)
        {
            using (var sha = SHA256.Create())
            {
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-", "");
            }
        }
    }
}
