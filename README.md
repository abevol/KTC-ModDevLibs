English | [中文](README.zh-CN.md)

# KTC-ModDevLibs

Patched **BepInEx** runtime releases for *Kingdom Two Crowns* players, plus compile-time reference assembly libraries for mod developers targeting both **IL2CPP** and **Mono** builds.

## For Players: Patched BepInEx for Kingdom Two Crowns

If the official BepInEx 6 bleeding-edge build crashes at startup on *Kingdom Two Crowns* (Unity 6000.3+ / IL2CPP Metadata v39, e.g. `NullReferenceException` in `Il2CppPropertyDefinition.get_RawPropertyType()` on `Haglet-Assembly-CSharp-02.dll`), install the pre-patched Windows x64 IL2CPP package from Releases.

- **Download**: [Latest Release](https://github.com/abevol/KTC-ModDevLibs/releases/latest)
- **Target platform**: Windows x64, IL2CPP build
- **Included fixes**:
  - [abevol/Cpp2IL](https://github.com/abevol/Cpp2IL): Metadata v39–v108 support and property metadata null-safety guards
  - [abevol/Il2CppInterop](https://github.com/abevol/Il2CppInterop): Upstream Unity 6000.3+ fixes aligned on `AsmResolver 6.0.1`, plus `GenericMethod::GetMethod` signature improvements

### Installation

1. Download `BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.*-KTC-Fix.zip` from [Releases](https://github.com/abevol/KTC-ModDevLibs/releases/latest).
2. If upgrading from an older BepInEx installation, delete `BepInEx/core` and `BepInEx/interop` in your game folder first while keeping `BepInEx/plugins` and `BepInEx/config`.
3. Extract the archive directly into the game root directory, next to `KingdomTwoCrowns.exe`, and launch the game.

## For Mod Developers: Directory Structure

```text
BIE6_IL2CPP/          # IL2CPP version reference libraries
  core/               # BepInEx core assemblies (0Harmony, BepInEx.Core, Il2CppInterop, etc.)
  interop/            # IL2CPP interop assemblies (Unity Engine, game assemblies, etc.)
BIE6_Mono/            # Mono version reference libraries
  core/               # BepInEx core assemblies (0Harmony, BepInEx.Core, Mono.Cecil, etc.)
  Managed/            # Mono managed assemblies (Unity Engine, game assemblies, publicized Assembly-CSharp, etc.)
  MakePublic.bat      # Assembly-CSharp publicizer tool
  BepInEx.AssemblyPublicizer.Cli.exe  # Assembly publicizer CLI
```

## Usage as a Mod Dependency

### Add as Git Submodule

```bash
# In your mod project root directory
mkdir -p deps
git submodule add https://github.com/abevol/KTC-ModDevLibs.git deps/KTC-ModDevLibs
```

This creates the following directory structure:

```text
YourModProject/
  deps/
    KTC-ModDevLibs/     # Reference library (submodule)
      BIE6_IL2CPP/
      BIE6_Mono/
  YourMod.csproj
  ...
```

### Reference in .csproj

After adding the submodule, add references in your `.csproj`:

```xml
<!-- IL2CPP build references -->
<Reference Include="Assembly-CSharp">
  <HintPath>..\deps\KTC-ModDevLibs\BIE6_IL2CPP\interop\Assembly-CSharp.dll</HintPath>
  <Private>False</Private>
</Reference>

<!-- Mono build references -->
<Reference Include="UnityEngine.CoreModule">
  <HintPath>..\deps\KTC-ModDevLibs\BIE6_Mono\Managed\UnityEngine.CoreModule.dll</HintPath>
  <Private>False</Private>
</Reference>
```

> **Cloning an existing project**: When cloning a project that already uses this submodule, run `git clone --recurse-submodules <url>` to pull everything at once. If you've already cloned without submodules, run `git submodule update --init --recursive`.

## Automated Updates

This repository is automatically updated via GitHub Actions [workflow](.github/workflows/update-deps.yml), eliminating manual maintenance.

- **Schedule**: Daily at UTC 18:00 via cron, with manual trigger support (`workflow_dispatch`, including `force_player_release`)
- **Phase 1 — Game Update**: Uses [DepotDownloader](https://github.com/abevol/DepotDownloader) to detect game manifest changes, automatically downloads updated managed assemblies and generates IL2CPP interop files via [BepInEx-CLI](https://github.com/abevol/BepInEx-CLI)
- **Phase 2 — BepInEx Update**: Monitors [BepInEx Bleeding Edge](https://builds.bepinex.dev/projects/bepinex_be) builds, updates IL2CPP/Mono core runtimes, and applies custom [Cpp2IL](https://github.com/abevol/Cpp2IL) / [Il2CppInterop](https://github.com/abevol/Il2CppInterop) patches ([Issue #24](https://github.com/abevol/KingdomMod/issues/24), [commit 7795dc4](https://github.com/abevol/KingdomMod/commit/7795dc417126ef8c8b8b7f92bd92974c7062650f))
- **Phase 3 — Player Release**: Packages the full patched Windows x64 IL2CPP BepInEx distribution and publishes it to GitHub Releases whenever BepInEx or custom patches update
- **Version Tracking**: `.update-state.json` records component versions (game manifest IDs, BepInEx build ID, and patch tags) to avoid redundant updates

### Required Secrets

The workflow requires the following [GitHub Secrets](https://docs.github.com/en/actions/security-for-github-actions/security-guides/using-secrets-in-github-actions):

| Secret | Description |
|--------|-------------|
| `STEAM_ACC` | Steam account username for downloading game depots |
| `STEAM_ACCOUNT_CONFIG` | Base64-encoded Steam `account.config` for authentication |

## Assembly Sources

| Assembly | Source |
|----------|--------|
| 0Harmony.dll | [Harmony](https://github.com/pardeike/Harmony) |
| BepInEx.Core.dll | [BepInEx](https://github.com/BepInEx/BepInEx) |
| Cpp2IL.Core.dll / LibCpp2IL.dll | [abevol/Cpp2IL](https://github.com/abevol/Cpp2IL) |
| Il2CppInterop.* | [abevol/Il2CppInterop](https://github.com/abevol/Il2CppInterop) |
| Mono.Cecil.dll | [Mono.Cecil](https://github.com/jbevain/cecil) |
| UnityEngine.* | Unity Engine (bundled with game) |
| Assembly-CSharp.dll | Kingdom Two Crowns game assembly (publicized) |
| Other third-party assemblies | Bundled with game (DOTween, PlayFab, Rewired, Steamworks.NET, etc.) |

## License

[MIT License](LICENSE)

> **Note**: This repository contains only reference assemblies (DLL files) for compile-time referencing in mod projects. It does not include any game assets or decompiled source code.
