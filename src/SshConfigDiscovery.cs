using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace CollaborationChatPreview
{
    internal sealed class DiscoveredSshHost
    {
        public string Alias;
        public string HostName;
        public string User;
        public string Port;
        public string IdentityFile;
        public string ProxyJump;
        public string SourcePath;

        public string EndpointSummary()
        {
            string target = string.IsNullOrWhiteSpace(HostName) ? Alias : HostName;
            string prefix = string.IsNullOrWhiteSpace(User) ? "" : User + "@";
            string portPart = string.IsNullOrWhiteSpace(Port) ? "" : ":" + Port;
            string endpoint = prefix + target + portPart;
            if (!string.IsNullOrWhiteSpace(ProxyJump)) endpoint += " (via " + ProxyJump + ")";
            return endpoint;
        }

        public string DisplayLabel()
        {
            string summary = EndpointSummary();
            if (string.Equals(summary, Alias, StringComparison.OrdinalIgnoreCase)) return Alias;
            return Alias + "  —  " + summary;
        }

        public string ShortSource()
        {
            if (string.IsNullOrWhiteSpace(SourcePath)) return "~/.ssh/config";
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrWhiteSpace(profile) && SourcePath.StartsWith(profile, StringComparison.OrdinalIgnoreCase))
            {
                string rest = SourcePath.Substring(profile.Length).TrimStart('\\', '/').Replace('\\', '/');
                return "~/" + rest;
            }
            return SourcePath;
        }
    }

    internal static class SshConfigDiscovery
    {
        private sealed class HostBlock
        {
            public List<string> Patterns = new List<string>();
            public string SourcePath;
            public string HostName;
            public string User;
            public string Port;
            public string IdentityFile;
            public string ProxyJump;
        }

        public static List<DiscoveredSshHost> DiscoverFromEnvironment()
        {
            var blocks = new List<HostBlock>();
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string path in DefaultConfigPaths())
                ParseFileRecursive(path, Path.GetDirectoryName(path), blocks, visited, 0);

            return ResolveHosts(blocks);
        }

        public static List<string> DefaultConfigPaths()
        {
            var paths = new List<string>();
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (string.IsNullOrWhiteSpace(userProfile))
                userProfile = Environment.GetEnvironmentVariable("USERPROFILE") ?? Environment.GetEnvironmentVariable("HOME");
            if (!string.IsNullOrWhiteSpace(userProfile))
                paths.Add(Path.Combine(userProfile, ".ssh", "config"));

            string programData = Environment.GetEnvironmentVariable("ProgramData");
            if (!string.IsNullOrWhiteSpace(programData))
                paths.Add(Path.Combine(programData, "ssh", "ssh_config"));

            return paths.Where(p => !string.IsNullOrWhiteSpace(p))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public static List<DiscoveredSshHost> ParseText(string content, string sourcePath = "~/.ssh/config")
        {
            var blocks = new List<HostBlock>();
            ParseLines(content ?? "", sourcePath, null, blocks, new HashSet<string>(StringComparer.OrdinalIgnoreCase), 0);
            return ResolveHosts(blocks);
        }

        private static void ParseFileRecursive(string filePath, string sshRootDir, List<HostBlock> blocks,
            HashSet<string> visited, int depth)
        {
            if (depth > 8 || string.IsNullOrWhiteSpace(filePath)) return;
            string fullPath;
            try { fullPath = Path.GetFullPath(filePath); }
            catch (ArgumentException) { return; }
            catch (NotSupportedException) { return; }
            catch (PathTooLongException) { return; }

            if (!File.Exists(fullPath) || !visited.Add(fullPath)) return;

            string text;
            try { text = File.ReadAllText(fullPath); }
            catch (IOException) { return; }
            catch (UnauthorizedAccessException) { return; }

            string root = string.IsNullOrWhiteSpace(sshRootDir) ? Path.GetDirectoryName(fullPath) : sshRootDir;
            ParseLines(text, fullPath, root, blocks, visited, depth);
        }

        private static void ParseLines(string content, string sourcePath, string sshRootDir,
            List<HostBlock> blocks, HashSet<string> visited, int depth)
        {
            HostBlock current = null;
            bool inMatch = false;

            using (var reader = new StringReader(content))
            {
                string rawLine;
                while ((rawLine = reader.ReadLine()) != null)
                {
                    string line = StripComment(rawLine).Trim();
                    if (string.IsNullOrEmpty(line)) continue;

                    string key;
                    string value;
                    if (!TrySplitDirective(line, out key, out value)) continue;

                    if (key.Equals("Include", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!string.IsNullOrWhiteSpace(sshRootDir))
                        {
                            foreach (string token in SplitTokens(value))
                                foreach (string expanded in ExpandIncludePattern(token, sshRootDir))
                                    ParseFileRecursive(expanded, sshRootDir, blocks, visited, depth + 1);
                        }
                        continue;
                    }

                    if (key.Equals("Host", StringComparison.OrdinalIgnoreCase))
                    {
                        inMatch = false;
                        List<string> patterns = SplitTokens(value);
                        if (patterns.Count == 0) { current = null; continue; }
                        current = new HostBlock { Patterns = patterns, SourcePath = sourcePath };
                        blocks.Add(current);
                        continue;
                    }

                    if (key.Equals("Match", StringComparison.OrdinalIgnoreCase))
                    {
                        inMatch = true;
                        current = null;
                        continue;
                    }

                    if (inMatch || current == null) continue;
                    string cleanValue = Unquote(value);
                    if (string.IsNullOrWhiteSpace(cleanValue)) continue;

                    if (key.Equals("HostName", StringComparison.OrdinalIgnoreCase))
                    {
                        if (string.IsNullOrEmpty(current.HostName)) current.HostName = cleanValue;
                    }
                    else if (key.Equals("User", StringComparison.OrdinalIgnoreCase))
                    {
                        if (string.IsNullOrEmpty(current.User)) current.User = cleanValue;
                    }
                    else if (key.Equals("Port", StringComparison.OrdinalIgnoreCase))
                    {
                        if (string.IsNullOrEmpty(current.Port)) current.Port = cleanValue;
                    }
                    else if (key.Equals("IdentityFile", StringComparison.OrdinalIgnoreCase))
                    {
                        if (string.IsNullOrEmpty(current.IdentityFile)) current.IdentityFile = cleanValue;
                    }
                    else if (key.Equals("ProxyJump", StringComparison.OrdinalIgnoreCase))
                    {
                        if (string.IsNullOrEmpty(current.ProxyJump)) current.ProxyJump = cleanValue;
                    }
                }
            }
        }

        private static List<DiscoveredSshHost> ResolveHosts(List<HostBlock> blocks)
        {
            var aliases = new List<string>();
            var aliasSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var sourceByAlias = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (HostBlock block in blocks)
            {
                foreach (string pattern in block.Patterns)
                {
                    if (!IsConcreteHostAlias(pattern)) continue;
                    if (aliasSet.Add(pattern))
                    {
                        aliases.Add(pattern);
                        sourceByAlias[pattern] = block.SourcePath;
                    }
                }
            }

            var results = new List<DiscoveredSshHost>(aliases.Count);
            foreach (string alias in aliases)
            {
                var entry = new DiscoveredSshHost
                {
                    Alias = alias,
                    SourcePath = sourceByAlias[alias]
                };
                foreach (HostBlock block in blocks)
                {
                    if (!MatchesBlock(alias, block.Patterns)) continue;
                    if (string.IsNullOrEmpty(entry.HostName) && !string.IsNullOrEmpty(block.HostName))
                        entry.HostName = block.HostName.Replace("%h", alias);
                    if (string.IsNullOrEmpty(entry.User) && !string.IsNullOrEmpty(block.User))
                        entry.User = block.User;
                    if (string.IsNullOrEmpty(entry.Port) && !string.IsNullOrEmpty(block.Port))
                        entry.Port = block.Port;
                    if (string.IsNullOrEmpty(entry.IdentityFile) && !string.IsNullOrEmpty(block.IdentityFile))
                        entry.IdentityFile = block.IdentityFile;
                    if (string.IsNullOrEmpty(entry.ProxyJump) && !string.IsNullOrEmpty(block.ProxyJump))
                        entry.ProxyJump = block.ProxyJump;
                }
                results.Add(entry);
            }
            return results;
        }

        private static bool IsConcreteHostAlias(string pattern)
        {
            if (string.IsNullOrWhiteSpace(pattern)) return false;
            if (pattern.StartsWith("!", StringComparison.Ordinal)) return false;
            if (pattern.IndexOf('*') >= 0 || pattern.IndexOf('?') >= 0) return false;
            if (pattern.StartsWith("-", StringComparison.Ordinal)) return false;
            return true;
        }

        private static bool MatchesBlock(string alias, List<string> patterns)
        {
            bool positive = false;
            foreach (string pattern in patterns)
            {
                if (string.IsNullOrWhiteSpace(pattern)) continue;
                bool negated = pattern.StartsWith("!", StringComparison.Ordinal);
                string body = negated ? pattern.Substring(1) : pattern;
                if (string.IsNullOrEmpty(body)) continue;
                if (WildcardMatch(alias, body))
                {
                    if (negated) return false;
                    positive = true;
                }
            }
            return positive;
        }

        private static bool WildcardMatch(string input, string pattern)
        {
            if (pattern == "*") return true;
            if (pattern.IndexOf('*') < 0 && pattern.IndexOf('?') < 0)
                return string.Equals(input, pattern, StringComparison.OrdinalIgnoreCase);
            string regex = "^" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$";
            return Regex.IsMatch(input, regex, RegexOptions.IgnoreCase);
        }

        private static IEnumerable<string> ExpandIncludePattern(string rawPattern, string sshRootDir)
        {
            string pattern = Unquote(rawPattern);
            if (string.IsNullOrWhiteSpace(pattern)) return Enumerable.Empty<string>();
            if (pattern.StartsWith("~/", StringComparison.Ordinal) || pattern.StartsWith("~\\", StringComparison.Ordinal))
            {
                string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrWhiteSpace(profile))
                    pattern = Path.Combine(profile, pattern.Substring(2));
            }
            else if (!Path.IsPathRooted(pattern))
            {
                pattern = Path.Combine(sshRootDir, pattern);
            }

            if (pattern.IndexOf('*') < 0 && pattern.IndexOf('?') < 0)
                return File.Exists(pattern) ? new[] { pattern } : Enumerable.Empty<string>();

            try
            {
                string dir = Path.GetDirectoryName(pattern);
                string search = Path.GetFileName(pattern);
                if (string.IsNullOrWhiteSpace(dir) || string.IsNullOrWhiteSpace(search) || !Directory.Exists(dir))
                    return Enumerable.Empty<string>();
                return Directory.GetFiles(dir, search).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray();
            }
            catch (IOException) { return Enumerable.Empty<string>(); }
            catch (UnauthorizedAccessException) { return Enumerable.Empty<string>(); }
            catch (ArgumentException) { return Enumerable.Empty<string>(); }
        }

        private static string StripComment(string line)
        {
            bool inQuotes = false;
            for (int i = 0; i < line.Length; i++)
            {
                char ch = line[i];
                if (ch == '"') inQuotes = !inQuotes;
                else if (ch == '#' && !inQuotes) return line.Substring(0, i);
            }
            return line;
        }

        private static bool TrySplitDirective(string line, out string key, out string value)
        {
            key = null;
            value = null;
            int idx = 0;
            while (idx < line.Length && !char.IsWhiteSpace(line[idx]) && line[idx] != '=') idx++;
            if (idx == 0) return false;
            key = line.Substring(0, idx);
            while (idx < line.Length && char.IsWhiteSpace(line[idx])) idx++;
            if (idx < line.Length && line[idx] == '=')
            {
                idx++;
                while (idx < line.Length && char.IsWhiteSpace(line[idx])) idx++;
            }
            value = idx < line.Length ? line.Substring(idx).Trim() : "";
            return !string.IsNullOrEmpty(value);
        }

        private static List<string> SplitTokens(string value)
        {
            var tokens = new List<string>();
            if (string.IsNullOrWhiteSpace(value)) return tokens;
            int i = 0;
            while (i < value.Length)
            {
                while (i < value.Length && char.IsWhiteSpace(value[i])) i++;
                if (i >= value.Length) break;
                if (value[i] == '"')
                {
                    i++;
                    int start = i;
                    while (i < value.Length && value[i] != '"') i++;
                    tokens.Add(value.Substring(start, i - start));
                    if (i < value.Length && value[i] == '"') i++;
                }
                else
                {
                    int start = i;
                    while (i < value.Length && !char.IsWhiteSpace(value[i])) i++;
                    tokens.Add(value.Substring(start, i - start));
                }
            }
            return tokens;
        }

        private static string Unquote(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "";
            string trimmed = value.Trim();
            if (trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[trimmed.Length - 1] == '"')
                return trimmed.Substring(1, trimmed.Length - 2).Trim();
            return trimmed;
        }
    }
}
