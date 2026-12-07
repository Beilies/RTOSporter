$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (-not (Test-Path -LiteralPath $compiler)) { throw '此系统缺少 Windows 自带的 .NET Framework 4 编译器。' }
$output = Join-Path $PSScriptRoot 'RTOSporter.exe'
& $compiler /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 /r:System.Windows.Forms.dll /r:System.Drawing.dll "/resource:$PSScriptRoot\src\rtosporter.cmake,rtosporter.cmake" "/resource:$PSScriptRoot\src\rtosporter_check.cmake,rtosporter_check.cmake" "/win32manifest:$PSScriptRoot\src\app.manifest" "/out:$output" (Join-Path $PSScriptRoot 'src\Program.cs')
if ($LASTEXITCODE -ne 0) { throw '编译失败。' }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'src\app.config') -Destination ($output + '.config') -Force
Write-Host "已生成：$output"
