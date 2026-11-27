param(
    [string]$Dotnet = 'dotnet',
    [string]$PackageDirectory
)
$ErrorActionPreference = 'Stop'
if ($PackageDirectory) {
    $PackageDirectory = [IO.Path]::GetFullPath($PackageDirectory)
    if ((Test-Path -LiteralPath $PackageDirectory) -or (Test-Path -LiteralPath "$PackageDirectory.zip")) {
        throw '请选择一个尚不存在的发行目录。'
    }
}
Push-Location $PSScriptRoot
try {
    & $Dotnet run --project '.\BluetoothReceiver.Tests\BluetoothReceiver.Tests.csproj' -c Release
    if ($LASTEXITCODE -ne 0) { throw '自动化测试失败' }
    $publish = Join-Path $PSScriptRoot 'BluetoothReceiver\bin\portable-win-x64'
    & $Dotnet publish '.\BluetoothReceiver\BluetoothReceiver.csproj' -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -p:DebugSymbols=false -o $publish
    if ($LASTEXITCODE -ne 0) { throw '发布失败' }
    if (!$PackageDirectory) { $PackageDirectory = Join-Path $PSScriptRoot '../便携版' }
    $help = Join-Path $PackageDirectory '帮助'
    $support = Join-Path $help '诊断'
    $licenses = Join-Path $help '许可证'
    New-Item -ItemType Directory -Force -Path $support,$licenses | Out-Null
    Copy-Item -LiteralPath (Join-Path $publish 'BluetoothReceiver.exe') -Destination $PackageDirectory
    Copy-Item -LiteralPath '发行资料\快速开始.txt' -Destination $help
    Copy-Item -LiteralPath '发行资料\声音排查.txt' -Destination $support
    Copy-Item -LiteralPath 'NAudio-LICENSE.txt' -Destination $licenses
    Copy-Item -Path '发行资料\许可证\*' -Destination $licenses
    # Use a fixed list even when the destination already contains local files.
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $entries = @('BluetoothReceiver.exe','帮助/快速开始.txt','帮助/诊断/声音排查.txt','帮助/许可证/NAudio-LICENSE.txt')
    $entries += Get-ChildItem -LiteralPath '发行资料\许可证' -File | ForEach-Object { '帮助/许可证/' + $_.Name }
    $zipStream = [IO.File]::Create("$PackageDirectory.zip")
    try {
        $zip = [IO.Compression.ZipArchive]::new($zipStream, [IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($entry in $entries) {
                [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,(Join-Path $PackageDirectory $entry),$entry) | Out-Null
            }
        } finally { $zip.Dispose() }
    } finally { $zipStream.Dispose() }
} finally { Pop-Location }
