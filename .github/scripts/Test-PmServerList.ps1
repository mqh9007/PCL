$ErrorActionPreference = 'Stop'
Add-Type -Path (Resolve-Path 'PCLCS/bin/fNbt.dll').Path
[void][Reflection.Assembly]::LoadFrom((Resolve-Path 'PCLCS/bin/PCLCS.dll').Path)
if ($env:PM_DEFAULT_SERVERS) {
    $validation = [PCLCS.McServerList]::Validate($env:PM_DEFAULT_SERVERS)
    if ($validation) { throw "Invalid PCL_DEFAULT_SERVERS variable. $validation" }
}

$root = Join-Path ([IO.Path]::GetTempPath()) ([Guid]::NewGuid().ToString('N'))
$path = Join-Path $root 'servers.dat'
$unicodeName = [string][char]0x670D + [char]0x52A1 + [char]::ConvertFromUtf32(0x1F680)
try {
    New-Item -ItemType Directory -Path $root | Out-Null
    $packDirectory = Join-Path $root 'config/yosbr'
    New-Item -ItemType Directory -Path $packDirectory -Force | Out-Null
    $defaults = Join-Path $packDirectory 'servers.dat'
    $doc = [fNbt.NbtFile]::new([fNbt.NbtCompound]::new(''))
    $doc.RootTag.Add([fNbt.NbtString]::new('pack', 'fixture'))
    $list = [fNbt.NbtList]::new('servers', [fNbt.NbtTagType]::Compound)
    $original = [fNbt.NbtCompound]::new()
    $original.Add([fNbt.NbtString]::new('name', 'My saved server'))
    $original.Add([fNbt.NbtString]::new('ip', 'play.example.net'))
    $original.Add([fNbt.NbtByte]::new('acceptTextures', 1))
    $list.Add($original)
    $doc.RootTag.Add($list)
    [void]$doc.SaveToFile($defaults, [fNbt.NbtCompression]::GZip)
    $defaultsHash = (Get-FileHash -LiteralPath $defaults).Hash

    $inputList = "Duplicate:PLAY.EXAMPLE.NET:25565,$($unicodeName):[2001:db8::1]:25570"
    if ([PCLCS.McServerList]::AddMissing($root, $inputList) -ne 1) { throw 'New server was not added exactly once.' }
    if ((Get-FileHash -LiteralPath $defaults).Hash -ne $defaultsHash) { throw 'Pack defaults were changed.' }
    $result = [fNbt.NbtFile]::new($path)
    $servers = $result.RootTag['servers']
    if ($result.FileCompression -ne [fNbt.NbtCompression]::GZip -or $result.RootTag['pack'].Value -ne 'fixture' -or
        $servers.Count -ne 2 -or $servers[0]['name'].Value -ne 'My saved server' -or $servers[0]['acceptTextures'].Value -ne 1 -or
        $servers[1]['name'].Value -cne $unicodeName -or $servers[1]['ip'].Value -ne '[2001:db8::1]:25570') {
        throw 'Server list or existing Java NBT settings were changed unexpectedly.'
    }
    $hash = (Get-FileHash -LiteralPath $path).Hash
    if ([PCLCS.McServerList]::AddMissing($root, $inputList) -ne 0 -or (Get-FileHash -LiteralPath $path).Hash -ne $hash) {
        throw 'A repeated launch duplicated entries or rewrote the file.'
    }
    if ([PCLCS.McServerList]::AddMissing($root, 'Replacement test:other.example.net:25570') -ne 1) {
        throw 'Adding entries to an existing servers.dat failed.'
    }
    if (![PCLCS.McServerList]::Validate('Invalid:example.net:99999')) { throw 'An invalid port was accepted.' }

    [IO.File]::WriteAllBytes($path, [byte[]]@(10, 0, 0, 9))
    $corruptHash = (Get-FileHash -LiteralPath $path).Hash
    $rejected = $false
    try { [void][PCLCS.McServerList]::AddMissing($root, $inputList) } catch { $rejected = $true }
    if (!$rejected -or (Get-FileHash -LiteralPath $path).Hash -ne $corruptHash) { throw 'A damaged server list was overwritten.' }
    Write-Output 'Server list import, deduplication, atomic replacement, and corrupt-file handling passed.'
} finally {
    Remove-Item -LiteralPath $root -Recurse -Force -ErrorAction SilentlyContinue
}
