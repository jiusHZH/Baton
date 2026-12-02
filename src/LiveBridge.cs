using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Threading;
using Microsoft.Win32.SafeHandles;

namespace CollaborationChatPreview
{
    internal sealed class LiveBridge : IDisposable
    {
        private const int MaxFrameBytes = 8 * 1024 * 1024;
        private static readonly UTF8Encoding WireEncoding = new UTF8Encoding(false, true);
        private static readonly Regex RoutingField = new Regex(
            @"\G""(?<key>type|workspace|pane|agent|run)"":(?<value>""(?:[^""\\]|\\.)*"")(?:,|})",
            RegexOptions.CultureInvariant);
        private readonly Dispatcher dispatcher;
        private readonly Action<IDictionary<string, object>> receive;
        private readonly string directory;
        private Process process;
        private StreamWriter input;
        private SafeFileHandle processJob;
        private string endpointPath;
        private readonly object stderrLock = new object();
        private readonly Queue<string> stderrLines = new Queue<string>();
        public bool IsRunning { get { return process != null && !process.HasExited; } }

        public LiveBridge(Dispatcher dispatcher, Action<IDictionary<string, object>> receive)
        {
            this.dispatcher = dispatcher;
            this.receive = receive;
            directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Baton", "bridge");
        }

        public string LastStderr()
        {
            lock (stderrLock) return string.Join(" | ", stderrLines);
        }

        public void Send(object message)
        {
            string frame = new JavaScriptSerializer { MaxJsonLength = MaxFrameBytes }.Serialize(message);
            if (WireEncoding.GetByteCount(frame) > MaxFrameBytes)
                throw new IOException("发往桥接的消息超过 8 MiB。");
            Start();
            input.WriteLine(frame);
        }

        private void Start()
        {
            if (process != null && !process.HasExited) return;
            DisposeProcess();
            string node = FindNode();
            if (node == null) throw new InvalidOperationException("找不到本机 Node.js。Agent 连接需要 Node.js 20 或更新版本。");
            Directory.CreateDirectory(directory);
            string script = Path.Combine(directory, "agent-bridge.cjs");
            string endpoint = Path.Combine(directory, "endpoint-" + Guid.NewGuid().ToString("N") + ".json");
            using (Stream resource = typeof(LiveBridge).Assembly.GetManifestResourceStream("AgentBridge.cjs"))
            using (var content = new MemoryStream())
            {
                resource.CopyTo(content);
                byte[] bytes = content.ToArray();
                if (!File.Exists(script) || !File.ReadAllBytes(script).SequenceEqual(bytes)) File.WriteAllBytes(script, bytes);
            }
            lock (stderrLock) stderrLines.Clear();
            var child = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = node, Arguments = "\"" + script + "\" \"" + endpoint + "\"", WorkingDirectory = directory,
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true,
                    RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
                },
                EnableRaisingEvents = true
            };
            child.ErrorDataReceived += (sender, args) =>
            {
                if (string.IsNullOrWhiteSpace(args.Data)) return;
                lock (stderrLock)
                {
                    string line = args.Data.Trim();
                    stderrLines.Enqueue(line.Length > 1000 ? line.Substring(line.Length - 1000) : line);
                    while (stderrLines.Count > 5) stderrLines.Dequeue();
                }
            };
            process = child;
            endpointPath = endpoint;
            try
            {
                if (!child.Start()) throw new InvalidOperationException("无法启动 Agent 连接。");
                SafeFileHandle job = processJob = AttachProcessTree(child);
                child.Exited += (sender, args) => { if (job != null) job.Dispose(); };
                if (child.HasExited && job != null) job.Dispose();
                input = new StreamWriter(child.StandardInput.BaseStream, WireEncoding) { AutoFlush = true };
                child.BeginErrorReadLine();
                ReadOutput(child, child.StandardOutput.BaseStream);
            }
            catch
            {
                DisposeProcess();
                throw;
            }
        }

        private async void ReadOutput(Process owner, Stream stdout)
        {
            string failure = null;
            try
            {
                using (var line = new MemoryStream())
                {
                    var buffer = new byte[16384];
                    bool oversized = false;
                    int count;
                    while ((count = await stdout.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false)) != 0)
                    {
                        int offset = 0;
                        while (offset < count)
                        {
                            int newline = Array.IndexOf(buffer, (byte)'\n', offset, count - offset);
                            int end = newline < 0 ? count : newline;
                            int length = end - offset;
                            if (!oversized)
                            {
                                if (line.Length + length > MaxFrameBytes)
                                {
                                    ReportFrameError(owner, line, "桥接消息超过 8 MiB。");
                                    oversized = true;
                                    line.SetLength(0);
                                }
                                else line.Write(buffer, offset, length);
                            }
                            offset = end + 1;
                            if (newline < 0) continue;
                            if (!oversized && line.Length != 0) ReadFrame(owner, line);
                            line.SetLength(0);
                            oversized = false;
                        }
                    }
                    if (!oversized && line.Length != 0) ReportFrameError(owner, line, "桥接消息尚未传完，连接已关闭。");
                }
            }
            catch (IOException error) { failure = error.Message; }
            catch (ObjectDisposedException) { }
            finally
            {
                Dispatch(owner, new Dictionary<string, object> { { "type", "offline" }, { "detail", failure ?? LastStderr() } });
            }
        }

        private void ReadFrame(Process owner, MemoryStream line)
        {
            try
            {
                string json = WireEncoding.GetString(line.GetBuffer(), 0, (int)line.Length).TrimEnd('\r');
                var payload = new JavaScriptSerializer { MaxJsonLength = MaxFrameBytes }.Deserialize<Dictionary<string, object>>(json);
                object type;
                if (payload == null || !payload.TryGetValue("type", out type) || !(type is string))
                    throw new ArgumentException("缺少消息类型。");
                if ((string)type != "shutdownComplete") Dispatch(owner, payload);
            }
            catch (ArgumentException) { ReportFrameError(owner, line, "桥接消息不是有效的 JSON 帧。"); }
            catch (InvalidOperationException) { ReportFrameError(owner, line, "桥接消息的 JSON 结构无效。"); }
        }

        private void ReportFrameError(Process owner, MemoryStream line, string message)
        {
            var packet = new Dictionary<string, object> { { "type", "ipcFrameError" }, { "text", message } };
            string prefix = Encoding.UTF8.GetString(line.GetBuffer(), 0, (int)Math.Min(line.Length, 4096));
            if (prefix.StartsWith("{", StringComparison.Ordinal))
            {
                var serializer = new JavaScriptSerializer();
                for (Match match = RoutingField.Match(prefix, 1); match.Success; match = match.NextMatch())
                {
                    string key = match.Groups["key"].Value;
                    try { packet[key == "type" ? "requestType" : key] = serializer.Deserialize<string>(match.Groups["value"].Value); }
                    catch (ArgumentException) { break; }
                    catch (InvalidOperationException) { break; }
                }
            }
            Dispatch(owner, packet);
        }

        private void Dispatch(Process owner, IDictionary<string, object> payload)
        {
            if (!dispatcher.HasShutdownStarted)
                dispatcher.BeginInvoke(new Action(() => { if (process == owner && payload != null) receive(payload); }));
        }

        private static string FindNode()
        {
            string standard = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "nodejs", "node.exe");
            if (File.Exists(standard)) return standard;
            foreach (string entry in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                try
                {
                    if (string.IsNullOrWhiteSpace(entry)) continue;
                    string candidate = Path.Combine(entry.Trim().Trim('"'), "node.exe");
                    if (Path.IsPathRooted(candidate) && File.Exists(candidate)) return candidate;
                }
                catch (ArgumentException) { }
            }
            return null;
        }

        public void Dispose()
        {
            DisposeProcess();
        }

        private void DisposeProcess()
        {
            Process child = process;
            process = null;
            if (input != null)
            {
                try { if (child != null && !child.HasExited) input.WriteLine("{\"type\":\"shutdown\"}"); }
                catch (IOException) { }
                catch (InvalidOperationException) { }
                try { input.Dispose(); } catch (IOException) { }
                input = null;
            }
            if (child != null)
            {
                try
                {
                    if (!child.HasExited && !child.WaitForExit(3000))
                    {
                        if (processJob != null && !processJob.IsClosed) processJob.Dispose();
                        else KillProcessTree(child);
                    }
                }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
                child.Dispose();
            }
            if (processJob != null)
            {
                processJob.Dispose();
                processJob = null;
            }
            if (endpointPath != null)
            {
                try { File.Delete(endpointPath); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                endpointPath = null;
            }
        }

        private static void KillProcessTree(Process child)
        {
            string taskkill = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "taskkill.exe");
            try
            {
                using (var killer = Process.Start(new ProcessStartInfo(taskkill, "/PID " + child.Id + " /T /F")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true
                }))
                    if (killer != null && killer.WaitForExit(1000) && killer.ExitCode == 0) return;
            }
            catch (System.ComponentModel.Win32Exception) { }
            if (!child.HasExited) child.Kill();
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JobLimits
        {
            public long PerProcessTime;
            public long PerJobTime;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSet;
            public UIntPtr MaximumWorkingSet;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
            public ulong ReadOperations;
            public ulong WriteOperations;
            public ulong OtherOperations;
            public ulong ReadBytes;
            public ulong WriteBytes;
            public ulong OtherBytes;
            public UIntPtr ProcessMemoryLimit;
            public UIntPtr JobMemoryLimit;
            public UIntPtr PeakProcessMemory;
            public UIntPtr PeakJobMemory;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern SafeFileHandle CreateJobObject(IntPtr attributes, string name);

        [DllImport("kernel32.dll")]
        private static extern bool SetInformationJobObject(SafeFileHandle job, int infoClass, ref JobLimits limits, uint size);

        [DllImport("kernel32.dll")]
        private static extern bool AssignProcessToJobObject(SafeFileHandle job, IntPtr child);

        private static SafeFileHandle AttachProcessTree(Process child)
        {
            const int ExtendedLimitInformation = 9;
            const uint KillOnJobClose = 0x2000;
            SafeFileHandle job = CreateJobObject(IntPtr.Zero, null);
            var limits = new JobLimits { LimitFlags = KillOnJobClose };
            if (!job.IsInvalid && SetInformationJobObject(job, ExtendedLimitInformation, ref limits, (uint)Marshal.SizeOf(typeof(JobLimits)))
                && AssignProcessToJobObject(job, child.Handle)) return job;
            job.Dispose();
            return null;
        }
    }
}
