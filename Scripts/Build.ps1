[CmdletBinding()]
param([string]$InnoCompiler)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location -LiteralPath $root
try {
    [version]$version = ([xml](Get-Content -Raw Version.props)).Project.PropertyGroup.Version
    if ($version.Build -lt 1 -or $version.Revision -lt 0 -or
        [Math]::Max([Math]::Max($version.Major, $version.Minor), [Math]::Max($version.Build, $version.Revision)) -gt 65534) {
        throw 'Version.props 必须提供有效的四段版本和正数阶段。'
    }
    $suffix = if ($version.Revision -eq 0) { 'Release' } else { "Beta-$($version.Build)" }
    $tag = "v$($version.ToString(2))-$suffix"
    $display = $tag.Replace('-', ' ')
    if ($version.Revision -gt 0) { $display += ".$($version.Revision)" }
    $buildRoot = [IO.Path]::GetFullPath((Join-Path $root '.build'))
    $stage = Join-Path $buildRoot 'Stage/App'
    $release = Join-Path $buildRoot $tag
    if (!$InnoCompiler) {
        $command = Get-Command ISCC.exe -ErrorAction SilentlyContinue
        if ($command) { $InnoCompiler = $command.Source }
        elseif (Test-Path -LiteralPath (Join-Path $buildRoot 'Tools/Inno/ISCC.exe')) {
            $InnoCompiler = Join-Path $buildRoot 'Tools/Inno/ISCC.exe'
        } else { throw '请准备官方 Inno Setup 7.1 编译器，并通过 -InnoCompiler 指定 ISCC.exe。构建脚本不会下载安装工具。' }
    }
    if (!(Test-Path -LiteralPath $InnoCompiler -PathType Leaf)) { throw '找不到 Inno Setup 编译器。' }
    function Clear-Generated([string]$path) {
        $absolute = [IO.Path]::GetFullPath($path)
        if (!$absolute.StartsWith($buildRoot + '\', [StringComparison]::OrdinalIgnoreCase)) { throw '输出目录越界。' }
        if (Test-Path -LiteralPath $absolute) {
            $cursor = Get-Item -LiteralPath $absolute
            while ($cursor -and $cursor.FullName.StartsWith($buildRoot, [StringComparison]::OrdinalIgnoreCase)) {
                if ($cursor.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw '输出目录不能经过链接。' }
                $cursor = $cursor.Parent
            }
            Remove-Item -LiteralPath $absolute -Recurse -Force
        }
    }
    $package = Join-Path $buildRoot 'Stage/Package'
    foreach ($dir in $buildRoot, (Join-Path $buildRoot 'Stage'), $release) {
        if ((Test-Path -LiteralPath $dir) -and ((Get-Item -LiteralPath $dir).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "输出目录不能经过链接：$dir"
        }
    }
    Clear-Generated $stage
    Clear-Generated $package
    dotnet publish Src/Desktop/AstralStation.csproj -c Release -r win-x64 --self-contained true -o $stage
    if ($LASTEXITCODE -ne 0) { throw '应用发布失败。' }
    dotnet publish Src/Monitor/AstralStation.Monitor.csproj -c Release -r win-x64 --self-contained true -o $stage
    if ($LASTEXITCODE -ne 0) { throw '后台发布失败。' }
    # Give Inno Setup the identity of each packaged file, so its native Check callback
    # can skip identical installed files before decompressing or replacing them.
    $fileList = Join-Path $buildRoot 'Stage/Files.iss'
    $entries = [Collections.Generic.List[string]]::new()
    $entries.Add('[Files]')
    $programBytes = 0L
    # ExtractTemporaryFile needs Prepare.exe before installation. Keep it first in the solid stream.
    foreach ($relative in 'AstralStation.Monitor.exe', 'AstralStation.exe') {
        $file = Get-Item -LiteralPath (Join-Path $stage $relative)
        if ($file.VersionInfo.ProductVersion -ne $version.ToString()) {
            throw "程序版本与 Version.props 不一致：$relative"
        }
        $programBytes += $file.Length
        $folder = [IO.Path]::GetDirectoryName($relative)
        $destination = if ($folder) { '{app}\' + $folder } else { '{app}' }
        $digest = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($relative -eq 'AstralStation.exe') {
            $entries.Add(('#define AppDigest "{0}"' -f $digest))
        } else {
            $entries.Add(('#define MonitorDigest "{0}"' -f $digest))
            $entries.Add(('Source: "{0}"; DestDir: "{{tmp}}"; DestName: "Prepare.exe"; Flags: dontcopy' -f $file.FullName))
        }
        $argument = $relative.Replace("'", "''")
        $entries.Add(('Source: "{0}"; DestDir: "{1}"; Flags: ignoreversion; Check: NeedsFile(''{2}'', ''{3}'')' -f $file.FullName, $destination, $argument, $digest))
    }
    # Count each installed executable once, excluding the temporary Prepare.exe alias.
    $entries.Add(('#define ProgramMB "{0}"' -f ($programBytes / 1MB).ToString('F1', [Globalization.CultureInfo]::InvariantCulture)))
    [IO.File]::WriteAllLines($fileList, $entries, [Text.UTF8Encoding]::new($false))
    [IO.Directory]::CreateDirectory($package) | Out-Null
    & $InnoCompiler ('/DFileListPath='+$fileList) ('/DOutputPath='+$package) ('/DDisplayVersion='+$display) ('/DTag='+$tag) ('/DFileVersion='+$version) ('/DAppIcon='+(Join-Path $root 'Src/Desktop/Assets/App.ico')) (Join-Path $root 'Installer/Setup.iss')
    if ($LASTEXITCODE -ne 0) { throw '安装器构建失败。' }
    $name = "AstralStation-$tag-Setup.exe"
    $setup = Get-Item -LiteralPath (Join-Path $package $name)
    if ($setup.Length -eq 0 -or $setup.VersionInfo.ProductVersion.Trim() -ne $display) { throw '安装包版本校验失败。' }
    [IO.Directory]::CreateDirectory($release) | Out-Null
    $destination = Join-Path $release $name
    [IO.File]::Move($setup.FullName, $destination, $true)
    Get-Item -LiteralPath $destination | Select-Object FullName,Length
} finally { Pop-Location }
