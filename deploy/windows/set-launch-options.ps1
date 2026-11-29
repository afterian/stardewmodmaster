# Stardew Mod Master - set Stardew Valley's Steam Launch Options on this PC
# (the Windows twin of deploy/deck/set_launch_options.py).
#
# Usage: set-launch-options.ps1 -Options '<launch options>' [-SteamPath <Steam folder>] [-File <localconfig.vdf> ...]
# Without -File it edits every Steam account's userdata\<id>\config\localconfig.vdf.
# Steam must be fully closed (it rewrites localconfig.vdf on exit).
# Keeps a backup next to each file: localconfig.vdf.stardew-modmaster.bak
# Keep this file ASCII only: Windows PowerShell 5.1 reads scripts without a BOM as ANSI.
param(
  [Parameter(Mandatory = $true)][string]$Options,
  [string]$SteamPath,
  [string[]]$File
)
$ErrorActionPreference = "Stop"

if (-not ("SmmVdf" -as [type])) {
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

// Steam's text VDF: "key" "value" pairs and "key" { ... } blocks.
// The file is read and written byte for byte (Latin-1), so nothing else in it changes.
// C# 5 only: Windows PowerShell 5.1 compiles this with the old compiler.
public static class SmmVdf
{
    public class Node { public string Key; public string Value; public List<Node> Children; }

    static readonly Encoding Latin1 = Encoding.GetEncoding(28591);

    static bool IsSpace(char c) { return c == ' ' || c == '\t' || c == '\r' || c == '\n' || c == '\f' || c == '\v'; }

    // Tokens: "{", "}", or "s" followed by the string (escapes kept exactly as Steam wrote them).
    static List<string> Tokenize(string t)
    {
        var toks = new List<string>();
        int i = 0, n = t.Length;
        while (i < n)
        {
            char c = t[i];
            if (IsSpace(c)) { i++; }
            else if (c == '/' && i + 1 < n && t[i + 1] == '/') { int j = t.IndexOf('\n', i); i = j < 0 ? n : j; }
            else if (c == '{' || c == '}') { toks.Add(c.ToString()); i++; }
            else if (c == '"')
            {
                i++;
                var sb = new StringBuilder();
                while (i < n && t[i] != '"')
                {
                    if (t[i] == '\\' && i + 1 < n) { sb.Append(t, i, 2); i += 2; }
                    else { sb.Append(t[i]); i++; }
                }
                i++;
                toks.Add("s" + sb.ToString());
            }
            else
            {
                int j = i;
                while (j < n && !IsSpace(t[j]) && t[j] != '{' && t[j] != '}' && t[j] != '"') j++;
                toks.Add("s" + t.Substring(i, j - i));
                i = j;
            }
        }
        return toks;
    }

    static List<Node> Block(List<string> toks, ref int pos)
    {
        var items = new List<Node>();
        while (pos < toks.Count)
        {
            string t = toks[pos];
            if (t == "}") { pos++; return items; }
            if (t == "{") throw new FormatException("unexpected {");
            string key = t.Substring(1);
            pos++;
            if (pos >= toks.Count) throw new FormatException("key without a value: " + key);
            string v = toks[pos];
            pos++;
            if (v == "{") items.Add(new Node { Key = key, Children = Block(toks, ref pos) });
            else if (v == "}") throw new FormatException("unexpected }");
            else items.Add(new Node { Key = key, Value = v.Substring(1) });
        }
        return items;
    }

    static void Dump(List<Node> items, int depth, StringBuilder sb)
    {
        string tab = new string('\t', depth);
        foreach (var kv in items)
        {
            if (kv.Children != null)
            {
                sb.Append(tab).Append('"').Append(kv.Key).Append("\"\n").Append(tab).Append("{\n");
                Dump(kv.Children, depth + 1, sb);
                sb.Append(tab).Append("}\n");
            }
            else
            {
                sb.Append(tab).Append('"').Append(kv.Key).Append("\"\t\t\"").Append(kv.Value).Append("\"\n");
            }
        }
    }

    static List<Node> Child(List<Node> items, string key)
    {
        foreach (var kv in items)
            if (kv.Children != null && string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase))
                return kv.Children;
        var made = new List<Node>();
        items.Add(new Node { Key = key, Children = made });
        return made;
    }

    static List<Node> App(List<Node> root, string appId)
    {
        var store = Child(root, "UserLocalConfigStore");
        var apps = Child(Child(Child(Child(store, "Software"), "Valve"), "Steam"), "apps");
        return Child(apps, appId);
    }

    static List<Node> Load(string path)
    {
        int pos = 0;
        return Block(Tokenize(Latin1.GetString(File.ReadAllBytes(path))), ref pos);
    }

    // The new value, escaped the way Steam writes it, as UTF-8 bytes in a Latin-1 string.
    static string Encode(string s)
    {
        return Latin1.GetString(Encoding.UTF8.GetBytes(s.Replace("\\", "\\\\").Replace("\"", "\\\"")));
    }

    static string Decode(string s)
    {
        return Encoding.UTF8.GetString(Latin1.GetBytes(s)).Replace("\\\"", "\"").Replace("\\\\", "\\");
    }

    public static void SetLaunchOptions(string path, string appId, string options)
    {
        var root = Load(path);
        var app = App(root, appId);
        string value = Encode(options);
        bool done = false;
        foreach (var kv in app)
        {
            if (kv.Children == null && string.Equals(kv.Key, "LaunchOptions", StringComparison.OrdinalIgnoreCase))
            {
                kv.Value = value;
                done = true;
                break;
            }
        }
        if (!done) app.Add(new Node { Key = "LaunchOptions", Value = value });
        var sb = new StringBuilder();
        Dump(root, 0, sb);
        File.Copy(path, path + ".stardew-modmaster.bak", true);
        string tmp = path + ".tmp";
        File.WriteAllBytes(tmp, Latin1.GetBytes(sb.ToString()));
        File.Copy(tmp, path, true);
        File.Delete(tmp);
    }

    public static string GetLaunchOptions(string path, string appId)
    {
        foreach (var kv in App(Load(path), appId))
            if (kv.Children == null && string.Equals(kv.Key, "LaunchOptions", StringComparison.OrdinalIgnoreCase))
                return Decode(kv.Value);
        return null;
    }
}
'@
}

$AppId = "413150"  # Stardew Valley
if (-not $File) {
  if (-not $SteamPath) {
    $reg = Get-ItemProperty "HKCU:\Software\Valve\Steam" -ErrorAction SilentlyContinue
    if ($reg -and $reg.SteamPath) { $SteamPath = $reg.SteamPath -replace '/', '\' } else { $SteamPath = "C:\Program Files (x86)\Steam" }
  }
  $File = @(Get-ChildItem (Join-Path $SteamPath "userdata") -Directory -ErrorAction SilentlyContinue |
    ForEach-Object { Join-Path $_.FullName "config\localconfig.vdf" } | Where-Object { Test-Path $_ })
}
if (-not $File) { Write-Host "  No Steam account found on this PC."; exit 1 }

$ok = 0
foreach ($f in $File) {
  try {
    [SmmVdf]::SetLaunchOptions($f, $AppId, $Options)
    if ([SmmVdf]::GetLaunchOptions($f, $AppId) -ne $Options) { throw "the new value didn't read back" }
    $ok++
  } catch {
    Write-Host "  Couldn't update ${f}: $($_.Exception.Message)"
  }
}
Write-Host "  Launch Options set for $ok Steam account(s)."
if ($ok) { exit 0 } else { exit 1 }
