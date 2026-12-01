@echo off
setlocal
rem Compila el launcher y las pruebas y lo ejecuta todo con datos temporales.
rem   Pruebas simuladas: siempre (servidor HTTP de pruebas y cuenta simulada).
rem   Integracion real: si el servicio del pack responde en http://127.0.0.1:8088 (..\JohtoBeta\SERVIR-PACK.cmd).
rem     Descarga Minecraft, Fabric y Java de Mojang (1 GB la primera vez, en %TEMP%\johto-launcher-pruebas\minecraft),
rem     arranca el juego con una sesion de prueba y lo cierra. Despues prueba la ventana del exe real.
cd /d "%~dp0.."
call "%~dp0..\build.cmd" || exit /b 1
set "out=%TEMP%\johto-launcher-pruebas"
dotnet build "tests\JohtoLauncher.Tests\JohtoLauncher.Tests.csproj" -c Debug -nologo -v q -o "%out%\tests" || exit /b 1
echo.
echo === Pruebas simuladas ===
"%out%\tests\JohtoLauncher.Tests.exe" || exit /b 1
powershell -NoProfile -Command "try { Invoke-WebRequest -UseBasicParsing -TimeoutSec 3 http://127.0.0.1:8088/manifest.json | Out-Null; exit 0 } catch { exit 1 }"
if errorlevel 1 (
    echo.
    echo Integracion omitida: abre ..\JohtoBeta\SERVIR-PACK.cmd, dejalo abierto y repite estas pruebas.
    exit /b 2
)
echo.
echo === Integracion real: servicio del pack, Mojang, Fabric y arranque del juego ===
"%out%\tests\JohtoLauncher.Tests.exe" --integracion http://127.0.0.1:8088/manifest.json || exit /b 1
echo.
echo === Ventana del ejecutable real ===
powershell -NoProfile -ExecutionPolicy Bypass -File "tests\prueba-interfaz.ps1" || exit /b 1
echo.
echo Todas las pruebas han pasado.
