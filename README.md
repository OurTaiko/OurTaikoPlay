# OurTaikoPlay

**使用 Unity 与 C# 开发的跨平台太鼓模拟器。**

[![Project Status: Active Development](https://img.shields.io/badge/Project%20Status-Active%20Development-brightgreen.svg)](https://github.com/OurTaiko/OurTaikoPlay)
[![License: GPL-3.0](https://img.shields.io/badge/License-GPL--3.0-blue.svg)](LICENSE)
[![Unity: 6000.6](https://img.shields.io/badge/Unity-6000.6-black.svg?logo=unity)](https://unity.com/)

**简体中文** · [English](README.en.md) · [日本語](README.ja.md)

OurTaikoPlay 是一个使用 Unity (C#) 开发的开源太鼓节奏游戏，提供还原街机体验的 Nijiiro 风格界面、低延迟原生音频、多模式演奏与在线曲库支持。

## 主要特性

- **完整演奏流程**：Entry → 选曲 → 演奏 → 结算。支持常规音符、连打、气球、くす玉、BPM/滚动变化及普通/玄人/达人谱面分支。
- **多种模式**：单人演奏、同屏双人演奏（共享くす玉）、ゴーストバトル（幽灵对战）、マルチ演奏（联机演奏：在线房间里最多 5 人同曲演奏）与段位道场（含外传课程）。
- **Nijiiro 视觉表现**：还原曲目板、难度卡、名牌、魂槽、舞者、皇冠、七阶 ScoreRank 图标与结算演出。
- **3D 咚酱**：移植自 YataiDON，读取 glb 模型，随节奏与演奏状态切换动作和表情；可在设置里换装（整套服装或头＋身体）与选择小伙伴。
- **原生低延迟音频**：基于 BASS 混音与解码（参考 MajdataPlay），支持 BassSimple、BassWASAPI 与 BassASIO。
- **曲库与选曲**：支持读取本地 `.tja` 谱面与 `box.def` 分类文件夹；内置 OurTaiko 在线曲库，支持曲目下载、自动离线缓存与成绩同步。
- **多端操作与多语言**：支持键盘、鼠标与屏幕触控鼓；提供简中、英语、日语完整界面语言。

## 真打计分与极分线

所有谱面统一使用以下经验推算式，由谱面解析库 TJAParser（`ShinuchiScoring`）算出，游戏只负责累加。`N` 为普通音符及 Kadon 的数量，`B` 为普通气球与 Kusudama 的要求打数之和，`T` 为黄条计分总时长（秒）。分歧谱面取共通部分与各分歧的达人路线。分歧前开始的长音符不能在分歧的路线里结束（解析器报错 `TJA1017`，这样的谱面不能游玩），只能在分歧前或分歧后结束。难度系数 `c` 在简单／普通／困难／鬼／里分别为 `6 / 7.5 / 10 / 15 / 15`：

```text
k = floor(c × T)
H = ceil(9 × k / 8)
A = 100 × (B + H)
单音良分 I = max(10, 10 × ceil((1000000 − A) / (10 × N)))
极分线 G = max(1000000, N × I + A)
```

没有普通音符与 Kadon 时，单音良分保持 1000000。气球要求打数不封顶 100 打；预算达到百万分时，普通音符仍至少得 10 分，极分线随预算提高。

黄条计分时长按每拍整数微秒、条内 BPM 变化与 DELAY 累计；非 16 分网格的明确结尾有至多 1/12 拍且不超过一格的补偿。所有黄条汇总后取整。负时长黄条、非正数气球要求不产生连打预算。

大小音符、GOGO 和连击数不额外倍率；黄条和气球每打仍加 100 分。Ad-Lib 不计入 `N` 或良／可／不可次数，打中照常得分、加连击和魂槽，属于极分线之外的额外分；地雷不得分。其余六档分数线按极分线的比例：白粋、銅粋、銀粋、金粋、桃雅、紫雅分别是极分线的 50%、60%、70%、80%、90%、95%（不取整，分数 × 100 ≥ 极分线 × 百分比），达到极分线本身为极。在线成绩由 OurTaikoNet 按判定数量用同一套规则重新计算分数和评级。经验式不保证每张谱面都匹配街机内部值。

已有成绩和录像文件不会被重写；使用新版本重新演算旧录像时，分数可能变化，历史成绩的动态评级也可能变化。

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

- 支持触控屏鼓面与鼠标点击。
- 大音符单侧敲击即可判定。
- 同时包含「おに」与「裏おに」的曲目，在おに难度上连续向右按 10 次即可切换。

**登录**：敲鼓加入时（Entry 的投币画面，或 2P 在选曲时加入）会出现登录面板。左侧是一圈展台：本机的账号按上次登录的时间排列，最近用过的在正面，每个展台上站着该账号上次登录时的小咚；正面往左一格是「登录其他账号」，再往左是「游客游玩」，往右账号越来越早，最后接回游客。咔转动展台，咚确认；在「登录其他账号」上敲咚会跳到右侧，用本机浏览器或手机扫码登录，咔移过两种方式的任一头就回到展台。选定账号加入后，展台上的小咚会跳到自己那一侧。在浏览器或手机上核对游戏显示的验证码、设备和账号后确认，再返回游戏；iPhone、iPad 和 Android 上授权页开在游戏上方，确认后自己关闭；Windows 上确认后浏览器会问是否打开 OurTaikoPlay，同意后回到游戏。新登录的账号会先问是否保存在本机：保存后下次可以直接选择，不保存则只用于这一次。1P 和 2P 各自选择，同一个账号不能同时坐两个座位。设置的账号页可以退出某个座位的登录，同时把该账号从本机移除。

## 从源码运行

### 环境要求

- **Unity 6000.6.8f1** 或更高 6000.6 系列
- Unity Hub 与 Git

### 获取代码

```sh
git clone --recurse-submodules https://github.com/OurTaiko/OurTaikoPlay.git
cd OurTaikoPlay
```

*如果已克隆仓库，请补齐子模块：`git submodule update --init --recursive`*

### 启动项目

1. 在 Unity Hub 中添加并打开项目，等待资源导入与包解析完成。
2. 打开 `Assets/Scenes/Entry.unity`，点击 **Play**。
3. 敲咚或点击画面加入，选择「演奏ゲーム」即可开始游玩。

## 曲目与数据存储

- **本地曲目**：将 `.tja` 谱面与对应音频放入数据目录下的 `Songs/` 文件夹（首次启动自动创建），支持使用 `box.def` 构建分类层级。
- **在线缓存**：游玩过的在线曲目与音频会自动缓存到 `cache/`，服务器离线时仍可游玩。

### 数据目录位置

| 平台 | 路径 |
| --- | --- |
| Windows / Linux | 游戏执行文件同级目录（不可写时转至 `persistentDataPath`） |
| macOS | `OurTaikoPlay.app` 包内（右键「显示包内容」） |
| iOS / iPadOS | 「文件」App →「我的 iPad／iPhone」→ OurTaikoPlay |
| Android / Unity Editor | `Application.persistentDataPath` |

主要数据文件包括：`settings.json`（系统设置）、`options.json`（演奏选项）、`player.json`（玩家档案）、`scores.sqlite3`（本地成绩与缓存索引）。

## 构建发布

在 Unity 菜单中选择 **OurTaiko → Build** 进行打包。

| 平台 | 输出产物 | 架构 |
| --- | --- | --- |
| Windows | `Builds/Windows/OurTaikoPlay.exe` | x64 |
| macOS | `Builds/macOS/OurTaikoPlay.app` | Universal (Intel + Apple Silicon) |
| Android | `Builds/Android/OurTaikoPlay.apk` | ARM64 |
| iOS / iPadOS | `Builds/iOS/OurTaikoPlay.xcodeproj` | ARM64 |

*注：iOS 构建需在 macOS 上使用 Xcode。*

## 致谢

- **[Sigaer](https://github.com/Sigaer)** — 提供 [DDFont.ttf](https://github.com/OurTaiko/OurTaikoPlay/blob/aee145dac58debe0d016e58ecdb745723ed75ae2/Assets/OurTaiko/Art/DDFont.ttf) 字体支持。
- **[TeamMajdata / MajdataPlay](https://github.com/TeamMajdata/MajdataPlay)** — 音频架构启发与 [ManagedBass 分支](https://github.com/TeamMajdata/ManagedBass) 维护。
- **[YataiDON](https://github.com/Yonokid/YataiDON)** & **[OpenTaiko](https://github.com/0auBSQ/OpenTaiko)** — 玩法表现与谱面解析参考。
- 以及 BASS、[unity-sqlite-net](https://github.com/gilzoide/unity-sqlite-net)、[Material Symbols](Documentation/ThirdParty/MaterialSymbols/README.md) 与社区美术、音频资源的作者（详见 [NOTICE](NOTICE) 与 [素材清单](Documentation/ImportedAssets.json)）。

## 许可证

本项目代码基于 [GNU GPL v3](LICENSE) 协议开源。第三方库、字体、美术与音频资源保留其各自权利归属与许可（详见 [NOTICE](NOTICE)）。
