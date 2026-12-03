using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Threading;
using Microsoft.Win32.SafeHandles;

namespace CollaborationChatPreview
{
    internal sealed class BridgeFrameTooLargeException : IOException
    {
        public BridgeFrameTooLargeException(string message) : base(message) { }
    }

    internal sealed class LiveBridge : IDisposable
    {
        private const int MaxFrameBytes = 8 * 1024 * 1024;
        private static readonly UTF8Encoding WireEncoding = new UTF8Encoding(false, true);

        public static string SanitizeUtf16(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            bool dirty = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (char.IsHighSurrogate(c))
                {
                    if (i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) i++;
                    else { dirty = true; break; }
                }
                else if (char.IsLowSurrogate(c)) { dirty = true; break; }
            }
            if (!dirty) return text;
            var sb = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (char.IsHighSurrogate(c))
                {
                    if (i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                    {
                        sb.Append(c);
                        sb.Append(text[i + 1]);
                        i++;
                    }
                    else sb.Append('\uFFFD');
                }
                else if (char.IsLowSurrogate(c)) sb.Append('\uFFFD');
                else sb.Append(c);
            }
            return sb.ToString();
        }

        public static string SafeSubstring(string text, int maxLength)
        {
            if (string.IsNullOrEmpty(text) || maxLength <= 0) return "";
            if (text.Length <= maxLength) return SanitizeUtf16(text);
            int end = maxLength;
            if (char.IsHighSurrogate(text[end - 1])) end--;
            return end <= 0 ? "" : SanitizeUtf16(text.Substring(0, end));
        }
        private static readonly Regex RoutingField = new Regex(
            @"""(?<key>type|workspace|pane|agent|run)""\s*:\s*(?<value>""(?:[^""\\]|\\.)*"")",
            RegexOptions.CultureInvariant);
        private readonly Dispatcher dispatcher;
        private readonly Action<IDictionary<string, object>> receive;
        private readonly string directory;
        private Process process;
        private StreamWriter input;
        private BlockingCollection<string> sendQueue;
        private SafeFileHandle processJob;
        private string endpointPath;
        private readonly object stderrLock = new object();
        private readonly Queue<string> stderrLines = new Queue<string>();
        public bool IsRunning
        {
            get
            {
                try
                {
                    Process p = process;
                    return p != null && !p.HasExited;
                }
                catch (InvalidOperationException) { return false; }
                catch (System.ComponentModel.Win32Exception) { return false; }
            }
        }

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
            string frame = SanitizeUtf16(new JavaScriptSerializer { MaxJsonLength = MaxFrameBytes }.Serialize(message));
            if (WireEncoding.GetByteCount(frame) > MaxFrameBytes)
                throw new BridgeFrameTooLargeException("发往桥接的消息超过 8 MiB。");
            Start();
            BlockingCollection<string> queue = sendQueue;
            if (queue == null) throw new IOException("桥接发送通道未就绪。");
            try
            {
                if (!queue.TryAdd(frame, 1000))
                    throw new IOException("桥接发送队列已满。");
            }
            catch (ObjectDisposedException) { throw new IOException("桥接发送通道已关闭。"); }
            catch (InvalidOperationException) { throw new IOException("桥接发送通道已关闭。"); }
        }

        private void Start()
        {
            if (IsRunning && sendQueue != null && !sendQueue.IsAddingCompleted) return;
            DisposeProcess(false);
            string node = FindNode();
            if (node == null) throw new InvalidOperationException("找不到本机 Node.js。Agent 连接需要 Node.js 20 或更新版本。");
            Directory.CreateDirectory(directory);
            string script;
            using (Stream resource = typeof(LiveBridge).Assembly.GetManifestResourceStream("AgentBridge.cjs"))
            using (var content = new MemoryStream())
            {
                resource.CopyTo(content);
                byte[] bytes = content.ToArray();
                string hashHex;
                using (var sha = SHA256.Create())
                {
                    byte[] digest = sha.ComputeHash(bytes);
                    hashHex = BitConverter.ToString(digest, 0, 6).Replace("-", "").ToLowerInvariant();
                }
                script = Path.Combine(directory, "agent-bridge-" + hashHex + ".cjs");
                if (!File.Exists(script))
                {
                    string tmpScript = script + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try
                    {
                        File.WriteAllBytes(tmpScript, bytes);
                        if (!File.Exists(script)) File.Move(tmpScript, script);
                    }
                    catch (IOException) { if (!File.Exists(script)) throw; }
                    finally
                    {
                        if (File.Exists(tmpScript)) { try { File.Delete(tmpScript); } catch (IOException) { } }
                    }
                }
            }
            string endpoint = Path.Combine(directory, "endpoint-" + Guid.NewGuid().ToString("N") + ".json");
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
                var writer = new StreamWriter(child.StandardInput.BaseStream, WireEncoding) { AutoFlush = true };
                input = writer;
                var queue = new BlockingCollection<string>(1024);
                sendQueue = queue;
                Task.Factory.StartNew(() => WriteLoop(writer, queue), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                child.BeginErrorReadLine();
                Task unused = ReadOutput(child, child.StandardOutput.BaseStream);
            }
            catch
            {
                DisposeProcess(false);
                throw;
            }
        }

        private static void WriteLoop(StreamWriter writer, BlockingCollection<string> queue)
        {
            try
            {
                foreach (string frame in queue.GetConsumingEnumerable())
                    writer.WriteLine(frame);
            }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
            finally
            {
                try { queue.Dispose(); } catch (ObjectDisposedException) { }
            }
        }

        private async Task ReadOutput(Process owner, Stream stdout)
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
            catch (Exception error) { failure = error.Message; }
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

        private static int SafeUtf8PrefixByteLength(byte[] bytes, int maxLen)
        {
            int end = Math.Min(bytes.Length, maxLen);
            int cont = 0;
            while (end - 1 - cont >= 0 && cont < 3 && (bytes[end - 1 - cont] & 0xC0) == 0x80) cont++;
            int lead = end - 1 - cont;
            if (lead >= 0)
            {
                byte b = bytes[lead];
                int expected = (b & 0x80) == 0 ? 1 : (b & 0xE0) == 0xC0 ? 2 : (b & 0xF0) == 0xE0 ? 3 : 4;
                if (cont + 1 < expected) end = lead;
            }
            return end;
        }

        private void ReportFrameError(Process owner, MemoryStream line, string message)
        {
            var packet = new Dictionary<string, object> { { "type", "ipcFrameError" }, { "text", message } };
            byte[] raw = line.GetBuffer();
            int len = SafeUtf8PrefixByteLength(raw, (int)Math.Min(line.Length, 4096));
            string prefix = Encoding.UTF8.GetString(raw, 0, len);
            if (prefix.StartsWith("{", StringComparison.Ordinal))
            {
                var serializer = new JavaScriptSerializer();
                foreach (Match match in RoutingField.Matches(prefix))
                {
                    string key = match.Groups["key"].Value;
                    string dest = key == "type" ? "requestType" : key;
                    if (packet.ContainsKey(dest)) continue;
                    try { packet[dest] = serializer.Deserialize<string>(match.Groups["value"].Value); }
                    catch (ArgumentException) { }
                    catch (InvalidOperationException) { }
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
            string standard = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "nodejs", "node.exe");
            if (File.Exists(standard)) return standard;
            return null;
        }

        public void Dispose()
        {
            DisposeProcess(true);
        }

        private void DisposeProcess(bool waitForExit)
        {
            Process child = process;
            StreamWriter writer = input;
            BlockingCollection<string> queue = sendQueue;
            SafeFileHandle job = processJob;
            string ep = endpointPath;

            process = null;
            input = null;
            sendQueue = null;
            processJob = null;
            endpointPath = null;

            if (queue != null)
            {
                try { queue.CompleteAdding(); } catch (ObjectDisposedException) { }
            }

            Action cleanup = () =>
            {
                if (writer != null)
                {
                    try { if (child != null && !child.HasExited) writer.WriteLine("{\"type\":\"shutdown\"}"); }
                    catch (IOException) { }
                    catch (ObjectDisposedException) { }
                    catch (InvalidOperationException) { }
                    try { writer.Dispose(); } catch (IOException) { } catch (ObjectDisposedException) { }
                }
                if (child != null)
                {
                    try
                    {
                        if (!child.HasExited && !child.WaitForExit(waitForExit ? 1500 : 3000))
                        {
                            if (job != null && !job.IsClosed) job.Dispose();
                            else KillProcessTree(child);
                        }
                    }
                    catch (InvalidOperationException) { }
                    catch (System.ComponentModel.Win32Exception) { }
                    child.Dispose();
                }
                if (job != null && !job.IsClosed) job.Dispose();
                if (ep != null)
                {
                    try { File.Delete(ep); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            };

            if (waitForExit) cleanup();
            else if (child != null || writer != null || job != null || ep != null) Task.Run(cleanup);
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
