# Compila AfinaPC con el compilador de C# que ya trae Windows. Uso: .\build.ps1 [-Test]
param([switch]$Test)
$ErrorActionPreference = 'Stop'
$net = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$salida = "$PSScriptRoot\dist"
New-Item -ItemType Directory -Force $salida | Out-Null

$comun = @('/nologo', '/utf8output', '/codepage:65001', '/optimize+', '/platform:x64', '/warnaserror+', "/lib:$net,$net\WPF",
    '/r:PresentationFramework.dll,PresentationCore.dll,WindowsBase.dll,System.Xaml.dll,System.Management.dll,System.Runtime.Serialization.dll,System.Xml.dll',
    "/resource:$PSScriptRoot\src\Ventana.xaml,Ventana.xaml", "/win32manifest:$PSScriptRoot\src\app.manifest")

function Compilar($nombre, $extra) {
    & "$net\csc.exe" $comun "/out:$salida\$nombre" $extra "$PSScriptRoot\src\*.cs"
    if ($LASTEXITCODE) { throw "No se pudo compilar $nombre" }
}

Compilar 'AfinaPC.exe' @('/target:winexe', '/main:AfinaPC.App', "/win32icon:$PSScriptRoot\src\icono.ico")
if ($Test) {
    Compilar 'Tests.exe' @('/target:exe', '/main:AfinaPC.Tests', "$PSScriptRoot\tests\Tests.cs")
    & "$salida\Tests.exe"
    if ($LASTEXITCODE) { throw 'Hay tests que fallan' }
}
Write-Host "Listo: $salida\AfinaPC.exe"
