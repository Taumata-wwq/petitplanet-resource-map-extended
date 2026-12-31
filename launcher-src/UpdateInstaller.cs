using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace PetitPlanetMap
{
    internal static class UpdateInstaller
    {
        public static string StagingDir(string root)
        {
            return Path.Combine(root, "state", "update", "staging");
        }

        public static string ManifestPath(string root)
        {
            return Path.Combine(root, "state", "update", "manifest.json");
        }

        public static bool ReadManifest(string root, out string version, out int fileCount, out string error)
        {
            version = null;
            fileCount = 0;
            error = null;
            try
            {
                string path = ManifestPath(root);
                if (!File.Exists(path))
                {
                    error = "未找到已准备的更新包";
                    return false;
                }
                var doc = Json.Parse(File.ReadAllText(path, Encoding.UTF8));
                if (doc == null)
                {
                    error = "更新清单无效";
                    return false;
                }
                version = Json.GetString(doc, "version") ?? "";
                fileCount = Json.GetInt(doc, "file_count", 0);
                string staging = StagingDir(root);
                if (string.IsNullOrWhiteSpace(version) || fileCount <= 0 || !Directory.Exists(staging))
                {
                    error = "更新包尚未准备完成";
                    return false;
                }
                var files = Json.GetArray(doc, "files");
                if (files == null || files.Length != fileCount)
                {
                    error = "更新清单文件列表不完整";
                    return false;
                }
                string stagingFull = Path.GetFullPath(staging).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                char[] invalidChars = { ':', '*', '?', '"', '<', '>', '|' };
                foreach (var item in files)
                {
                    string rel = item as string;
                    if (string.IsNullOrWhiteSpace(rel) || Path.IsPathRooted(rel) || rel.IndexOf('\0') >= 0)
                    {
                        error = "更新清单包含非法路径";
                        return false;
                    }
                    if (rel.IndexOfAny(invalidChars) >= 0)
                    {
                        error = "更新清单包含非法路径";
                        return false;
                    }
                    string normalized = rel.Replace('/', '\\').Trim();
                    string[] parts = normalized.Split('\\');
                    if (parts.Length == 0)
                    {
                        error = "更新清单包含非法路径";
                        return false;
                    }
                    foreach (string part in parts)
                    {
                        if (string.IsNullOrEmpty(part) || part == "." || part == ".." || part != part.TrimEnd(' ', '.'))
                        {
                            error = "更新清单包含非法路径";
                            return false;
                        }
                    }
                    if (!seen.Add(normalized))
                    {
                        error = "更新清单包含重复文件";
                        return false;
                    }
                    string src = Path.GetFullPath(Path.Combine(stagingFull, normalized));
                    if (!src.StartsWith(stagingFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !File.Exists(src))
                    {
                        error = "更新文件尚未准备完整，请重新下载";
                        return false;
                    }
                }
                string expectedSha = Json.GetString(doc, "sha256");
                if (!string.IsNullOrWhiteSpace(expectedSha))
                {
                    string patch = Path.Combine(root, "state", "update", "patch.zip");
                    if (!File.Exists(patch))
                    {
                        error = "更新补丁包缺失，请重新下载";
                        return false;
                    }
                    string actualSha;
                    using (var sha = SHA256.Create())
                    using (var stream = File.OpenRead(patch))
                    {
                        actualSha = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                    }
                    if (!string.Equals(actualSha, expectedSha.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        error = "更新包校验失败，请重新下载";
                        return false;
                    }
                }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static bool Launch(string root, int launcherPid, string staging, out string error)
        {
            error = null;
            try
            {
                string script = BuildPowerShellScript(launcherPid, root, staging);
                string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
                var psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -EncodedCommand " + encoded,
                    WorkingDirectory = root,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                var proc = Process.Start(psi);
                if (proc == null)
                {
                    error = "无法启动更新程序";
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        internal static string PsQuote(string value)
        {
            return "'" + (value ?? "").Replace("'", "''") + "'";
        }

        internal static string BuildPowerShellScript(int launcherPid, string root, string staging)
        {
            string log = Path.Combine(root, "state", "update", "update.log");
            string exe = Path.Combine(root, "PetitPlanetMap.exe");
            string patch = Path.Combine(root, "state", "update", "patch.zip");
            return @"
$ErrorActionPreference = 'Stop'
$pidToWait = " + launcherPid + @"
$root = " + PsQuote(root) + @"
$stage = " + PsQuote(staging) + @"
$log = " + PsQuote(log) + @"
$exe = " + PsQuote(exe) + @"
$patch = " + PsQuote(patch) + @"
$manifestPath = Join-Path $root 'state\update\manifest.json'
$backup = Join-Path $root 'state\update\backup'
function Write-UpdateLog([string]$m) {
  try { Add-Content -LiteralPath $log -Value ('[' + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss') + '] ' + $m) -Encoding UTF8 } catch {}
}
function Restart-Launcher {
  try {
    if (Test-Path -LiteralPath $exe -PathType Leaf) {
      Start-Sleep -Milliseconds 300
      $p = Start-Process -FilePath $exe -WorkingDirectory $root -PassThru -ErrorAction Stop
      if ($null -eq $p) { Write-UpdateLog 'launcher restart failed: no process' } else { Write-UpdateLog 'launcher restarted' }
    } else { Write-UpdateLog 'launcher exe missing' }
  } catch { Write-UpdateLog ('launcher restart failed: ' + $_.Exception.Message) }
}
function Fail-Update([string]$m, [bool]$restart) {
  Write-UpdateLog ('FAILED: ' + $m)
  if ($restart) { Restart-Launcher }
  exit 1
}
Write-UpdateLog ('updater started, waiting pid=' + $pidToWait)
for ($i = 0; $i -lt 240; $i++) {
  if (-not (Get-Process -Id $pidToWait -ErrorAction SilentlyContinue)) { break }
  Start-Sleep -Milliseconds 250
}
if (Get-Process -Id $pidToWait -ErrorAction SilentlyContinue) {
  Write-UpdateLog 'timeout waiting launcher; nothing changed'
  exit 1
}
Write-UpdateLog 'launcher exited'
Start-Sleep -Milliseconds 800
if (-not (Test-Path -LiteralPath $stage -PathType Container)) { Fail-Update 'staging missing' $true }
try {
  $manifest = Get-Content -LiteralPath $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
} catch { Fail-Update ('manifest read failed: ' + $_.Exception.Message) $true }
$expected = 0
try { $expected = [int]$manifest.file_count } catch { $expected = 0 }
$list = @()
if ($null -ne $manifest.files) { $list = @($manifest.files | ForEach-Object { [string]$_ }) }
if ($expected -le 0 -or $list.Count -ne $expected) { Fail-Update 'manifest file list invalid' $true }
if ($manifest.sha256) {
  if (-not (Test-Path -LiteralPath $patch -PathType Leaf)) { Fail-Update 'patch missing' $true }
  try {
    $actualHash = (Get-FileHash -LiteralPath $patch -Algorithm SHA256).Hash.ToLowerInvariant()
  } catch { Fail-Update ('patch hash failed: ' + $_.Exception.Message) $true }
  if ($actualHash -ne ([string]$manifest.sha256).ToLowerInvariant()) { Fail-Update 'patch checksum mismatch' $true }
}
$rootFull = [IO.Path]::GetFullPath($root).TrimEnd('\')
$stageFull = [IO.Path]::GetFullPath($stage).TrimEnd('\')
$seen = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
$items = New-Object System.Collections.ArrayList
foreach ($relRaw in $list) {
  $rel = ([string]$relRaw).Replace('/', '\')
  if ([string]::IsNullOrWhiteSpace($rel)) { Fail-Update 'invalid manifest path' $true }
  if ([IO.Path]::IsPathRooted($rel) -or $rel -match '(^|\\)\.\.?(\\|$)' -or $rel -match '[:*?""<>|]') { Fail-Update ('invalid manifest path: ' + $rel) $true }
  if (-not $seen.Add($rel)) { Fail-Update ('duplicate manifest path: ' + $rel) $true }
  $src = [IO.Path]::GetFullPath((Join-Path $stageFull $rel))
  $dst = [IO.Path]::GetFullPath((Join-Path $rootFull $rel))
  if (-not $src.StartsWith($stageFull + '\', [StringComparison]::OrdinalIgnoreCase)) { Fail-Update ('staging path escape: ' + $rel) $true }
  if (-not $dst.StartsWith($rootFull + '\', [StringComparison]::OrdinalIgnoreCase)) { Fail-Update ('install path escape: ' + $rel) $true }
  if (-not (Test-Path -LiteralPath $src -PathType Leaf)) { Fail-Update ('staged file missing: ' + $rel) $true }
  [void]$items.Add([pscustomobject]@{ Rel = $rel; Src = $src; Dst = $dst })
}
if ($items.Count -le 0) { Fail-Update 'manifest has no files' $true }
if (Test-Path -LiteralPath $backup) {
  try { Remove-Item -LiteralPath $backup -Recurse -Force -ErrorAction Stop } catch { Fail-Update ('backup cleanup failed: ' + $_.Exception.Message) $true }
}
try { New-Item -ItemType Directory -Path $backup -Force -ErrorAction Stop | Out-Null } catch { Fail-Update ('backup dir failed: ' + $_.Exception.Message) $true }
$hadOriginal = @{}
foreach ($it in $items) {
  if (Test-Path -LiteralPath $it.Dst -PathType Leaf) {
    $b = Join-Path $backup $it.Rel
    $bd = Split-Path -Parent $b
    try {
      if (-not (Test-Path -LiteralPath $bd)) { New-Item -ItemType Directory -Path $bd -Force -ErrorAction Stop | Out-Null }
      Copy-Item -LiteralPath $it.Dst -Destination $b -Force -ErrorAction Stop
    } catch { Fail-Update ('backup failed: ' + $it.Rel) $true }
    $hadOriginal[$it.Rel] = $true
  } else { $hadOriginal[$it.Rel] = $false }
}
$attempted = New-Object System.Collections.ArrayList
$failed = New-Object System.Collections.Generic.List[string]
foreach ($it in $items) {
  [void]$attempted.Add($it)
  $dir = Split-Path -Parent $it.Dst
  $ok = $false
  try {
    if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Path $dir -Force -ErrorAction Stop | Out-Null }
  } catch { $failed.Add($it.Rel); break }
  for ($try = 0; $try -lt 40; $try++) {
    try { Copy-Item -LiteralPath $it.Src -Destination $it.Dst -Force -ErrorAction Stop; $ok = $true; break } catch { Start-Sleep -Milliseconds 300 }
  }
  if (-not $ok) { $failed.Add($it.Rel); break }
}
if ($failed.Count -gt 0) {
  Write-UpdateLog ('copy failed: ' + ($failed -join ', ') + '; rolling back')
  $rollbackFailed = New-Object System.Collections.Generic.List[string]
  foreach ($it in $attempted) {
    try {
      if ($hadOriginal[$it.Rel]) {
        $b = Join-Path $backup $it.Rel
        Copy-Item -LiteralPath $b -Destination $it.Dst -Force -ErrorAction Stop
      } else {
        if (Test-Path -LiteralPath $it.Dst -PathType Leaf) { Remove-Item -LiteralPath $it.Dst -Force -ErrorAction Stop }
      }
    } catch { $rollbackFailed.Add($it.Rel) }
  }
  if ($rollbackFailed.Count -eq 0) { Write-UpdateLog 'rollback complete' } else { Write-UpdateLog ('rollback failed: ' + ($rollbackFailed -join ', ')) }
  try { Remove-Item -LiteralPath $backup -Recurse -Force -ErrorAction Stop } catch {}
  try { Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction Stop } catch {}
  try { Remove-Item -LiteralPath $patch -Force -ErrorAction Stop } catch {}
  try { Remove-Item -LiteralPath $manifestPath -Force -ErrorAction Stop } catch {}
  Restart-Launcher
  exit 1
}
Write-UpdateLog ('copy done, files=' + $items.Count)
try { Remove-Item -LiteralPath $backup -Recurse -Force -ErrorAction Stop } catch {}
try { Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction Stop } catch {}
try { Remove-Item -LiteralPath $patch -Force -ErrorAction Stop } catch {}
try { Remove-Item -LiteralPath $manifestPath -Force -ErrorAction Stop } catch {}
Restart-Launcher
";
        }
    }
}
