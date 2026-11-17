<#
.SYNOPSIS
  Prepara IIS en el servidor para Inspecciones SST. Se ejecuta UNA vez, en el servidor, en
  PowerShell como administrador. Se puede repetir sin problema: solo crea lo que falta.

.DESCRIPTION
  1. Comprueba el ASP.NET Core Hosting Bundle (módulo aspnetcorev2.dll).
  2. Instala WebSocket Protocol (avisos en tiempo real) y Application Initialization.
  3. Crea el grupo de aplicaciones (sin código administrado, siempre encendido).
  4. Asigna el grupo a la raíz del sitio app_sst_sig (ya creado por el administrador) y activa la
     precarga. Con -Aplicacion "nombre" crea en cambio una subaplicación /nombre dentro de -Sitio.
  5. Crea la carpeta de fotos fuera de wwwroot y da permisos al grupo de aplicaciones.
  6. Muestra los enlaces (bindings) del sitio y las reglas del firewall para 80 y 443.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File .\configurar-iis.ps1
  powershell -ExecutionPolicy Bypass -File .\configurar-iis.ps1 -Sitio "Default Web Site" -Aplicacion app_sst_sig
#>
param(
    [string]$Sitio = 'app_sst_sig',
    # Vacío: la app va en la raíz del sitio (https://sst.movitecnica.pe/).
    [string]$Aplicacion = '',
    [string]$Carpeta = 'C:\inetpub\wwwroot\app_sst_sig',
    [string]$Grupo = 'app_sst_sig',
    [string]$Datos = 'C:\inetpub\sst_datos'
)

$ErrorActionPreference = 'Stop'
$appcmd = Join-Path $env:windir 'System32\inetsrv\appcmd.exe'

function Paso($texto) { Write-Host "`n== $texto" -ForegroundColor Cyan }
function Ok($texto) { Write-Host "   OK  $texto" -ForegroundColor Green }
function Aviso($texto) { Write-Host "   !!  $texto" -ForegroundColor Yellow }

$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
    [Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $admin) { throw 'Ejecuta este script en PowerShell como administrador.' }
if (-not (Test-Path $appcmd)) { throw 'IIS no está instalado (falta appcmd.exe).' }

Paso 'ASP.NET Core Hosting Bundle'
$modulo = Join-Path $env:windir 'System32\inetsrv\aspnetcorev2.dll'
$runtimes = Get-ChildItem 'C:\Program Files\dotnet\shared\Microsoft.AspNetCore.App' -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -like '9.*' } | ForEach-Object { $_.Name }
if (-not (Test-Path $modulo) -or -not $runtimes) {
    Aviso 'Falta el Hosting Bundle (el módulo que conecta IIS con .NET).'
    Aviso 'Descarga "ASP.NET Core Runtime 9.0.x - Windows Hosting Bundle" desde https://dotnet.microsoft.com/download/dotnet/9.0'
    Aviso 'Instálalo y vuelve a ejecutar este script SIN reiniciar IIS todavía: al final te dice si hace falta'
    Aviso 'un único "iisreset" (corta unos segundos TODOS los sitios del servidor: hazlo en un horario tranquilo).'
    exit 1
}
Ok ("módulo de IIS presente; runtimes 9: " + ($runtimes -join ', '))
$reiniciar = $false

Paso 'Características de IIS'
foreach ($f in 'Web-WebSockets', 'Web-AppInit') {
    $estado = (Get-WindowsFeature $f).InstallState
    if ($estado -ne 'Installed') {
        Install-WindowsFeature $f | Out-Null
        $reiniciar = $true
        Ok "$f instalado"
    } else { Ok "$f ya estaba instalado" }
}

Paso "Grupo de aplicaciones '$Grupo'"
$existe = & $appcmd list apppool /name:$Grupo
if (-not $existe) {
    & $appcmd add apppool /name:$Grupo | Out-Null
    Ok 'creado'
} else { Ok 'ya existía' }
# Sin código administrado (.NET Core corre su propio runtime), siempre encendido y sin apagarse
# por inactividad: la cola de correos y los avisos en tiempo real viven dentro de la app.
& $appcmd set apppool /apppool.name:$Grupo /managedRuntimeVersion:"" /startMode:AlwaysRunning /processModel.idleTimeout:00:00:00 | Out-Null
Ok 'sin código administrado, AlwaysRunning, sin apagado por inactividad'

if (-not (& $appcmd list site /name:$Sitio)) {
    Aviso "No existe el sitio '$Sitio'. Sitios disponibles:"
    & $appcmd list site
    throw "Vuelve a ejecutar con -Sitio ""<nombre del sitio>""."
}
if ($Aplicacion) {
    Paso "Aplicación /$Aplicacion en el sitio '$Sitio'"
    $ruta = "$Sitio/$Aplicacion"
    New-Item -ItemType Directory -Force -Path $Carpeta | Out-Null
    if (-not (& $appcmd list app $ruta)) {
        & $appcmd add app /site.name:$Sitio /path:/$Aplicacion /physicalPath:$Carpeta /applicationPool:$Grupo | Out-Null
        Ok 'aplicación creada'
    } else { Ok 'la aplicación ya existía' }
} else {
    Paso "Raíz del sitio '$Sitio'"
    $ruta = "$Sitio/"
    # La carpeta la definió quien creó el sitio: se usa la real y se avisa si no es la esperada.
    $real = [Environment]::ExpandEnvironmentVariables((& $appcmd list vdir "$Sitio/" /text:physicalPath))
    if ($real -and ($real.TrimEnd([char]92) -ne $Carpeta.TrimEnd([char]92))) {
        Aviso "El sitio apunta a $real (no a $Carpeta). Se usa esa carpeta; publica con deploy.ps1 -Destino hacia ella."
        $Carpeta = $real
    }
    New-Item -ItemType Directory -Force -Path $Carpeta | Out-Null
    Ok "carpeta $Carpeta"
}
New-Item -ItemType Directory -Force -Path (Join-Path $Carpeta 'logs') | Out-Null
& $appcmd set app $ruta /applicationPool:$Grupo /preloadEnabled:true | Out-Null
Ok "grupo '$Grupo' asignado y precarga activada"

Paso 'Carpetas y permisos'
$fotos = Join-Path $Datos 'fotos'
New-Item -ItemType Directory -Force -Path $fotos | Out-Null
$identidad = "IIS AppPool\$Grupo"
icacls $Datos /grant "${identidad}:(OI)(CI)M" | Out-Null
icacls (Join-Path $Carpeta 'logs') /grant "${identidad}:(OI)(CI)M" | Out-Null
icacls $Carpeta /grant "${identidad}:(OI)(CI)RX" | Out-Null
Ok "fotos en $fotos (modificar), logs (modificar), app (leer)"

Paso "Enlaces del sitio '$Sitio'"
& $appcmd list site /name:$Sitio /text:bindings
Write-Host '   Para HTTPS debe haber un enlace https con el certificado del dominio (ver README).'

Paso 'Firewall de Windows (entrada 80 y 443)'
$reglas = Get-NetFirewallRule -Direction Inbound -Enabled True -Action Allow -ErrorAction SilentlyContinue |
    Where-Object { ($_ | Get-NetFirewallPortFilter).LocalPort -match '^(80|443)$' }
if ($reglas) { $reglas | ForEach-Object { Ok ("regla '" + $_.DisplayName + "'") } }
else { Aviso 'No hay reglas que permitan 80/443. Para abrirlas: New-NetFirewallRule -DisplayName "IIS 80/443" -Direction Inbound -Protocol TCP -LocalPort 80,443 -Action Allow' }

Paso 'Reinicio de IIS'
if ($reiniciar) {
    Aviso 'Se instalaron características de IIS. Ejecuta UNA vez "iisreset" (corta unos segundos todos los sitios).'
} else {
    Write-Host '   Si instalaste el Hosting Bundle hace poco y aún no reiniciaste IIS, ejecuta UNA vez "iisreset".'
}

Paso 'Siguiente paso'
Write-Host "   Crea $Carpeta\appsettings.Production.json (el deploy.ps1 lo hace la primera vez) y publica con deploy.ps1."
