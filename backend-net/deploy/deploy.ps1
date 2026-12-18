<#
.SYNOPSIS
  Compila, prueba y publica Inspecciones SST (API C# + app Ionic) en el servidor.

  -Modo IIS (por defecto): sitio de IIS "app_sst_sig", como los demás sistemas del servidor. Se
   prepara una vez con configurar-iis.ps1 en el servidor (no instala nada ni reinicia IIS).
  -Modo Servicio: alternativa como servicio de Windows con HTTP.sys (instalar-servicio.ps1).
  En los dos modos la app se publica con su propio .NET 9 incluido (no depende del servidor).

.DESCRIPTION
  Se ejecuta desde el equipo de desarrollo, en la raíz del repositorio o desde cualquier carpeta:

    1. Corre las pruebas de C# (se puede saltar con -SinPruebas).
    2. Compila la app Ionic para IIS (frontend/www-iis) y publica la API en Release.
    3. Junta las dos en backend-net/publish/app_sst_sig (la app queda en wwwroot).
    4. Detiene la app (app_offline.htm en IIS, o el servicio), copia solo lo que cambió y la vuelve a abrir.
       En modo IIS, si aún existe el servicio InsstSst, lo detiene y lo deshabilita (cambio de modo).
    5. Comprueba que /api/health responda.

  Nunca copia ni borra en el servidor appsettings.Production.json (claves) ni la carpeta logs.
  La primera vez, si ese archivo no existe, lo crea preguntando los datos (la clave de la base
  se escribe oculta y solo queda en el servidor).

  Los cambios de base de datos NO se aplican aquí: si hay migraciones nuevas, genera el script con
  -ScriptBaseDatos y ejecútalo en SSMS con una cuenta administradora.

.EXAMPLE
  .\backend-net\deploy\deploy.ps1
  .\backend-net\deploy\deploy.ps1 -SoloPreparar          # compila y deja el paquete, sin copiar
  .\backend-net\deploy\deploy.ps1 -SinCompilarApp        # reutiliza frontend\www-iis (si falta memoria para compilar)
  .\backend-net\deploy\deploy.ps1 -ScriptBaseDatos       # solo genera el script SQL de tablas
  .\backend-net\deploy\deploy.ps1 -Entorno Pruebas       # sitio de pruebas (sstpruebas.movitecnica.pe)
#>
param(
    [ValidateSet('Servicio', 'IIS')]
    [string]$Modo = 'IIS',
    # Pruebas: otro sitio de IIS (app_sst_pruebas), otra base y la cinta «Entorno de pruebas».
    # Cambia los valores por defecto de Destino, NombreServicio, UrlPublica y UrlInterna.
    [ValidateSet('Produccion', 'Pruebas')]
    [string]$Entorno = 'Produccion',
    [string]$Servidor = '192.168.200.71',
    [string]$Destino = '\\192.168.200.71\wwwroot\app_sst_sig',
    [string]$NombreServicio = 'InsstSst',
    [string]$UrlPublica = 'https://sst.movitecnica.pe',
    # Dirección en la red interna, para comprobar mientras no haya DNS.
    [string]$UrlInterna = 'http://192.168.200.71:8006',
    [switch]$SinPruebas,
    [switch]$SinCompilarApp,
    [switch]$SoloPreparar,
    [switch]$ScriptBaseDatos,
    [switch]$Forzar
)

$ErrorActionPreference = 'Stop'
$esPruebas = $Entorno -eq 'Pruebas'
if ($esPruebas) {
    if (-not $PSBoundParameters.ContainsKey('Destino')) { $Destino = '\\192.168.200.71\wwwroot\app_sst_pruebas' }
    if (-not $PSBoundParameters.ContainsKey('NombreServicio')) { $NombreServicio = 'InsstSstPruebas' }
    if (-not $PSBoundParameters.ContainsKey('UrlPublica')) { $UrlPublica = 'https://sstpruebas.movitecnica.pe' }
    # Pruebas no tiene puerto interno (el 8007 lo usa otro sistema): solo el dominio.
    if (-not $PSBoundParameters.ContainsKey('UrlInterna')) { $UrlInterna = $UrlPublica }
}
# Configuración de producción: la de pruebas se arma a partir de ella la primera vez.
$configProduccion = '\\192.168.200.71\wwwroot\app_sst_sig\appsettings.Production.json'
$raiz = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$backend = Join-Path $raiz 'backend-net'
$frontend = Join-Path $raiz 'frontend'
$proyecto = Join-Path $backend 'src\Insst.Api\Insst.Api.csproj'
$paquete = Join-Path $backend 'publish\app_sst_sig'
$temporal = Join-Path $env:TEMP 'insst-deploy'
$configServidor = 'appsettings.Production.json'
$esServicio = $Modo -eq 'Servicio'

function Paso($texto) { Write-Host "`n== $texto" -ForegroundColor Cyan }
function Ok($texto) { Write-Host "   OK  $texto" -ForegroundColor Green }
function Aviso($texto) { Write-Host "   !!  $texto" -ForegroundColor Yellow }
function Ejecutar([string]$descripcion, [scriptblock]$bloque) {
    # Los programas externos (npx, dotnet) escriben avisos en stderr: en PowerShell 5.1 eso
    # cuenta como error si se detiene ante cualquiera. Solo importa su código de salida.
    $anterior = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        & $bloque 2>&1 | ForEach-Object {
            $linea = if ($_ -is [Management.Automation.ErrorRecord]) { $_.TargetObject } else { $_ }
            if ("$linea".Trim()) { "$linea" }
        }
    }
    finally { $ErrorActionPreference = $anterior }
    if ($LASTEXITCODE -ne 0) { throw "$descripcion falló (código $LASTEXITCODE)." }
}

# ---------------------------------------------------------------- script de base de datos
if ($ScriptBaseDatos) {
    Paso 'Script SQL de tablas (idempotente)'
    $salida = Join-Path $backend 'publish\esquema.sql'
    New-Item -ItemType Directory -Force -Path (Split-Path $salida) | Out-Null
    Push-Location $backend
    try {
        Ejecutar 'dotnet tool restore' { dotnet tool restore | Out-Null }
        Ejecutar 'Generar el script' {
            dotnet tool run dotnet-ef migrations script --idempotent --configuration Release -p $proyecto -o $salida
        }
    } finally { Pop-Location }
    Ok $salida
    Write-Host '   Ejecútalo en SSMS sobre la base de la app con una cuenta administradora.'
    Write-Host '   Base nueva: después ejecuta también backend-net\deploy\sembrar-roles-permisos.sql.'
    return
}

# ---------------------------------------------------------------- versión
Paso 'Versión'
$commit = (git -C $raiz rev-parse --short HEAD).Trim()
$rama = (git -C $raiz rev-parse --abbrev-ref HEAD).Trim()
$sucio = [bool](git -C $raiz status --porcelain)
Ok "rama $rama, commit $commit"
if ($sucio) { Aviso 'Hay cambios sin commit: se publicará lo que está en disco, no lo del commit.' }

# ---------------------------------------------------------------- pruebas
if (-not $SinPruebas) {
    Paso 'Pruebas de C#'
    # Carpeta aparte para no chocar con una API que esté corriendo en desarrollo.
    Ejecutar 'Las pruebas' {
        dotnet test (Join-Path $backend 'tests\Insst.Api.Tests') --artifacts-path (Join-Path $temporal 'pruebas') --nologo -v q
    }
    Ok 'todas pasan'
}

# ---------------------------------------------------------------- compilar
Paso 'App Ionic (configuración iis)'
if ($SinCompilarApp) {
    # Reutiliza la compilación anterior (por ejemplo, si al equipo le falta memoria para compilar).
    $indice = Join-Path $frontend 'www-iis\index.html'
    if (-not (Test-Path $indice)) { throw 'No hay una compilación previa en frontend\www-iis: quita -SinCompilarApp.' }
    Aviso "se usa la compilación existente de frontend\www-iis ($((Get-Item $indice).LastWriteTime.ToString('dd/MM HH:mm')))"
} else {
    Push-Location $frontend
    try {
        if (-not (Test-Path 'node_modules')) { Ejecutar 'npm ci' { npm ci } }
        Ejecutar 'La compilación de Ionic' { npx ng build --configuration iis }
    } finally { Pop-Location }
}
Ok 'frontend\www-iis'

Paso 'API (Release)'
if (Test-Path $paquete) { Remove-Item -Recurse -Force $paquete }
# Se publica con su propio .NET incluido: no depende de lo que haya instalado en el servidor, y los
# parches de .NET se aplican volviendo a publicar (sin tocar IIS).
$opcionesPublicacion = @('-r', 'win-x64', '--self-contained', 'true')
Ejecutar 'La publicación de la API' { dotnet publish $proyecto -c Release -o $paquete @opcionesPublicacion --nologo -v q }
# La carpeta está dentro de wwwroot, que IIS publica: en modo servicio el web.config le prohíbe a IIS
# servir cualquier archivo de ella (si no, appsettings.Production.json sería descargable).
$guardia = Join-Path $PSScriptRoot 'web.servicio.config'
if ($esServicio) { Copy-Item -Force $guardia (Join-Path $paquete 'web.config') }
# Los scripts del servidor viajan con la app (en IIS no se pueden descargar: todo lo atiende la app).
foreach ($script in 'configurar-iis.ps1', 'instalar-servicio.ps1') {
    Copy-Item -Force (Join-Path $PSScriptRoot $script) $paquete
}
$web = Join-Path $paquete 'wwwroot'
New-Item -ItemType Directory -Force -Path $web | Out-Null
Copy-Item -Recurse -Force (Join-Path $frontend 'www-iis\*') $web
foreach ($sobra in 'appsettings.Development.json', $configServidor) {
    Remove-Item -Force -ErrorAction SilentlyContinue (Join-Path $paquete $sobra)
}
"$commit $rama $(Get-Date -Format 'yyyy-MM-dd HH:mm')$(if ($sucio) { ' (con cambios sin commit)' })" |
    Set-Content -Encoding UTF8 (Join-Path $paquete 'version.txt')
Ok "paquete listo en $paquete"

if ($SoloPreparar) { return }

# ---------------------------------------------------------------- servidor
Paso "Servidor: $Destino"
$recurso = ($Destino -split '\\')[0..3] -join '\'
if (-not (Test-Path $Destino) -and (Test-Path $recurso)) {
    New-Item -ItemType Directory -Force -Path $Destino | Out-Null
    Ok 'carpeta creada'
}
if (-not (Test-Path $Destino)) {
    throw "No se puede abrir $Destino. Conéctate con: net use $recurso /user:<servidor>\<usuario administrador>"
}
$contenido = @(Get-ChildItem -Force $Destino | Where-Object { $_.Name -notin 'logs', $configServidor, 'app_offline.htm', 'web.config' })
$esNuestra = (Test-Path (Join-Path $Destino 'Insst.Api.dll')) -or (Test-Path (Join-Path $Destino 'Insst.Api.exe'))
if ($contenido.Count -gt 0 -and -not $esNuestra -and -not $Forzar) {
    Aviso 'La carpeta del servidor tiene archivos que no son de esta app:'
    $contenido | Select-Object -First 10 | ForEach-Object { Write-Host "      $($_.Name)" }
    throw 'La copia los borraría. Revisa la carpeta y, si se pueden borrar, vuelve a ejecutar con -Forzar.'
}

if ($esServicio) {
    # Antes de que exista la clave en el servidor, la carpeta ya debe estar protegida.
    Copy-Item -Force $guardia (Join-Path $Destino 'web.config')
    Ok 'web.config de protección en su sitio (IIS no sirve nada de esta carpeta)'
}

$rutaConfig = Join-Path $Destino $configServidor
if ($esPruebas -and -not (Test-Path $rutaConfig)) {
    Paso "Primera vez en pruebas: crear $configServidor a partir del de producción"
    if (-not (Test-Path $configProduccion)) { throw "No se puede leer $configProduccion para copiar la configuración." }
    $config = Get-Content -Raw -Encoding UTF8 $configProduccion | ConvertFrom-Json
    $baseSql = Read-Host '   Base de datos de pruebas [MVT_SST_PRUEBAS]'; if (-not $baseSql) { $baseSql = 'MVT_SST_PRUEBAS' }
    $usuarioSql = Read-Host '   Usuario SQL de pruebas [MVT_SST_PRUEBAS_USER]'; if (-not $usuarioSql) { $usuarioSql = 'MVT_SST_PRUEBAS_USER' }
    $claveSegura = Read-Host '   Clave de ese usuario (no se muestra)' -AsSecureString
    $puntero = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($claveSegura)
    try { $claveSql = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($puntero) }
    finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($puntero) }
    if (-not $claveSql) { throw 'La clave no puede estar vacía.' }
    if ($claveSql -match ';') { throw 'La clave no puede contener ";" (rompe la cadena de conexión). Cámbiala en SQL Server.' }
    $soloPara = Read-Host '   Correos que recibirán TODOS los avisos de pruebas (separados por coma)'
    $listaCorreos = @($soloPara -split '[,; ]+' | Where-Object { $_ -match '^[^@\s]+@[^@\s]+$' })
    if ($listaCorreos.Count -eq 0) { throw 'Escribe al menos un correo: en pruebas los avisos no deben llegarle a otras personas.' }

    $servidorSql = if ("$($config.ConnectionStrings.Default)" -match '(?i)Server=([^;]+)') { $Matches[1] } else { '192.168.200.95' }
    $config.ConnectionStrings.Default = "Server=$servidorSql;Database=$baseSql;User Id=$usuarioSql;Password=$claveSql;Encrypt=True;TrustServerCertificate=True"
    $claveSql = $null
    $dominio = ([Uri]$UrlPublica).Host
    $config | Add-Member -Force -NotePropertyName Entorno -NotePropertyValue 'Pruebas'
    $config | Add-Member -Force -NotePropertyName DominioHttps -NotePropertyValue $dominio
    if (-not $config.Storage) { $config | Add-Member -Force -NotePropertyName Storage -NotePropertyValue ([pscustomobject]@{}) }
    $config.Storage | Add-Member -Force -NotePropertyName FotosRoot -NotePropertyValue 'C:\apps\sst_pruebas_datos\fotos'
    if (-not $config.Notificaciones) { $config | Add-Member -Force -NotePropertyName Notificaciones -NotePropertyValue ([pscustomobject]@{}) }
    $config.Notificaciones | Add-Member -Force -NotePropertyName FrontendUrl -NotePropertyValue $UrlPublica
    if (-not $config.Correo) { $config | Add-Member -Force -NotePropertyName Correo -NotePropertyValue ([pscustomobject]@{}) }
    $config.Correo | Add-Member -Force -NotePropertyName SoloPara -NotePropertyValue $listaCorreos
    if ($config.Microsoft) {
        $config.Microsoft | Add-Member -Force -NotePropertyName RedirectUri -NotePropertyValue "$UrlPublica/api/v1/auth/microsoft/callback"
        $config.Microsoft | Add-Member -Force -NotePropertyName FrontendUrl -NotePropertyValue $UrlPublica
    }
    foreach ($sobra in 'HttpSys', 'Urls') { if ($config.PSObject.Properties[$sobra]) { $config.PSObject.Properties.Remove($sobra) } }
    $config | ConvertTo-Json -Depth 10 | Set-Content -Encoding UTF8 $rutaConfig
    $config = $null
    Ok "creado con la base $baseSql; los correos de pruebas van solo a: $($listaCorreos -join ', ')"
}
if (-not (Test-Path $rutaConfig)) {
    Paso "Primera vez: crear $configServidor en el servidor"
    $servidorSql = Read-Host '   Servidor SQL [192.168.200.95]'; if (-not $servidorSql) { $servidorSql = '192.168.200.95' }
    $baseSql = Read-Host '   Base de datos [MVT_SST]'; if (-not $baseSql) { $baseSql = 'MVT_SST' }
    $usuarioSql = Read-Host '   Usuario SQL [MVT_SST_USER]'; if (-not $usuarioSql) { $usuarioSql = 'MVT_SST_USER' }
    $claveSegura = Read-Host '   Clave del usuario SQL (no se muestra)' -AsSecureString
    $puntero = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($claveSegura)
    try { $claveSql = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($puntero) }
    finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($puntero) }
    if (-not $claveSql) { throw 'La clave no puede estar vacía.' }
    if ($claveSql -match ';') { throw 'La clave no puede contener ";" (rompe la cadena de conexión). Cámbiala en SQL Server.' }
    $fotosPorDefecto = 'C:\apps\sst_datos\fotos'
    $fotos = Read-Host "   Carpeta de fotos en el servidor [$fotosPorDefecto]"
    if (-not $fotos) { $fotos = $fotosPorDefecto }

    $config = [ordered]@{
        ConnectionStrings = [ordered]@{
            Default = "Server=$servidorSql;Database=$baseSql;User Id=$usuarioSql;Password=$claveSql;Encrypt=True;TrustServerCertificate=True"
        }
        Database = [ordered]@{ CompatibilityLevel = 150 }
        Storage = [ordered]@{ FotosRoot = $fotos }
        Notificaciones = [ordered]@{ FrontendUrl = $UrlPublica }
        Microsoft = [ordered]@{
            RedirectUri = "$UrlPublica/api/v1/auth/microsoft/callback"
            FrontendUrl = $UrlPublica
        }
    }
    if ($esServicio) {
        # HTTP.sys: la IP interna y el dominio por http. El https se agrega con
        # instalar-servicio.ps1 -HuellaCertificado cuando exista el certificado.
        $config.HttpSys = [ordered]@{ Activo = $true }
        $config.Urls = "$($UrlInterna.TrimEnd('/'))/;http://$(([Uri]$UrlPublica).Host):80/"
    }
    $config | ConvertTo-Json -Depth 5 | Set-Content -Encoding UTF8 $rutaConfig
    $claveSql = $null
    Ok "creado (la clave solo está en el servidor). Para cambiarlo, edita $rutaConfig"
}

Paso 'Copiar'
function ControlServicio([string[]]$argumentos) {
    # sc.exe en el servidor remoto. Solo importa su código de salida (ver Ejecutar).
    $ErrorActionPreference = 'Continue'
    $salida = & sc.exe "\\$Servidor" @argumentos 2>&1 | ForEach-Object { "$_" }
    [pscustomobject]@{ Codigo = $LASTEXITCODE; Texto = ($salida -join "`n") }
}
function DetenerServicio {
    ControlServicio @('stop', $NombreServicio) | Out-Null
    foreach ($i in 1..30) {
        if ((ControlServicio @('query', $NombreServicio)).Texto -match 'STOPPED') { break }
        Start-Sleep -Seconds 1
    }
}
if (-not $esServicio) {
    # Cambio de modo: el servicio tiene abiertos los archivos y las direcciones de la app.
    $consulta = ControlServicio @('query', $NombreServicio)
    if ($consulta.Codigo -eq 0) {
        DetenerServicio
        ControlServicio @('config', $NombreServicio, 'start=', 'disabled') | Out-Null
        Ok "servicio $NombreServicio detenido y deshabilitado (ahora la atiende IIS; se puede volver atrás, ver README)"
    } elseif ($consulta.Codigo -ne 1060) {
        Aviso "No se pudo consultar el servicio $NombreServicio en $Servidor (sc código $($consulta.Codigo))."
        throw "Si existe, detenlo en el servidor (Stop-Service $NombreServicio; Set-Service $NombreServicio -StartupType Disabled) o conéctate con net use \\$Servidor\IPC$ y vuelve a ejecutar."
    }
}
if ($esServicio) {
    $consulta = ControlServicio @('query', $NombreServicio)
    $hayServicio = $consulta.Codigo -eq 0
    if ($consulta.Codigo -eq 1060) {
        Aviso "El servicio $NombreServicio no existe todavía: se copian los archivos y no se arranca nada."
        Aviso 'Después ejecuta instalar-servicio.ps1 en el servidor (ver README).'
    } elseif (-not $hayServicio) {
        throw "No se pudo consultar el servicio en $Servidor (sc código $($consulta.Codigo)). Conéctate antes con: net use \\$Servidor\IPC$ /user:<servidor>\<administrador>  o detén el servicio en el servidor (Stop-Service $NombreServicio) y vuelve a ejecutar."
    }
    if ($hayServicio) {
        DetenerServicio
        Ok 'servicio detenido'
    }
    try {
        # /MIR deja el servidor igual que el paquete, salvo la configuración del servidor y los logs.
        robocopy $paquete $Destino /MIR /XF $configServidor /XD logs descargas /R:5 /W:3 /NFL /NDL /NP /NJH
        if ($LASTEXITCODE -ge 8) { throw "robocopy falló (código $LASTEXITCODE)." }
        Ok 'archivos copiados'
    } finally {
        if ($hayServicio) {
            $inicio = ControlServicio @('start', $NombreServicio)
            if ($inicio.Codigo -eq 0) { Ok 'servicio iniciado' } else { Aviso "No arrancó el servicio: $($inicio.Texto)" }
        }
    }
} else {
    $offline = Join-Path $Destino 'app_offline.htm'
    @'
<!doctype html><html lang="es"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width">
<title>Actualizando</title></head><body style="font-family:sans-serif;text-align:center;padding:3rem">
<h2>Inspecciones SST se está actualizando</h2><p>Vuelve a intentarlo en un minuto.</p></body></html>
'@ | Set-Content -Encoding UTF8 $offline
    Start-Sleep -Seconds 3   # da tiempo a IIS para detener la app y soltar los archivos
    try {
        robocopy $paquete $Destino /MIR /XF $configServidor app_offline.htm /XD logs descargas /R:5 /W:3 /NFL /NDL /NP /NJH
        if ($LASTEXITCODE -ge 8) { throw "robocopy falló (código $LASTEXITCODE)." }
        Ok 'archivos copiados'
    } finally {
        Remove-Item -Force -ErrorAction SilentlyContinue $offline
    }
    Ok 'app abierta de nuevo'
}

# ---------------------------------------------------------------- comprobación
Paso 'Comprobar /api/health'
$bien = $false
foreach ($intento in 1..10) {
    foreach ($base in $UrlPublica, $UrlInterna) {
        try {
            $r = Invoke-WebRequest -UseBasicParsing -TimeoutSec 10 "$base/api/health"
            if ($r.StatusCode -eq 200) { $bien = $true; break }
        } catch { }
    }
    if ($bien) { break }
    Start-Sleep -Seconds 3
}
if ($bien) { Ok "la API responde en $base. Versión publicada: $commit" }
else {
    Aviso 'No respondió desde este equipo (puede ser DNS o firewall). Revísalo en el servidor:'
    if ($esServicio) {
        Aviso "  - Get-Service $NombreServicio  (¿está Running?)"
        Aviso '  - Visor de eventos > Registros de Windows > Aplicación (origen "Insst.Api" o "Service Control Manager")'
    } else {
        Aviso '  - Si es la primera vez en IIS, en el servidor y como administrador:'
        if ($esPruebas) {
            Aviso '      cd C:\inetpub\wwwroot\app_sst_pruebas; powershell -ExecutionPolicy Bypass -File .\configurar-iis.ps1 -Entorno Pruebas'
        } else {
            Aviso '      cd C:\inetpub\wwwroot\app_sst_sig; powershell -ExecutionPolicy Bypass -File .\configurar-iis.ps1'
        }
        Aviso '  - Visor de eventos > Registros de Windows > Aplicación (origen "IIS AspNetCore Module V2")'
        Aviso "  - o pon stdoutLogEnabled=""true"" en $Destino\web.config y mira la carpeta logs"
    }
}

# El código de salida no debe quedar con el de robocopy (1-7 = copió bien): 0 = publicado y la API
# responde; 2 = publicado, pero no se pudo comprobar desde este equipo. Los fallos ya cortaron antes.
if ($bien) { exit 0 } else { exit 2 }
