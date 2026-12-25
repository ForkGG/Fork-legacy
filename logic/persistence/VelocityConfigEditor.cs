using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Fork.Logic.Persistence;

public static class VelocityConfigEditor
{
    /// <summary>
    ///     Returns the content of forwarding.secret, creating a random one if it doesn't exist yet.
    /// </summary>
    public static string GetOrCreateForwardingSecret(string velocityDir)
    {
        string path = Path.Combine(velocityDir, "forwarding.secret");
        if (File.Exists(path))
            return File.ReadAllText(path, Encoding.UTF8).Trim();

        byte[] bytes = new byte[12];
        using var rng = RandomNumberGenerator.Create();
        rng.GetBytes(bytes);
        string secret = Convert.ToBase64String(bytes);
        File.WriteAllText(path, secret, Encoding.UTF8);
        return secret;
    }

    /// <summary>
    ///     Parses name=address entries from the [servers] section of velocity.toml.
    /// </summary>
    public static List<(string Name, string Address)> GetServers(string toml)
    {
        var result = new List<(string, string)>();
        if (string.IsNullOrEmpty(toml)) return result;

        bool inServers = false;
        foreach (string rawLine in toml.Split('\n'))
        {
            string line = rawLine.Trim();
            if (line == "[servers]") { inServers = true; continue; }
            if (inServers && line.StartsWith("[")) break;
            if (!inServers || line.StartsWith("#") || line.StartsWith("try")) continue;

            int eq = line.IndexOf('=');
            if (eq <= 0) continue;

            string name = line.Substring(0, eq).Trim();
            string addr = line.Substring(eq + 1).Trim().Trim('"');
            if (addr.Contains(':'))
                result.Add((name, addr));
        }

        return result;
    }

    /// <summary>
    ///     Adds a server entry to velocity.toml text and appends it to the try list.
    /// </summary>
    public static string AddServer(string toml, string name, string address)
    {
        var lines = new System.Collections.Generic.List<string>(toml.Split('\n'));

        bool inServers = false;
        int insertAt = -1;
        for (int i = 0; i < lines.Count; i++)
        {
            string t = lines[i].Trim();
            if (t == "[servers]") { inServers = true; continue; }
            if (!inServers) continue;
            if ((t.StartsWith("try") && t.Contains('=')) || (t.StartsWith("[") && t != "[servers]"))
            {
                // Walk back past any blank/comment lines so the entry lands before them
                insertAt = i;
                while (insertAt > 0 && (lines[insertAt - 1].Trim().StartsWith("#") || lines[insertAt - 1].Trim() == ""))
                    insertAt--;
                break;
            }
        }

        if (insertAt >= 0)
            lines.Insert(insertAt, $"{name} = \"{address}\"");
        else
            lines.Add($"{name} = \"{address}\"");

        return AddToTryList(string.Join('\n', lines), name);
    }

    /// <summary>
    ///     Removes a server entry from velocity.toml text and from the try list.
    /// </summary>
    public static string RemoveServer(string toml, string name)
    {
        var lines = new System.Collections.Generic.List<string>(toml.Split('\n'));
        lines.RemoveAll(l =>
        {
            string t = l.Trim();
            return t.StartsWith(name + " =") || t.StartsWith(name + "=");
        });
        return RemoveFromTryList(string.Join('\n', lines), name);
    }

    /// <summary>
    ///     Sets player-info-forwarding-mode in velocity.toml text.
    /// </summary>
    public static string SetForwardingMode(string toml, string mode = "MODERN")
    {
        var lines = new System.Collections.Generic.List<string>(toml.Split('\n'));
        for (int i = 0; i < lines.Count; i++)
        {
            if (lines[i].Trim().StartsWith("player-info-forwarding-mode"))
            {
                lines[i] = $"player-info-forwarding-mode = \"{mode}\"";
                return string.Join('\n', lines);
            }
        }

        lines.Add($"player-info-forwarding-mode = \"{mode}\"");
        return string.Join('\n', lines);
    }

    /// <summary>
    ///     Modifies paper-global.yml text to enable and configure Velocity modern forwarding.
    /// </summary>
    public static string ApplyVelocityForwarding(string yaml, string secret)
    {
        var lines = new System.Collections.Generic.List<string>(yaml.Split('\n'));

        bool inProxies = false, inVelocity = false;
        bool foundEnabled = false, foundOnlineMode = false, foundSecret = false;
        int velocityInsertAt = -1;
        int proxiesInsertAt = -1;

        for (int i = 0; i < lines.Count; i++)
        {
            string trimmed = lines[i].TrimStart();
            int indent = lines[i].Length - trimmed.Length;

            if (indent == 0 && trimmed.StartsWith("proxies:"))
            {
                inProxies = true;
                proxiesInsertAt = i + 1;
                continue;
            }

            if (inProxies && indent == 2 && trimmed.StartsWith("velocity:"))
            {
                inVelocity = true;
                velocityInsertAt = i + 1;
                continue;
            }

            if (inVelocity && indent >= 4 && trimmed.Length > 0)
            {
                if (trimmed.StartsWith("enabled:")) { lines[i] = "    enabled: true"; foundEnabled = true; }
                else if (trimmed.StartsWith("online-mode:")) { lines[i] = "    online-mode: true"; foundOnlineMode = true; }
                else if (trimmed.StartsWith("secret:")) { lines[i] = $"    secret: '{secret}'"; foundSecret = true; }
            }
            else if (inVelocity && trimmed.Length > 0 && !trimmed.StartsWith("#") && indent < 4)
            {
                inVelocity = false;
            }
            else if (inProxies && trimmed.Length > 0 && !trimmed.StartsWith("#") && indent < 2)
            {
                inProxies = false;
                inVelocity = false;
            }
        }

        if (velocityInsertAt >= 0)
        {
            // velocity: section found — insert any missing keys
            int at = velocityInsertAt;
            if (!foundEnabled) { lines.Insert(at, "    enabled: true"); at++; }
            if (!foundOnlineMode) { lines.Insert(at, "    online-mode: true"); at++; }
            if (!foundSecret) { lines.Insert(at, $"    secret: '{secret}'"); }
        }
        else if (proxiesInsertAt >= 0)
        {
            int at = proxiesInsertAt;
            lines.Insert(at++, "  velocity:");
            lines.Insert(at++, "    enabled: true");
            lines.Insert(at++, "    online-mode: true");
            lines.Insert(at, $"    secret: '{secret}'");
        }
        else
        {
            lines.Add("proxies:");
            lines.Add("  velocity:");
            lines.Add("    enabled: true");
            lines.Add("    online-mode: true");
            lines.Add($"    secret: '{secret}'");
        }

        return string.Join('\n', lines);
    }

    /// <summary>
    ///     Replaces the entire [servers] section content with the given list, then rebuilds
    ///     the try list to match. Call this whenever the Servers collection changes.
    /// </summary>
    public static string SetServers(string toml, IEnumerable<(string Name, string Address)> servers)
    {
        var lines = new List<string>(toml.Split('\n'));
        var serverList = servers.ToList();

        // Locate [servers] section
        int serversStart = -1, serversEnd = lines.Count;
        for (int i = 0; i < lines.Count; i++)
        {
            string t = lines[i].Trim();
            if (t == "[servers]") { serversStart = i; continue; }
            if (serversStart >= 0 && t.StartsWith("[") && t != "[servers]") { serversEnd = i; break; }
        }

        if (serversStart < 0) return toml;

        // Remove all existing server-entry lines (key = "value") but keep comments, blanks, try block
        for (int i = serversEnd - 1; i > serversStart; i--)
        {
            string t = lines[i].Trim();
            if (t.StartsWith("#") || t == "" || t.StartsWith("try") || t.StartsWith("[")) continue;
            if (t.Contains('=')) lines.RemoveAt(i);
        }

        // Find insertion point (before comments + try block, or before next section)
        int insertAt = serversEnd <= lines.Count ? serversEnd : lines.Count;
        for (int i = serversStart + 1; i < lines.Count; i++)
        {
            string t = lines[i].Trim();
            if (t.StartsWith("[") && t != "[servers]") { insertAt = i; break; }
            if (t.StartsWith("try") && t.Contains('='))
            {
                insertAt = i;
                while (insertAt > 0 && (lines[insertAt - 1].Trim().StartsWith("#") || lines[insertAt - 1].Trim() == ""))
                    insertAt--;
                break;
            }
        }

        // Insert new entries in reverse so they end up in the right order
        for (int i = serverList.Count - 1; i >= 0; i--)
            lines.Insert(insertAt, $"{serverList[i].Name} = \"{serverList[i].Address}\"");

        return RebuildTryList(string.Join('\n', lines), serverList.Select(s => s.Name).ToList());
    }

    private static string RebuildTryList(string toml, List<string> serverNames)
    {
        var match = Regex.Match(toml, @"\btry\s*=\s*\[([\s\S]*?)\]");
        if (!match.Success) return toml;

        string content = match.Groups[1].Value;

        // Preserve existing order for servers that are still present, append new ones at the end
        var existing = Regex.Matches(content, @"""([^""]+)""")
                            .Select(m => m.Groups[1].Value)
                            .Where(serverNames.Contains)
                            .ToList();
        foreach (string name in serverNames)
            if (!existing.Contains(name))
                existing.Add(name);

        string newContent = existing.Count > 0
            ? "\n" + string.Join(",\n", existing.Select(n => $"    \"{n}\"")) + "\n"
            : "";

        int start = match.Groups[1].Index;
        int len = match.Groups[1].Length;
        return toml.Substring(0, start) + newContent + toml.Substring(start + len);
    }

    private static string AddToTryList(string toml, string name)
    {
        var match = Regex.Match(toml, @"\btry\s*=\s*\[([\s\S]*?)\]");
        if (!match.Success) return toml;

        string content = match.Groups[1].Value;
        if (Regex.IsMatch(content, $@"""{Regex.Escape(name)}""")) return toml;

        string newContent;
        if (content.Contains('\n'))
        {
            string trimEnd = content.TrimEnd();
            newContent = trimEnd.Length > 0
                ? $"{trimEnd},\n    \"{name}\"\n"
                : $"\n    \"{name}\"\n";
        }
        else
        {
            newContent = content.Trim().Length > 0
                ? $"{content.TrimEnd()}, \"{name}\""
                : $"\"{name}\"";
        }

        int start = match.Groups[1].Index;
        int len = match.Groups[1].Length;
        return toml.Substring(0, start) + newContent + toml.Substring(start + len);
    }

    private static string RemoveFromTryList(string toml, string name)
    {
        var match = Regex.Match(toml, @"\btry\s*=\s*\[([\s\S]*?)\]");
        if (!match.Success) return toml;

        string content = match.Groups[1].Value;
        string escaped = Regex.Escape(name);
        if (!Regex.IsMatch(content, $@"""{escaped}""")) return toml;

        // Remove the line(s) containing "name", then strip any orphaned trailing comma
        var contentLines = new List<string>(content.Split('\n'));
        contentLines.RemoveAll(l => Regex.IsMatch(l, $@"""{escaped}"""));
        string newContent = string.Join('\n', contentLines);
        // Remove trailing comma left on the last entry (e.g. "lobby", → "lobby")
        newContent = Regex.Replace(newContent, @",(\s*\n?\s*)$", "$1", RegexOptions.Multiline);
        // Also fix ",  ]" edge-case from single-line format
        newContent = Regex.Replace(newContent, @",(\s*$)", "$1");

        int start = match.Groups[1].Index;
        int len = match.Groups[1].Length;
        return toml.Substring(0, start) + newContent + toml.Substring(start + len);
    }
}
