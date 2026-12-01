using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace HMExcelConfigEditor
{
    /// <summary>先在目标目录暂存导出文件，全部写好后替换，替换失败时恢复原文件。</summary>
    internal sealed class ExcelExportFiles : IDisposable
    {
        /// <summary>记录一个目标文件、暂存文件以及替换时保存的原件。</summary>
        private sealed class Entry
        {
            internal string Target;
            internal string Temporary;
            internal string Backup;
            internal bool Applied;
        }

        private readonly List<Entry> _entries = new List<Entry>();
        private readonly HashSet<string> _targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        internal void Write(string path, Action<Stream> write)
        {
            var entry = Add(path);
            Directory.CreateDirectory(Path.GetDirectoryName(entry.Target));
            entry.Temporary = entry.Target + "." + Guid.NewGuid().ToString("N") + "~";
            using (var stream = new FileStream(entry.Temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                write(stream);
            }
        }

        internal void WriteText(string path, string text, Encoding encoding)
        {
            Write(path, stream =>
            {
                using (var writer = new StreamWriter(stream, encoding))
                {
                    writer.Write(text);
                }
            });
        }

        internal void RemoveAsset(string path)
        {
            if (!File.Exists(path))
            {
                return;
            }

            Add(path);
            if (File.Exists(path + ".meta"))
            {
                Add(path + ".meta");
            }
        }

        private Entry Add(string path)
        {
            var entry = new Entry { Target = Path.GetFullPath(path) };
            if (!_targets.Add(entry.Target))
            {
                throw new IOException($"多个导出结果使用了同一路径 {entry.Target}");
            }

            _entries.Add(entry);
            return entry;
        }

        internal void Commit()
        {
            // 备份留在同一文件系统。普通更新沿用原 .meta，只对实际撤销的资产清理对应 .meta。
            try
            {
                foreach (var entry in _entries)
                {
                    if (File.Exists(entry.Target))
                    {
                        entry.Backup = entry.Target + "." + Guid.NewGuid().ToString("N") + "~";
                        if (entry.Temporary == null)
                        {
                            File.Move(entry.Target, entry.Backup);
                        }
                        else
                        {
                            File.Replace(entry.Temporary, entry.Target, entry.Backup);
                        }
                    }
                    else if (entry.Temporary != null)
                    {
                        File.Move(entry.Temporary, entry.Target);
                    }

                    entry.Applied = true;
                }
            }
            catch (Exception writeError)
            {
                var errors = new List<Exception> { writeError };
                foreach (var entry in _entries.Where(item => item.Applied).Reverse())
                {
                    try
                    {
                        if (entry.Backup != null)
                        {
                            if (File.Exists(entry.Target))
                            {
                                File.Replace(entry.Backup, entry.Target, null);
                            }
                            else
                            {
                                File.Move(entry.Backup, entry.Target);
                            }
                        }
                        else if (entry.Temporary != null)
                        {
                            File.Delete(entry.Target);
                        }
                    }
                    catch (Exception restoreError)
                    {
                        errors.Add(new IOException($"恢复 {entry.Target} 失败，备份位于 {entry.Backup}", restoreError));
                    }
                }

                throw new AggregateException("导出文件替换失败。", errors);
            }

            foreach (var entry in _entries)
            {
                DeleteTemporary(entry.Backup);
            }
        }

        /// <summary>清除本次尚未替换到目标路径的暂存文件。</summary>
        public void Dispose()
        {
            foreach (var entry in _entries)
            {
                DeleteTemporary(entry.Temporary);
            }
        }

        private static void DeleteTemporary(string path)
        {
            if (path == null)
            {
                return;
            }

            try
            {
                File.Delete(path);
            }
            catch (IOException e)
            {
                Debug.LogWarning($"未能清理导出暂存文件 {path}：{e.Message}");
            }
            catch (UnauthorizedAccessException e)
            {
                Debug.LogWarning($"未能清理导出暂存文件 {path}：{e.Message}");
            }
        }
    }
}
