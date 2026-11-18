<#
.SYNOPSIS
  Instala Inspecciones SST como servicio de Windows con HTTP.sys, sin tocar la configuración global
  de IIS ni reiniciarlo. Se ejecuta en el servidor, en PowerShell como administrador, DESPUÉS de la
  primera publicación con deploy.ps1. Se puede repetir sin problema: solo crea lo que falta.

.DESCRIPTION
  HTTP.sys es el componente de Windows que IIS usa por debajo. Varios programas pueden compartir los
  puertos 80 y 443 si cada uno registra sus propias direcciones (por nombre de dominio). La app
  registra la IP interna (http://192.168.200.71:8006/) y sst.movitecnica.pe; IIS sigue con los suyos.

    0. Comprueba el web.config que impide a IIS servir los archivos de la carpeta (está en wwwroot).
    1. Detiene el sitio de IIS "app_sst_sig" (solo ese sitio) para liberar el puerto 8006.
    2. Crea las carpetas de datos y el servicio InsstSst (cuenta virtual "NT SERVICE\InsstSst",
       inicio automático y reinicio si falla).
    3. Da permisos: lectura en la app, modificación en los datos.
    4. Reserva las direcciones en HTTP.sys para esa cuenta.
    5. Con -HuellaCertificado: enlaza el certificado a sst.movitecnica.pe:443 y agrega https a la
       configuración. Sirve también para la renovación (ver README).
    6. Arranca el servicio y comprueba /api/health.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File .\instalar-servicio.ps1
  powershell -ExecutionPolicy Bypass -File .\instalar-servicio.ps1 -HuellaCertificado 0123ABCD...
  powershell -ExecutionPolicy Bypass -File .\instalar-servicio.ps1 -SoloCertificado -HuellaCertificado 0123ABCD...
#>
param(
    [string]$Nombre = 'InsstSst',
    [string]$Carpeta = 'C:\inetpub\wwwroot\app_sst_sig',
    [string]$Datos = 'C:\apps\sst_datos',
    [string]$UrlInterna = 'http://192.168.200.71:8006/',
    [string]$Dominio = 'sst.movitecnica.pe',
    [string]$SitioIis = 'app_sst_sig',
    [string]$HuellaCertificado = '',
    [switch]$SoloCertificado
)

$ErrorActionPreference = 'Stop'
$cuenta = "NT SERVICE\$Nombre"
$exe = Join-Path $Carpeta 'Insst.Api.exe'
$config = Join-Path $Carpeta 'appsettings.Production.json'
# Identificador fijo de esta app para los enlaces de certificado de HTTP.sys.
$appId = '{6f1c2b5e-3a8d-4c7e-9b21-5d0e8a4f7c13}'

function Paso($texto) { Write-Host "`n== $texto" -ForegroundColor Cyan }
function Ok($texto) { Write-Host "   OK  $texto" -ForegroundColor Green }
function Aviso($texto) { Write-Host "   !!  $texto" -ForegroundColor Yellow }

$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
    [Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $admin) { throw 'Ejecuta este script en PowerShell como administrador.' }
if (-not (Test-Path $exe)) {
    throw "No está $exe. Publica primero desde el equipo de desarrollo con deploy.ps1 (crea la carpeta y la configuración)."
}
# La carpeta está dentro de wwwroot, que IIS publica: sin el web.config de protección (lo copia
# deploy.ps1) IIS entregaría appsettings.Production.json con la clave de la base.
$guardia = Join-Path $Carpeta 'web.config'
if (-not (Select-String -Quiet -Path $guardia -Pattern 'allowUnlisted="false"' -ErrorAction SilentlyContinue)) {
    throw "Falta el web.config de protección en $Carpeta. Vuelve a publicar con deploy.ps1 antes de seguir."
}
if (-not (Test-Path $config)) { throw "Falta $config. Vuelve a ejecutar deploy.ps1: la primera vez lo crea." }

function Reservar([string]$url) {
    $actual = netsh http show urlacl url=$url | Out-String
    if ($actual -match [regex]::Escape($cuenta)) { Ok "reservada $url"; return }
    if ($actual -match 'Reserved URL|URL reservada') { netsh http delete urlacl url=$url | Out-Null }
    $salida = netsh http add urlacl url=$url user="$cuenta" listen=yes
    if ($LASTEXITCODE -ne 0) { throw "No se pudo reservar $url : $salida" }
    Ok "reservada $url"
}

function LeerConfig { Get-Content -Raw -Encoding UTF8 $config | ConvertFrom-Json }
function GuardarConfig($cfg) { $cfg | ConvertTo-Json -Depth 10 | Set-Content -Encoding UTF8 $config }
function Propiedad($objeto, [string]$nombre, $valor) {
    $objeto | Add-Member -Force -NotePropertyName $nombre -NotePropertyValue $valor
}

if (-not $SoloCertificado) {
    Paso "Sitio de IIS '$SitioIis'"
    $appcmd = Join-Path $env:windir 'System32\inetsrv\appcmd.exe'
    if ((Test-Path $appcmd) -and (& $appcmd list site /name:$SitioIis)) {
        # Solo este sitio (estaba vacío): los demás sitios y la configuración global de IIS no se tocan.
        & $appcmd stop site /site.name:$SitioIis | Out-Null
        & $appcmd set site /site.name:$SitioIis /serverAutoStart:false | Out-Null
        Ok 'detenido y sin arranque automático (libera el puerto 8006). Se puede borrar más adelante.'
    } else { Ok 'no existe: nada que hacer' }

    Paso 'Carpetas'
    New-Item -ItemType Directory -Force -Path (Join-Path $Datos 'fotos') | Out-Null
    Ok "datos en $Datos"

    Paso "Servicio $Nombre"
    if (-not (Get-Service $Nombre -ErrorAction SilentlyContinue)) {
        $salida = sc.exe create $Nombre binPath= "`"$exe`"" start= delayed-auto obj= "$cuenta" DisplayName= 'Inspecciones SST'
        if ($LASTEXITCODE -ne 0) { throw "No se pudo crear el servicio: $salida" }
        Ok 'creado (inicio automático retrasado)'
    } else { Ok 'ya existía' }
    sc.exe description $Nombre 'API y app web de Inspecciones SST (HTTP.sys).' | Out-Null
    # Si se cae: reintenta a los 5 s, 5 s y 30 s; el contador se reinicia cada día.
    sc.exe failure $Nombre reset= 86400 actions= restart/5000/restart/5000/restart/30000 | Out-Null
    Ok 'se reinicia solo si falla'

    # Origen del Visor de eventos: la cuenta del servicio no puede crearlo por su cuenta.
    if (-not [Diagnostics.EventLog]::SourceExists('Insst.Api')) {
        New-EventLog -LogName Application -Source 'Insst.Api'
    }
    Ok 'errores en Visor de eventos > Aplicación, origen "Insst.Api"'

    Paso 'Permisos'
    icacls $Carpeta /grant "${cuenta}:(OI)(CI)RX" | Out-Null
    icacls $Datos /grant "${cuenta}:(OI)(CI)M" | Out-Null
    # La configuración tiene la clave de la base: solo administradores, SYSTEM y el servicio.
    icacls $config /inheritance:r /grant:r '*S-1-5-32-544:F' '*S-1-5-18:F' "${cuenta}:R" | Out-Null
    Ok "app (leer), datos (modificar), $([IO.Path]::GetFileName($config)) (solo el servicio y administradores)"

    Paso 'Direcciones en HTTP.sys'
    Reservar $UrlInterna
    Reservar "http://${Dominio}:80/"
}

if ($HuellaCertificado) {
    Paso "Certificado de $Dominio"
    $huella = ($HuellaCertificado -replace '[^0-9A-Fa-f]', '').ToUpper()
    # win-acme guarda por defecto en "Hospedaje web" (WebHosting); otros, en "Personal" (My).
    $almacen = $null; $cert = $null
    foreach ($nombreAlmacen in 'My', 'WebHosting') {
        $cert = Get-Item "Cert:\LocalMachine\$nombreAlmacen\$huella" -ErrorAction SilentlyContinue
        if ($cert) { $almacen = $nombreAlmacen; break }
    }
    if (-not $cert) { throw "No hay un certificado con huella $huella en Equipo local > Personal ni > Hospedaje web." }
    if (-not $cert.HasPrivateKey) { throw "El certificado $huella no tiene clave privada en este equipo." }
    if (-not ($cert.DnsNameList.Unicode -contains $Dominio)) { Aviso "El certificado no menciona $Dominio (es para: $($cert.DnsNameList.Unicode -join ', '))." }
    Ok "vence el $($cert.NotAfter.ToString('yyyy-MM-dd'))"
    netsh http delete sslcert hostnameport="${Dominio}:443" 2>&1 | Out-Null
    $salida = netsh http add sslcert hostnameport="${Dominio}:443" certhash=$huella certstorename=$almacen appid="$appId"
    if ($LASTEXITCODE -ne 0) { throw "No se pudo enlazar el certificado: $salida" }
    Ok "enlazado a ${Dominio}:443 (SNI; los certificados de los otros sitios no cambian)"
    Reservar "https://${Dominio}:443/"

    $cfg = LeerConfig
    $urls = @(("$($cfg.Urls)" -split ';') | Where-Object { $_ })
    if ($urls -notcontains "https://${Dominio}:443/") { $urls += "https://${Dominio}:443/" }
    Propiedad $cfg 'Urls' ($urls -join ';')
    if (-not $cfg.HttpSys) { Propiedad $cfg 'HttpSys' ([pscustomobject]@{ Activo = $true }) }
    Propiedad $cfg.HttpSys 'DominioHttps' $Dominio
    GuardarConfig $cfg
    Ok 'configuración: https agregado y http del dominio redirige a https'
}

Paso 'Arrancar'
Restart-Service $Nombre
Ok 'servicio iniciado'
$bien = $false
foreach ($i in 1..10) {
    try {
        $r = Invoke-WebRequest -UseBasicParsing -TimeoutSec 5 "$($UrlInterna.TrimEnd('/'))/api/health"
        if ($r.StatusCode -eq 200) { $bien = $true; break }
    } catch { Start-Sleep -Seconds 2 }
}
if ($bien) { Ok "responde en $UrlInterna" }
else { Aviso 'No respondió. Revisa Get-Service y el Visor de eventos (origen "Insst.Api" o "Service Control Manager").' }
