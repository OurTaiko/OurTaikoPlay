# OurTaikoPlay

> [!NOTE]
> 我在 TJADB 的 discord 看到有人说本项目是模仿虹版的盗版软件，我想请问还有不模仿不盗版的太鼓模拟器吗？这一句话能把太鼓模拟器全部骂一遍了，开源的 OpenTaiko, YataiDON, TaikoUnity，闭源的 TaikoNauts, TNDE 全都能用你这句话骂。你要不想玩盗版就去机厅，就别在手机电脑上下来下去，机厅里面不是那么多正版吗？

[![Release](https://img.shields.io/github/v/release/OurTaiko/OurTaikoPlay?label=%E6%AD%A3%E5%BC%8F%E7%89%88)](https://github.com/OurTaiko/OurTaikoPlay/releases/latest)
[![License: GPL-3.0](https://img.shields.io/badge/License-GPL--3.0-blue.svg)](LICENSE)

**简体中文** · [English](README.en.md) · [日本語](README.ja.md)

OurTaikoPlay 是 [OurTaiko](https://net.ourtaiko.org) 社区的太鼓游戏客户端，支持 Windows、macOS、Linux、Android 和 iPhone／iPad。可以玩本地的 `.tja` 谱面，也可以玩在线曲库里社区上传的谱面；登录后成绩同步到网站，也能联机演奏。

## 下载

- Windows、macOS 推荐用 [RhythmHub 启动器](https://rhythmhub.sparkbarry.com/) 安装，会自动更新。
- 安装包在 Releases：[正式版](https://github.com/OurTaiko/OurTaikoPlay/releases/latest)，或者更新更快、可能不稳定的 [nightly](https://github.com/OurTaiko/OurTaikoPlay/releases/tag/nightly)。
- iPhone／iPad 通过 TestFlight 安装，入口在[下载页](https://www.ourtaiko.org/play/#download)。

| 平台 | 文件 | 安装 |
| --- | --- | --- |
| Windows（x64） | `OurTaikoPlay-<版本>-Windows-x64.zip` | 解压到可写的文件夹（不要放进 `Program Files`），运行 `OurTaikoPlay.exe` |
| macOS | `OurTaikoPlay-<版本>-macOS-universal.zip` | 解压后打开 `OurTaikoPlay.app`；被系统拦下时见[常见问题](#常见问题) |
| Linux（x64） | `OurTaikoPlay-<版本>-Linux-x64.tar.gz` | 解压到可写的文件夹，运行 `OurTaikoPlay` |
| Android（ARM64） | `OurTaikoPlay-<版本>-Android-arm64.apk` | 下载后安装 |

升级时用新版本覆盖游戏文件。Windows、Linux、macOS 的歌曲、成绩和设置就在游戏文件旁边，覆盖或删除游戏文件夹前先备份 `Songs/`、`Skins/` 和存档文件。

## 模式

| 模式 | 内容 |
| --- | --- |
| 演奏游戏 | 自由选歌；第二位玩家可以在选曲时敲鼓加入 |
| 段位道场 | 连续演奏最多三首课程曲目，达成课题获得段位 |
| 练习模式 | 选起始小节、速度和分歧路线反复练习 |
| 幽灵对战 | 和其他玩家的演奏记录在同一谱面上对决 |
| 联机演奏 | 最多 5 人同曲演奏，需要登录 |
| 剧情 | 随游玩展开的故事 |

计分规则见 [Documentation/Scoring.md](Documentation/Scoring.md)。

## 操作

| 场景 | 操作 | 默认按键 |
| --- | --- | --- |
| 演奏 | 左／右 咚 | `F` / `J` |
| 演奏 | 左／右 咔 | `D` / `K` |
| 选曲与菜单 | 左右移动 | `D` / `K` 或 `←` / `→` |
| 选曲与菜单 | 确认 | `F` / `J` 或 `Enter` |
| 菜单 | 返回 | `Esc` |
| 演奏 | 暂停／继续 | `Space` 或 `Esc` |
| 演奏 | 重新开始 | `F1` |
| Windows | 切换全屏 | `Alt` + `Enter` |

按键可以在「游戏设置 → 按键」里改，1P、2P 和菜单各一套。也支持太鼓控制器、鼠标和触屏鼓面。同时有「おに」和「裏おに」的歌，在おに难度上连续向右按 10 次切换。

## 账号与联机

不登录也能以游客身份玩本地和在线曲目。登录 OurTaiko 账号后，在线曲目的成绩同步到 [net.ourtaiko.org](https://net.ourtaiko.org)，并且可以联机演奏。登录在敲鼓加入时进行，用本机浏览器或手机扫码确认。

游戏启动时按所在地区自动选择服务器线路（源站或中国大陆），选中的连不上就用另一条；也可以在「游戏设置 → 账号 → 服务器线路」里指定。

联机演奏可以进公开的自由房间、开私人房间（把 5 位房间号告诉朋友），或者输入房间号加入。房间里每人选一首在线曲库的歌，由抽选决定演奏哪首。

在 [net.ourtaiko.org](https://net.ourtaiko.org) 可以[上传谱面](https://net.ourtaiko.org/upload)、用[网页编辑器](https://net.ourtaiko.org/edit)写谱面、浏览和创建[段位课程](https://net.ourtaiko.org/dans)。

## 歌曲与数据

- **在线曲目**：选了就自动下载，缓存在 `cache/`，连不上服务器时玩过的歌也能玩。
- **本地曲目**：把 `.tja` 和音频放进 `Songs/`（首次启动时创建），可以用 `box.def` 分类。
- **皮肤包**：放进 `Skins/` 下的一个文件夹，在「游戏设置」里选择，下次启动生效。见[皮肤包说明](Documentation/SkinPacks.md)。

| 平台 | 数据文件夹 |
| --- | --- |
| Windows / Linux | 游戏可执行文件所在的文件夹（不可写时改用系统的应用数据目录） |
| macOS | `OurTaikoPlay.app` 包内（右键「显示包内容」） |
| iPhone／iPad | 「文件」App →「我的 iPhone／iPad」→ OurTaikoPlay |
| Android | `Android/data/` 下本游戏的文件夹 |

`settings.json` 是系统设置，`player.json` 是玩家档案，`scores.sqlite3` 是本地成绩和缓存索引。

## 常见问题

**敲击总是偏早或偏晚**：演奏后的判定详情页会给出偏移建议，可以一键调整；也可以在「游戏设置」里改「偏移 A（音频）」和「偏移 B（判定）」。A 相对音乐移动谱面，B 调整判定时机。

**macOS 提示无法打开**：在 Finder 里右键 `OurTaikoPlay.app` 选「打开」，或者到「系统设置 → 隐私与安全性」里选「仍要打开」。

## 反馈

到 [Issues](https://github.com/OurTaiko/OurTaikoPlay/issues/new/choose) 选对应的模板提交。先搜一下有没有人报告过；一个 issue 只写一个问题，涉及谱面时写明曲名和难度，最好附上 `.tja`。

## 致谢

- [TeamMajdata / MajdataPlay](https://github.com/TeamMajdata/MajdataPlay)：游戏架构参考，维护 [ManagedBass 分支](https://github.com/TeamMajdata/ManagedBass)。
- [YataiDON](https://github.com/Yonokid/YataiDON)、[OpenTaiko](https://github.com/0auBSQ/OpenTaiko)：视觉效果与谱面解析参考；3D 咚酱移植自 YataiDON。

## 许可证与开发

代码以 [GNU GPL v3](LICENSE) 开源，第三方库、字体、美术和音频保留各自的许可（见 [NOTICE](NOTICE)）。从源码运行、构建和提交代码见 [CONTRIBUTING.md](CONTRIBUTING.md)。
