# Johto Launcher

Launcher autónomo para Windows de los jugadores del servidor Cobblemon de Johto. El jugador abre
**`Johto Launcher.exe`** y pulsa **Jugar**: el launcher descarga Minecraft Java 1.21.1, Fabric, Java 21 y el
pack del servidor, inicia sesión con Microsoft y entra directamente en Johto.
No usa Modrinth App, CurseForge, Prism ni el launcher oficial, ni sus perfiles o sesiones.

## Para el jugador

Requisitos: Windows 10/11 de 64 bits (ya incluye .NET Framework 4.8), una cuenta de Microsoft con
Minecraft: Java Edition y ~2 GB libres.

1. Copia en una carpeta `Johto Launcher.exe` y `Johto Launcher.exe.config` (los dos juntos).
2. Abre **`Johto Launcher.exe`** y pulsa **Jugar**.
   - La primera vez descarga alrededor de 1 GB y abre el navegador para iniciar sesión con Microsoft.
   - Las siguientes veces sólo consulta el manifiesto y descarga lo que haya cambiado.
3. Minecraft se abre con el paquete de recursos de Johto activo y entra en el servidor. En Multijugador
   queda además la entrada «Johto» con la misma dirección.

Otros botones: **Solo preparar** (descarga todo sin abrir el juego), **Cancelar**, **Abrir carpeta del juego**,
**Cambiar de cuenta / Cerrar sesión**, y la dirección del servidor (**Guardar**, **Restablecer**, **Comprobar**).

### Dónde guarda cada cosa

```
%APPDATA%\JohtoLauncher\
  config.json        dirección del servidor y URL del pack elegidas por el jugador
  sesion.dat         sesión de Microsoft/Minecraft cifrada con DPAPI (sólo este usuario de Windows)
  launcher.log       registro del launcher (sin tokens)
  minecraft\         versions, libraries, assets y runtime\java-runtime-delta (Java 21 de Mojang)
  instancia\         carpeta del juego de Johto
    mods\            gestionada por el launcher: sólo los mods del pack
    resourcepacks\   el paquete de Johto + los que añada el jugador
    options.txt, saves\, screenshots\, servers.dat ...   del jugador, se conservan
    .johto\          estado del pack, descargas en curso y mods ajenos retirados
```

## Para el administrador

### 1. Servicio del pack

En el equipo anfitrión, abre `..\JohtoBeta\SERVIR-PACK.cmd` (o `..\JohtoBeta\INICIAR.cmd`, que también lo sirve
junto al servidor). Publica `distribucion\manifest.json` y `distribucion\objects\` en
`http://127.0.0.1:8088/manifest.json`. Déjalo abierto mientras se juega.

Para otros equipos, sirve el mismo contenido de `distribucion\` por **HTTPS** (primero `objects/`, por último
`manifest.json`). El launcher sólo acepta HTTP en el propio equipo (127.0.0.1/localhost).

### 2. Configurar el launcher antes de repartirlo

Edita `Johto Launcher.exe.config`:

```xml
<add key="ManifestUrl" value="https://tu-dominio/manifest.json" />
<add key="ServerAddress" value="tu-dominio-o-ip:25565" />
<add key="MicrosoftClientId" value="00000000-0000-0000-0000-000000000000" />
```

`build.cmd` no sobrescribe un `.config` que ya tenga estos valores.

### 3. Identificador de aplicación de Microsoft (necesario para jugar en el servidor)

El inicio de sesión usa el ID de cliente público registrado para Johto. Sin él, el launcher prepara el pack y
Minecraft, y avisa: «Inicio de sesión bloqueado… MicrosoftClientId». Para obtenerlo:

1. Azure Portal → Microsoft Entra ID → Registros de aplicaciones → Nuevo registro.
   Cuentas: **solo cuentas personales de Microsoft**. Redireccionamiento: **Cliente público/nativo (móvil y
   escritorio)** con `http://localhost`. En Autenticación, **Permitir flujos de cliente público: Sí**.
2. Copia el **Id. de aplicación (cliente)** en `MicrosoftClientId`.
3. Pide a Mojang acceso a los servicios de Minecraft para ese ID: https://aka.ms/mce-reviewappid
   Hasta que lo aprueben, Microsoft y Xbox aceptan la cuenta pero Minecraft responde 403; el launcher lo indica
   como «Bloqueado en: Minecraft… Mojang aún no lo ha autorizado».

El servidor mantiene `online-mode=true`; el launcher no ofrece modo sin conexión.

## Compilar

Requisitos: .NET SDK 6 o posterior y el *targeting pack* de .NET Framework 4.8.

```
build.cmd
```

## Pruebas

```
tests\ejecutar-pruebas.cmd
```

- **Simuladas** (siempre): servidor HTTP de pruebas con cortes de conexión y archivos incorrectos, y servicios
  de Microsoft/Xbox/Minecraft simulados. Cubren manifiesto, instalación limpia, segunda apertura, actualización
  con retirada de mods, interrupción y reintento, `options.txt`, `servers.dat`, argumentos y cuenta.
- **Integración real** (si responde `http://127.0.0.1:8088`): pack real del servicio, Minecraft/Fabric/Java
  descargados de Mojang y Fabric, y arranque real del juego con una **sesión de prueba** y conexión directa.
  Si no hay servidor de Minecraft en 25565, un receptor simulado comprueba que el cliente se conecta y envía
  su nombre. Una conexión con cuenta real requiere el ID de aplicación aprobado.
- **Ventana del exe real** (`tests\prueba-interfaz.ps1`), manejada con mensajes Win32 y datos temporales.

## Estructura

```
src/JohtoLauncher/Core/   lógica sin interfaz
  PackManifest, PackSync         manifiesto y sincronización verificada de mods/recursos
  MinecraftInstaller, Downloader Minecraft, Fabric, assets y Java desde Mojang/Fabric
  MicrosoftAuth                  Microsoft (PKCE) → Xbox → XSTS → Minecraft; SessionStore (DPAPI)
  GameLauncher, Nbt              arranque, options.txt y servers.dat
  LauncherService                orquesta todo
src/JohtoLauncher/Ui/MainForm.cs  ventana
tests/                            pruebas
version-anterior-modrinth.zip     beta anterior basada en Modrinth App
```
