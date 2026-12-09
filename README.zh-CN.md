[English](README.md) | 中文

# KTC-ModDevLibs

为《王国：两位君主》玩家提供开箱即用的 **BepInEx 修复版发行包**，同时为基于 [BepInEx](https://github.com/BepInEx/BepInEx) 框架的模组开发者提供支持 **IL2CPP** 与 **Mono** 双版本的编译期引用程序集集合。

## 玩家下载：BepInEx 王国两位君主修复版

如果使用官方原版 BepInEx 6 前沿构建启动《王国：两位君主》（Unity 6000.3+ / IL2CPP Metadata v39）时出现 `Haglet-Assembly-CSharp-02.dll` 触发 `Il2CppPropertyDefinition.get_RawPropertyType()` 空引用崩溃导致无法生成 Interop 程序集，请直接使用本仓库 Releases 中提供的整合修复版。

- **下载地址**：[最新 Release](https://github.com/abevol/KTC-ModDevLibs/releases/latest)
- **适用版本**：Windows x64 IL2CPP 版
- **修复内容**：
  - [abevol/Cpp2IL](https://github.com/abevol/Cpp2IL)：支持 Metadata v39–v108，并为缺失 getter/setter 元数据的属性增加空引用防护
  - [abevol/Il2CppInterop](https://github.com/abevol/Il2CppInterop)：对齐上游 Unity 6000.3+ 修复与 `AsmResolver 6.0.1`，保留 `GenericMethod::GetMethod` 签名增强

### 安装步骤

1. 前往 [Releases](https://github.com/abevol/KTC-ModDevLibs/releases/latest) 下载最新的 `BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.*-KTC-Fix.zip`。
2. 如果游戏目录中此前安装过旧版 BepInEx，请先删除游戏目录下的 `BepInEx/core` 和 `BepInEx/interop` 文件夹（可保留 `BepInEx/plugins` 与 `BepInEx/config`）。
3. 将压缩包内所有文件解压并覆盖到游戏根目录（与 `KingdomTwoCrowns.exe` 同级），然后正常启动游戏即可。

## 模组开发者目录结构

```text
BIE6_IL2CPP/          # IL2CPP 版本引用库
  core/               # BepInEx 核心程序集（0Harmony、BepInEx.Core、Il2CppInterop 等）
  interop/            # IL2CPP 互操作程序集（Unity 引擎、游戏程序集等）
BIE6_Mono/            # Mono 版本引用库
  core/               # BepInEx 核心程序集（0Harmony、BepInEx.Core、Mono.Cecil 等）
  Managed/            # Mono Managed 程序集（Unity 引擎、游戏程序集、公版化 Assembly-CSharp 等）
  MakePublic.bat      # Assembly-CSharp 公版化工具
  BepInEx.AssemblyPublicizer.Cli.exe  # 程序集公版化 CLI
```

## 作为模组依赖使用

### 添加为 Git Submodule

```bash
# 在模组项目根目录下
mkdir -p deps
git submodule add https://github.com/abevol/KTC-ModDevLibs.git deps/KTC-ModDevLibs
```

目录结构：

```text
YourModProject/
  deps/
    KTC-ModDevLibs/     # 引用库（子仓库）
      BIE6_IL2CPP/
      BIE6_Mono/
  YourMod.csproj
  ...
```

### 在 .csproj 中添加引用

添加 submodule 后，在 `.csproj` 中添加引用：

```xml
<!-- IL2CPP 版本引用示例 -->
<Reference Include="Assembly-CSharp">
  <HintPath>..\deps\KTC-ModDevLibs\BIE6_IL2CPP\interop\Assembly-CSharp.dll</HintPath>
  <Private>False</Private>
</Reference>

<!-- Mono 版本引用示例 -->
<Reference Include="UnityEngine.CoreModule">
  <HintPath>..\deps\KTC-ModDevLibs\BIE6_Mono\Managed\UnityEngine.CoreModule.dll</HintPath>
  <Private>False</Private>
</Reference>
```

> **克隆已有项目**：克隆已使用本 submodule 的项目时，用 `git clone --recurse-submodules <url>` 可一次性拉取所有内容。如果已克隆但未拉取 submodule，运行 `git submodule update --init --recursive`。

## 自动化更新

本仓库通过 GitHub Actions [workflow](.github/workflows/update-deps.yml) 自动更新依赖并构建玩家修复版发行包，无需手动维护。

- **触发**：每天 UTC 18:00 定时运行，支持手动触发（`workflow_dispatch`，可选 `force_player_release` 强制重建玩家包）
- **阶段一 — 游戏更新**：使用 [DepotDownloader](https://github.com/abevol/DepotDownloader) 检测游戏清单变化，自动下载最新托管程序集并通过 [BepInEx-CLI](https://github.com/abevol/BepInEx-CLI) 生成 IL2CPP interop 文件
- **阶段二 — BepInEx 更新**：监控 [BepInEx Bleeding Edge](https://builds.bepinex.dev/projects/bepinex_be) 最新构建，更新 IL2CPP/Mono core 运行时并应用自定义 [Cpp2IL](https://github.com/abevol/Cpp2IL) / [Il2CppInterop](https://github.com/abevol/Il2CppInterop) 补丁（[Issue #24](https://github.com/abevol/KingdomMod/issues/24)、[commit 7795dc4](https://github.com/abevol/KingdomMod/commit/7795dc417126ef8c8b8b7f92bd92974c7062650f)）
- **阶段三 — 玩家发行包**：当 BepInEx 或补丁版本更新时，自动打包完整的 Windows x64 IL2CPP 修复版压缩包并发布至 GitHub Releases
- **版本追踪**：`.update-state.json` 记录各组件版本（游戏 manifest ID、BepInEx build ID 与补丁 Tag），避免重复更新

### 所需 Secrets

Workflow 需要在仓库中配置以下 [GitHub Secrets](https://docs.github.com/en/actions/security-for-github-actions/security-guides/using-secrets-in-github-actions)：

| Secret | 说明 |
|--------|------|
| `STEAM_ACC` | Steam 账号用户名（用于下载游戏 depot） |
| `STEAM_ACCOUNT_CONFIG` | Base64 编码的 Steam `account.config`（用于身份验证） |

## 程序集来源

| 程序集 | 来源 |
|--------|------|
| 0Harmony.dll | [Harmony](https://github.com/pardeike/Harmony) |
| BepInEx.Core.dll | [BepInEx](https://github.com/BepInEx/BepInEx) |
| Cpp2IL.Core.dll / LibCpp2IL.dll | [abevol/Cpp2IL](https://github.com/abevol/Cpp2IL) |
| Il2CppInterop.* | [abevol/Il2CppInterop](https://github.com/abevol/Il2CppInterop) |
| Mono.Cecil.dll | [Mono.Cecil](https://github.com/jbevain/cecil) |
| UnityEngine.* | Unity 引擎（游戏自带） |
| Assembly-CSharp.dll | Kingdom Two Crowns 游戏程序集（已公版化） |
| 其他第三方程序集 | 游戏自带（DOTween、PlayFab、Rewired、Steamworks.NET 等） |

## 许可证

[MIT License](LICENSE)

> **注意**：本仓库仅包含引用程序集（DLL 文件），用于模组项目编译时引用。不包含任何游戏资源或反编译源代码。
