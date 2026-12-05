# Desktop graphics hosts

Windows packages contain two game hosts built from the same gameplay and rendering sources. `Data/Game/dx12/` contains the Direct3D 12 runtime and shaders. `Data/Game/vulkan/` contains their Vulkan equivalents. Linux and macOS packages include the Vulkan host. The hosts share the package data, mods, player saves and settings.

The dispatcher selects a host before starting the game. The `--graphics-backend` option takes precedence over `Graphics.Backend` in the UI settings file. A missing preference selects Auto. The launcher and Config → Graphics expose the available choices. Changing the renderer from inside the game requires a restart. See the [migration specification](graphics-backend-migration.md) for the old settings contract.

Auto tries Direct3D 12 first when the OS supports it, then Vulkan if the host is missing or reports a graphics initialization failure. Elsewhere Auto starts Vulkan directly. An explicit selection uses only the requested renderer. Invalid settings, missing game resources, unknown startup failures and timeouts surface as errors. Once the host presents its first frame, the dispatcher returns that host's exit status. The launcher confirms startup from the matching readiness receipt.

```powershell
./Build.ps1
./artifacts/package/win-x64/Data/Memoria.FF8.exe --graphics-backend Direct3D12 --game-dir $env:MEMORIA_FF8_GAME_DIR
./artifacts/package/win-x64/Data/Memoria.FF8.exe --graphics-backend Vulkan --game-dir $env:MEMORIA_FF8_GAME_DIR
```

Diagnostics record requested and actual backends, initialization attempts, device identity, target formats and sample counts, process output and exit status. `MEMORIA_FF8_HOST_DIAGNOSTICS_DIRECTORY` overrides the default application log directory. The native window adapter resolves the Windows window owned by the game thread.

Use separate output trees for development builds.

```powershell
dotnet build src/Memoria.FF8.App -p:MemoriaGraphicsBackend=Direct3D12 --artifacts-path artifacts/build/dx12
dotnet build src/Memoria.FF8.App -p:MemoriaGraphicsBackend=Vulkan --artifacts-path artifacts/build/vulkan
```

The packaged dispatcher supplies the shared data directory. For direct nested-host debugging, set `MEMORIA_FF8_APPLICATION_DIRECTORY` to the absolute package `Data` directory. See [shader generation and validation](shaders.md) and [build checks](building-and-testing.md).
