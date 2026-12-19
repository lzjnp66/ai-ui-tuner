using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace AiUiTuner
{
    internal enum BridgeFramework
    {
        Unknown,
        Wpf,
        WinForms,
        WinUi3,
        PyQtPySide,
        Tkinter
    }

    internal sealed class BridgeCandidate
    {
        public string FullPath;
        public string RelativePath;
        public BridgeFramework Framework;
        public int InsertLineNumber; // 1-based line number shown in preview
        public int AnchorLineIndex;  // 0-based line index in split lines
        public bool InsertBefore;    // true for Python fence blocks, false for C# lines
        public string Indent;
        public string TargetVar;
        public string AnchorPreview;
        public string SnippetPreview;

        public override string ToString()
        {
            return string.Format("{0}  (第 {1} 行: {2})", RelativePath, InsertLineNumber, AnchorPreview);
        }
    }

    internal sealed class BridgeInspectionResult
    {
        public string ProjectDir;
        public BridgeFramework Framework;
        public string FrameworkLabel;
        public bool IsMounted;
        public bool HasLegacyCsproj;
        public string CsprojToPatchRelPath;
        public string BridgeTargetRelPath;
        public string BridgeSourcePath;
        public string ManifestPath;
        public string Message;
        public List<BridgeCandidate> Candidates = new List<BridgeCandidate>();
        public List<string> Residue = new List<string>();
    }

    internal sealed class BridgeOperationResult
    {
        public bool Ok;
        public string Summary;
        public List<string> Details = new List<string>();
    }

    internal sealed class MountedProjectRecord
    {
        public string ProjectDir { get; set; }
        public string Framework { get; set; }
        public string MountedAt { get; set; }
    }

    internal sealed class BridgeManifest
    {
        public int Version { get; set; }
        public string Framework { get; set; }
        public string MountedAt { get; set; }
        public List<string> CopiedFiles { get; set; }
        public List<string> PatchedFiles { get; set; }
    }

    internal static class BridgeInjector
    {
        public const string ManifestFileName = ".ai-ui-tuner-bridge.json";
        public const string CsTempMarker = "// [AI-UI-TUNER-TEMP]";
        public const string CsprojTempMarker = "<!-- [AI-UI-TUNER-TEMP] -->";
        public const string PyFenceStart = "# >>> AI-UI-TUNER-TEMP-START";
        public const string PyFenceEnd = "# <<< AI-UI-TUNER-TEMP-END";
        private const string BridgeSignature = "ai-ui-tuner-live/1";

        private static readonly HashSet<string> SkipDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".git", ".vs", ".idea", "bin", "obj", "node_modules", ".venv", "venv",
            "__pycache__", "release", "dist", "build", "webview2-data", "packages"
        };

        private static readonly Regex PyShowRegex = new Regex(@"^([ \t]*)([A-Za-z_][A-Za-z0-9_\.]*)\.show\(\s*\)\s*(?:#.*)?$");
        private static readonly Regex PyMainLoopRegex = new Regex(@"^([ \t]*)([A-Za-z_][A-Za-z0-9_\.]*)\.mainloop\(\s*\)\s*(?:#.*)?$");

        private sealed class TextDoc
        {
            public bool HasBom;
            public string NewLine;
            public bool EndsWithNewLine;
            public List<string> Lines;
        }

        public static string GetFrameworkLabel(BridgeFramework fw)
        {
            switch (fw)
            {
                case BridgeFramework.Wpf: return "WPF (C#)";
                case BridgeFramework.WinForms: return "WinForms (C#)";
                case BridgeFramework.WinUi3: return "WinUI 3 (C# / .NET 6/8)";
                case BridgeFramework.PyQtPySide: return "PyQt / PySide (Python)";
                case BridgeFramework.Tkinter: return "Tkinter (Python)";
                default: return "未识别";
            }
        }

        public static string GetBridgeRelativeAsset(BridgeFramework fw)
        {
            switch (fw)
            {
                case BridgeFramework.Wpf: return Path.Combine("wpf", "AiUiTunerWpfBridge.cs");
                case BridgeFramework.WinForms: return Path.Combine("winforms", "AiUiTunerWinFormsBridge.cs");
                case BridgeFramework.WinUi3: return Path.Combine("winui3", "AiUiTunerWinUi3Bridge.cs");
                case BridgeFramework.PyQtPySide:
                case BridgeFramework.Tkinter:
                    return Path.Combine("python", "ai_ui_tuner_bridge.py");
                default: return "";
            }
        }

        public static string GetBridgeFileName(BridgeFramework fw)
        {
            switch (fw)
            {
                case BridgeFramework.Wpf: return "AiUiTunerWpfBridge.cs";
                case BridgeFramework.WinForms: return "AiUiTunerWinFormsBridge.cs";
                case BridgeFramework.WinUi3: return "AiUiTunerWinUi3Bridge.cs";
                case BridgeFramework.PyQtPySide:
                case BridgeFramework.Tkinter:
                    return "ai_ui_tuner_bridge.py";
                default: return "";
            }
        }

        public static string ResolveBridgeSourcePath(BridgeFramework fw)
        {
            string rel = GetBridgeRelativeAsset(fw);
            if (string.IsNullOrEmpty(rel)) return "";
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string[] candidates = new string[]
            {
                Path.Combine(baseDir, "bridges", rel),
                Path.GetFullPath(Path.Combine(baseDir, "..", "..", "bridges", rel))
            };
            for (int i = 0; i < candidates.Length; i++)
            {
                if (File.Exists(candidates[i])) return candidates[i];
            }
            return "";
        }

        private static string GetRegistryPath()
        {
            string udf = MainWindow.ResolveUserDataFolder();
            return Path.Combine(udf, "mounted-projects.json");
        }

        public static List<MountedProjectRecord> LoadMountedProjects()
        {
            try
            {
                string path = GetRegistryPath();
                if (!File.Exists(path)) return new List<MountedProjectRecord>();
                string json = File.ReadAllText(path, Encoding.UTF8);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                List<MountedProjectRecord> list = ser.Deserialize<List<MountedProjectRecord>>(json);
                return list ?? new List<MountedProjectRecord>();
            }
            catch
            {
                return new List<MountedProjectRecord>();
            }
        }

        private static void SaveMountedProjects(List<MountedProjectRecord> list)
        {
            try
            {
                string path = GetRegistryPath();
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                File.WriteAllText(path, ser.Serialize(list), Encoding.UTF8);
            }
            catch
            {
            }
        }

        private static void RegisterMountedProject(string projectDir, BridgeFramework fw)
        {
            string norm = Path.GetFullPath(projectDir);
            List<MountedProjectRecord> list = LoadMountedProjects();
            list.RemoveAll(delegate(MountedProjectRecord r)
            {
                return string.Equals(r.ProjectDir, norm, StringComparison.OrdinalIgnoreCase);
            });
            list.Insert(0, new MountedProjectRecord
            {
                ProjectDir = norm,
                Framework = GetFrameworkLabel(fw),
                MountedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
            });
            SaveMountedProjects(list);
        }

        private static void UnregisterMountedProject(string projectDir)
        {
            string norm = Path.GetFullPath(projectDir);
            List<MountedProjectRecord> list = LoadMountedProjects();
            int removed = list.RemoveAll(delegate(MountedProjectRecord r)
            {
                return string.Equals(r.ProjectDir, norm, StringComparison.OrdinalIgnoreCase);
            });
            if (removed > 0) SaveMountedProjects(list);
        }

        public static BridgeInspectionResult InspectProject(string projectDir)
        {
            BridgeInspectionResult res = new BridgeInspectionResult();
            res.Framework = BridgeFramework.Unknown;
            res.FrameworkLabel = GetFrameworkLabel(BridgeFramework.Unknown);

            if (string.IsNullOrWhiteSpace(projectDir) || !Directory.Exists(projectDir))
            {
                res.Message = "目录不存在，请选择有效的项目根目录。";
                return res;
            }

            string root = Path.GetFullPath(projectDir);
            res.ProjectDir = root;
            res.ManifestPath = Path.Combine(root, ManifestFileName);
            res.Residue = ScanResidue(root);
            res.IsMounted = File.Exists(res.ManifestPath) || res.Residue.Count > 0;

            List<string> csprojFiles = new List<string>();
            List<string> csFiles = new List<string>();
            List<string> pyFiles = new List<string>();
            CollectProjectFiles(root, root, 0, csprojFiles, csFiles, pyFiles);

            // 1) Detect framework via .csproj first
            string legacyCsproj = null;
            for (int i = 0; i < csprojFiles.Count; i++)
            {
                string content = ReadHeadText(csprojFiles[i], 32768);
                if (res.Framework == BridgeFramework.Unknown)
                {
                    if (ContainsIgnoreCase(content, "UseWinUI") || ContainsIgnoreCase(content, "Microsoft.WindowsAppSDK"))
                    {
                        res.Framework = BridgeFramework.WinUi3;
                    }
                    else if (ContainsIgnoreCase(content, "UseWPF") || ContainsIgnoreCase(content, "PresentationFramework"))
                    {
                        res.Framework = BridgeFramework.Wpf;
                    }
                    else if (ContainsIgnoreCase(content, "UseWindowsForms") || ContainsIgnoreCase(content, "System.Windows.Forms"))
                    {
                        res.Framework = BridgeFramework.WinForms;
                    }
                }
                if (legacyCsproj == null && IsLegacyNonSdkCsproj(content))
                {
                    legacyCsproj = csprojFiles[i];
                }
            }

            // 2) Fallback: scan .cs files
            if (res.Framework == BridgeFramework.Unknown)
            {
                for (int i = 0; i < csFiles.Count; i++)
                {
                    if (ShouldSkipCsCandidate(csFiles[i])) continue;
                    string content = ReadHeadText(csFiles[i], 32768);
                    if (Regex.IsMatch(content, @"\bclass\s+\w+\s*:\s*(?:Microsoft\.UI\.Xaml\.)?Window\b") &&
                        content.Contains("Microsoft.UI.Xaml"))
                    {
                        res.Framework = BridgeFramework.WinUi3;
                        break;
                    }
                    if (Regex.IsMatch(content, @"\bclass\s+\w+\s*:\s*(?:System\.Windows\.)?Window\b"))
                    {
                        res.Framework = BridgeFramework.Wpf;
                        break;
                    }
                    if (Regex.IsMatch(content, @"\bclass\s+\w+\s*:\s*(?:System\.Windows\.Forms\.)?Form\b"))
                    {
                        res.Framework = BridgeFramework.WinForms;
                        break;
                    }
                }
            }

            // 3) Fallback: scan .py files
            if (res.Framework == BridgeFramework.Unknown)
            {
                for (int i = 0; i < pyFiles.Count; i++)
                {
                    if (ShouldSkipPyCandidate(pyFiles[i])) continue;
                    string content = ReadHeadText(pyFiles[i], 32768);
                    if (content.Contains("PyQt5") || content.Contains("PyQt6") ||
                        content.Contains("PySide2") || content.Contains("PySide6"))
                    {
                        res.Framework = BridgeFramework.PyQtPySide;
                        break;
                    }
                    if (content.Contains("tkinter") || content.Contains("import tk"))
                    {
                        res.Framework = BridgeFramework.Tkinter;
                        break;
                    }
                }
            }

            res.FrameworkLabel = GetFrameworkLabel(res.Framework);
            res.BridgeSourcePath = ResolveBridgeSourcePath(res.Framework);

            if (res.Framework == BridgeFramework.Wpf ||
                res.Framework == BridgeFramework.WinForms ||
                res.Framework == BridgeFramework.WinUi3)
            {
                for (int i = 0; i < csFiles.Count; i++)
                {
                    if (ShouldSkipCsCandidate(csFiles[i])) continue;
                    BridgeCandidate cand = FindCsCandidate(root, csFiles[i], res.Framework);
                    if (cand != null) res.Candidates.Add(cand);
                }

                bool hasSrcDir = Directory.Exists(Path.Combine(root, "src"));
                string bridgeFile = GetBridgeFileName(res.Framework);
                if (hasSrcDir)
                {
                    res.BridgeTargetRelPath = Path.Combine("src", bridgeFile);
                }
                else if (res.Candidates.Count > 0)
                {
                    string entryDir = Path.GetDirectoryName(res.Candidates[0].RelativePath);
                    res.BridgeTargetRelPath = string.IsNullOrEmpty(entryDir) ? bridgeFile : Path.Combine(entryDir, bridgeFile);
                }
                else
                {
                    res.BridgeTargetRelPath = bridgeFile;
                }

                if (!string.IsNullOrEmpty(legacyCsproj))
                {
                    res.HasLegacyCsproj = true;
                    res.CsprojToPatchRelPath = MakeRelativePath(root, legacyCsproj);
                }
            }
            else if (res.Framework == BridgeFramework.PyQtPySide || res.Framework == BridgeFramework.Tkinter)
            {
                for (int i = 0; i < pyFiles.Count; i++)
                {
                    if (ShouldSkipPyCandidate(pyFiles[i])) continue;
                    BridgeCandidate cand = FindPyCandidate(root, pyFiles[i], res.Framework);
                    if (cand != null) res.Candidates.Add(cand);
                }
                if (res.Candidates.Count > 0)
                {
                    string entryDir = Path.GetDirectoryName(res.Candidates[0].RelativePath);
                    res.BridgeTargetRelPath = string.IsNullOrEmpty(entryDir)
                        ? "ai_ui_tuner_bridge.py"
                        : Path.Combine(entryDir, "ai_ui_tuner_bridge.py");
                }
                else
                {
                    res.BridgeTargetRelPath = "ai_ui_tuner_bridge.py";
                }
            }

            if (res.IsMounted)
            {
                res.Message = string.Format("检测到临时挂载或残留 {0} 处（可一键无残留卸载）。", res.Residue.Count);
            }
            else if (res.Framework == BridgeFramework.Unknown)
            {
                res.Message = "未识别到支持的原生桌面框架（WPF / WinForms / WinUI 3 / PyQt / PySide / Tkinter）。";
            }
            else if (res.Candidates.Count == 0)
            {
                res.Message = "已识别为 " + res.FrameworkLabel + "，但未自动匹配到可注入的窗口入口行。";
            }
            else
            {
                res.Message = string.Format("识别成功：{0}，发现 {1} 个候选入口窗口。", res.FrameworkLabel, res.Candidates.Count);
            }

            return res;
        }

        public static BridgeOperationResult Mount(BridgeInspectionResult inspection, BridgeCandidate candidate)
        {
            BridgeOperationResult result = new BridgeOperationResult();
            if (inspection == null || string.IsNullOrEmpty(inspection.ProjectDir) || !Directory.Exists(inspection.ProjectDir))
            {
                result.Summary = "项目目录无效。";
                return result;
            }
            if (inspection.Framework == BridgeFramework.Unknown || candidate == null)
            {
                result.Summary = "请先识别项目并选择一个入口窗口候选文件。";
                return result;
            }
            if (File.Exists(inspection.ManifestPath))
            {
                result.Summary = "该项目已存在临时挂载记录（.ai-ui-tuner-bridge.json），请先执行「一键无残留卸载」。";
                return result;
            }
            if (string.IsNullOrEmpty(inspection.BridgeSourcePath) || !File.Exists(inspection.BridgeSourcePath))
            {
                result.Summary = "找不到内置 Bridge 源文件：" + GetBridgeRelativeAsset(inspection.Framework);
                return result;
            }

            TextDoc targetDoc = ReadTextDoc(candidate.FullPath);
            for (int i = 0; i < targetDoc.Lines.Count; i++)
            {
                if (targetDoc.Lines[i].Contains("[AI-UI-TUNER-TEMP]") || targetDoc.Lines[i].Contains(PyFenceStart))
                {
                    result.Summary = "目标文件已包含 AI UI Tuner 临时标记，请先执行卸载清理：" + candidate.RelativePath;
                    return result;
                }
            }

            string root = inspection.ProjectDir;
            string bridgeRel = ComputeBridgeTargetRelPath(inspection, candidate);
            string bridgeDest = Path.Combine(root, bridgeRel);

            if (File.Exists(bridgeDest))
            {
                string existing = ReadHeadText(bridgeDest, 4096);
                if (!existing.Contains(BridgeSignature))
                {
                    result.Summary = "目标路径已存在同名非本工具文件，已拒绝覆盖：" + bridgeRel;
                    return result;
                }
            }

            List<string> copiedFiles = new List<string>();
            List<string> patchedFiles = new List<string>();

            // 1) Copy single-file bridge
            string destDir = Path.GetDirectoryName(bridgeDest);
            if (!string.IsNullOrEmpty(destDir)) Directory.CreateDirectory(destDir);
            File.Copy(inspection.BridgeSourcePath, bridgeDest, true);
            copiedFiles.Add(bridgeRel);
            result.Details.Add("已复制 Bridge -> " + bridgeRel);

            // 2) Patch entry source file
            if (candidate.Framework == BridgeFramework.PyQtPySide || candidate.Framework == BridgeFramework.Tkinter)
            {
                string indent = candidate.Indent ?? "";
                string varName = string.IsNullOrEmpty(candidate.TargetVar) ? "window" : candidate.TargetVar;
                List<string> block = new List<string>
                {
                    indent + PyFenceStart,
                    indent + "from ai_ui_tuner_bridge import attach as _ai_tuner_attach",
                    indent + "_ai_tuner_handle = _ai_tuner_attach(" + varName + ")",
                    indent + PyFenceEnd
                };
                int idx = Math.Max(0, Math.Min(targetDoc.Lines.Count, candidate.AnchorLineIndex));
                targetDoc.Lines.InsertRange(idx, block);
                WriteTextDoc(candidate.FullPath, targetDoc);
                patchedFiles.Add(candidate.RelativePath);
                result.Details.Add("已注入围栏代码 -> " + candidate.RelativePath + " (第 " + (idx + 1) + " 行前)");
            }
            else
            {
                string callLine = BuildCsAttachLine(candidate.Framework, candidate.Indent);
                int idx = Math.Max(0, Math.Min(targetDoc.Lines.Count, candidate.AnchorLineIndex + 1));
                targetDoc.Lines.Insert(idx, callLine);
                WriteTextDoc(candidate.FullPath, targetDoc);
                patchedFiles.Add(candidate.RelativePath);
                result.Details.Add("已注入挂载语句 -> " + candidate.RelativePath + " (第 " + (idx + 1) + " 行)");
            }

            // 3) Patch legacy non-SDK .csproj if needed
            if (inspection.HasLegacyCsproj && !string.IsNullOrEmpty(inspection.CsprojToPatchRelPath))
            {
                string csprojFull = Path.Combine(root, inspection.CsprojToPatchRelPath);
                if (File.Exists(csprojFull))
                {
                    string csprojDir = Path.GetDirectoryName(csprojFull);
                    string relFromProj = MakeRelativePath(csprojDir, bridgeDest).Replace('/', '\\');
                    if (PatchLegacyCsproj(csprojFull, relFromProj))
                    {
                        patchedFiles.Add(inspection.CsprojToPatchRelPath);
                        result.Details.Add("已登记旧式 .csproj -> " + inspection.CsprojToPatchRelPath + " (" + relFromProj + ")");
                    }
                }
            }

            // 4) Write manifest & registry
            BridgeManifest manifest = new BridgeManifest
            {
                Version = 1,
                Framework = GetFrameworkLabel(inspection.Framework),
                MountedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                CopiedFiles = copiedFiles,
                PatchedFiles = patchedFiles
            };
            JavaScriptSerializer ser = new JavaScriptSerializer();
            File.WriteAllText(inspection.ManifestPath, ser.Serialize(manifest), Encoding.UTF8);
            RegisterMountedProject(root, inspection.Framework);

            result.Ok = true;
            result.Summary = "临时挂载完成！请编译/重启目标软件后，点「⚡ 去连接实时热调」。";
            return result;
        }

        public static BridgeOperationResult Unmount(string projectDir)
        {
            BridgeOperationResult result = new BridgeOperationResult();
            if (string.IsNullOrWhiteSpace(projectDir) || !Directory.Exists(projectDir))
            {
                result.Summary = "项目目录不存在。";
                return result;
            }

            string root = Path.GetFullPath(projectDir);
            string manifestPath = Path.Combine(root, ManifestFileName);
            HashSet<string> candidatePatched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> candidateCopied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (File.Exists(manifestPath))
            {
                try
                {
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    BridgeManifest m = ser.Deserialize<BridgeManifest>(File.ReadAllText(manifestPath, Encoding.UTF8));
                    if (m != null)
                    {
                        if (m.PatchedFiles != null)
                        {
                            for (int i = 0; i < m.PatchedFiles.Count; i++)
                            {
                                candidatePatched.Add(Path.GetFullPath(Path.Combine(root, m.PatchedFiles[i])));
                            }
                        }
                        if (m.CopiedFiles != null)
                        {
                            for (int i = 0; i < m.CopiedFiles.Count; i++)
                            {
                                candidateCopied.Add(Path.GetFullPath(Path.Combine(root, m.CopiedFiles[i])));
                            }
                        }
                    }
                }
                catch
                {
                }
            }

            // Also scan entire tree so even if manifest was manually deleted, residue is still cleanly stripped
            List<string> allFiles = new List<string>();
            CollectScannableFiles(root, root, 0, allFiles);
            for (int i = 0; i < allFiles.Count; i++)
            {
                string f = allFiles[i];
                if (IsBridgeFileName(f))
                {
                    string head = ReadHeadText(f, 4096);
                    if (head.Contains(BridgeSignature)) candidateCopied.Add(f);
                }
                else
                {
                    candidatePatched.Add(f);
                }
            }

            int strippedCount = 0;
            foreach (string file in candidatePatched)
            {
                if (!File.Exists(file)) continue;
                int removedLines = StripTempMarkersFromFile(file);
                if (removedLines > 0)
                {
                    strippedCount++;
                    result.Details.Add(string.Format("已移除 {0} 行临时标记 -> {1}", removedLines, MakeRelativePath(root, file)));
                }
            }

            int deletedFiles = 0;
            foreach (string file in candidateCopied)
            {
                if (!File.Exists(file)) continue;
                string head = ReadHeadText(file, 4096);
                if (head.Contains(BridgeSignature))
                {
                    File.Delete(file);
                    deletedFiles++;
                    result.Details.Add("已删除临时 Bridge -> " + MakeRelativePath(root, file));
                }
            }

            if (File.Exists(manifestPath))
            {
                File.Delete(manifestPath);
                result.Details.Add("已删除挂载清单 -> " + ManifestFileName);
            }

            UnregisterMountedProject(root);

            List<string> left = ScanResidue(root);
            if (left.Count == 0)
            {
                result.Ok = true;
                result.Summary = string.Format("零残留卸载完成！（清理源码 {0} 个，删除临时文件 {1} 个，残留 0 处）", strippedCount, deletedFiles);
            }
            else
            {
                result.Ok = false;
                result.Summary = string.Format("卸载后仍有 {0} 处残留，请检查。", left.Count);
                for (int i = 0; i < left.Count; i++) result.Details.Add("残留: " + left[i]);
            }
            return result;
        }

        public static List<string> ScanResidue(string projectDir)
        {
            List<string> found = new List<string>();
            if (string.IsNullOrWhiteSpace(projectDir) || !Directory.Exists(projectDir)) return found;

            string root = Path.GetFullPath(projectDir);
            string manifestPath = Path.Combine(root, ManifestFileName);
            if (File.Exists(manifestPath)) found.Add(ManifestFileName);

            List<string> allFiles = new List<string>();
            CollectScannableFiles(root, root, 0, allFiles);
            for (int i = 0; i < allFiles.Count; i++)
            {
                string f = allFiles[i];
                string rel = MakeRelativePath(root, f);
                if (rel.IndexOf("bridges\\", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    rel.IndexOf("bridges/", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    continue;
                }
                if (IsBridgeFileName(f))
                {
                    string head = ReadHeadText(f, 4096);
                    if (head.Contains(BridgeSignature)) found.Add(rel + " (临时 Bridge 文件)");
                    continue;
                }
                string text = ReadAllSafe(f);
                if (text.Contains("[AI-UI-TUNER-TEMP]") || text.Contains(PyFenceStart) || text.Contains(PyFenceEnd))
                {
                    found.Add(rel + " (含临时标记)");
                }
            }
            return found;
        }

        public static string BuildMountPreview(BridgeInspectionResult inspection, BridgeCandidate candidate)
        {
            if (inspection == null) return "";
            if (inspection.Framework == BridgeFramework.Unknown)
            {
                return inspection.Message ?? "未识别项目框架。";
            }
            if (candidate == null)
            {
                return "框架: " + inspection.FrameworkLabel + "\r\n" + (inspection.Message ?? "");
            }

            string bridgeRel = ComputeBridgeTargetRelPath(inspection, candidate);
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("【框架】 " + inspection.FrameworkLabel);
            sb.AppendLine("【1. 复制临时 Bridge】 " + bridgeRel);
            sb.AppendLine("【2. 外科手术插入位置】 " + candidate.RelativePath + " · 第 " + candidate.InsertLineNumber + " 行" + (candidate.InsertBefore ? "之前" : "之后"));
            if (inspection.HasLegacyCsproj && !string.IsNullOrEmpty(inspection.CsprojToPatchRelPath))
            {
                sb.AppendLine("【3. 旧式 .csproj 登记】 " + inspection.CsprojToPatchRelPath + " (卸载时精确移除标记行)");
            }
            sb.AppendLine();
            sb.AppendLine("插入内容预览：");
            sb.AppendLine(candidate.SnippetPreview);
            sb.AppendLine();
            sb.AppendLine("卸载时仅删除带 [AI-UI-TUNER-TEMP] 标记的行/围栏块和本工具 Bridge 文件，绝不覆盖你在调参期间写回的正式代码。");
            return sb.ToString();
        }

        private static string ComputeBridgeTargetRelPath(BridgeInspectionResult inspection, BridgeCandidate candidate)
        {
            if (candidate.Framework == BridgeFramework.PyQtPySide || candidate.Framework == BridgeFramework.Tkinter)
            {
                string dir = Path.GetDirectoryName(candidate.RelativePath);
                return string.IsNullOrEmpty(dir) ? "ai_ui_tuner_bridge.py" : Path.Combine(dir, "ai_ui_tuner_bridge.py");
            }
            return inspection.BridgeTargetRelPath;
        }

        private static string BuildCsAttachLine(BridgeFramework fw, string indent)
        {
            string ind = indent ?? "            ";
            string cls = fw == BridgeFramework.WinForms
                ? "AiUiTunerWinFormsBridge"
                : (fw == BridgeFramework.WinUi3 ? "AiUiTunerWinUi3Bridge" : "AiUiTunerWpfBridge");
            return ind + "AiUiTunerBridge." + cls + ".Attach(this); " + CsTempMarker;
        }

        private static BridgeCandidate FindCsCandidate(string root, string fullPath, BridgeFramework fw)
        {
            TextDoc doc = ReadTextDoc(fullPath);
            if (doc.Lines.Count == 0) return null;

            string whole = string.Join("\n", doc.Lines.ToArray());
            bool looksWindow = Regex.IsMatch(whole, @"\bclass\s+\w+\s*:\s*(?:System\.Windows\.|System\.Windows\.Forms\.|Microsoft\.UI\.Xaml\.)?(?:Window|Form)\b");
            if (!looksWindow) return null;

            int bestIdx = -1;
            int bestRank = 99;
            for (int i = 0; i < doc.Lines.Count; i++)
            {
                string line = doc.Lines[i];
                string trim = line.Trim();
                if (trim.StartsWith("//")) continue;
                if (trim.Contains("InitializeComponent();"))
                {
                    bestIdx = i;
                    bestRank = 1;
                    break;
                }
                if (bestRank > 2 && Regex.IsMatch(trim, @"^Content\s*=.*;\s*(?://.*)?$"))
                {
                    bestIdx = i;
                    bestRank = 2;
                }
                else if (bestRank > 3 && Regex.IsMatch(trim, @"^(?:Title|Text)\s*=.*;\s*(?://.*)?$"))
                {
                    bestIdx = i;
                    bestRank = 3;
                }
            }
            if (bestIdx < 0) return null;

            string indent = ExtractIndent(doc.Lines[bestIdx]);
            string snippet = BuildCsAttachLine(fw, indent);
            return new BridgeCandidate
            {
                FullPath = fullPath,
                RelativePath = MakeRelativePath(root, fullPath),
                Framework = fw,
                AnchorLineIndex = bestIdx,
                InsertLineNumber = bestIdx + 1,
                InsertBefore = false,
                Indent = indent,
                AnchorPreview = doc.Lines[bestIdx].Trim(),
                SnippetPreview = snippet
            };
        }

        private static BridgeCandidate FindPyCandidate(string root, string fullPath, BridgeFramework fw)
        {
            TextDoc doc = ReadTextDoc(fullPath);
            if (doc.Lines.Count == 0) return null;

            Regex re = fw == BridgeFramework.Tkinter ? PyMainLoopRegex : PyShowRegex;
            for (int i = 0; i < doc.Lines.Count; i++)
            {
                Match m = re.Match(doc.Lines[i]);
                if (!m.Success) continue;
                string indent = m.Groups[1].Value;
                string varName = m.Groups[2].Value;
                string snippet =
                    indent + PyFenceStart + "\r\n" +
                    indent + "from ai_ui_tuner_bridge import attach as _ai_tuner_attach\r\n" +
                    indent + "_ai_tuner_handle = _ai_tuner_attach(" + varName + ")\r\n" +
                    indent + PyFenceEnd;
                return new BridgeCandidate
                {
                    FullPath = fullPath,
                    RelativePath = MakeRelativePath(root, fullPath),
                    Framework = fw,
                    AnchorLineIndex = i,
                    InsertLineNumber = i + 1,
                    InsertBefore = true,
                    Indent = indent,
                    TargetVar = varName,
                    AnchorPreview = doc.Lines[i].Trim(),
                    SnippetPreview = snippet
                };
            }
            return null;
        }

        private static bool IsLegacyNonSdkCsproj(string content)
        {
            if (string.IsNullOrEmpty(content)) return false;
            if (!content.Contains("<Compile Include=")) return false;
            return !Regex.IsMatch(content, @"<Project\b[^>]*\bSdk\s*=", RegexOptions.IgnoreCase);
        }

        private static bool PatchLegacyCsproj(string csprojPath, string includeRelPath)
        {
            TextDoc doc = ReadTextDoc(csprojPath);
            bool inCompileGroup = false;
            int insertIdx = -1;
            string indent = "    ";

            for (int i = 0; i < doc.Lines.Count; i++)
            {
                string line = doc.Lines[i];
                if (line.IndexOf("<Compile Include=", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    inCompileGroup = true;
                    indent = ExtractIndent(line);
                    if (line.IndexOf(includeRelPath, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return false;
                    }
                }
                else if (inCompileGroup && line.IndexOf("</ItemGroup>", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    insertIdx = i;
                    break;
                }
            }
            if (insertIdx < 0) return false;

            string newLine = indent + "<Compile Include=\"" + includeRelPath + "\" /> " + CsprojTempMarker;
            doc.Lines.Insert(insertIdx, newLine);
            WriteTextDoc(csprojPath, doc);
            return true;
        }

        private static int StripTempMarkersFromFile(string path)
        {
            TextDoc doc = ReadTextDoc(path);
            if (doc.Lines.Count == 0) return 0;

            List<string> kept = new List<string>(doc.Lines.Count);
            bool inPyFence = false;
            int removed = 0;

            for (int i = 0; i < doc.Lines.Count; i++)
            {
                string line = doc.Lines[i];
                if (line.Contains(PyFenceStart))
                {
                    inPyFence = true;
                    removed++;
                    continue;
                }
                if (inPyFence)
                {
                    removed++;
                    if (line.Contains(PyFenceEnd)) inPyFence = false;
                    continue;
                }
                if (line.Contains("[AI-UI-TUNER-TEMP]"))
                {
                    removed++;
                    continue;
                }
                kept.Add(line);
            }

            if (removed > 0)
            {
                doc.Lines = kept;
                WriteTextDoc(path, doc);
            }
            return removed;
        }

        private static void CollectProjectFiles(string root, string dir, int depth, List<string> csprojFiles, List<string> csFiles, List<string> pyFiles)
        {
            if (depth > 3) return;
            string[] files = null;
            try { files = Directory.GetFiles(dir); } catch { return; }
            for (int i = 0; i < files.Length; i++)
            {
                string ext = Path.GetExtension(files[i]).ToLowerInvariant();
                if (ext == ".csproj") csprojFiles.Add(files[i]);
                else if (ext == ".cs") csFiles.Add(files[i]);
                else if (ext == ".py") pyFiles.Add(files[i]);
            }

            string[] subDirs = null;
            try { subDirs = Directory.GetDirectories(dir); } catch { return; }
            for (int i = 0; i < subDirs.Length; i++)
            {
                string name = Path.GetFileName(subDirs[i]);
                if (SkipDirs.Contains(name)) continue;
                CollectProjectFiles(root, subDirs[i], depth + 1, csprojFiles, csFiles, pyFiles);
            }
        }

        private static void CollectScannableFiles(string root, string dir, int depth, List<string> output)
        {
            if (depth > 4) return;
            string[] files = null;
            try { files = Directory.GetFiles(dir); } catch { return; }
            for (int i = 0; i < files.Length; i++)
            {
                string ext = Path.GetExtension(files[i]).ToLowerInvariant();
                if (ext == ".cs" || ext == ".py" || ext == ".csproj")
                {
                    output.Add(files[i]);
                }
            }

            string[] subDirs = null;
            try { subDirs = Directory.GetDirectories(dir); } catch { return; }
            for (int i = 0; i < subDirs.Length; i++)
            {
                string name = Path.GetFileName(subDirs[i]);
                if (SkipDirs.Contains(name)) continue;
                CollectScannableFiles(root, subDirs[i], depth + 1, output);
            }
        }

        private static bool IsBridgeFileName(string path)
        {
            string name = Path.GetFileName(path);
            return string.Equals(name, "AiUiTunerWpfBridge.cs", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "AiUiTunerWinFormsBridge.cs", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "AiUiTunerWinUi3Bridge.cs", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "ai_ui_tuner_bridge.py", StringComparison.OrdinalIgnoreCase);
        }

        private static bool ShouldSkipCsCandidate(string path)
        {
            string name = Path.GetFileName(path);
            return name.StartsWith("AiUiTuner", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith(".g.i.cs", StringComparison.OrdinalIgnoreCase);
        }

        private static bool ShouldSkipPyCandidate(string path)
        {
            string name = Path.GetFileName(path);
            return string.Equals(name, "ai_ui_tuner_bridge.py", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("test_", StringComparison.OrdinalIgnoreCase);
        }

        private static string ExtractIndent(string line)
        {
            int i = 0;
            while (i < line.Length && (line[i] == ' ' || line[i] == '\t')) i++;
            return line.Substring(0, i);
        }

        private static bool ContainsIgnoreCase(string hay, string needle)
        {
            if (string.IsNullOrEmpty(hay) || string.IsNullOrEmpty(needle)) return false;
            return hay.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string MakeRelativePath(string rootDir, string fullPath)
        {
            string r = Path.GetFullPath(rootDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string f = Path.GetFullPath(fullPath);
            if (f.StartsWith(r + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                return f.Substring(r.Length + 1);
            }
            return f;
        }

        private static string ReadHeadText(string path, int maxBytes)
        {
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    int len = (int)Math.Min(maxBytes, fs.Length);
                    byte[] buf = new byte[len];
                    int read = fs.Read(buf, 0, len);
                    int start = (read >= 3 && buf[0] == 0xEF && buf[1] == 0xBB && buf[2] == 0xBF) ? 3 : 0;
                    return Encoding.UTF8.GetString(buf, start, read - start);
                }
            }
            catch
            {
                return "";
            }
        }

        private static string ReadAllSafe(string path)
        {
            try
            {
                byte[] raw = File.ReadAllBytes(path);
                int start = (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF) ? 3 : 0;
                return Encoding.UTF8.GetString(raw, start, raw.Length - start);
            }
            catch
            {
                return "";
            }
        }

        private static TextDoc ReadTextDoc(string path)
        {
            byte[] raw = File.ReadAllBytes(path);
            bool hasBom = raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF;
            int start = hasBom ? 3 : 0;
            string text = Encoding.UTF8.GetString(raw, start, raw.Length - start);
            string nl = text.Contains("\r\n") ? "\r\n" : "\n";
            bool endsNl = text.EndsWith("\n");

            List<string> lines = new List<string>();
            if (text.Length > 0)
            {
                string norm = text.Replace("\r\n", "\n");
                string[] parts = norm.Split('\n');
                int count = (endsNl && parts.Length > 0 && parts[parts.Length - 1].Length == 0)
                    ? parts.Length - 1
                    : parts.Length;
                for (int i = 0; i < count; i++) lines.Add(parts[i]);
            }

            return new TextDoc
            {
                HasBom = hasBom,
                NewLine = nl,
                EndsWithNewLine = endsNl,
                Lines = lines
            };
        }

        private static void WriteTextDoc(string path, TextDoc doc)
        {
            string body = string.Join(doc.NewLine, doc.Lines.ToArray());
            if (doc.EndsWithNewLine && doc.Lines.Count > 0) body += doc.NewLine;
            UTF8Encoding enc = new UTF8Encoding(doc.HasBom);
            File.WriteAllText(path, body, enc);
        }
    }
}
