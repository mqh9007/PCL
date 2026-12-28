$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework
foreach ($dependency in 'MeloongCore', 'MeloongCore.Wpf', 'Newtonsoft.Json', 'PCLCS') {
    [void][Reflection.Assembly]::LoadFrom((Resolve-Path "PCLCS/bin/$dependency.dll").Path)
}
$launcher = [Reflection.Assembly]::LoadFrom((Resolve-Path 'Plain Craft Launcher 2/obj/Release/Plain Craft Launcher 2.exe').Path)
$flags = [Reflection.BindingFlags]'Static,Public,NonPublic'
$page = $launcher.GetType('PCL.PageInstanceMod', $true)
$click = $launcher.GetType('PCL.MyButton', $true).GetEvent('Click').EventHandlerType.GetMethod('Invoke')
$handler = $page.GetMethod('CompleteLinkMods', [Reflection.BindingFlags]'Instance,NonPublic')
$expectedSignature = ($click.GetParameters().ParameterType.FullName -join ',')
$actualSignature = ($handler.GetParameters().ParameterType.FullName -join ',')
if ($handler.ReturnType -ne $click.ReturnType -or $actualSignature -cne $expectedSignature) {
    throw 'The link mod button handler does not match the MyButton.Click delegate.'
}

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
$panel.Measure([Windows.Size]::new(680, 800))
$panel.Arrange([Windows.Rect]::new(0, 0, 680, 800))
$heading = $panel.Children[2]
if ($heading.Text -ne 'Changes' -or $heading.FontSize -lt 19) {
    throw "Unexpected heading. Count $($panel.Children.Count) Text [$($heading.Text)] Size $($heading.FontSize) Type $($heading.GetType().Name)"
}
$bullet = $panel.Children[3].Children[1]
$text = [Windows.Documents.TextRange]::new($bullet.ContentStart, $bullet.ContentEnd).Text
if ($text -ne 'New and code' -or $bullet.FontSize -lt 17 -or $bullet.Inlines.FirstInline -isnot [Windows.Documents.Bold]) {
    throw "Unexpected bullet. Text [$text] Size $($bullet.FontSize) Type $($bullet.Inlines.FirstInline.GetType().Name)"
}
