# Backend shader artifacts

The six effects share shader model 6 HLSL sources for Direct3D 12 and Vulkan. Both profiles use `Texture2D.Sample` and matching explicit `tN` and `sN` register slots. Triangle batches use slots 0 through 7 for ordinary 2D textures. Each slot carries its own size, hardware sampler and shader filter mode. The same image can occupy separate battle texture slots when faces use different samplers. Field lighting uses slot 8 for the shadow map. Scene grading uses two linear-clamped lookup samplers at slots 9 and 10. These samplers are independent of the eight ordinary image samplers. Ordinary vertices retain world position and normal at TEXCOORD5/6 and select their texture at TEXCOORD7. World terrain and title rendering use slot 0. Scene feedback samples the source frame through slot 0. Frame comparison uses slots 0 and 1 for the current and previous textures. This keeps the effect's reflected sampler bindings within the runtime texture collection. Unassigned registers can compile successfully while failing when the effect pass binds its textures. The sampling coordinates, material calculations, techniques and effect parameter names remain shared.

The detail technique reserves slot 7 for a separate, linearly sampled repeating texture. Its batches carry up to seven primary textures. The shader derives the second UV from the interpolated primary UV, then fades multiplication and brightness by projected distance. Other techniques keep their existing texture capacity.

Triangle materials can independently request premultiplied RGB and a minimum visible color. The color test uses the brightest tinted channel multiplied by opacity, before any fixed blend factor. Both options default to off. This allows masked additive passes to preserve the destination and depth where the source contributes no light.

From the product root on Windows, regenerate every supported variant:

```powershell
pwsh -File tools/Update-Shaders.ps1
```

This restores `dotnet-mgfxc` 3.8.5.1 from `.config/dotnet-tools.json`, compiles `Triangles.fx`, `FrameDifference.fx`, `SceneFeedback.fx`, `TitleScene.fx`, `MeteorScene.fx` and `MistScene.fx` for `DirectX_12` and `Vulkan`, and records source hashes, output hashes, profiles and compiler version in [shader-manifest.json](../../tools/shader-manifest.json). Source hashes use UTF-8 without a BOM and normalized LF line endings so checkout conventions do not invalidate them; output hashes cover the exact binary bytes. Commit the sources, twelve artifacts and manifest together. Outputs contain no debug information or generation timestamps. Repeating generation with unchanged inputs produces the same artifact hashes.

The `.dx12.mgfxo` and `.vulkan.mgfxo` files contain the Direct3D 12 and Vulkan variants. Each host embeds its own variant under the existing logical resource name. Runtime packages consume committed blobs and require no compiler or graphics SDK.

The generator always invokes the compiler from the product root with product-relative source paths. MGFX records the input path in its metadata, so this convention is required for reproducible artifacts and keeps checkout-specific absolute paths out of distributed blobs.

Run the following validation on any build host before packaging:

```powershell
pwsh -File tools/Update-Shaders.ps1 -Check
```

Validation checks the complete required inventory, the pinned compiler identity, source and artifact hashes, and the MGFX binary header's backend profile. It fails if a source or compiled payload changes without regeneration, or a payload from another backend is substituted. It does not require a graphics device or run gameplay tests. Compilation and hash validation do not establish visual equivalence; exercise each host's renderer separately.

`pwsh -File tools/Test-Shaders.ps1` exercises validation with isolated temporary fixtures, including changed sources, missing profiles, compiler drift, line ending changes and a Direct3D 12 payload substituted for Vulkan. On Windows after tool restore, add `-Compile` to check that all twelve artifacts reproduce byte-for-byte from a different source directory.

After publishing each Windows host, the distribution checker validates the actual shipped resources without loading MonoGame or creating a graphics device:

```powershell
dotnet <checker.dll> --graphics-payload <host-directory> <Direct3D12|Vulkan> tools/shader-manifest.json
```

This checks the host's `win-x64` dependency graph and pinned MonoGame package family, the actual framework's platform type metadata, required Native runtime ABI, shipped native images, and all six embedded effects against the selected profile and artifact hashes. Both profile entries must identify the same source hash. When checking against the source manifest, available source files are hashed as well; a manifest copied into the distribution remains usable without shipping HLSL sources. Hashes establish artifact correspondence, not authenticity of an independently supplied manifest.

`pwsh -File tools/Test-GraphicsPayload.ps1 -CheckerAssembly <checker.dll>` tests both packaged hosts and isolated negative fixtures for swapped frameworks, scene/title blobs, dependencies, native runtime, compiler versions and hashes. Host paths default to `artifacts/package/win-x64/Data/Game/dx12` and `vulkan`; override them with `-Dx12Host` and `-VulkanHost` when validating an extracted package.

## Visual comparison

Compare winding, depth, blending, texture coordinates, retained targets and multisample resolve on each host. In the title scene, floating-point noise can amplify small arithmetic differences between shader profiles. Check composition, lighting and motion at matching frame times.
