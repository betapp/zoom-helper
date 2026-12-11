param(
    [string]$Output = (Join-Path $PSScriptRoot '..\build\Zoom-Phone-Helper.exe'),
    [switch]$Test
)

$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path -LiteralPath (Join-Path $framework 'csc.exe'))) {
    $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'
}
$compiler = Join-Path $framework 'csc.exe'
$wpf = Join-Path $framework 'WPF'
$references = @(
    (Join-Path $framework 'mscorlib.dll')
    (Join-Path $framework 'System.dll')
    (Join-Path $framework 'System.Core.dll')
    (Join-Path $framework 'System.Xaml.dll')
    (Join-Path $framework 'System.Xml.dll')
    (Join-Path $framework 'Accessibility.dll')
    (Join-Path $framework 'System.Runtime.Serialization.dll')
    (Join-Path $wpf 'WindowsBase.dll')
    (Join-Path $wpf 'PresentationCore.dll')
    (Join-Path $wpf 'PresentationFramework.dll')
    (Join-Path $wpf 'UIAutomationClient.dll')
    (Join-Path $wpf 'UIAutomationTypes.dll')
)
$compilerOptions = @('/nologo', '/noconfig', '/nostdlib+', '/optimize+', '/warnaserror+')
$resources = 'Theme.xaml','Directory.xaml','ContactDialog.xaml','ProfileDialog.xaml','StartupProfilePicker.xaml','ZoomScan.xaml','ZoomConflicts.xaml','Notice.xaml','Help.xaml','ReleaseInfo.xaml' | ForEach-Object {
    '/resource:' + (Join-Path $PSScriptRoot $_) + ',' + $_
}
$resources += 'en.po','de.po','ru.po','uk.po','es.po' | ForEach-Object {
    '/resource:' + (Join-Path $PSScriptRoot $_) + ',' + $_
}
$resources += '/resource:' + (Join-Path $PSScriptRoot '..\LICENSE') + ',LICENSE'
$sources = @(
    'Program.cs','Localize.cs','AppMenu.cs','DirectoryWindow.cs','ContactListView.cs'
    'Contacts.cs','ContactStore.cs','ProfileSettings.cs','AtomicFile.cs','DialogHost.cs','Editors.cs'
    'ZoomWindows.cs','ZoomAccessibility.cs','ZoomParticipantScan.cs','ZoomPhoneNumber.cs','ZoomParticipantRename.cs'
    'ZoomLegacyMenu.cs','ZoomScanPanel.cs','ZoomConflicts.cs','ZoomMatching.cs','ZoomLog.cs','ZoomMonitor.cs'
    'ZoomContactPresence.cs','ScreenPulse.cs','GitHubUpdate.cs','UpdateInstaller.cs','UpdatePrompt.cs','ReleaseInfoDialog.cs'
) | ForEach-Object { Join-Path $PSScriptRoot $_ }
$referenceArguments = $references | ForEach-Object { '/reference:' + $_ }

$buildFolder = Join-Path ([IO.Path]::GetTempPath()) ('zoom-helper-build-' + [Guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($buildFolder) | Out-Null
$core = Join-Path $buildFolder 'ZoomHelper.Core.exe'
$payload = Join-Path $buildFolder 'Payload.gz'
$metadata = Join-Path $buildFolder 'Metadata.cs'
try {
    if ($Test) {
        $testSources = Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'Tests') -Filter '*.cs' -File |
            ForEach-Object { $_.FullName }
        $testArguments = $compilerOptions + @('/target:exe', '/main:ZoomHelper.Tests.TestRunner', "/out:$core")
        & $compiler @testArguments @referenceArguments @resources @sources @testSources
        if ($LASTEXITCODE -ne 0) { throw "The test compiler exited with code $LASTEXITCODE." }
        & $core
        if ($LASTEXITCODE -ne 0) { throw 'One or more tests failed.' }
        return
    }

    $coreArguments = $compilerOptions + @('/target:winexe', '/nowin32manifest', "/out:$core")
    $coreArguments += $referenceArguments
    $coreArguments += $resources + $sources
    & $compiler @coreArguments
    if ($LASTEXITCODE -ne 0) { throw "The application compiler exited with code $LASTEXITCODE." }

    $bytes = [IO.File]::ReadAllBytes($core)
    $compressed = [IO.Compression.GZipStream]::new([IO.File]::Create($payload), [IO.Compression.CompressionLevel]::Optimal)
    try {
        $compressed.Write($bytes, 0, $bytes.Length)
    }
    finally {
        $compressed.Dispose()
    }

    $attributes = [IO.File]::ReadAllLines((Join-Path $PSScriptRoot 'Program.cs')) -match '^\[assembly:'
    [IO.File]::WriteAllLines($metadata, $attributes, [Text.UTF8Encoding]::new($true))
    $outputPath = [IO.Path]::GetFullPath($Output)
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($outputPath)) | Out-Null
    $launcherArguments = $compilerOptions + @(
        '/target:winexe'
        ('/out:' + $outputPath)
        ('/win32manifest:' + (Join-Path $PSScriptRoot 'app.manifest'))
        ('/win32icon:' + (Join-Path $PSScriptRoot 'App.ico'))
        ('/reference:' + (Join-Path $framework 'mscorlib.dll'))
        ('/reference:' + (Join-Path $framework 'System.dll'))
        "/resource:$payload,ZoomHelper.Payload,private"
        (Join-Path $PSScriptRoot 'Launcher.cs')
        $metadata
    )
    & $compiler @launcherArguments
    if ($LASTEXITCODE -ne 0) { throw "The launcher compiler exited with code $LASTEXITCODE." }
}
finally {
    [IO.File]::Delete($core)
    [IO.File]::Delete($payload)
    [IO.File]::Delete($metadata)
    [IO.Directory]::Delete($buildFolder)
}
Get-Item -LiteralPath $outputPath
