# Prints the version label ("V1", "V1.1", ...) for the zip file name. Reads the <Version> line in FluxFlow.csproj.
$csproj = Join-Path $PSScriptRoot 'FluxFlow.csproj'
$node = ([xml](Get-Content -Raw $csproj)).SelectSingleNode('//Version')
if ($node -eq $null) { Write-Output 'build'; exit 0 }

$v = [version]$node.InnerText
$minor = [Math]::Max(0, $v.Minor)
$patch = [Math]::Max(0, $v.Build)

$label = 'V' + $v.Major
if ($minor -gt 0 -or $patch -gt 0) { $label += '.' + $minor }
if ($patch -gt 0) { $label += '.' + $patch }
Write-Output $label
