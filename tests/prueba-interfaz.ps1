<#
  Prueba del launcher REAL ("Johto Launcher.exe") manejado con mensajes Win32 (tests\WinFormsDriver.cs).
  Usa datos temporales (JOHTO_LAUNCHER_DATA) y la caché de Minecraft de la prueba de integración (JOHTO_MINECRAFT_DIR)
  para no repetir la descarga de 1 GB. Necesita el servicio del pack en http://127.0.0.1:8088/manifest.json.

  Uso: powershell -ExecutionPolicy Bypass -File tests\prueba-interfaz.ps1 [-MinecraftDir <carpeta>]
#>
param(
    [string]$Launcher,
    [string]$MinecraftDir = (Join-Path ([IO.Path]::GetTempPath()) 'johto-launcher-pruebas\minecraft')
)
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $Launcher) { $Launcher = Join-Path $here "..\Johto Launcher.exe" }
$ErrorActionPreference = 'Stop'
Add-Type -Path (Join-Path $here 'WinFormsDriver.cs')
$D = [WinFormsDriver]
$Launcher = (Resolve-Path $Launcher).Path
$work = Join-Path ([IO.Path]::GetTempPath()) ("johto-ui-" + [Guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory $work | Out-Null
$script:passed = 0; $script:failed = 0; $script:started = @()

function Check([bool]$ok, [string]$name) {
    if ($ok) { $script:passed++; Write-Host "  OK    $name" }
    else { $script:failed++; Write-Host "  FALLO $name" -ForegroundColor Red }
}

function Start-Launcher([string]$data) {
    $psi = New-Object Diagnostics.ProcessStartInfo $Launcher
    $psi.UseShellExecute = $false
    $psi.EnvironmentVariables['JOHTO_LAUNCHER_DATA'] = $data
    $psi.EnvironmentVariables['JOHTO_MINECRAFT_DIR'] = $MinecraftDir
    $psi.EnvironmentVariables['JOHTO_LAUNCHER_MINIMIZED'] = '1'
    $p = [Diagnostics.Process]::Start($psi)
    $script:started += $p
    for ($i = 0; $i -lt 100; $i++) {
        foreach ($h in $D::TopWindows($p.Id)) { if ($D::GetText($h) -eq 'Johto · Launcher') { return @{ Process = $p; Window = $h } } }
        Start-Sleep -Milliseconds 200
    }
    throw "No aparece la ventana del launcher"
}
function El($app, [string]$id) { $h = $D::Find($app.Window, $id); if ($h -eq [IntPtr]::Zero) { $null } else { $h } }
function Text($app, [string]$id) { $h = El $app $id; if ($h) { $D::GetText($h) } else { $null } }
function Click($app, [string]$id) { $h = El $app $id; if (-not $h) { throw "No existe el control $id" }; $D::Click($h) }
function SetValue($app, [string]$id, [string]$value) { $D::SetText((El $app $id), $value) }
function WaitFor([scriptblock]$cond, [int]$seconds = 20) {
    $end = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $end) { try { if (& $cond) { return $true } } catch { }; Start-Sleep -Milliseconds 300 }
    return $false
}
function Stop-Launcher($app) { if (-not $app.Process.HasExited) { $app.Process.Kill(); $app.Process.WaitForExit() } }
function Config($dir) { $f = Join-Path $dir 'config.json'; if (Test-Path $f) { Get-Content $f -Raw -Encoding UTF8 | ConvertFrom-Json } else { $null } }

try {
    Write-Host "1. Primera apertura en un equipo limpio (sin ID de aplicación configurado)"
    $dataA = Join-Path $work 'A'
    $app = Start-Launcher $dataA
    Check ((Text $app 'estadoTitulo') -eq 'Primera vez en este equipo') "título: $(Text $app 'estadoTitulo')"
    Check ((Text $app 'botonPrincipal') -eq 'Jugar') "botón principal «Jugar»"
    Check ((Text $app 'cuenta') -like '*Inicio de sesión bloqueado*MicrosoftClientId*') "la cuenta indica el bloqueo y dónde configurarlo"
    Check ($null -eq (El $app 'iniciarSesion')) "sin botón de iniciar sesión mientras falte el ID"
    Check ((Text $app 'direccion') -eq '127.0.0.1:25565' -and (Text $app 'urlManifiesto') -eq 'http://127.0.0.1:8088/manifest.json') "dirección y URL iniciales del administrador"

    Write-Host "2. «Solo preparar»: descarga el pack real y comprueba Minecraft"
    Click $app 'preparar'
    Check (WaitFor { (Text $app 'estadoTitulo') -eq 'Johto está preparado' } 900) "preparado: $(Text $app 'estadoTitulo')"
    Check ((Text $app 'mensaje') -like '*Pack actualizado: 7 archivos descargados*') "mensaje: $(Text $app 'mensaje')"
    Check (Test-Path (Join-Path $dataA 'instancia\mods\Cobblemon-fabric-1.8.1+1.21.1.jar')) "mods en la instancia propia de Johto"
    Check ((Get-Content (Join-Path $dataA 'instancia\options.txt') -Raw) -like '*file/Cobblemon-Johto.zip*') "paquete de recursos activado"
    Stop-Launcher $app

    Write-Host "3. Segunda apertura y Jugar: sin descargas; se señala la parte bloqueada del inicio de sesión"
    $app = Start-Launcher $dataA
    Check ((Text $app 'estadoTitulo') -eq 'Johto está instalado') "título: $(Text $app 'estadoTitulo')"
    $before = (Get-Content (Join-Path $dataA 'launcher.log') -Encoding UTF8 | Where-Object { $_ -like '*descargados*' }).Count
    Click $app 'botonPrincipal'
    Check (WaitFor { (Text $app 'estadoTitulo') -eq 'Preparado, pero falta el inicio de sesión' } 120) "título: $(Text $app 'estadoTitulo')"
    Check ((Text $app 'mensaje') -like 'Bloqueado en: Microsoft*MicrosoftClientId*') "mensaje: $(Text $app 'mensaje')"
    $after = (Get-Content (Join-Path $dataA 'launcher.log') -Encoding UTF8 | Where-Object { $_ -like '*descargados*' }).Count
    Check ($before -eq $after) "segunda apertura sin descargas ($before → $after líneas de descarga en el registro)"
    Check ((Get-Process javaw -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$MinecraftDir*" }).Count -eq 0) "sin sesión no se abre Minecraft"

    Write-Host "4. Dirección del servidor y URL del pack, por separado"
    SetValue $app 'direccion' '192.168.1.20:25570'
    Check (WaitFor { (Text $app 'tipoDireccion') -eq 'sin guardar' } 5) "cambio sin guardar señalado"
    Click $app 'guardarDireccion'
    Check (WaitFor { (Config $dataA).ServerAddress -eq '192.168.1.20:25570' } 5) "dirección guardada en config.json"
    Check ((Text $app 'tipoDireccion') -eq '(Otro equipo)') "etiqueta «Otro equipo»"
    SetValue $app 'urlManifiesto' 'http://192.168.1.20:8088/manifest.json'
    Click $app 'guardarUrl'
    Check (WaitFor { (Text $app 'estadoUrl') -like '*HTTPS*' } 5) "HTTP fuera del equipo rechazado: $(Text $app 'estadoUrl')"
    SetValue $app 'urlManifiesto' 'https://johto.example.net/manifest.json'
    Click $app 'guardarUrl'
    Check (WaitFor { (Config $dataA).ManifestUrl -eq 'https://johto.example.net/manifest.json' } 5) "URL HTTPS guardada"
    Check ((Config $dataA).ServerAddress -eq '192.168.1.20:25570') "la URL no cambia la dirección del servidor"
    Stop-Launcher $app
    $app = Start-Launcher $dataA
    Check ((Text $app 'direccion') -eq '192.168.1.20:25570' -and (Text $app 'urlManifiesto') -eq 'https://johto.example.net/manifest.json') "ambas se conservan al reabrir"
    Click $app 'restablecerUrl'; Click $app 'usarEsteEquipo'
    Check (WaitFor { (Text $app 'direccion') -eq '127.0.0.1:25565' -and (Text $app 'urlManifiesto') -eq 'http://127.0.0.1:8088/manifest.json' } 5) "restablecer vuelve a los valores del administrador"
    Stop-Launcher $app

    Write-Host "5. Equipo limpio con el servicio del pack inaccesible"
    $dataB = Join-Path $work 'B'
    New-Item -ItemType Directory $dataB | Out-Null
    '{"ManifestUrl":"http://127.0.0.1:1/manifest.json","JoinDirectly":true}' | Set-Content (Join-Path $dataB 'config.json') -Encoding ASCII
    $app = Start-Launcher $dataB
    Click $app 'botonPrincipal'
    Check (WaitFor { (Text $app 'estadoTitulo') -eq 'No se ha podido completar' } 60) "título: $(Text $app 'estadoTitulo')"
    Check ((Text $app 'mensaje') -like '*No se puede leer el pack de Johto*Reintentar*') "mensaje: $(Text $app 'mensaje')"
    Check (-not (Test-Path (Join-Path $dataB 'instancia\mods'))) "no se ha creado una instancia a medias"
    Check ((Text $app 'botonPrincipal') -eq 'Jugar' -and $D::GetText((El $app 'botonPrincipal')) -ne $null) "se puede reintentar"
    Stop-Launcher $app
}
finally {
    foreach ($p in $script:started) { if (-not $p.HasExited) { $p.Kill() } }
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
Write-Host ""
Write-Host "$($script:passed) correctas, $($script:failed) fallidas"
if ($script:failed -gt 0) { exit 1 }
