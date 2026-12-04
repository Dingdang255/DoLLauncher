# ModLoader Neo 资产说明

本目录是 [SayakoFurry/ModLoader-Neo](https://github.com/SayakoFurry/ModLoader-Neo) `main` 分支的原始文件副本，
以嵌入资源形式随 DoLLauncher 打包，仅用于给用户自备的官方游戏 HTML 注入 ModLoader。

- 许可证：MIT（见同目录 `LICENSE`）
- `Copyright (c) 2023 LyokoJeremie`
- `Copyright (c) 2026 SayakoFurry (ModLoader Neo modifications)`
- 上游 `main` 采集时间：2026-11-29

## 文件

| 文件 | 来源 | 说明 |
| --- | --- | --- |
| `versions/*.json` | `versions/` | 逐版本的注入补丁表，`_generic.json` 为通用回退 |
| `dist/modloader-neo.slim.js` | `dist/` | 加载器本体（Neo 1.0.6 / 内部 2.101.1） |
| `dist/i10n-sc2patch.js` | `dist/` | SugarCube 引擎的 i10n 补丁 |
| `packs/ModLoaderGui.mod.zip` | `packs/` | Mod 管理器后端（1.9.1），版权归原 Mod 作者 |
| `packs/ModLoaderNeoUI.mod.zip` | `packs/` | Neo 管理器界面（1.0.6），版权归原 Mod 作者 |

## 第三方组件

加载器内置了 core-js、JSZip、pako、Lodash、Moment 等库，各自的许可证随上游 `dist` 产物一并提供；
`packs/` 内的两个 Mod 遵循其原始作者的授权，不因本项目的 MIT 许可而改变。

## 本仓库不包含

游戏 HTML、游戏图片包、APK、存档。注入只在用户本地的版本目录内进行。
