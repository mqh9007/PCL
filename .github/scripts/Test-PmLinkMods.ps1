$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework
foreach ($dependency in 'MeloongCore', 'MeloongCore.Wpf', 'Newtonsoft.Json', 'PCLCS') {
    [void][Reflection.Assembly]::LoadFrom((Resolve-Path "PCLCS/bin/$dependency.dll").Path)
}
$launcher = [Reflection.Assembly]::LoadFrom((Resolve-Path 'Plain Craft Launcher 2/obj/Release/Plain Craft Launcher 2.exe').Path)
$flags = [Reflection.BindingFlags]'Static,Public,NonPublic'
$mods = $launcher.GetType('PCL.PmLinkMods', $true)
$names = $mods.GetMethod('NameKey', $flags)
foreach ($name in 'Ping Wheel', 'ping-wheel', 'PingWheel [Fabric]') {
    if ($names.Invoke($null, @($name)) -cne 'pingwheel') { throw 'Project name matching failed.' }
}
if ($names.Invoke($null, @('Better Ping Display')) -cne 'betterpingdisplay') { throw 'Multiword name matching failed.' }
$expectedList = ([string]$env:PM_LINK_MOD_LIST) -replace '\r\n?|\n', ','
if ($mods.GetField('DefaultList', $flags).GetValue($null) -cne $expectedList) { throw 'Incorrect embedded mod list.' }
if ($expectedList.Trim()) { Write-Output 'Preset list configured.' } else { Write-Output 'Empty preset list.' }

$compatible = $mods.GetMethod('IsCompatible', $flags)
$game = [PCLCS.McVersion]::new('1.20.1', $true)
$game.ModLoaderVersions.Add([PCLCS.ModLoaders]::Fabric, '0.16.0')
$item = [Activator]::CreateInstance($launcher.GetType('PCL.ResourceVersion', $true))
$item.ModLoaders = [PCLCS.ModLoaders]::Fabric
$item.GameVersions = [Collections.Generic.List[string]]::new()
$item.GameVersions.Add('1.20.1')
$item.DownloadUrls = [Collections.Generic.List[string]]::new()
$item.DownloadUrls.Add('https://example.com/example.jar')
$item.FileName = 'example.jar'
$item.Hash = 'a' * 40
$item.Size = 42
if (!$compatible.Invoke($null, @($item, $game))) { throw 'Compatible file was rejected.' }
$item.ModLoaders = [PCLCS.ModLoaders]::Forge
if ($compatible.Invoke($null, @($item, $game))) { throw 'Wrong loader was accepted.' }
$item.ModLoaders = [PCLCS.ModLoaders]::Fabric
$item.GameVersions[0] = '1.20.2'
if ($compatible.Invoke($null, @($item, $game))) { throw 'Wrong game version was accepted.' }
$item.GameVersions[0] = '1.20.1'
$item.FileName = '../outside.jar'
if ($compatible.Invoke($null, @($item, $game))) { throw 'Invalid file name was accepted.' }

$view = $launcher.GetType('PCL.PmNotesView', $true).GetMethod('Create', $flags)
$panel = $view.Invoke($null, @('Updated', '1.0.0.0-pm-2', "## Changes`n- **New** and ``code``"))
if ($panel.Children[2].Text -ne 'Changes' -or $panel.Children[2].FontSize -lt 19) { throw 'Heading was not rendered.' }
$bullet = $panel.Children[3].Children[1]
if ($bullet.Text -ne 'New and code' -or $bullet.FontSize -lt 17) { throw 'List or inline formatting failed.' }
