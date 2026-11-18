<#
.SYNOPSIS
  Pone Inspecciones SST en el sitio de IIS "app_sst_sig", como los demás sistemas del servidor.
  Se ejecuta en el servidor, en PowerShell como administrador, DESPUÉS de publicar con deploy.ps1
  (modo IIS). Se puede repetir sin problema: deja todo como debe quedar.

.DESCRIPTION
  No instala nada en IIS ni lo reinicia: solo cambia el sitio y el grupo de aplicaciones de esta app.

    1. Comprueba que IIS tenga el módulo de ASP.NET Core (AspNetCoreModuleV2). Si no lo tiene, se
       detiene sin cambiar nada (instalarlo sí reinicia IIS).
    2. Si la app venía funcionando como servicio (InsstSst), lo deja detenido y deshabilitado,
       libera sus direcciones en HTTP.sys y recupera la huella de su certificado.
    3. Configuración: desactiva HTTP.sys (dentro de IIS no se usa) y deja la redirección a https
       solo para el dominio.
    4. Grupo de aplicaciones: sin código administrado, siempre encendido, sin reciclajes diarios.
    5. Sitio: carpeta de la app (no wwwroot), enlaces http 8006 (IP interna), http 80 y https 443
       (SNI) para el dominio, con su certificado. Inicio automático.
    6. Permisos para la identidad del grupo y arranque con comprobación de /api/health.

  Volver al modo servicio: ver "Volver al modo servicio" en el README.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File .\configurar-iis.ps1
  powershell -ExecutionPolicy Bypass -File .\configurar-iis.ps1 -HuellaCertificado 0123ABCD...
#>
param(
    [string]$Sitio = 'app_sst_sig',
    [string]$Grupo = 'app_sst_sig',
    [string]$Carpeta = 'C:\inetpub\wwwroot\app_sst_sig',
    [string]$Datos = 'C:\apps\sst_datos',
    [string]$Dominio = 'sst.movitecnica.pe',
    [string]$Ip = '192.168.200.71',
    [int]$PuertoInterno = 8006,
    # Vacío: usa el certificado que tenía el servicio, o el de IIS si ya estaba enlazado.
    [string]$HuellaCertificado = '',
    [string]$Servicio = 'InsstSst'
)

$ErrorActionPreference = 'Stop'
$appcmd = Join-Path $env:windir 'System32\inetsrv\appcmd.exe'
$config = Join-Path $Carpeta 'appsettings.Production.json'
$identidad = "IIS AppPool\$Grupo"
$cuentaServicio = "NT SERVICE\$Servicio"

function Paso($texto) { Write-Host "`n== $texto" -ForegroundColor Cyan }
function Ok($texto) { Write-Host "   OK  $texto" -ForegroundColor Green }
function Aviso($texto) { Write-Host "   !!  $texto" -ForegroundColor Yellow }
function Nativo {
    # Programas externos (netsh, appcmd): sus mensajes en stderr no deben detener el script.
    $ErrorActionPreference = 'Continue'
    $programa, $resto = $args
    & $programa @resto 2>&1 | ForEach-Object { "$_" }
}
function Appcmd {
    $salida = & $appcmd @args 2>&1 | ForEach-Object { "$_" }
    if ($LASTEXITCODE -ne 0) { throw "appcmd $($args -join ' ') falló: $($salida -join ' ')" }
    $salida
}

$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
    [Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $admin) { throw 'Ejecuta este script en PowerShell como administrador.' }
if (-not (Test-Path $appcmd)) { throw 'IIS no está instalado (falta appcmd.exe).' }

# ---------------------------------------------------------------- 1. comprobaciones (sin cambios)
Paso 'Módulo de ASP.NET Core en IIS'
$modulos = & $appcmd list config -section:system.webServer/globalModules | Out-String
if ($modulos -notmatch 'AspNetCoreModuleV2') {
    Aviso 'IIS no tiene el módulo AspNetCoreModuleV2. Instalarlo (Hosting Bundle) reinicia IIS para todos'
    Aviso 'los sitios. No se cambió nada: la app puede seguir como servicio (instalar-servicio.ps1).'
    exit 1
}
Ok 'AspNetCoreModuleV2 registrado (el mismo que usan los otros sistemas .NET del servidor)'

$webConfig = Join-Path $Carpeta 'web.config'
if (-not (Select-String -Quiet -Path $webConfig -Pattern 'AspNetCoreModuleV2' -ErrorAction SilentlyContinue)) {
    throw "El web.config de $Carpeta no es el de IIS. Publica primero con deploy.ps1 (modo IIS, el predeterminado)."
}
if (-not (Test-Path (Join-Path $Carpeta 'Insst.Api.exe'))) { throw "No está Insst.Api.exe en $Carpeta. Publica con deploy.ps1." }
if (-not (Test-Path $config)) { throw "Falta $config. deploy.ps1 lo crea la primera vez." }
if (-not (& $appcmd list site /name:$Sitio)) { throw "No existe el sitio '$Sitio' en IIS." }
Ok 'app publicada para IIS'

# ---------------------------------------------------------------- 2. servicio anterior
Paso "Servicio $Servicio (modo anterior)"
$huellaServicio = $null; $almacenServicio = $null
$enlaceDominio = Nativo netsh http show sslcert hostnameport="${Dominio}:443" | Out-String
if ($enlaceDominio -match '(?im)^\s*(Certificate Hash|Hash de certificado)\s*:\s*([0-9a-f]{40})') { $huellaServicio = $Matches[2].ToUpper() }
if ($enlaceDominio -match '(?im)^\s*(Certificate Store Name|Nombre del almac[eé]n de certificados)\s*:\s*(\S+)') { $almacenServicio = $Matches[2] }

$svc = Get-Service $Servicio -ErrorAction SilentlyContinue
if ($svc) {
    if ($svc.Status -ne 'Stopped') { Stop-Service $Servicio -Force; Ok 'detenido' }
    Set-Service $Servicio -StartupType Disabled
    Ok 'deshabilitado (no se borra: sirve para volver atrás)'
} else { Ok 'no existe: nada que hacer' }

foreach ($url in "http://${Ip}:$PuertoInterno/", "http://${Dominio}:80/", "https://${Dominio}:443/") {
    $actual = Nativo netsh http show urlacl url=$url | Out-String
    if ($actual -match [regex]::Escape($cuentaServicio)) {
        Nativo netsh http delete urlacl url=$url | Out-Null
        Ok "liberada $url"
    }
}

# ---------------------------------------------------------------- 3. configuración de la app
Paso 'Configuración de la app'
$cfg = Get-Content -Raw -Encoding UTF8 $config | ConvertFrom-Json
$cambios = $false
if ($cfg.PSObject.Properties['Urls']) { $cfg.PSObject.Properties.Remove('Urls'); $cambios = $true }
if ($cfg.PSObject.Properties['HttpSys']) { $cfg.PSObject.Properties.Remove('HttpSys'); $cambios = $true }
if ("$($cfg.DominioHttps)" -ne $Dominio) {
    $cfg | Add-Member -Force -NotePropertyName DominioHttps -NotePropertyValue $Dominio
    $cambios = $true
}
if ($cambios) {
    # Set-Content sobre el archivo existente conserva sus permisos.
    $cfg | ConvertTo-Json -Depth 10 | Set-Content -Encoding UTF8 $config
    Ok 'sin HTTP.sys; http del dominio redirige a https'
} else { Ok 'ya estaba lista' }

# ---------------------------------------------------------------- 4. grupo de aplicaciones
Paso "Grupo de aplicaciones '$Grupo'"
if (-not (& $appcmd list apppool /name:$Grupo)) { Appcmd add apppool /name:$Grupo | Out-Null; Ok 'creado' }
# Sin código administrado (la app lleva su propio .NET), siempre encendido, sin apagado por
# inactividad ni reciclaje cada 29 h: la cola de correos y los avisos en vivo viven dentro de la app.
Appcmd set apppool /apppool.name:$Grupo /managedRuntimeVersion:"" /startMode:AlwaysRunning `
    /processModel.idleTimeout:00:00:00 /recycling.periodicRestart.time:00:00:00 | Out-Null
Ok 'sin código administrado, siempre encendido, sin reciclajes programados'

# ---------------------------------------------------------------- 5. sitio
Paso "Sitio '$Sitio'"
Appcmd set vdir "$Sitio/" /physicalPath:$Carpeta | Out-Null
Appcmd set app "$Sitio/" /applicationPool:$Grupo /preloadEnabled:true | Out-Null
Ok "carpeta $Carpeta (la app; wwwroot lo sirve ella misma)"

Import-Module WebAdministration
# Solo los enlaces de este sitio; sslFlags 1 = SNI (cada dominio con su certificado, como los demás).
Set-ItemProperty "IIS:\Sites\$Sitio" -Name bindings -Value @(
    @{ protocol = 'http'; bindingInformation = "${Ip}:${PuertoInterno}:" },
    @{ protocol = 'http'; bindingInformation = "${Ip}:80:$Dominio" },
    @{ protocol = 'https'; bindingInformation = "${Ip}:443:$Dominio"; sslFlags = 1 }
)
Appcmd set site /site.name:$Sitio /serverAutoStart:true | Out-Null
Ok "enlaces: http://${Ip}:$PuertoInterno, http://$Dominio, https://$Dominio (SNI); inicio automático"

# Certificado: el indicado, el que tenía el servicio, o el que ya tenía IIS en ese nombre.
$huella = ($HuellaCertificado -replace '[^0-9A-Fa-f]', '').ToUpper()
if (-not $huella) { $huella = $huellaServicio }
if ($huella) {
    $cert = $null; $almacen = $null
    foreach ($nombreAlmacen in 'My', 'WebHosting') {
        $cert = Get-Item "Cert:\LocalMachine\$nombreAlmacen\$huella" -ErrorAction SilentlyContinue
        if ($cert) { $almacen = $nombreAlmacen; break }
    }
    if (-not $cert) { throw "No hay un certificado con huella $huella en Equipo local > Personal ni > Hospedaje web." }
    if (-not ($cert.DnsNameList.Unicode -contains $Dominio)) { Aviso "El certificado no menciona $Dominio (es para: $($cert.DnsNameList.Unicode -join ', '))." }
    # Se vuelve a crear con el identificador de IIS (el del servicio era otro). Solo este nombre.
    Nativo netsh http delete sslcert hostnameport="${Dominio}:443" | Out-Null
    (Get-WebBinding -Name $Sitio -Protocol https -HostHeader $Dominio).AddSslCertificate($huella, $almacen)
    Ok "certificado $huella ($almacen) en https://$Dominio, vence el $($cert.NotAfter.ToString('yyyy-MM-dd'))"
} else {
    Aviso "No hay certificado para $Dominio. Elígelo en IIS: sitio $Sitio > Enlaces > https > Certificado SSL,"
    Aviso 'o vuelve a ejecutar con -HuellaCertificado <huella>.'
}

# ---------------------------------------------------------------- 6. permisos y arranque
Paso 'Permisos'
New-Item -ItemType Directory -Force -Path (Join-Path $Datos 'fotos'), (Join-Path $Carpeta 'logs') | Out-Null
icacls $Carpeta /grant "${identidad}:(OI)(CI)RX" | Out-Null
icacls (Join-Path $Carpeta 'logs') /grant "${identidad}:(OI)(CI)M" | Out-Null
icacls $Datos /grant "${identidad}:(OI)(CI)M" | Out-Null
# La configuración tiene la clave de la base: solo administradores, SYSTEM y la app.
icacls $config /inheritance:r /grant:r '*S-1-5-32-544:F' '*S-1-5-18:F' "${identidad}:R" | Out-Null
Ok "app (leer), logs y $Datos (modificar), $([IO.Path]::GetFileName($config)) (solo la app y administradores)"

Paso 'Arrancar'
Nativo $appcmd start apppool /apppool.name:$Grupo | Out-Null
Nativo $appcmd start site /site.name:$Sitio | Out-Null
$estado = (& $appcmd list site /name:$Sitio /text:state)
if ($estado -ne 'Started') { throw "El sitio no arrancó (estado: $estado). ¿Otro sitio usa los mismos enlaces? Revisa con: appcmd list site" }
Ok 'sitio iniciado'
$bien = $false
foreach ($i in 1..15) {
    try {
        $r = Invoke-WebRequest -UseBasicParsing -TimeoutSec 10 "http://${Ip}:$PuertoInterno/api/health"
        if ($r.StatusCode -eq 200) { $bien = $true; break }
    } catch { Start-Sleep -Seconds 2 }
}
if ($bien) { Ok "responde en http://${Ip}:$PuertoInterno y https://$Dominio" }
else { Aviso 'No respondió. Visor de eventos > Aplicación (origen "IIS AspNetCore Module V2" o "Insst.Api").' }

# ---------------------------------------------------------------- avisos (no se cambia nada)
Paso 'Para saber'
if ((Get-WindowsFeature Web-WebSockets).InstallState -ne 'Installed') {
    Write-Host '   - WebSocket Protocol no está instalado: los avisos en vivo funcionan igual con otro transporte.'
    Write-Host '     Instalarlo es opcional y recicla los sitios de IIS: hacerlo solo en un horario tranquilo.'
}
Write-Host "   - Renovación del certificado (win-acme): ahora puede instalarlo en el sitio IIS '$Sitio', como los demás."
Write-Host "   - El servicio $Servicio quedó deshabilitado. Para borrarlo cuando todo esté bien: sc.exe delete $Servicio"
