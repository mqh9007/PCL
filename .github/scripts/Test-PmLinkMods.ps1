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

# Populate the normal resource caches with a diamond and cycle. No network or disk writes.
$instanceFlags = [Reflection.BindingFlags]'Instance,Public,NonPublic'
$resource = $item.GetType()
$project = $launcher.GetType('PCL.ResourceProject', $true)
$projects = $project.GetField('Cache', $flags).GetValue($null)
$versions = $resource.GetField('ProjectFilesCache', $flags).GetValue($null)
$nodes = @{}
foreach ($id in 'A','B','C','D') {
    $file = [Activator]::CreateInstance($resource)
    $file.FileName = "$id.jar"
    $file.Id = $id
    $file.Hash = $id.ToLowerInvariant() * 40
    $file.Size = 42
    $file.GameVersions = $item.GameVersions
    $file.DownloadUrls = $item.DownloadUrls
    $file.ModLoaders = $item.ModLoaders
    $resource.GetField('SourcePlatform', $instanceFlags).SetValue($file, [PCLCS.ResourcePlatforms]::Modrinth)
    $resource.GetField('SourceProjectId', $instanceFlags).SetValue($file, $id)
    $nodes[$id] = $file
    $projects[$id] = [Runtime.Serialization.FormatterServices]::GetUninitializedObject($project)
    $list = [Activator]::CreateInstance($versions.GetType().GetGenericArguments()[1])
    $list.Add($file)
    $versions[$id] = $list
}
$required = $resource.GetField('RequiredProjects', $instanceFlags)
$required.GetValue($nodes.A).Add('B', '')
$required.GetValue($nodes.A).Add('C', '')
$required.GetValue($nodes.B).Add('D', 'D')
$required.GetValue($nodes.C).Add('D', '')
$required.GetValue($nodes.D).Add('A', '')
$planType = $mods.GetNestedType('InstallPlan', [Reflection.BindingFlags]::NonPublic)
$folder = [IO.Path]::Combine([IO.Path]::GetTempPath(), [guid]::NewGuid().ToString('N'))
$plan = [Activator]::CreateInstance($planType, @($folder, $game, [Threading.CancellationToken]::None))
$plan.Visit($nodes.A, $null)
$plan.Visit($nodes.B, $null)
if ($plan.Files.Count -ne 4 -or $plan.Files[0].Value.Id -ne 'D' -or $plan.Files[3].Value.Id -ne 'A') {
    throw 'Recursive or shared dependencies were not resolved correctly.'
}
$required.GetValue($nodes.B)['D'] = 'wrong-version'
$conflict = [Activator]::CreateInstance($planType, @($folder, $game, [Threading.CancellationToken]::None))
try {
    $conflict.Visit($nodes.B, $null)
    throw 'An incompatible version pin was ignored.'
} catch {
    if ($_.Exception.GetBaseException() -isnot [IO.IOException]) { throw }
}
