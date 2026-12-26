# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
# Third-party components retain their terms.
# Builds the Windows package (Games only): one self-contained .exe plus its native libraries, zipped with every notice.
# Installs nothing, elevates nothing, publishes nothing. Usage: powershell -File scripts\package-windows-x64.ps1
Set-StrictMode -Version 2
$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'; $env:AVALONIA_TELEMETRY_OPTOUT = '1'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$repo = Split-Path -Parent $PSScriptRoot
$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe' # per-user SDK first: the dotnet in PATH may be a runtime alone
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }
$version = ([xml](Get-Content -Raw -Encoding UTF8 "$repo\src\Directory.Build.props")).SelectSingleNode('//Version').InnerText
$name = "Ilmenyx-Controller-$version-windows-x64.zip"
$zip = "$repo\.artifacts\$name"
if ((Test-Path $zip) -or (Test-Path "$zip.sha256")) { throw "Já existe: $zip" }
$work = "$repo\.artifacts\windows-x64-" + [guid]::NewGuid().ToString('N').Substring(0, 8) # own obj/bin, so the development build is untouched
$bundle = "$work\Ilmenyx Controller"
$notices = "$bundle\licenses-terceiros" # not "licenses": Windows would merge it with LICENSES
New-Item -ItemType Directory $bundle, $notices | Out-Null
try {
    & $dotnet publish "$repo\src\Ilmenyx.Desktop\Ilmenyx.Desktop.csproj" -c Release -r win-x64 --self-contained true --nologo -v minimal `
        --artifacts-path "$work\build" -o $bundle "-p:PathMap=$repo=/_" -p:DebugType=None -p:DebugSymbols=false `
        -p:PublishSingleFile=true -p:PublishReadyToRun=true -p:PublishTrimmed=false
    if ($LASTEXITCODE -ne 0) { throw 'dotnet publish falhou' }
    Get-ChildItem $bundle -Filter *.pdb | Remove-Item # symbols that the SkiaSharp and HarfBuzzSharp packages bring along
    Rename-Item "$bundle\Ilmenyx.Desktop.exe" 'Ilmenyx Controller.exe' # the assembly inside keeps its name

    # Notices of what is really inside: packages with managed or native files for this target, the .NET runtime, the font and the icons.
    $deps = Get-Content -Raw -Encoding UTF8 "$work\build\bin\Ilmenyx.Desktop\release_win-x64\Ilmenyx.Desktop.deps.json" | ConvertFrom-Json
    $target = $deps.targets.PSObject.Properties | Where-Object Name -like '*/win-x64'
    $cache = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { "$env:USERPROFILE\.nuget\packages" }
    $list = foreach ($lib in $target.Value.PSObject.Properties) {
        $parts = $lib.Name -split '/'
        $type = $deps.libraries.($lib.Name).type
        if ($type -eq 'project' -or -not ($lib.Value.PSObject.Properties.Name | Where-Object { $_ -in 'runtime', 'native' })) { continue }
        $id = $parts[0] -replace '^runtimepack\.', ''
        $source = "$cache\$($id.ToLowerInvariant())\$($parts[1])"
        if (-not (Test-Path $source)) { throw "Pacote fora do cache: $id $($parts[1])" }
        $files = @(Get-ChildItem $source -File | Where-Object Name -match '^(LICENSE|NOTICE|COPYING|THIRD-PARTY)')
        if ($files) {
            New-Item -ItemType Directory "$notices\$id" | Out-Null
            $files | Copy-Item -Destination "$notices\$id"
        } elseif ($id -notmatch '^(Avalonia(\..+)?|MicroCom\.Runtime|NWayland|Silk\.NET\.(Core|Vulkan)|Tmds\.DBus\.Protocol)$') { throw "Sem texto de licença: $id (ver packaging\licenses\MIT-bibliotecas.txt)" }
        "$id`t$($parts[1])`t$(if ($files) { "$id\" } else { 'MIT-bibliotecas.txt' })"
    }
    [IO.File]::WriteAllLines("$notices\dependencias.tsv", [string[]](@("pacote`tversao`taviso") + $list))
    Copy-Item "$repo\packaging\licenses\MIT-bibliotecas.txt", "$repo\packaging\licenses\Avalonia-NOTICE.md" $notices
    Copy-Item "$repo\packaging\licenses\Inter-OFL-1.1.txt" "$notices\Inter-font-OFL-1.1.txt"
    Copy-Item "$repo\packaging\licenses\Apache-2.0.txt" "$notices\MaterialDesignIcons-Apache-2.0.txt"

    $readme = [IO.File]::ReadAllText("$repo\packaging\windows\LEIA-ME.txt").Replace("`r`n", "`n").Replace('@VERSION@', $version).Replace("`n", "`r`n")
    [IO.File]::WriteAllText("$bundle\LEIA-ME.txt", $readme, (New-Object Text.UTF8Encoding $true))
    $revision = & git -C $repo rev-parse HEAD
    $state = if (& git -C $repo status --porcelain) { 'dirty' } else { 'clean' }
    $runtime = ($target.Value.PSObject.Properties.Name | Where-Object { $_ -like 'runtimepack.*' }) -replace '.*/', ''
    $package = [ordered]@{ product = 'Ilmenyx Controller'; version = $version; maintainer = 'Ilmenyx Technology'; rid = 'win-x64'; selfContained = $true
        runtime = "Microsoft.NETCore.App $runtime (embutido)"; sourceRevision = $revision; sourceWorkingTree = $state } | ConvertTo-Json
    [IO.File]::WriteAllText("$bundle\package.json", $package)

    foreach ($file in 'LICENSE', 'LICENSING.md', 'NOTICE.md', 'THIRD-PARTY-NOTICES.md', 'LICENSES\MIT.txt', 'Ilmenyx Controller.exe', 'libSkiaSharp.dll', 'libHarfBuzzSharp.dll', 'av_libglesv2.dll') {
        if (-not (Test-Path "$bundle\$file")) { throw "Falta no pacote: $file" }
    }
    # No personal path may leave this PC: the repository and the user's folder, as ASCII or UTF-16, with either slash.
    $latin = [Text.Encoding]::GetEncoding(28591)
    $needles = foreach ($path in $repo, $env:USERPROFILE) { foreach ($p in $path, $path.Replace('\', '/')) { $latin.GetString([Text.Encoding]::UTF8.GetBytes($p)); $latin.GetString([Text.Encoding]::Unicode.GetBytes($p)) } }
    foreach ($file in Get-ChildItem $bundle -Recurse -File) {
        $text = $latin.GetString([IO.File]::ReadAllBytes($file.FullName))
        foreach ($needle in $needles) { if ($text.IndexOf($needle, [StringComparison]::OrdinalIgnoreCase) -ge 0) { throw "Caminho pessoal dentro de $($file.Name)" } }
    }

    # Entry by entry: Windows PowerShell's own zip commands write backslashes, which other systems do not read as folders.
    $archive = [IO.Compression.ZipFile]::Open("$work\$name", 'Create')
    try {
        foreach ($file in Get-ChildItem $bundle -Recurse -File | Sort-Object FullName) {
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $file.FullName.Substring($work.Length + 1).Replace('\', '/'), 'Optimal')
        }
    } finally { $archive.Dispose() }
    Move-Item "$work\$name" $zip
    $hash = (Get-FileHash -Algorithm SHA256 $zip).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText("$zip.sha256", "$hash  $name`n")
    "Pacote: $zip ($([Math]::Round((Get-Item $zip).Length / 1MB, 1)) MB, fonte $state)"
    "SHA-256: $hash"
} finally { Remove-Item -Recurse -Force $work }
