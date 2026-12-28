param(
    [Parameter(Mandatory)][string] $Launcher,
    [Parameter(Mandatory)][string] $Version
)

$ErrorActionPreference = 'Stop'
$launcherPath = (Resolve-Path -LiteralPath $Launcher).Path
$launcherName = 'Plain Craft Launcher 2.exe'
$tagParts = $Version -split '-pm-', 2
$nextVersion = "$($tagParts[0])-pm-$([int]$tagParts[1] + 1)"
$work = Join-Path ([IO.Path]::GetTempPath()) ([Guid]::NewGuid().ToString('N'))
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'

function New-UpdateFixture($Folder, $ProductVersion) {
    New-Item -ItemType Directory -Path $Folder -Force | Out-Null
    $source = Join-Path $Folder 'fixture.cs'
    $exe = Join-Path $Folder $launcherName
    @"
using System;
using System.IO;
using System.Reflection;
[assembly: AssemblyInformationalVersion("$ProductVersion")]
internal static class Program {
    private static void Main(string[] args) {
        if (args.Length != 3 || args[1] != "--pm-update-result") return;
        string stage = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, args[2]);
        if (File.Exists(Path.Combine(stage, "error.txt")))
            File.WriteAllText(Path.Combine(stage, "test-restored"), "");
        else if (!File.Exists(Path.Combine(stage, "test-fail")))
            File.WriteAllText(Path.Combine(stage, "started"), "");
    }
}
"@ | Set-Content -LiteralPath $source -Encoding UTF8
    & $compiler /nologo /target:winexe "/out:$exe" $source
    if ($LASTEXITCODE -ne 0) { throw 'Failed to compile updater fixture.' }
    return $exe
}

try {
    $old = New-UpdateFixture (Join-Path $work 'old') $Version
    $new = New-UpdateFixture (Join-Path $work 'new') $nextVersion
    $oldHash = (Get-FileHash -LiteralPath $old).Hash
    $newHash = (Get-FileHash -LiteralPath $new).Hash

    foreach ($scenario in @('install', 'rollback', 'reject-digest')) {
        $install = Join-Path $work $scenario
        $stage = Join-Path $install ('.pcl-pm-update-' + [Guid]::NewGuid().ToString('N'))
        $incoming = Join-Path $stage 'incoming'
        New-Item -ItemType Directory -Path $incoming -Force | Out-Null
        $target = Join-Path $install $launcherName
        $helper = Join-Path $stage $launcherName
        Copy-Item -LiteralPath $old -Destination $target
        Copy-Item -LiteralPath $launcherPath -Destination $helper
        Copy-Item -LiteralPath $new -Destination (Join-Path $incoming $launcherName)
        $digest = if ($scenario -eq 'reject-digest') { '0' * 64 } else { $newHash }
        @{
            version = $nextVersion
            notes = 'Test release notes'
            size = (Get-Item -LiteralPath $new).Length
            digest = $digest
            previous = $oldHash
        } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $stage 'update.json') -Encoding utf8NoBOM
        if ($scenario -eq 'rollback') { New-Item -ItemType File -Path (Join-Path $stage 'test-fail') | Out-Null }

        # 用已退出的进程模拟启动器先于更新助手退出。
        $parent = Start-Process -FilePath $old -PassThru
        $parent.WaitForExit()
        $updater = Start-Process -FilePath $helper -WorkingDirectory $install -ArgumentList '--pm-apply-update', $parent.Id, '1' -PassThru
        if (!$updater.WaitForExit(20000)) {
            $updater.Kill()
            throw "Updater timed out in scenario '$scenario'."
        }
        $expectedHash = if ($scenario -eq 'install') { $newHash } else { $oldHash }
        $marker = Join-Path $stage $(if ($scenario -eq 'install') { 'started' } else { 'test-restored' })
        for ($attempt = 0; $attempt -lt 25 -and !(Test-Path -LiteralPath $marker); $attempt++) {
            Start-Sleep -Milliseconds 200
        }
        if (!(Test-Path -LiteralPath $marker) -or (Get-FileHash -LiteralPath $target).Hash -ne $expectedHash) {
            $errorPath = Join-Path $stage 'error.txt'
            $detail = if (Test-Path -LiteralPath $errorPath) { Get-Content -Raw -LiteralPath $errorPath }
            throw "Updater failed scenario '$scenario'. $detail"
        }
        if ($scenario -eq 'rollback' -and !(Get-Content -LiteralPath (Join-Path $stage 'error.txt')).Contains('未能完成启动')) {
            throw 'Rollback did not exercise the post-replacement startup failure.'
        }
        if ($scenario -eq 'reject-digest' -and !(Get-Content -LiteralPath (Join-Path $stage 'error.txt')).Contains('SHA-256')) {
            throw 'Package was not rejected by the digest check.'
        }
        Write-Output "Passed PM update scenario '$scenario'."
    }
}
finally {
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
