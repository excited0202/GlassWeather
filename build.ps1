param([string]$OutputName='GlassWeather.exe')
$ErrorActionPreference = 'Stop'
$destination = if ([IO.Path]::IsPathRooted($OutputName)) { $OutputName } else { Join-Path $PSScriptRoot $OutputName }
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$refs = @('PresentationCore','PresentationFramework','WindowsBase') | ForEach-Object {
    '/reference:' + (Join-Path $framework "WPF\$_.dll")
}
$work = Join-Path ([IO.Path]::GetTempPath()) ('CodexTasks\glass-weather-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $work -Force
Push-Location $work
try {
    & "$framework\csc.exe" /nologo /target:winexe "/win32manifest:$PSScriptRoot\GlassWeather.manifest" /optimize+ /codepage:65001 @refs /reference:System.Xaml.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Web.Extensions.dll /reference:System.Net.Http.dll "/resource:$PSScriptRoot\Weather.xaml,Weather.xaml" "/resource:$PSScriptRoot\Motion-LICENSE.txt,Motion-LICENSE.txt" "/out:$work\GlassWeather.exe" "$PSScriptRoot\GlassWeather.cs" "$PSScriptRoot\Material.cs" "$PSScriptRoot\CardMotion.cs" "$PSScriptRoot\LiveBackdrop.cs" "$PSScriptRoot\OpticsBench.cs"
    if ($LASTEXITCODE) { throw "Build failed ($LASTEXITCODE)" }
    Copy-Item -LiteralPath "$work\GlassWeather.exe" -Destination $destination -Force
} finally {
    Pop-Location
    if (Test-Path -LiteralPath "$work\GlassWeather.exe") { Remove-Item -LiteralPath "$work\GlassWeather.exe" }
    if (!(Get-ChildItem -LiteralPath $work -Force)) { [IO.Directory]::Delete($work) }
}
