#requires -Version 7
<#
.SYNOPSIS
Compiles and runs all fixtures of EmberAPI_Test/Fixtures against a finished build, as x64 and as x86.

.DESCRIPTION
Everything happens in copies below -Work: the builds, the settings and the libraries. FixtureLibrary creates an invented
library and FFmpeg of the build an invented video, so no private data is needed. The live modes of the fixtures are not used.
The exit code is the number of runs that failed.

.EXAMPLE
pwsh EmberAPI_Test/run-fixtures.ps1
.EXAMPLE
pwsh EmberAPI_Test/run-fixtures.ps1 -Names TVShowSave,CleanDatabase -Architectures x64 -Details
#>
param(
    [string[]]$Names,
    [ValidateSet('x64', 'x86')][string[]]$Architectures = @('x64', 'x86'),
    [string]$BuildX64 = (Join-Path $PSScriptRoot '..\EmberMM - Release - x64'),
    [string]$BuildX86 = (Join-Path $PSScriptRoot '..\EmberMM - Release - x86'),
    [string]$Work = (Join-Path ([IO.Path]::GetTempPath()) 'ember-fixtures'),
    [string]$Compiler,
    [int]$Parallel = 10,
    [int]$TimeoutSeconds = 240,
    [switch]$Details
)
$ErrorActionPreference = 'Stop'
$watch = [Diagnostics.Stopwatch]::StartNew()
$Names = @($Names -split ',' | Where-Object { $_ }) # 'pwsh -File' passes a list as one text

# A fixture that crashes has to end with its message and not with a window on the screen.
Add-Type -Namespace Fixtures -Name Native -MemberDefinition '[DllImport("kernel32")] public static extern uint SetErrorMode(uint mode);'
[void][Fixtures.Native]::SetErrorMode(3)

if (!$Compiler) {
    $where = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
    if (Test-Path $where) { $Compiler = & $where -latest -prerelease -products * -find 'MSBuild\Current\Bin\Roslyn\csc.exe' | Select-Object -First 1 }
    if (!$Compiler) { throw 'The C# compiler of Visual Studio was not found. Pass it with -Compiler.' }
}

# Fixtures that need more than the build. Modules: referenced and copied beside the program (alias=folder). Own: uses files of the
# program folder, so it gets its own copy. Alone: measures times, so it runs after the others. Library: 'work' or 'program', where the invented library is created. Runs: one line of
# arguments per run; {sample}, {program}, {library} and {out} are replaced.
$special = @{
    'ArchitectureCompatibility' = @{ Own = $true; Runs = @('{sample}') }
    'ArtworkSourceFailure'      = @{ Runs = @('--report') }
    'CleanDatabase'             = @{ Library = 'work'; Runs = @('', '--rollback', '--countries', '--people people.txt') }
    'EpisodeLookupIndexes'      = @{ Own = $true; Library = 'program'; Runs = @('--indexed') }
    'FanartArtwork'             = @{ Modules = 'scraper.image.fanarttv' }
    'IMDbStageB/StageB'         = @{ Modules = 'scraper.data.imdb' }
    'IMDbStageB/MetadataOutcomes' = @{ Own = $true; Runs = @('{program}') }
    'InfoPanel'                 = @{ Runs = @('{program} {out}.png') }
    'KodiInterface'             = @{ Runs = @('', '--watched') }
    'ListRows'                  = @{ Library = 'work' }
    'MediaInfoPersistentCache'  = @{ Own = $true; Runs = @('--regression {sample}') }
    'MediaInfoReuse'            = @{ Runs = @('--regression {sample}') }
    'MovieMetadataPilot'        = @{ Modules = 'IMDbData=scraper.data.imdb,TMDbData=scraper.data.tmdb,scraper.data.trakttv,scraper.data.omdb,scraper.data.ofdb,scraper.data.moviepilotde' }
    'MoviepilotMetadata'        = @{ Modules = 'scraper.data.moviepilotde' }
    'OFDbMetadata'              = @{ Modules = 'scraper.data.ofdb' }
    'OMDbMetadata'              = @{ Modules = 'scraper.data.omdb' }
    'RetiredTrailerProviders'   = @{ Modules = 'scraper.image.tmdb' }
    'ScrapeCancel'              = @{ Alone = $true }
    'TelevisionTunes'           = @{ Alone = $true; Modules = 'scraper.theme.televisiontunes' }
    'TMDbInitialization'        = @{ Modules = 'scraper.data.tmdb' }
    'TMDbMetadata'              = @{ Modules = 'scraper.data.tmdb,scraper.image.tmdb'; Skip = 'Trailer' }
    'TMDbTrailer'               = @{ Modules = 'scraper.data.tmdb'; Runs = @('{folder}') }
    'TraktReliability'          = @{ Modules = 'scraper.data.trakttv' }
    'TVArtwork'                 = @{ Own = $true; Library = 'work'; Runs = @('', '--selection-defaults', '--amazon-404', '--movie-progressive', '--top-previews') }
    'TVChildIdentity'           = @{ Library = 'work'; Runs = @('normal', 'locked', 'cleanup') }
    'TVDBActors'                = @{ Modules = 'scraper.data.tvdb,TVDBImage=scraper.image.tvdb' }
    'TVEpisodeMergePreview'     = @{ Library = 'work'; Runs = @('', '--child-parallel', '--apply-whole-show', '--whole-catalog-parallel', '--provider-failure', '--diagnostics', '--apply') }
    'TVEpisodeSelection'        = @{ Library = 'work' }
    'TVMetadataParallel'        = @{ Modules = 'scraper.data.omdb,scraper.data.tvdb,scraper.data.trakttv' }
    'TVSeasonMergePreview'      = @{ Library = 'work'; EmptyMedia = $true }
    'TVShowSave'                = @{ Library = 'work'; Runs = @('--regression {library}', '--benchmark {library}') }
    'VideoHdr'                  = @{ Runs = @('{program} {out}.png') }
    'YouTubeResolver'           = @{ Assembly = 'EmberAPI_Test' }
}

$fixtures = foreach ($folder in Get-ChildItem (Join-Path $PSScriptRoot 'Fixtures') -Directory) {
    $parts = @($special.Keys | Where-Object { $_.StartsWith($folder.Name + '/') })
    foreach ($key in $(if ($parts) { $parts } else { $folder.Name })) {
        $setup = $special[$key] ?? @{}
        $id = $key.Split('/')[-1]
        if ($Names -and $Names -notcontains $id -and $Names -notcontains $folder.Name) { continue }
        [pscustomobject]@{
            Id = $id; Setup = $setup; Assembly = $setup.Assembly ?? $id
            Sources = @((Get-ChildItem $folder.FullName -Filter $(if ($parts) { "$id.cs" } else { '*.cs' })).FullName)
        }
    }
}
if ($Names) { foreach ($name in $Names) { if (!(Test-Path (Join-Path $PSScriptRoot "Fixtures\$name")) -and $name -notin $fixtures.Id) { throw "There is no fixture named $name." } } }

$framework = 'System.Windows.Forms', 'System.Drawing', 'System.Data', 'System.Xml', 'System.Xml.Linq', 'System.Net.Http', 'System.Web', 'System.Runtime', 'System.Threading.Tasks', 'System.IO.Compression', 'System.IO.Compression.FileSystem'
$Work = [IO.Path]::GetFullPath($Work)
$shared = @{ Compiler = $Compiler; Framework = $framework; Work = $Work; Timeout = $TimeoutSeconds; Builds = @{ x64 = $BuildX64; x86 = $BuildX86 } }

# The program copies of the last time are updated, which is faster than new ones. The rest is made new each time.
if (Test-Path "$Work\runs") { Remove-Item "$Work\runs" -Recurse -Force }
foreach ($architecture in $Architectures) {
    $build = $shared.Builds[$architecture]
    if (!(Test-Path "$build\Ember Media Manager.exe")) { throw "There is no $architecture build in $build." }
    robocopy $build "$Work\$architecture\shared" /MIR /MT:8 /XD Profiles /NFL /NDL /NJH /NJS | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "The $architecture build could not be copied." }
    $refs = 'EmberAPI.dll', 'System.Data.SQLite.dll' | ForEach-Object { "/r:$Work\$architecture\shared\$_" }
    $errors = & $Compiler /nologo /langversion:latest "/platform:$architecture" /target:exe "/out:$Work\$architecture\shared\FixtureLibrary.exe" $refs /r:System.Data.dll /r:System.Windows.Forms.dll "$PSScriptRoot\FixtureLibrary\FixtureLibrary.cs" 2>&1 | Where-Object { $_ -match 'error' }
    if ($errors) { throw ($errors -join "`n") }
    Copy-Item "$Work\$architecture\shared\Ember Media Manager.exe.config" "$Work\$architecture\shared\FixtureLibrary.exe.config" -Force
}
$sample = "$Work\sample.mkv"
if (!(Test-Path $sample)) {
    & "$Work\$($Architectures[0])\shared\Bin\ffmpeg.exe" -loglevel error -y -f lavfi -i 'testsrc=size=320x240:rate=25:duration=6' -f lavfi -i 'sine=frequency=440:duration=6' -c:v mpeg4 -c:a ac3 -metadata:s:a:0 language=eng $sample
    if ($LASTEXITCODE -or !(Test-Path $sample)) { throw 'The sample video could not be created.' }
}
$shared.Sample = $sample

$jobs = foreach ($fixture in $fixtures) { foreach ($architecture in $Architectures) { [pscustomobject]@{ Fixture = $fixture; Architecture = $architecture } } }
$test = {
    $s = $using:shared; $architecture = $_.Architecture; $fixture = $_.Fixture; $id = $fixture.Id; $setup = $fixture.Setup
    function Result([string]$arguments, [bool]$passed, [double]$seconds, [string[]]$output) {
        [pscustomobject]@{ Fixture = $id; Architecture = $architecture; Arguments = $arguments; Passed = $passed; Seconds = [Math]::Round($seconds, 1); Output = $output }
    }
    function Start-Program([string]$file, [string]$arguments, [string]$folder) {
        $info = [Diagnostics.ProcessStartInfo]::new($file, $arguments)
        $info.WorkingDirectory = $folder; $info.UseShellExecute = $false; $info.CreateNoWindow = $true
        $info.RedirectStandardOutput = $info.RedirectStandardError = $true
        $time = [Diagnostics.Stopwatch]::StartNew(); $process = [Diagnostics.Process]::Start($info)
        $out = $process.StandardOutput.ReadToEndAsync(); $err = $process.StandardError.ReadToEndAsync()
        $ended = $process.WaitForExit($s.Timeout * 1000)
        if (!$ended) { $process.Kill($true); $process.WaitForExit() }
        $lines = @(($out.Result + "`n" + $err.Result) -split "`r?`n" | Where-Object { $_.Trim() })
        if (!$ended) { $lines += "Stopped after $($s.Timeout) seconds." }
        [pscustomobject]@{ Passed = $ended -and $process.ExitCode -eq 0; Seconds = $time.Elapsed.TotalSeconds; Output = $lines }
    }
    try {
        $common = "$($s.Work)\$architecture\shared"
        $modules = @("$($setup.Modules)".Split(',') | Where-Object { $_ })
        $program = $common
        if ($setup.Own -or $modules) {
            $program = "$($s.Work)\$architecture\$id"
            robocopy $s.Builds[$architecture] $program /MIR /MT:4 /XD Profiles /NFL /NDL /NJH /NJS | Out-Null
            if ($LASTEXITCODE -ge 8) { throw 'The build could not be copied.' }
            if (Test-Path "$program\Profiles") { Remove-Item "$program\Profiles" -Recurse -Force }
        }

        $refs = @(); $seen = @{}
        foreach ($module in $modules) {
            $alias, $folder = if ($module.Contains('=')) { $module.Split('=') } else { $null, $module }
            foreach ($file in Get-ChildItem "$program\Modules\$folder\*.dll") {
                Copy-Item $file.FullName $program -Force
                try { [void][Reflection.AssemblyName]::GetAssemblyName($file.FullName) } catch { continue }
                if ($seen[$file.Name]) { continue }
                $seen[$file.Name] = $true
                if ($setup.Skip -and $file.Name -match $setup.Skip) { continue }
                $refs += if ($alias -and $file.Name -like 'scraper*') { "/r:$alias=$($file.FullName)" } else { "/r:$($file.FullName)" }
            }
        }
        foreach ($file in Get-ChildItem "$($s.Builds[$architecture])\*" -Include *.dll, 'Ember Media Manager.exe') {
            if ($seen[$file.Name]) { continue }
            try { [void][Reflection.AssemblyName]::GetAssemblyName($file.FullName); $refs += "/r:$($file.FullName)" } catch { }
        }
        $refs += $s.Framework | Where-Object { !(Test-Path "$program\$_.dll") } | ForEach-Object { "/r:$_.dll" }
        $exe = "$program\$($fixture.Assembly).exe"
        $errors = & $s.Compiler /nologo /langversion:latest "/platform:$architecture" /target:exe "/out:$exe" $refs $fixture.Sources 2>&1 | Where-Object { $_ -match 'error' }
        if ($errors) { return Result 'compile' $false 0 @($errors | Select-Object -First 5 | ForEach-Object { "$_" }) }
        Copy-Item "$program\Ember Media Manager.exe.config" "$exe.config" -Force
        $takesX64 = $architecture -eq 'x64' -and (Select-String -Path $fixture.Sources -SimpleMatch '"--x64"' -Quiet)

        $number = 0
        foreach ($run in $(if ($setup.Runs) { $setup.Runs } else { '' })) {
            $folder = (New-Item -ItemType Directory "$($s.Work)\runs\$architecture\$id-$((++$number))" -Force).FullName
            if ($modules -or $id -eq 'MetadataOutcomes') { New-Item -ItemType Directory "$folder\Profiles\Default", "$program\Profiles\Default" -Force | Out-Null }
            if ($setup.Library) {
                $library = if ($setup.Library -eq 'program') { $program } else { $folder }
                $made = Start-Program "$common\FixtureLibrary.exe" "`"$library`" `"$($s.Sample)`"" $common
                if (!$made.Passed) { Result "$run (library)" $false $made.Seconds $made.Output; continue }
                if ($setup.EmptyMedia) { Get-ChildItem "$folder\media" | Remove-Item }
            }
            $arguments = $run.Replace('{sample}', "`"$($s.Sample)`"").Replace('{program}', "`"$program\Ember Media Manager.exe`"").Replace('{folder}', "`"$program`"").Replace('{library}', "`"$folder\Profiles\Default\MyVideos48.emm`"").Replace('{out}', 'output')
            if ($takesX64) { $arguments = "$arguments --x64".Trim() }
            $result = Start-Program $exe $arguments $folder
            Result $run $result.Passed $result.Seconds $result.Output
        }
    }
    catch { Result 'set-up' $false 0 @("$_") }
}
$results = @($jobs | Where-Object { !$_.Fixture.Setup.Alone } | ForEach-Object -ThrottleLimit $Parallel -Parallel $test)
$results += @($jobs | Where-Object { $_.Fixture.Setup.Alone } | ForEach-Object -ThrottleLimit 1 -Parallel $test)

$failed = @($results | Where-Object { !$_.Passed })
foreach ($group in $results | Sort-Object Fixture, Architecture | Group-Object Fixture) {
    $bad = @($group.Group | Where-Object { !$_.Passed })
    '{0,-6} {1,-28} {2}' -f $(if ($bad) { 'FAILED' } else { 'ok' }), $group.Name, (($group.Group | Group-Object Architecture | ForEach-Object { "$($_.Name): $($_.Count) run(s), $([Math]::Round(($_.Group.Seconds | Measure-Object -Sum).Sum, 1)) s" }) -join '   ')
    foreach ($item in $(if ($Details) { $group.Group } else { $bad })) {
        "       [$($item.Architecture)] $($item.Arguments)"
        $item.Output | Select-Object -Last $(if ($item.Passed) { 1 } else { 12 }) | ForEach-Object { '         ' + $_.Substring(0, [Math]::Min(260, $_.Length)) }
    }
}
''
"$($results.Count) runs of $(@($results | Group-Object Fixture).Count) fixtures, $($failed.Count) failed, $([int]$watch.Elapsed.TotalSeconds) seconds."
exit $failed.Count
