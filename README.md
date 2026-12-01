# Johto Launcher

A small, non-commercial Windows launcher for **Johto**, a private Cobblemon (Fabric) server for
Minecraft: Java Edition. Spanish documentation: [LEEME.md](LEEME.md).

The player opens `Johto Launcher.exe` and presses **Jugar** (Play). The launcher:

1. Downloads the server's client pack (mods and resource pack) from the server's own HTTPS service,
   verifying every file's size and SHA-256 before it is used.
2. Installs vanilla Minecraft 1.21.1, its libraries, assets and the Java 21 runtime from Mojang's official
   distribution, plus Fabric Loader from meta.fabricmc.net, into the launcher's own folder.
3. Signs the player in with **their own Microsoft account** and starts the game, connecting directly to the server.

It does not use or modify other launchers, their profiles or sessions.

## Sign-in and Minecraft services

- Microsoft identity platform, **authorization code flow with PKCE** in the system browser.
  Public client, no secret; redirect `http://localhost` on a random loopback port; scope `XboxLive.signin offline_access`.
- Xbox Live user token → XSTS (`rp://api.minecraftservices.com/`) → `authentication/login_with_xbox`.
- `minecraft/profile` is read to verify the player owns Java Edition and to get their name and UUID.
- Tokens are stored only on the player's PC, encrypted with Windows DPAPI (current user). They are sent only to
  Microsoft, Xbox and Minecraft endpoints and to the game process. Tokens are never logged.
- **No offline mode**: the server runs with `online-mode=true`. No account sharing, no analytics, no data collection.

## Code

- `src/JohtoLauncher/Core/MicrosoftAuth.cs`: sign-in chain and DPAPI session store
- `src/JohtoLauncher/Core/MinecraftInstaller.cs`, `Downloader.cs`: official Mojang/Fabric install, verified downloads
- `src/JohtoLauncher/Core/PackManifest.cs`, `PackSync.cs`: server pack manifest and atomic updates
- `src/JohtoLauncher/Core/GameLauncher.cs`: launch arguments, `options.txt` and `servers.dat`
- `tests/`: automated tests

Build: `build.cmd` (.NET SDK 6+, .NET Framework 4.8). The server administrator sets the manifest URL, the server
address and the Azure application (client) ID in `Johto Launcher.exe.config`.

Not affiliated with or endorsed by Mojang Studios or Microsoft.
