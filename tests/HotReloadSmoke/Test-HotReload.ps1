#Requires -Version 7.4
# Run after dotnet build tests/MewUI.Headless.Test -c Debug -f net10.0, with the .NET 10 SDK installed.
# All edits happen in a fresh copy, outside the repository and dotnet watch's obj/bin exclusions.
$ErrorActionPreference = 'Stop'
$assemblies = Join-Path $PSScriptRoot '../MewUI.Headless.Test/bin/Debug/net10.0'
if (!(Test-Path -LiteralPath (Join-Path $assemblies 'Aprillz.MewUI.Headless.dll'))) {
    throw 'Build tests/MewUI.Headless.Test in Debug for net10.0 first.'
}

function Wait-ProbeLine([string]$Path, [string]$Pattern, [int]$Count = 1) {
    $deadline = [DateTime]::UtcNow.AddSeconds(75)
    do {
        $lines = @(Select-String -LiteralPath $Path -Pattern $Pattern)
        if ($lines.Count -ge $Count) { return $lines[$Count-1].Line }
        if ($watch.HasExited -or (Select-String -LiteralPath $stderr -Pattern 'Unhandled exception|Build failed|Exited with error')) { break }
        Start-Sleep -Milliseconds 150
    } while ([DateTime]::UtcNow -lt $deadline)
    throw "Missing probe output '$Pattern' (occurrence $Count)."
}

$trial = [IO.Directory]::CreateTempSubdirectory('MewUI-HotReload-')
$watch = $null
try {
    $dir = $trial.FullName
    $stdout = Join-Path $dir 'out.log'
    $stderr = Join-Path $dir 'err.log'
    $program = Join-Path $dir 'Program.cs'
    $source = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'Program.cs')
    [IO.File]::WriteAllText($program, $source)
    $lib = New-Item -ItemType Directory -Path (Join-Path $dir 'lib')
    Get-ChildItem -LiteralPath $assemblies -Filter 'Aprillz.*.dll' -Exclude '*.Test.dll' |
        Copy-Item -Destination $lib.FullName
    '{"sdk":{"version":"10.0.100","rollForward":"latestFeature"}}' | Set-Content -LiteralPath (Join-Path $dir 'global.json')
    @'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <RestoreSources>$(MSBuildThisFileDirectory)lib</RestoreSources>
  </PropertyGroup>
  <ItemGroup>
    <Reference Include="lib/*.dll" />
  </ItemGroup>
</Project>
'@ | Set-Content -LiteralPath (Join-Path $dir 'Probe.csproj')

    $options = @{
        FilePath = 'dotnet'
        ArgumentList = 'watch', '--verbose', '--non-interactive', 'run'
        WorkingDirectory = $dir
        Environment = @{ DOTNET_CLI_UI_LANGUAGE = 'en-US'; DOTNET_WATCH_SUPPRESS_LAUNCH_BROWSER = '1' }
        RedirectStandardOutput = $stdout
        RedirectStandardError = $stderr
        PassThru = $true
    }
    if ($IsWindows) { $options.WindowStyle = 'Hidden' }
    $watch = Start-Process @options
    $first = Wait-ProbeLine $stdout '^PASS 0 '
    Write-Output $first
    $processId = [regex]::Match($first, 'pid=\d+').Value
    # The app can be ready before the SDK has attached the file watcher.
    Wait-ProbeLine $stderr 'Waiting for changes' | Out-Null

    $edits = @(
        @('Submit() => 10', 'Submit() => 11'),
        @('Fee() => 20', 'Fee() => 21'),
        @('Unused() => 30', 'Unused() => 31'),
        @('Title = "Fee="', 'Title = "Tax="'),
        @('Text = "seed"', 'Text = "replacement"'),
        @('Fee() => 21', 'Fee() => 22'),
        @('Items("Red", "Blue", "Green")', 'Items("Red", "Green", "Blue")'),
        @('Defaults() => (0, false, 10)', 'Defaults() => (1, null, 40)'),
        @('Unused() => 31', 'Unused() => 32'),
        @('Items("Red", "Green", "Blue")', 'Items("Amber", "Green", "Blue")'),
        @('"Home", "Personal", "Team"', '"Home", "Team", "Personal"'),
        @('teamTemplate = "original template"', 'teamTemplate = "updated template"'),
        @('Setter.Create(Slider.ValueProperty, 10.0)', 'Setter.Create(Slider.ValueProperty, 30.0)')
    )
    $step = 0
    foreach ($edit in $edits) {
        $step++
        if (!$source.Contains($edit[0])) { throw "Missing edit target $($edit[0])" }
        $source = $source.Replace($edit[0], $edit[1])
        [IO.File]::WriteAllText($program, $source)
        Wait-ProbeLine $stderr '\[MewUI HotReload\] scope=' $step
        [IO.File]::WriteAllText((Join-Path $dir "obj/check-$step"), '')
        Wait-ProbeLine $stdout "^PASS $step $processId "
    }
    Wait-ProbeLine $stderr '\[Probe .*\] Process id .*exited with exit code 0\.' | Out-Null
}
catch {
    Get-Content -LiteralPath $stdout, $stderr -Tail 24 -ErrorAction SilentlyContinue
    throw
}
finally {
    if ($watch -and !$watch.HasExited) {
        $watch.Kill($true)
        $watch.WaitForExit()
    }
    $tempRoot = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath([IO.Path]::GetTempPath()))
    if ($trial.Parent.FullName -eq $tempRoot -and $trial.Name.StartsWith('MewUI-HotReload-') -and !$trial.LinkType) {
        Remove-Item -LiteralPath $trial.FullName -Recurse -Force
    }
}
