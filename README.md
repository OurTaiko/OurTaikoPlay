# OurTaikoPlay

> [!NOTE]
> 我在 TJADB 的 discord 看到有人说本项目是模仿虹版的盗版软件，我想请问还有不模仿不盗版的太鼓模拟器吗？这一句话能把太鼓模拟器全部骂一遍了，开源的 OpenTaiko, YataiDON, TaikoUnity，闭源的 TaikoNauts, TNDE 全都能用你这句话骂。你要不想玩盗版就去机厅，就别在手机电脑上下来下去，机厅里面不是那么多正版吗？

**开源、跨平台的太鼓节奏游戏：玩自己的谱面，也玩社区的谱面。**

[![Release](https://img.shields.io/github/v/release/OurTaiko/OurTaikoPlay?label=%E6%AD%A3%E5%BC%8F%E7%89%88)](https://github.com/OurTaiko/OurTaikoPlay/releases/latest)
[![License: GPL-3.0](https://img.shields.io/badge/License-GPL--3.0-blue.svg)](LICENSE)

**简体中文** · [English](README.en.md) · [日本語](README.ja.md)

OurTaikoPlay 是 [OurTaiko](https://net.ourtaiko.org) 社区的游戏端。它还原街机 Nijiiro 风格的画面与手感，可以读取你电脑里的 `.tja` 谱面，也内置 OurTaiko 在线曲库：社区上传的谱面打开就能玩，成绩自动同步，还能和朋友开房间一起演奏。支持 Windows、macOS、Linux、Android 与 iPhone／iPad，界面有简体中文、English、日本語。

## 下载与安装

各平台的安装方式和 iPhone／iPad 的 TestFlight 入口都在 [OurTaikoPlay 下载页](https://www.ourtaiko.org/play/#download)。

**Windows 与 macOS 推荐使用 [RhythmHub 启动器](https://rhythmhub.sparkbarry.com/)** 安装：它会自动更新游戏（正式版与 nightly 两个频道），更新时只下载变化的文件。

也可以到 [Releases 页面](https://github.com/OurTaiko/OurTaikoPlay/releases) 直接下载安装包：

- **正式版**：[最新正式版](https://github.com/OurTaiko/OurTaikoPlay/releases/latest)，推荐大多数玩家使用。
- **Nightly 测试版**：[nightly](https://github.com/OurTaiko/OurTaikoPlay/releases/tag/nightly)，包含最新改动，更新快，也可能不稳定。

| 平台 | 下载的文件 | 安装方法 |
| --- | --- | --- |
| Windows（x64） | `OurTaikoPlay-<版本>-Windows-x64.zip` | 解压到一个可写的文件夹（建议不要放进 `Program Files`），运行 `OurTaikoPlay.exe` |
| macOS（Intel 与 Apple 芯片） | `OurTaikoPlay-<版本>-macOS-universal.zip` | 解压得到 `OurTaikoPlay.app`，双击打开；首次打开被系统拦下时见[常见问题](#常见问题) |
| Linux（x64） | `OurTaikoPlay-<版本>-Linux-x64.tar.gz` | 解压到一个可写的文件夹，运行其中的 `OurTaikoPlay` |
| Android（ARM64） | `OurTaikoPlay-<版本>-Android-arm64.apk` | 在手机上下载并安装，需要允许安装来自浏览器或文件管理器的应用 |
| iPhone／iPad | — | 通过 TestFlight 安装，入口见[下载页](https://www.ourtaiko.org/play/#download) |

手动安装时，升级用新版本覆盖旧的游戏文件即可。歌曲、成绩和设置都在[数据文件夹](#数据文件夹在哪里)里；Windows、Linux、macOS 的数据文件夹就在游戏文件旁边，**覆盖或删除游戏文件夹之前先把 `Songs/`、`Skins/` 和存档文件备份出来**。

## 开始游玩

1. 启动游戏，敲咚（或点击画面）加入，按提示登录 OurTaiko 账号，或者选择游客游玩。
2. 在模式牌上用咔左右挑选、咚确认，选「演奏游戏」进入选曲。
3. 选歌、选难度，开始演奏。

### 游戏模式

| 模式 | 内容 |
| --- | --- |
| 演奏游戏 | 自由选歌演奏；第二位玩家可以在选曲时敲鼓加入，同屏双人演奏（くす玉两人共享） |
| 段位道场 | 连续演奏一组课程曲目（最多三首），达成所有课题即可获得段位认定；含外传课程 |
| 练习模式 | 选择起始小节、速度和分歧路线，反复练习 |
| 幽灵对战 | 和其他玩家的演奏记录在同一谱面上对决 |
| 联机演奏 | 在线房间里最多 5 人同曲演奏，见下方[联机演奏](#联机演奏) |
| 剧情 | 观看随游玩展开的故事 |
| 游戏设置 | 语言、音频、偏移、按键、皮肤包、账号等 |

### 主要特性

- **完整的街机流程**：Entry → 选曲 → 演奏 → 结算，支持常规音符、连打、气球、くす玉、BPM／滚动变化，以及普通／玄人／达人谱面分歧。
- **Nijiiro 风格表现**：曲目板、难度卡、名牌、魂槽、舞者、皇冠、七阶 ScoreRank 图标与结算演出。
- **3D 咚酱**：随节奏和演奏状态切换动作与表情；可在设置里换装（整套服装或头＋身体）、选择小伙伴。
- **低延迟音频**：基于 BASS 的原生音频，Windows 上可选 WASAPI、ASIO 输出。
- **多种操作方式**：键盘、太鼓控制器、鼠标，以及手机和平板的屏幕触控鼓。
- **计分**：采用真打计分与极分线，在线成绩由服务器按同一套规则重算。详细规则见[计分规则](Documentation/Scoring.md)。

## 操作说明

| 场景 | 操作 | 默认按键 |
| --- | --- | --- |
| 演奏 | 左／右 咚（面） | `F` / `J` |
| 演奏 | 左／右 咔（渊） | `D` / `K` |
| 选曲与菜单 | 左右移动 | `D` / `K` 或 `←` / `→` |
| 选曲与菜单 | 确认选择 | `F` / `J` 或 `Enter` |
| 菜单 | 返回上一级 | `Esc` |
| 演奏 | 暂停／继续 | `Space` 或 `Esc` |
| 演奏 | 重新开始 | `F1` |
| Windows | 切换全屏／窗口 | `Alt` + `Enter` |
| Android | 等同 `Esc` | 系统返回键或返回手势 |

- 按键可以在「游戏设置 → 按键」里修改，1P、2P 和菜单各有一套。
- 支持触控屏鼓面与鼠标点击。
- 大音符单侧敲击即可判定。
- 同时包含「おに」与「裏おに」的曲目，在おに难度上连续向右按 10 次即可切换。

## 账号与在线功能

登录 OurTaiko 账号后，在线曲库的成绩会同步到 [net.ourtaiko.org](https://net.ourtaiko.org)，也能使用联机演奏。不登录也可以以游客身份游玩本地和在线曲目。

### 登录

敲鼓加入时（Entry 的投币画面，或 2P 在选曲时加入）会出现登录面板。

- 左侧是一圈展台：本机的账号按上次登录的时间排列，最近用过的在正面，每个展台上站着该账号上次登录时的小咚。正面往左一格是「登录其他账号」，再往左是「游客游玩」；往右账号越来越早，最后接回游客。咔转动展台，咚确认。
- 在「登录其他账号」上敲咚会跳到右侧，用本机浏览器或手机扫码登录；咔移过两种方式的任一头就回到展台。
- 在浏览器或手机上核对游戏显示的验证码、设备和账号后确认，再返回游戏。iPhone、iPad 和 Android 上授权页开在游戏上方，确认后自己关闭；Windows 上确认后浏览器会问是否打开 OurTaikoPlay，同意后回到游戏。
- 新登录的账号会先问是否保存在本机：保存后下次可以直接选择，不保存则只用于这一次。
- 选定账号加入后，展台上的小咚会跳到自己那一侧。1P 和 2P 各自选择，同一个账号不能同时坐两个座位。
- 设置的账号页可以退出某个座位的登录，同时把该账号从本机移除。

### 联机演奏

在 Entry 选「联机演奏」，需要登录 OurTaiko 账号。

- **自由房间**：进入正在等人的公开房间，或者开一个谁都能进的房间。
- **私人房间**：创建房间，把 5 位房间号告诉朋友。
- **输入房间号**：用朋友给的房间号加入。

房间里每人选一首歌（也可以选「随机」），由抽选决定这一局演奏哪首；房间里只能选在线曲库里的歌曲。

### 自制谱面与社区

[net.ourtaiko.org](https://net.ourtaiko.org) 是 OurTaiko 的谱面社区：

- 浏览社区谱面、查看玩家主页与成绩。
- [上传](https://net.ourtaiko.org/upload)自己做的谱面，发布后就会出现在游戏的在线曲库里。
- 用网页版的[谱面编辑器](https://net.ourtaiko.org/edit)制作谱面。
- 浏览和创建[段位课程](https://net.ourtaiko.org/dans)。

## 歌曲与数据

- **在线曲库**：选曲画面里的在线曲目直接游玩，游戏会自动下载；玩过的曲目与音频缓存在 `cache/`，服务器连不上时也能继续玩。
- **本地曲目**：把 `.tja` 谱面和对应的音频放进数据文件夹里的 `Songs/`（首次启动自动创建），可以用 `box.def` 分类文件夹。
- **皮肤包**：把图片和声音放进 `Skins/` 里的一个文件夹，即可替换游戏自带的素材，在「游戏设置」里选择，下次启动生效。制作方法见[皮肤包说明](Documentation/SkinPacks.md)。

### 数据文件夹在哪里

| 平台 | 位置 |
| --- | --- |
| Windows / Linux | 游戏可执行文件所在的文件夹（不可写时改用系统的应用数据目录） |
| macOS | `OurTaikoPlay.app` 包内（右键「显示包内容」） |
| iPhone／iPad | 「文件」App →「我的 iPhone／iPad」→ OurTaikoPlay |
| Android | 应用自己的数据目录（`Android/data/` 下的本游戏文件夹） |

主要文件：`settings.json`（系统设置，含本机默认演奏选项）、`player.json`（玩家档案）、`scores.sqlite3`（本地成绩与缓存索引）。

## 常见问题

**敲击总是偏早或偏晚？**
演奏结束后的判定详情页会显示平均偏差，并给出偏移建议，可以一键调整。也可以在「游戏设置」里手动修改「偏移 A（音频）」和「偏移 B（判定）」：A 相对音乐移动谱面，B 调整判定时机。

**macOS 提示无法打开、无法验证开发者？**
在 Finder 里右键 `OurTaikoPlay.app` 选择「打开」，或者到「系统设置 → 隐私与安全性」里选择「仍要打开」。

**服务器连不上时还能玩吗？**
能。本地曲目随时可玩；在线曲目只要之前玩过、已经缓存，也可以继续玩。

**怎么切换到裏おに？**
在おに难度卡上连续向右按 10 次。

## 反馈与支持

- 遇到问题：到 [Issues](https://github.com/OurTaiko/OurTaikoPlay/issues/new/choose) 用「问题报告」模板提交。**一个 issue 只写一个问题**，涉及谱面时写明曲名、难度，最好附上 `.tja`。
- 想要新功能：同样在 [Issues](https://github.com/OurTaiko/OurTaikoPlay/issues/new/choose) 选择功能建议模板。
- 提交前先搜索已有的 issue，同一个问题已经有人报告时，在那里补充信息即可。

## 致谢

- **[Sigaer](https://github.com/Sigaer)** — 提供 [DDFont.ttf](https://github.com/OurTaiko/OurTaikoPlay/blob/aee145dac58debe0d016e58ecdb745723ed75ae2/Assets/OurTaiko/Art/DDFont.ttf) 字体支持。
- **[TeamMajdata / MajdataPlay](https://github.com/TeamMajdata/MajdataPlay)** — 音频架构启发与 [ManagedBass 分支](https://github.com/TeamMajdata/ManagedBass) 维护。
- **[YataiDON](https://github.com/Yonokid/YataiDON)** & **[OpenTaiko](https://github.com/0auBSQ/OpenTaiko)** — 玩法表现与谱面解析参考；3D 咚酱移植自 YataiDON。
- 以及 BASS、[unity-sqlite-net](https://github.com/gilzoide/unity-sqlite-net)、[Material Symbols](Documentation/ThirdParty/MaterialSymbols/README.md) 与社区美术、音频资源的作者（详见 [NOTICE](NOTICE) 与 [素材清单](Documentation/ImportedAssets.json)）。

## 许可证

本项目代码基于 [GNU GPL v3](LICENSE) 协议开源。第三方库、字体、美术与音频资源保留其各自权利归属与许可（详见 [NOTICE](NOTICE)）。

## 参与开发

想从源码运行、构建或提交代码，请看 [贡献指南（CONTRIBUTING.md）](CONTRIBUTING.md)。计分规则的完整说明见 [Documentation/Scoring.md](Documentation/Scoring.md)。
