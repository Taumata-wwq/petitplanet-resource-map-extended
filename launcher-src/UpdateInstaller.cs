using System;
using System.Diagnostics;
using System.IO;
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
                if (fileCount <= 0 || !Directory.Exists(StagingDir(root)))
                {
                    error = "更新包尚未准备完成";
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
$ErrorActionPreference = 'SilentlyContinue'
$pidToWait = " + launcherPid + @"
$root = " + PsQuote(root) + @"
$stage = " + PsQuote(staging) + @"
$log = " + PsQuote(log) + @"
$exe = " + PsQuote(exe) + @"
$patch = " + PsQuote(patch) + @"
function Write-UpdateLog([string]$m) {
  try { Add-Content -LiteralPath $log -Value ('[' + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss') + '] ' + $m) -Encoding UTF8 } catch {}
}
Write-UpdateLog ('updater started, waiting pid=' + $pidToWait)
for ($i = 0; $i -lt 240; $i++) {
  if (-not (Get-Process -Id $pidToWait -ErrorAction SilentlyContinue)) { break }
  Start-Sleep -Milliseconds 250
}
Write-UpdateLog 'launcher exited'
Start-Sleep -Milliseconds 800
if (-not (Test-Path -LiteralPath $stage)) { Write-UpdateLog 'staging missing'; exit 1 }
$files = @(Get-ChildItem -LiteralPath $stage -Recurse -File -Force)
Write-UpdateLog ('copying ' + $files.Count + ' files')
$failed = New-Object System.Collections.Generic.List[string]
foreach ($f in $files) {
  $rel = $f.FullName.Substring($stage.Length).TrimStart([char]92)
  $dst = Join-Path $root $rel
  $dir = Split-Path -Parent $dst
  if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
  $ok = $false
  for ($try = 0; $try -lt 40; $try++) {
    try { Copy-Item -LiteralPath $f.FullName -Destination $dst -Force -ErrorAction Stop; $ok = $true; break } catch { Start-Sleep -Milliseconds 300 }
  }
  if (-not $ok) { $failed.Add($rel) }
}
Write-UpdateLog ('copy done, failed=' + $failed.Count)
if ($failed.Count -gt 0) { Write-UpdateLog ('failed files: ' + ($failed -join ', ')) }
if ($failed.Count -eq 0) {
  try { Remove-Item -LiteralPath $stage -Recurse -Force } catch {}
  try { Remove-Item -LiteralPath $patch -Force } catch {}
}
if (Test-Path -LiteralPath $exe) {
  Start-Sleep -Milliseconds 300
  Start-Process -FilePath $exe -WorkingDirectory $root
  Write-UpdateLog 'launcher restarted'
} else { Write-UpdateLog 'launcher exe missing' }
";
        }
    }
}
