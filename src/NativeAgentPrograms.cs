using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace CollaborationChatPreview
{
    internal enum LaunchVerification { Verified, Unverified, Invalid }

    internal sealed class LaunchCheck
    {
        public readonly LaunchVerification Verification;
        public readonly string Detail;

        public LaunchCheck(LaunchVerification verification, string detail)
        {
            Verification = verification;
            Detail = detail;
        }
    }

    internal static class NativeAgentPrograms
    {
        private static readonly string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        private static readonly string system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        private static readonly string powershell = Path.Combine(system, "WindowsPowerShell", "v1.0", "powershell.exe");
        private static readonly object codexSync = new object();
        private static CodexInstallation cachedCodex;
        private static long codexLastAttemptUtcTicks;
        private static int codexPreloading;

        private sealed class CodexInstallation
        {
            public string AppId;
            public string File;
            public string InstallLocation;
        }

        public static void PreloadCodexAsync()
        {
            if (Interlocked.CompareExchange(ref codexPreloading, 1, 0) != 0) return;
            Task.Run(delegate
            {
                try { GetCodex(); }
                finally { Interlocked.Exchange(ref codexPreloading, 0); }
            });
        }

        private static CodexInstallation GetCodex()
        {
            lock (codexSync)
            {
                if (cachedCodex != null) return cachedCodex;
                long nowTicks = DateTime.UtcNow.Ticks;
                if (codexLastAttemptUtcTicks != 0 && (nowTicks - codexLastAttemptUtcTicks) < TimeSpan.FromSeconds(15).Ticks)
                    return null;
                codexLastAttemptUtcTicks = nowTicks;
            }
            CodexInstallation found = FindCodexFast() ?? FindCodex();
            if (found != null)
            {
                lock (codexSync) cachedCodex = found;
            }
            return found;
        }

        private static CodexInstallation FindCodexFast()
        {
            try
            {
                string packagesRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps");
                string bestDir = null;
                // 1. Registry AppModel lookup (fast and works even if WindowsApps folder listing is restricted)
                try
                {
                    using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages"))
                    {
                        if (key != null)
                        {
                            string[] names = key.GetSubKeyNames()
                                .Where(n => n.StartsWith("OpenAI.Codex_", StringComparison.OrdinalIgnoreCase))
                                .OrderByDescending(n => n, StringComparer.OrdinalIgnoreCase)
                                .ToArray();
                            foreach (string sub in names)
                            {
                                using (var pkg = key.OpenSubKey(sub))
                                {
                                    string rootFolder = pkg == null ? null : pkg.GetValue("PackageRootFolder") as string;
                                    if (!string.IsNullOrWhiteSpace(rootFolder) && Directory.Exists(rootFolder))
                                    {
                                        bestDir = rootFolder;
                                        string family = pkg.GetValue("PackageFamilyName") as string;
                                        if (string.IsNullOrWhiteSpace(family))
                                        {
                                            int firstSep = sub.IndexOf('_');
                                            int lastSep = sub.LastIndexOf('_');
                                            if (firstSep > 0 && lastSep > firstSep)
                                                family = sub.Substring(0, firstSep) + sub.Substring(lastSep);
                                        }
                                        string exe = ResolveCodexExeInPackage(bestDir);
                                        if (!string.IsNullOrEmpty(exe))
                                            return new CodexInstallation
                                            {
                                                AppId = string.IsNullOrWhiteSpace(family) ? null : family + "!App",
                                                File = exe,
                                                InstallLocation = bestDir
                                            };
                                    }
                                }
                            }
                        }
                    }
                }
                catch { }

                // 2. Direct WindowsApps directory scan fallback
                if (bestDir == null && Directory.Exists(packagesRoot))
                {
                    foreach (string dir in Directory.EnumerateDirectories(packagesRoot, "OpenAI.Codex_*").OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase))
                    {
                        string exe = ResolveCodexExeInPackage(dir);
                        if (!string.IsNullOrEmpty(exe))
                            return new CodexInstallation { AppId = null, File = exe, InstallLocation = dir };
                    }
                }
            }
            catch { }
            return null;
        }

        private static string ResolveCodexExeInPackage(string installDir)
        {
            if (string.IsNullOrWhiteSpace(installDir)) return null;
            try
            {
                string manifest = Path.Combine(installDir, "AppxManifest.xml");
                if (File.Exists(manifest))
                {
                    string xml = File.ReadAllText(manifest, Encoding.UTF8);
                    // Prefer the primary <Application Id="App" Executable="..."> (e.g. app/ChatGPT.exe)
                    // instead of helper stubs like app/Codex.exe which have no embedded app icon.
                    Match appTag = Regex.Match(xml, @"<Application\b[^>]*\bId\s*=\s*""App""[^>]*>", RegexOptions.IgnoreCase);
                    if (appTag.Success)
                    {
                        Match exeMatch = Regex.Match(appTag.Value, @"\bExecutable\s*=\s*""([^""]+\.exe)""", RegexOptions.IgnoreCase);
                        if (exeMatch.Success)
                        {
                            string full = Path.Combine(installDir, exeMatch.Groups[1].Value.Replace('/', '\\'));
                            if (File.Exists(full)) return full;
                        }
                    }
                    Match anyApp = Regex.Match(xml, @"<Application\b[^>]*\bExecutable\s*=\s*""([^""]+\.exe)""", RegexOptions.IgnoreCase);
                    if (anyApp.Success)
                    {
                        string full = Path.Combine(installDir, anyApp.Groups[1].Value.Replace('/', '\\'));
                        if (File.Exists(full)) return full;
                    }
                }
            }
            catch { }
            string[] candidates = {
                Path.Combine(installDir, "app", "ChatGPT.exe"),
                Path.Combine(installDir, "ChatGPT.exe"),
                Path.Combine(installDir, "app", "Codex.exe"),
                Path.Combine(installDir, "Codex.exe")
            };
            foreach (string c in candidates)
                if (File.Exists(c)) return c;
            return null;
        }

        public static string IconAssetPath(AgentKind agent)
        {
            if (agent != AgentKind.Codex) return null;
            CodexInstallation info = GetCodex();
            string root = info == null ? null : (info.InstallLocation ?? (string.IsNullOrEmpty(info.File) ? null : Path.GetDirectoryName(info.File)));
            if (string.IsNullOrWhiteSpace(root)) return null;
            try
            {
                string[] icoCandidates = {
                    Path.Combine(root, "app", "resources", "icon-chatgpt.ico"),
                    Path.Combine(root, "app", "resources", "chatgpt-app-dark.ico"),
                    Path.Combine(root, "resources", "icon-chatgpt.ico")
                };
                foreach (string ico in icoCandidates)
                    if (File.Exists(ico)) return ico;

                string assetsDir = Path.Combine(root, "assets");
                if (!Directory.Exists(assetsDir))
                {
                    string parent = Path.GetDirectoryName(root);
                    if (!string.IsNullOrEmpty(parent)) assetsDir = Path.Combine(parent, "assets");
                }
                if (Directory.Exists(assetsDir))
                {
                    string[] patterns = { "*Square44x44Logo*targetsize-64*unplated.png", "*Square44x44Logo*targetsize-48*unplated.png", "*Square44x44Logo*scale-200*.png", "*Square44x44Logo*.png", "*StoreLogo*.png", "icon.png" };
                    foreach (string pat in patterns)
                    {
                        string hit = Directory.EnumerateFiles(assetsDir, pat).FirstOrDefault();
                        if (!string.IsNullOrEmpty(hit)) return hit;
                    }
                }
            }
            catch { }
            return null;
        }

        public static AgentLaunchSettings Default(AgentKind agent)
        {
            var value = new AgentLaunchSettings { Agent = agent };
            switch (agent)
            {
                case AgentKind.Codex:
                    CodexInstallation codexInfo = GetCodex();
                    value.Path = codexInfo == null ? "" : codexInfo.File;
                    break;
                case AgentKind.Dsh:
                    value.Path = Path.Combine(local, "Programs", "DeepSeek Harness", "DeepSeek Harness.exe");
                    break;
                case AgentKind.Antigravity:
                    value.Path = Path.Combine(local, "Programs", "antigravity", "Antigravity.exe");
                    break;
                case AgentKind.WorkBuddy:
                    value.Path = FindTerminal("codebuddy") ?? FindWorkBuddy() ?? "";
                    break;
                default:
                    value.Path = FindTerminal(AgentCatalog.TerminalName(agent)) ?? "";
                    break;
            }
            return value;
        }

        public static string IconProgramPath(AgentKind agent)
        {
            if (agent == AgentKind.WorkBuddy)
            {
                string desktop = FindWorkBuddy();
                if (!string.IsNullOrEmpty(desktop)) return desktop;
            }
            return Default(agent).Path;
        }

        private static string FindWorkBuddy()
        {
            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            string[] candidates = {
                Path.Combine(local, "Programs", "WorkBuddy", "WorkBuddy.exe"),
                Path.Combine(local, "Programs", "workbuddy", "WorkBuddy.exe"),
                Path.Combine(programFiles, "WorkBuddy", "WorkBuddy.exe"),
                Path.Combine(programFilesX86, "WorkBuddy", "WorkBuddy.exe")
            };
            return candidates.FirstOrDefault(path => !string.IsNullOrEmpty(path) && File.Exists(path));
        }

        private static string FindTerminal(string command)
        {
            if (string.IsNullOrEmpty(command)) return null;
            var entries = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')
                .Select(value => value.Trim().Trim('"'))
                .Concat(new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm") });
            foreach (string root in entries)
            {
                if (!Regex.IsMatch(root, @"^[A-Za-z]:[\\/]")) continue;
                foreach (string suffix in new[] { ".exe", ".cmd" })
                {
                    string file;
                    try { file = Path.Combine(root, command + suffix); }
                    catch (ArgumentException) { continue; }
                    if (File.Exists(file)) return file;
                }
            }
            return null;
        }

        private static CodexInstallation FindCodex()
        {
            string query = "[Console]::OutputEncoding=[System.Text.Encoding]::UTF8; " +
                "$p=Get-AppxPackage -Name OpenAI.Codex | Sort-Object Version -Descending | Select-Object -First 1; " +
                "if($p){$a=(Get-AppxPackageManifest $p).Package.Applications.Application | Where-Object Id -eq 'App' | Select-Object -First 1; " +
                "if($a){[Console]::WriteLine($p.PackageFamilyName+'!'+$a.Id);[Console]::WriteLine((Join-Path $p.InstallLocation $a.Executable))}}";
            if (!File.Exists(powershell)) return null;
            string output;
            try
            {
                if (Probe(powershell, "-NoLogo -NoProfile -NonInteractive -EncodedCommand " + Encode(query), out output) != 0) return null;
            }
            catch (System.ComponentModel.Win32Exception) { return null; }
            var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length != 2 || !lines[0].StartsWith("OpenAI.Codex_", StringComparison.OrdinalIgnoreCase) || !File.Exists(lines[1])) return null;
            return new CodexInstallation { AppId = lines[0], File = lines[1], InstallLocation = Path.GetDirectoryName(Path.GetDirectoryName(lines[1])) ?? Path.GetDirectoryName(lines[1]) };
        }

        public static LaunchCheck Check(AgentLaunchSettings entry)
        {
            if (entry == null || string.IsNullOrWhiteSpace(entry.Path)) return Invalid("请填写启动路径。");
            try
            {
                if (!Regex.IsMatch(entry.Path, @"^[A-Za-z]:[\\/]") || entry.Path.IndexOfAny(new[] { '\r', '\n' }) >= 0)
                    return Invalid("请选择本机磁盘上的完整文件路径。");
                string file = Path.GetFullPath(entry.Path);
                if (!File.Exists(file)) return Invalid("找不到这个文件。");
                string extension = Path.GetExtension(file);
                string terminal = AgentCatalog.TerminalName(entry.Agent);
                if (terminal != null && string.Equals(extension, ".cmd", StringComparison.OrdinalIgnoreCase))
                {
                    if (string.Equals(file, FindTerminal(terminal), StringComparison.OrdinalIgnoreCase))
                        return new LaunchCheck(LaunchVerification.Verified, "已识别为本机安装的 " + PaneView.AgentName(entry.Agent) + " CLI。");
                    return new LaunchCheck(LaunchVerification.Unverified, "这是自定义 .cmd 启动脚本，打开前会显示路径并再次确认。");
                }
                if (entry.Agent == AgentKind.Antigravity && string.Equals(extension, ".bat", StringComparison.OrdinalIgnoreCase)) return CheckBatch(file);
                if (!string.Equals(extension, ".exe", StringComparison.OrdinalIgnoreCase)) return Invalid("请选择这个 Agent 的 .exe 启动文件。");
                return CheckWindowsProgram(entry.Agent, file);
            }
            catch (Exception error)
            {
                if (!(error is IOException || error is UnauthorizedAccessException || error is ArgumentException ||
                    error is System.ComponentModel.Win32Exception || error is NotSupportedException)) throw;
                return Invalid("无法检测这个路径。请检查文件是否可读。");
            }
        }

        private static LaunchCheck CheckWindowsProgram(AgentKind agent, string file)
        {
            string baseName = Path.GetFileNameWithoutExtension(file);
            var version = FileVersionInfo.GetVersionInfo(file);
            string product = (version.ProductName ?? "").Trim();
            string description = (version.FileDescription ?? "").Trim();
            string metadata = product + " " + description;
            if (Regex.IsMatch(baseName, @"^(?:uninstall|setup|installer|squirrel|update)|webview", RegexOptions.IgnoreCase) ||
                Regex.IsMatch(metadata, @"\buninstaller\b", RegexOptions.IgnoreCase)) return Invalid("这是安装或卸载程序，请选择主程序。");

            AgentKind detected = DetectProduct(product, description);
            if (detected != AgentKind.None && detected != agent)
                return Invalid("这个路径属于 " + PaneView.AgentName(detected) + "。请选择 " + PaneView.AgentName(agent) + " 的路径。");
            if (detected == agent) return new LaunchCheck(LaunchVerification.Verified, "已识别为 " + PaneView.AgentName(agent) + " 主程序。");
            if (Regex.IsMatch(baseName, @"^(chrome|msedge|firefox|brave|vivaldi|opera|iexplore|chromium|browser)$", RegexOptions.IgnoreCase) ||
                Regex.IsMatch(metadata, @"Google Chrome|Microsoft Edge|Mozilla Firefox|Brave Browser|Vivaldi|Opera Browser|\bChromium\b", RegexOptions.IgnoreCase))
                return Invalid("这个路径指向浏览器，请选择对应的 Agent。");
            return new LaunchCheck(LaunchVerification.Unverified, "文件存在，产品身份无法确认。可以保存为自定义路径，打开前会再次确认。");
        }

        private static AgentKind DetectProduct(string product, string description)
        {
            foreach (string value in new[] { product, description })
            {
                if (string.Equals(value, "Codex", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(value, "OpenAI Codex", StringComparison.OrdinalIgnoreCase)) return AgentKind.Codex;
                if (string.Equals(value, "DeepSeek Harness", StringComparison.OrdinalIgnoreCase)) return AgentKind.Dsh;
                if (string.Equals(value, "Antigravity", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(value, "Google Antigravity", StringComparison.OrdinalIgnoreCase)) return AgentKind.Antigravity;
                if (string.Equals(value, "WorkBuddy", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(value, "CodeBuddy", StringComparison.OrdinalIgnoreCase)) return AgentKind.WorkBuddy;
            }
            return AgentKind.None;
        }

        private static LaunchCheck CheckBatch(string file)
        {
            if (new FileInfo(file).Length > 65536) return new LaunchCheck(LaunchVerification.Unverified, "批处理较长，打开前会要求确认内容。");
            string commands = string.Join("\n", File.ReadLines(file).Where(line => !Regex.IsMatch(line, @"^\s*(?:::|@?rem(?:\s|$))", RegexOptions.IgnoreCase)));
            if (Regex.IsMatch(commands, @"\b(?:chrome|msedge|firefox|brave|opera|vivaldi|codex|chatgpt|DeepSeek Harness)[.]exe\b", RegexOptions.IgnoreCase))
                return Invalid("这个批处理包含浏览器或其他 Agent 的启动目标。");
            return new LaunchCheck(LaunchVerification.Unverified, "这是自定义批处理，运行前会显示路径并确认。");
        }

        public static ProcessStartInfo CreateStartInfo(AgentLaunchSettings entry)
        {
            string workingDir = "";
            try { workingDir = Path.GetDirectoryName(entry.Path) ?? ""; } catch (ArgumentException) { }
            if (AgentCatalog.TerminalName(entry.Agent) != null &&
                string.Equals(Path.GetExtension(entry.Path), ".cmd", StringComparison.OrdinalIgnoreCase))
            {
                string pathB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(entry.Path));
                string script = "$t=[System.Text.Encoding]::UTF8.GetString([System.Convert]::FromBase64String('" + pathB64 + "')); & $t";
                return new ProcessStartInfo(powershell, "-NoLogo -NoProfile -NoExit -EncodedCommand " + Encode(script))
                {
                    UseShellExecute = true,
                    WorkingDirectory = workingDir
                };
            }
            CodexInstallation codexInfo = entry.Agent == AgentKind.Codex ? GetCodex() : null;
            if (codexInfo != null &&
                string.Equals(Path.GetFullPath(entry.Path), Path.GetFullPath(codexInfo.File), StringComparison.OrdinalIgnoreCase))
            {
                string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                return new ProcessStartInfo(explorer, Quote("shell:AppsFolder\\" + codexInfo.AppId))
                {
                    UseShellExecute = true,
                    WorkingDirectory = workingDir
                };
            }
            return new ProcessStartInfo(entry.Path) { UseShellExecute = true, WorkingDirectory = workingDir };
        }

        private static string Encode(string script) { return Convert.ToBase64String(Encoding.Unicode.GetBytes(script)); }

        private static string Quote(string text)
        {
            if (text.Length != 0 && !text.Any(character => char.IsWhiteSpace(character) || character == '"')) return text;
            var result = new StringBuilder("\"");
            int slashes = 0;
            foreach (char character in text)
            {
                if (character == '\\') { slashes++; continue; }
                result.Append('\\', character == '"' ? slashes * 2 + 1 : slashes);
                result.Append(character);
                slashes = 0;
            }
            return result.Append('\\', slashes * 2).Append('"').ToString();
        }

        private static int Probe(string executable, string args, out string output)
        {
            var start = new ProcessStartInfo(executable, args)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            using (Process process = Process.Start(start))
            {
                if (process == null)
                {
                    output = "";
                    return -1;
                }
                var stdout = process.StandardOutput.ReadToEndAsync();
                var stderr = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(9500))
                {
                    KillProcessTree(process);
                    Task.WhenAll(stdout, stderr).Wait(1000);
                    output = "";
                    return -1;
                }
                if (!Task.WhenAll(stdout, stderr).Wait(1500))
                {
                    output = stdout.IsCompleted ? stdout.Result.Replace("\0", "").Trim() : "";
                    return process.ExitCode;
                }
                output = stdout.Result.Replace("\0", "").Trim();
                return process.ExitCode;
            }
        }

        private static void KillProcessTree(Process process)
        {
            try
            {
                var tk = new ProcessStartInfo(Path.Combine(system, "taskkill.exe"), "/T /F /PID " + process.Id)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using (Process killer = Process.Start(tk))
                {
                    if (killer != null) killer.WaitForExit(2000);
                }
            }
            catch (Exception) { }
            try { if (!process.HasExited) process.Kill(); } catch (Exception) { }
        }

        private static LaunchCheck Invalid(string text) { return new LaunchCheck(LaunchVerification.Invalid, text); }
    }
}
