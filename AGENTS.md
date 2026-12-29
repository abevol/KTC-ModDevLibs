# KTC-ModDevLibs 项目协作指南

本文件记录《王国：两位君主》模组依赖库与 BepInEx 修复生态的多仓库上下文，供后续排查问题、同步上游与发布版本时直接参考。

## 仓库拓扑与职责

| 仓库 | 本地路径 | 远端地址与分支 | 职责 |
|------|----------|----------------|------|
| `KTC-ModDevLibs` | `d:\workspace\games\KingdomTwoCrowns\KTC-ModDevLibs` | `abevol/KTC-ModDevLibs` `master` | 模组开发引用库（作为各模组项目的 git submodule），并通过 GitHub Releases 分发面向玩家的 Windows x64 IL2CPP BepInEx 修复包 |
| `Cpp2IL` | `D:\workspace\engines\unity\abevol\Cpp2IL` | `abevol/Cpp2IL` `ktc-patch` | 基于 `SamboyCoding/Cpp2IL` `development` 的精简补丁分支；负责修复游戏 IL2CPP 元数据解析崩溃并输出 `netstandard2.0` 核心程序集 |
| `Il2CppInterop` | `D:\workspace\engines\unity\abevol\Il2CppInterop` | `abevol/Il2CppInterop` `ktc-patch` | 基于 `BepInEx/Il2CppInterop` `master` 的精简补丁分支；负责 Unity 6 结构体/Hook 兼容及与官方 BepInEx 的二进制接口适配 |
| `BepInEx-CLI` | `D:\workspace\engines\unity\abevol\BepInEx-CLI` | `abevol/BepInEx-CLI` `master` | 独立单文件 CLI 工具 `il2cpp-interop-cli`，通过子模块引用上述两个 `ktc-patch` 仓库，供 `update-deps.yml` 生成 `BIE6_IL2CPP/interop/` |

## 本地游戏与实测环境

- **游戏安装路径**：`D:\SteamLibrary\steamapps\common\Kingdom Two Crowns`
- **Steam App / Depot**：AppID `701160`；Windows IL2CPP Depot `701161`；Linux Mono Depot `701163`
- **启动方式**：因集成 Steamworks 检查，直接拉起 `KingdomTwoCrowns.exe` 会退出重连，需通过 `steam://rungameid/701160` 启动；`BepInEx\LogOutput.log` 为运行主日志，前置异常会写入游戏根目录的 `preloader_*.log`

## 已知补丁与兼容性说明

### Cpp2IL

- **根因问题**：游戏程序集 `Haglet-Assembly-CSharp-02.dll`（如 `AndroidManager+<_InitiateSignIn>d__21_Server`）包含缺失 getter/setter 参数元数据的属性，触发 `Il2CppPropertyDefinition.get_RawPropertyType()` 空引用异常。
- **补丁位置**：
  - `LibCpp2IL/Metadata/Il2CppPropertyDefinition.cs`：为 `PropertyType`、`RawPropertyType`、`IsStatic` 增加空安全导航与默认值兜底。
  - `Cpp2IL.Core/Utils/AsmResolver/AsmResolverAssemblyPopulator.cs`：在 `CopyPropertiesInType` 与 `PopulateCustomAttributes` 中跳过缺失 `Definition`/`RawPropertyType` 或 `AsmResolverProperty` 数据的属性，并输出 Verbose 诊断。
- **构建约束**：需使用 `.NET 10.0` SDK（`LangVersion 14`），发布目标为 `netstandard2.0`；通过 `.github/workflows/ktc-release.yml` 在推送 `v*-ktc*` Tag 时自动发布 `Cpp2IL-netstandard2.0-asmresolver-6.0.1.zip`（含 `AsmResolver 6.0.1`、`AssetRipper.CIL 1.3.2` 等匹配依赖）。

### Il2CppInterop

- **补丁位置**：
  - `Il2CppInterop.Runtime/Injection/Hooks/GenericMethod_GetMethod_Hook.cs`：保留 Unity `2020.3.46f1c1`、`6000.0.61f1` 签名及 Unity 2020 扩展 Xref 扫描回退。
  - `Il2CppInterop.Runtime/Startup/Il2CppInteropRuntime.cs`：BepInEx `#794` 已迁移至 `Il2CppInterop 1.6.0`（`AssetRipper.Primitives.UnityVersion`）；`v1.6.0-ktc.2` 已移除旧版 `#793` 的 `System.Version` 适配层，`ktc-patch` 当前仅保留 `GenericMethod_GetMethod_Hook.cs` 补丁。
- **构建约束**：使用 `global.json` 指定的 `.NET 8.0` SDK 构建；通过 `.github/workflows/ktc-release.yml` 发布 `Il2CppInterop-net6.0-asmresolver-6.0.1.zip`，必须包含运行时新增依赖 `TerraFX.Interop.Windows.dll`（不打包构建期工具 `Il2CppInterop.StructGenerator.dll`）。

### BepInEx-CLI

- **子模块跟踪**：`.gitmodules` 指向 `abevol/Cpp2IL` 与 `abevol/Il2CppInterop` 的 `ktc-patch` 分支。
- **联动要求**：每当 `Cpp2IL` 或 `Il2CppInterop` 升级上游或更新补丁后，若涉及 `Cpp2IL.Core`、`LibCpp2IL`、`Il2CppInterop.Common` 或 `Il2CppInterop.Generator`，必须同步更新 `BepInEx-CLI` 的子模块指针并发布新 Tag；`BepInEx-CLI` 不引用 `Il2CppInterop.Runtime`，仅修改 `Il2CppInterop.Runtime` 时无需重新发布 CLI。
- **发布流程**：通过 `.github/workflows/release.yml`（`.NET 10.0` SDK）在推送 `v*` Tag 时产出 `linux-x64` 与 `win-x64` 自包含单文件可执行产物。

## 标准升级与发布顺序

1. **同步并发布补丁库**
   - `Cpp2IL`：同步 `development` 至上游最新、`rebase`/`merge` 至 `ktc-patch`、本地 `dotnet publish -f netstandard2.0` 验证后打 `v*-ktc*` Tag 推送。
   - `Il2CppInterop`：同步 `master` 至上游最新、`rebase`/`merge` 至 `ktc-patch`、确认与目标 BepInEx BE 构建的 ABI 兼容后打 `v*-ktc*` Tag 推送。
2. **本地游戏端到端实测**
   - 推荐直接运行自动化验证脚本（支持先验证再转正）：`powershell -NoProfile -ExecutionPolicy Bypass -File scripts/verify-and-promote-release.ps1 -Tag <tag> [-Promote]`（脚本会先跑 `VerifyCoreAbi`，再自动备份现有 `BepInEx/core`、`interop` 与 doorstop 文件，清空日志并经 `steam://rungameid/701160` 冷启动校验 `Assembly-CSharp.dll` 与 `Haglet-Assembly-CSharp-02.dll` 生成及 `Chainloader startup complete` 无异常；默认自动回滚备份，加 `-KeepDeployed` 保留部署，加 `-Promote` 在通过后转正 `Latest`）。
   - 如需手工测试：备份游戏 `BepInEx/core`；将官方 BepInEx BE 压缩包解压至临时目录并覆盖两个补丁包输出，清理 `*.deps.json` 与 `System.*.dll`；清空游戏 `BepInEx/interop`、`BepInEx/LogOutput.log`、`BepInEx/ErrorLog.log` 及根目录 `preloader_*.log`，覆盖部署后通过 `steam://rungameid/701160` 启动核查。
3. **更新并发布 CLI**
   - 在 `BepInEx-CLI` 更新 `deps/Cpp2IL` 与 `deps/Il2CppInterop` 子模块至已推送的最新 `ktc-patch` 提交，本地 `win-x64` 单文件发布并对游戏目录实测通过后推送并打 `v*` Tag。
4. **同步主仓库与发布/转正玩家修复版**
   - 更新 `KTC-ModDevLibs` 中 `.github/workflows/update-deps.yml` 的锁定环境变量 `BEPINEX_BUILD_ID`、`BEPINEX_COMMIT_HASH`、`BEPINEX_CLI_VERSION`、`CPP2IL_PATCH_TAG`、`IL2CPPINTEROP_PATCH_TAG`、`PLAYER_RELEASE_REV`，推送后触发 `workflow_dispatch`（默认 `promote_latest=false`）即可同步 `BIE6_IL2CPP/core/` 并以 **Prerelease** 发布玩家修复版。
   - 待运行 `scripts/verify-and-promote-release.ps1 -Tag <tag> -Promote` 实机冷启动验证通过后，再将对应 Prerelease 转正为 `Latest`（或在已完成本地实机验证时于 `workflow_dispatch` 显式勾选 `promote_latest=true`）。

## 关键约束与避坑指南

- **防止目录被误清空**：`update-deps.yml` 中 `BIE6_IL2CPP/interop/` 与 `BIE6_Mono/Managed/` 必须先写入临时目录并校验关键 DLL（如 `Assembly-CSharp.dll`、`UnityEngine.CoreModule.dll`）存在，校验通过后再替换目标目录。
- **锁定 BepInEx Build 与 Prerelease 门禁**：`update-deps.yml` 阶段一（游戏 Depot 更新）继续每日全自动运行；阶段二严禁自动抓取浮动最新 BepInEx Build 覆盖 `core/` 或直发 `Latest`，必须由 `BEPINEX_BUILD_ID` 与 `BEPINEX_COMMIT_HASH` 显式锁定。定时任务检测到上游新 Build 时仅创建/去重提醒 Issue；新玩家包默认以 `--prerelease` 发布，须通过实机冷启动验证后再转正为 `Latest`。
- **保持版本与依赖对齐**：`Cpp2IL` 与 `Il2CppInterop` 必须共用同一版本的 `AsmResolver`（当前为 `6.0.1`），禁止将旧补丁直接覆盖新版 BepInEx。
- **静态 ABI 校验强拦截**：`scripts/VerifyCoreAbi`（基于 `AsmResolver.DotNet 6.0.1`）在 `update-deps.yml` 应用补丁后对 `BIE6_IL2CPP/core` 与 `il2cpp-full/BepInEx/core` 校验残留文件、必需程序集、版本兼容性及跨程序集 `TypeReference`/`MemberReference` 解析；任意 ABI 失配会直接中断工作流，阻止提交和发布 Release。
- **核心目录与仓库清洁度**：`BIE6_IL2CPP/core/` 中严禁残留 `*.deps.json`、`System.*.dll` 与 `Il2CppInterop.StructGenerator.dll`；玩家用整包 Zip 仅通过 GitHub Release 分发，严禁提交进 Git 仓库，临时日志（如 `docs/logs/`）也不得纳入提交。
