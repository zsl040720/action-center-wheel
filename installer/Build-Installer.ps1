[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$WixDirectory,
    [Parameter(Mandatory = $true)][string]$ExePath,
    [Parameter(Mandatory = $true)][string]$OutputPath
)

$ErrorActionPreference = 'Stop'
$tools = (Resolve-Path -LiteralPath $WixDirectory).Path
$exe = Get-Item -LiteralPath $ExePath
$msi = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath)
if ($exe.VersionInfo.FileVersion -ne '1.0.1.0' -or $exe.VersionInfo.ProductName -ne 'ActionCenterWheel') {
    throw 'Build ActionCenterWheel.exe version 1.0.1.0 before building the installer.'
}
if ([System.IO.Path]::GetExtension($msi) -ne '.msi') {
    throw 'OutputPath must end in .msi.'
}

[void][System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($msi))
$objectFile = Join-Path ([System.IO.Path]::GetDirectoryName($msi)) ('acw-' + [Guid]::NewGuid().ToString('N') + '.wixobj')
$definition = Join-Path $PSScriptRoot 'ActionCenterWheel.wxs'
try {
    & (Join-Path $tools 'candle.exe') -nologo -wx -arch x86 "-dAppExe=$($exe.FullName)" -out $objectFile $definition
    if ($LASTEXITCODE -ne 0) { throw "candle.exe failed ($LASTEXITCODE)." }
    # ICE91 warns about per-machine use of LocalAppData. This package is per-user only.
    & (Join-Path $tools 'light.exe') -nologo -wx -sice:ICE91 -spdb -out $msi $objectFile
    if ($LASTEXITCODE -ne 0) { throw "light.exe failed ($LASTEXITCODE)." }
}
finally {
    if (Test-Path -LiteralPath $objectFile) { Remove-Item -LiteralPath $objectFile }
}
