# Script de Build y Deploy para Android
# Para Windows PowerShell

param(
    [Parameter(Mandatory = $false)]
    [ValidateSet('debug', 'release')]
    [string]$BuildType = 'debug',
    
    [Parameter(Mandatory = $false)]
    [switch]$Install,
    
    [Parameter(Mandatory = $false)]
    [string]$Device,

    # Texto que verán los usuarios en el aviso de actualización.
    [string]$Notas = '',

    # Copia el APK y su version.json a la carpeta «descargas» del servidor: la web ofrece la
    # descarga y las apps instaladas avisan que hay una versión nueva.
    [switch]$Publicar,
    # Pruebas: app aparte (SST Pruebas) contra sstpruebas.movitecnica.pe, publicada en su propio sitio.
    [ValidateSet('Produccion', 'Pruebas')]
    [string]$Entorno = 'Produccion',
    [string]$DestinoDescargas = ''
)

# "Continue": npx, gradle y adb escriben avisos en stderr; en PowerShell 5.1, con "Stop", eso corta
# el script. Cada paso revisa $LASTEXITCODE.
$ErrorActionPreference = "Continue"

Write-Host "=========================================" -ForegroundColor Cyan
Write-Host "Build Android - Inspecciones SST" -ForegroundColor Cyan
Write-Host "=========================================" -ForegroundColor Cyan
Write-Host ""

$ProjectRoot = $PSScriptRoot
$esPruebas = $Entorno -eq 'Pruebas'
$sitioWeb = if ($esPruebas) { 'https://sstpruebas.movitecnica.pe' } else { 'https://sst.movitecnica.pe' }
if (-not $DestinoDescargas) {
    $DestinoDescargas = if ($esPruebas) { '\\192.168.200.71\wwwroot\app_sst_pruebas\descargas' }
                        else { '\\192.168.200.71\wwwroot\app_sst_sig\descargas' }
}
$AndroidDir = "$ProjectRoot\android"

Set-Location $ProjectRoot

# 0. Herramientas: Java 17 o 21 (el Gradle del proyecto no funciona con Java 25, el que trae
#    Android Studio) y el Android SDK (API 35).
function Get-VersionJava([string]$JavaHome) {
    $exe = Join-Path $JavaHome 'bin\java.exe'
    if (-not (Test-Path $exe)) { return 0 }
    $texto = (& cmd /c "`"$exe`" -version 2>&1") -join ' '
    if ($texto -match 'version "(\d+)') { return [int]$Matches[1] }
    return 0
}
$candidatos = @($env:JAVA_HOME) + @(Get-ChildItem 'C:\Program Files\Microsoft', 'C:\Program Files\Eclipse Adoptium',
    'C:\Program Files\Java', "$env:USERPROFILE\.jdks" -Directory -ErrorAction SilentlyContinue | ForEach-Object FullName)
$jdk = $candidatos | Where-Object { $_ -and (Get-VersionJava $_) -in 17..21 } | Select-Object -First 1
if (-not $jdk) {
    Write-Host "✗ Falta Java 17 o 21. Instálalo con: winget install Microsoft.OpenJDK.21" -ForegroundColor Red
    exit 1
}
$env:JAVA_HOME = $jdk
Write-Host "  Java: $jdk" -ForegroundColor Gray

$sdk = @($env:ANDROID_HOME, $env:ANDROID_SDK_ROOT, "$env:LOCALAPPDATA\Android\Sdk") |
    Where-Object { $_ -and (Test-Path (Join-Path $_ 'platforms')) } | Select-Object -First 1
if (-not $sdk) {
    Write-Host "✗ Falta el Android SDK. Abre Android Studio una vez (More Actions → SDK Manager) e instala Android 15 (API 35)." -ForegroundColor Red
    exit 1
}
# local.properties es propio de cada equipo (está en .gitignore).
Set-Content "$AndroidDir\local.properties" ("sdk.dir=" + ($sdk -replace '\\', '\\')) -Encoding ascii
Write-Host "  Android SDK: $sdk" -ForegroundColor Gray

# Versión: versionCode = número de commits (siempre sube) y versionName = versión de package.json.
$commits = [int]((git -C $ProjectRoot rev-list --count HEAD 2>$null) | Select-Object -First 1)
if (-not $commits) { $commits = 1 }
$paquete = Get-Content (Join-Path $ProjectRoot 'package.json') -Raw | ConvertFrom-Json
$partes = ($paquete.version -split '\.')
$versionName = "$($partes[0]).$($partes[1]).$commits"
$versionCode = $commits
Write-Host "  Versión: $versionName (código $versionCode)" -ForegroundColor Gray
$propiedades = @("-PinsstVersionCode=$versionCode", "-PinsstVersionName=$versionName")
if ($esPruebas) {
    $propiedades += '-PinsstEntorno=pruebas'
    Write-Host "  Entorno: PRUEBAS (app «SST Pruebas», API $sitioWeb)" -ForegroundColor Magenta
}

# 1. Build del frontend (API de producción o de pruebas: environment.android.ts / environment.android-pruebas.ts)
Write-Host "[1/4] Compilando frontend..." -ForegroundColor Yellow
npx ng build --configuration $(if ($esPruebas) { 'android-pruebas' } else { 'android' })
if ($LASTEXITCODE -ne 0) {
    Write-Host "✗ Error al compilar frontend" -ForegroundColor Red
    exit 1
}
Write-Host "✓ Frontend compilado" -ForegroundColor Green

# 2. Sincronizar con Capacitor
Write-Host "[2/4] Sincronizando con Android..." -ForegroundColor Yellow
npx cap sync android
if ($LASTEXITCODE -ne 0) {
    Write-Host "✗ Error al sincronizar con Android" -ForegroundColor Red
    exit 1
}
Write-Host "✓ Sincronizado con Android" -ForegroundColor Green

# 3. Build de Android
Set-Location $AndroidDir

if ($BuildType -eq 'release') {
    Write-Host "[3/4] Compilando APK/AAB de Release..." -ForegroundColor Yellow
    
    # Verificar que existe keystore
    if (-not (Test-Path "keystore.properties")) {
        Write-Host "⚠ No se encontró keystore.properties" -ForegroundColor Yellow
        Write-Host "  El APK será generado sin firmar" -ForegroundColor Yellow
    }
    
    # Compilar AAB (para Play Store)
    Write-Host "  Generando AAB..." -ForegroundColor Cyan
    .\gradlew.bat bundleRelease @propiedades
    
    if ($LASTEXITCODE -eq 0) {
        $AabPath = "$AndroidDir\app\build\outputs\bundle\release\app-release.aab"
        if (Test-Path $AabPath) {
            $AabSize = [math]::Round((Get-Item $AabPath).Length / 1MB, 2)
            Write-Host "✓ AAB generado: $AabSize MB" -ForegroundColor Green
            Write-Host "  Ubicación: $AabPath" -ForegroundColor Gray
        }
    }
    
    # Compilar APK (para distribución directa)
    Write-Host "  Generando APK..." -ForegroundColor Cyan
    .\gradlew.bat assembleRelease @propiedades
    
    if ($LASTEXITCODE -eq 0) {
        $ApkPath = "$AndroidDir\app\build\outputs\apk\release\app-release.apk"
        if (Test-Path $ApkPath) {
            $ApkSize = [math]::Round((Get-Item $ApkPath).Length / 1MB, 2)
            Write-Host "✓ APK generado: $ApkSize MB" -ForegroundColor Green
            Write-Host "  Ubicación: $ApkPath" -ForegroundColor Gray
        }
    }
    else {
        Write-Host "✗ Error al compilar release" -ForegroundColor Red
        exit 1
    }
    
}
else {
    Write-Host "[3/4] Compilando APK de Debug..." -ForegroundColor Yellow
    .\gradlew.bat assembleDebug @propiedades
    
    if ($LASTEXITCODE -ne 0) {
        Write-Host "✗ Error al compilar debug" -ForegroundColor Red
        exit 1
    }
    
    $ApkPath = "$AndroidDir\app\build\outputs\apk\debug\app-debug.apk"
    if (Test-Path $ApkPath) {
        $ApkSize = [math]::Round((Get-Item $ApkPath).Length / 1MB, 2)
        Write-Host "✓ APK Debug generado: $ApkSize MB" -ForegroundColor Green
        Write-Host "  Ubicación: $ApkPath" -ForegroundColor Gray
    }
}

# APK listo para publicar: frontend\dist-apk\inspecciones-sst.apk + version.json
$apkGenerado = if ($BuildType -eq 'release') { "$AndroidDir\app\build\outputs\apk\release\app-release.apk" }
               else { "$AndroidDir\app\build\outputs\apk\debug\app-debug.apk" }
$distApk = Join-Path $ProjectRoot 'dist-apk'
if (Test-Path $apkGenerado) {
    if ($BuildType -eq 'release' -and -not (Test-Path "$AndroidDir\keystore.properties")) {
        Write-Host "⚠ El APK de release no está firmado: no se puede instalar ni publicar." -ForegroundColor Yellow
        $Publicar = $false
    }
    New-Item -ItemType Directory -Force -Path $distApk | Out-Null
    Copy-Item -Force $apkGenerado (Join-Path $distApk 'inspecciones-sst.apk')
    $version = [ordered]@{
        version   = $versionName
        codigo    = $versionCode
        archivo   = 'inspecciones-sst.apk'
        fecha     = (Get-Date).ToString('yyyy-MM-ddTHH:mm:ssK')
        tamano_mb = [math]::Round((Get-Item $apkGenerado).Length / 1MB, 1)
        tipo      = $BuildType
        notas     = $Notas
    }
    $version | ConvertTo-Json | Set-Content (Join-Path $distApk 'version.json') -Encoding utf8
    Write-Host "✓ Listo para publicar: $distApk" -ForegroundColor Green

    if ($Publicar) {
        Write-Host "  Publicando en $DestinoDescargas ..." -ForegroundColor Cyan
        New-Item -ItemType Directory -Force -Path $DestinoDescargas | Out-Null
        # Primero el APK y al final version.json: nadie recibe el aviso antes de que el archivo esté.
        Copy-Item -Force (Join-Path $distApk 'inspecciones-sst.apk') $DestinoDescargas
        Copy-Item -Force (Join-Path $distApk 'version.json') $DestinoDescargas
        Write-Host "✓ Publicado: $sitioWeb/descargas/inspecciones-sst.apk" -ForegroundColor Green
    }
}

# 4. Instalar en dispositivo (opcional)
if ($Install) {
    Write-Host "[4/4] Instalando en dispositivo..." -ForegroundColor Yellow
    
    # Verificar adb
    try {
        $AdbPath = (Get-Command adb -ErrorAction Stop).Source
    }
    catch {
        Write-Host "✗ ADB no encontrado. Instala Android SDK Platform Tools" -ForegroundColor Red
        exit 1
    }
    
    # Listar dispositivos
    $Devices = adb devices | Select-String -Pattern "device$"
    
    if ($Devices.Count -eq 0) {
        Write-Host "✗ No se encontraron dispositivos conectados" -ForegroundColor Red
        Write-Host "  Conecta un dispositivo por USB o inicia un emulador" -ForegroundColor Yellow
        exit 1
    }
    
    Write-Host "  Dispositivos disponibles:" -ForegroundColor Cyan
    adb devices
    
    # Instalar APK
    if ($BuildType -eq 'release') {
        $InstallApk = "$AndroidDir\app\build\outputs\apk\release\app-release.apk"
    }
    else {
        $InstallApk = "$AndroidDir\app\build\outputs\apk\debug\app-debug.apk"
    }
    
    if ($Device) {
        Write-Host "  Instalando en dispositivo: $Device" -ForegroundColor Cyan
        adb -s $Device install -r $InstallApk
    }
    else {
        Write-Host "  Instalando en primer dispositivo..." -ForegroundColor Cyan
        adb install -r $InstallApk
    }
    
    if ($LASTEXITCODE -eq 0) {
        Write-Host "✓ App instalada exitosamente" -ForegroundColor Green
        
        # Opcional: Iniciar la app
        Write-Host "  Iniciando app..." -ForegroundColor Cyan
        adb shell am start -n pe.movitecnica.inspeccionessst/.MainActivity
    }
    else {
        Write-Host "⚠ Error al instalar app" -ForegroundColor Yellow
    }
}
else {
    Write-Host "[4/4] Omitiendo instalación (usa -Install para instalar)" -ForegroundColor Gray
}

# Resumen
Write-Host ""
Write-Host "=========================================" -ForegroundColor Cyan
Write-Host "✓ BUILD COMPLETADO" -ForegroundColor Green
Write-Host "=========================================" -ForegroundColor Cyan
Write-Host "Tipo: $BuildType" -ForegroundColor White
Write-Host "Ubicación: $AndroidDir\app\build\outputs\" -ForegroundColor White
Write-Host ""

if ($BuildType -eq 'release') {
    Write-Host "📦 Archivos generados:" -ForegroundColor Yellow
    Write-Host "  • AAB (Play Store): app\build\outputs\bundle\release\app-release.aab" -ForegroundColor White
    Write-Host "  • APK (Directo):    app\build\outputs\apk\release\app-release.apk" -ForegroundColor White
}
else {
    Write-Host "📦 APK Debug: app\build\outputs\apk\debug\app-debug.apk" -ForegroundColor White
}

Write-Host ""
Write-Host "Uso:" -ForegroundColor Cyan
Write-Host "  Debug:   .\build-android.ps1 -BuildType debug" -ForegroundColor Gray
Write-Host "  Release: .\build-android.ps1 -BuildType release" -ForegroundColor Gray
Write-Host "  Install: .\build-android.ps1 -BuildType debug -Install" -ForegroundColor Gray
Write-Host "=========================================" -ForegroundColor Cyan

Set-Location $ProjectRoot
