# Graphics backend migration specification

## Distribution and launch

Windows packages must contain two isolated game hosts, Direct3D 12 and Vulkan. Linux and macOS packages must contain the Vulkan host. The game, field editor, launcher, command-line tools, shader pipeline and release validation must use this same set. A release must install and update through the previously shipped updater. The update must retire formerly managed host files while preserving user files and supporting rollback.

On Windows where the operating system supports the Direct3D 12 runtime, Auto must try Direct3D 12 first. It may fall back to Vulkan under the dispatcher's existing rules for an unavailable host or a recorded graphics initialization failure. On operating systems without Direct3D 12, Auto must choose Vulkan. An explicit choice of a supported renderer must retain its existing launch and error handling. The graphics readiness receipt still marks the boundary after which the dispatcher cannot retry a different host.

The OS compatibility check requires the system `d3d12.dll` to export `D3D12CreateDevice` and DXGI to provide `IDXGIFactory6`, which the native host uses to enumerate adapters. Creating the GPU device and checking the driver belong to host initialization. Settings migration must work before the game opens a window.

## Persisted preferences

| Stored preference | Required behavior |
| --- | --- |
| Missing or Auto (0) | Keep the existing default and resolve it at launch. |
| Direct3D11 (1) | Persist Direct3D12 on a compatible Windows OS, otherwise Vulkan. |
| Direct3D12 (2) or Vulkan (3) | Keep the original selection, including its stable serialized ordinal. |
| Invalid or unknown value | Use the existing invalid-settings error path. |

Recognize the representations that the previous settings reader accepted, including case variations of the retired name. Migration applies to existing settings for launcher, direct game and dispatcher launches. It must preserve other settings, including unknown fields, commit the change atomically, and be safe to repeat after interruption. It must preserve gameplay progress without replay or save conversion.

The launcher may show a nonblocking, localized notice naming the replacement renderer once per migrated settings file. Fresh installations and existing users of Auto, Direct3D12 or Vulkan must see no migration notice. The retired renderer must be absent from active choices, CLI help, build options and shipped shader variants.

## Acceptance

- Exercise compatible and incompatible OS decisions with legacy string and numeric preferences. Verify persisted values, unrelated settings, repeated reads and the launcher notice.
- Check Windows and Unix Auto order, explicit selection, and the existing boundary for fallback. Validate both retained graphics payloads and verify that the archive contains exactly the expected host set.
- Exercise installation and rollback with the released updater. Check that obsolete managed files are removed and user data survives.
- Run the distribution build and focused graphics, settings and packaging checks. Gameplay save migration is outside the scope of this distribution change.
