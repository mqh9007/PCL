$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework
foreach ($dependency in 'MeloongCore', 'MeloongCore.Wpf', 'Newtonsoft.Json', 'PCLCS') {
    [void][Reflection.Assembly]::LoadFrom((Resolve-Path "PCLCS/bin/$dependency.dll").Path)
}
$launcher = [Reflection.Assembly]::LoadFrom((Resolve-Path 'Plain Craft Launcher 2/obj/Release/Plain Craft Launcher 2.exe').Path)
$page = $launcher.GetType('PCL.PageOtherTest', $true)
$flags = [Reflection.BindingFlags]'Static,Public,NonPublic'
$content = $page.GetMethod('LoadMessages', $flags).Invoke($null, $null)
$sizes = for ($index = 0; $index -lt $content.Cave.Length; $index++) { $content.Cave[$index].Length }
if (($sizes -join ',') -ne '100,105,100,100,100,100,100' -or
    $content.Clues.Length -ne 30 -or $content.Hints.Length -lt 26 -or ($content.Hints -match 'String::Format')) {
    throw "Invalid groups: $($sizes -join ',') clues=$($content.Clues.Length) hints=$($content.Hints.Length)"
}
$score = $page.GetMethod('DailyScore', $flags)
$values = foreach ($day in 0..365) {
    $arguments = @(([datetime]'2024-01-01').AddDays($day).PSObject.BaseObject, 'test-machine')
    $value = $score.Invoke($null, $arguments)
    if ($value -lt 0 -or $value -gt 100 -or $value -ne $score.Invoke($null, $arguments)) {
        throw 'Invalid or inconsistent daily score.'
    }
    $value
}
if (($values | Select-Object -Unique).Count -lt 2) { throw 'Daily score is constant.' }

# Only exercise the recursive helper inside an isolated temporary directory.
[string]$fixture = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($fixture)
try {
    $protected = @('WailaErrorOutput.txt', 'saves/world/level.dat', 'mods/test.jar',
                   'natives-windows-x86_64/test.dll', 'world/level.dat', 'game/options.txt')
    foreach ($relative in $protected + @('old/old.log')) {
        $target = Join-Path $fixture $relative
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
        [IO.File]::WriteAllText($target, 'test')
    }
    [void]$page.GetMethod('ClearTree', $flags).Invoke($null, @($fixture.PSObject.BaseObject))
    foreach ($relative in $protected) {
        if (![IO.File]::Exists((Join-Path $fixture $relative))) { throw "Removed protected file $relative" }
    }
    if ([IO.File]::Exists((Join-Path $fixture 'old/old.log'))) { throw 'Old log was not removed.' }
} finally {
    if ([IO.Directory]::Exists($fixture)) { [IO.Directory]::Delete($fixture, $true) }
}

$downloads = $page.GetMethod('DownloadsFolder', $flags).Invoke($null, $null)
if (![IO.Path]::IsPathRooted($downloads) -or !$downloads.EndsWith('\')) {
    throw 'The default Windows downloads folder is invalid.'
}
