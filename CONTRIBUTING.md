# 贡献指南

感谢你为 OurTaikoPlay 出力。这个仓库是 OurTaiko 的 Unity 游戏客户端（Windows、macOS、Linux、Android、iOS）。**开发在 `main` 分支上进行，构建发布由提交信息决定**：推送 `main` 默认不构建，只有推送的最后一个提交的提交信息里带 `[build]` 时，CI 才构建全部平台并发给玩家：GitHub 的 `nightly` 预发布、RhythmHub 启动器的 nightly 频道和 TestFlight；推送 `v*` 标签发布正式版（见 [.github/workflows/build.yml](.github/workflows/build.yml)）。任何一次带 `[build]` 的推送都等于一次面向玩家的发布，发出去的是当时 `main` 上的全部内容。所以 `main` 要随时保持可以发布的状态，下面的规则都是从这一点出发的。

AI 编程助手（AI Agent）除本文外还要遵守 [AGENTS.md](AGENTS.md)，两者冲突时以更严格的一方为准。

## 0. 先理解系统

动手之前先弄清楚改动落在哪一层、谁依赖它。人类贡献者先从 [README.md](README.md) 了解游戏本身，再看 `Assets/OurTaiko/` 下各目录：

| 目录 | 职责 |
|---|---|
| `Runtime/Core` | 谱面、曲库、存档、段位等不依赖画面的核心数据与逻辑；单独的程序集 `OurTaiko.Core`，只被上层引用，自己不引用 Runtime 的其他部分（用到上层的类型会编译失败） |
| `Runtime/Play` | 演奏：音符、判定、魂槽、连打、分歧 |
| `Runtime/Audio` | BASS 音频引擎与各平台输出（WASAPI、ASIO、ALSA 等） |
| `Runtime/Input` | 键盘、太鼓控制器与触屏输入 |
| `Runtime/Online`、`Runtime/Multi` | 与 net.ourtaiko.org 的接口、マルチ演奏（gRPC） |
| `Runtime/World` | 世界模式：`Net` 大厅的连接、`Hall` 大厅场景与界面、`People` 人物、`Drumming` 打鼓动作、`Watch` 机台屏幕上的观战。大厅的模型、光照和场景由 `Editor/World` 生成（菜单 OurTaiko > World），不手改 |
| `Runtime/Scenes`、`Runtime/Settings`、`Runtime/Chara` | 各画面、设置、角色 |
| `Runtime/Skin` | 皮肤包：用玩家文件夹里的图片和声音替换游戏自带的（见 [Documentation/SkinPacks.md](Documentation/SkinPacks.md)） |
| `Editor` | 构建（`PlayerBuilds`）与编辑器工具 |
| `Tests` | EditMode／PlayMode 测试；`Finished/` 是开 PR 前必过的回归套件，`PlayMode/` 只放还不能必过的 PlayMode 测试 |

### 从源码运行与构建

#### 环境要求

- **Unity 6000.6.8f1** 或更高 6000.6 系列
- Unity Hub 与 Git（含 Git LFS）

#### 获取代码

```sh
git clone --recurse-submodules https://github.com/OurTaiko/OurTaikoPlay.git
cd OurTaikoPlay
```

*如果已克隆仓库，请补齐子模块：`git submodule update --init --recursive`。不取子模块也能运行，只是没有对战模式（见第 3 节）。*

#### 启动项目

1. 在 Unity Hub 中添加并打开项目，等待资源导入与包解析完成。
2. 打开 `Assets/Scenes/Entry.unity`，点击 **Play**。
3. 敲咚或点击画面加入，选择「演奏ゲーム」即可开始游玩。

在 Editor 里运行时，数据目录（`Songs/`、`settings.json` 等）在 `Application.persistentDataPath`。

#### 本机构建

在 Unity 菜单中选择 **OurTaiko → Build** 进行打包（`Assets/OurTaiko/Editor/PlayerBuilds.cs`）。

| 平台 | 输出产物 | 架构 |
| --- | --- | --- |
| Windows | `Builds/Windows/OurTaikoPlay.exe` | x64 |
| macOS | `Builds/macOS/OurTaikoPlay.app` | Universal (Intel + Apple Silicon) |
| Linux | `Builds/Linux/OurTaikoPlay.x86_64` | x64 |
| Android | `Builds/Android/OurTaikoPlay.apk` | ARM64 |
| iOS / iPadOS | `Builds/iOS/OurTaikoPlay.xcodeproj` | ARM64 |

*注：iOS 构建需在 macOS 上使用 Xcode。面向玩家的发布包由 CI 构建，见第 4 节。*

开场的贡献者页列出 GitHub 上 OurTaikoPlay、OurTaikoNET、OTView 的贡献者的 GitHub 昵称和头像（`Assets/OurTaiko/Branding/Contributors.json`）。CI 每次构建前运行 `python3 -I Tools/fetch_contributors.py` 重新抓取并打包进游戏，游戏运行时不联网；抓不到时用仓库里已提交的快照。本机构建直接用快照，想刷新就先运行这条命令再提交这个文件（设 `GITHUB_TOKEN` 可避开接口的每小时 60 次限额）。机器人账号自动排除，其他要排除的账号写在 `Tools/contributors.config.json`。

## 1. 做最佳实践，不打补丁

修改代码时，目标是把问题在**正确的位置、以正确的方式**解决，而不是让症状消失。审批者会按下面几条判断一个改动是「最佳实践」还是「补丁」：

- **先找根因。** 说清楚问题为什么会发生，在产生问题的地方修，而不是在它表现出来的地方绕过去。只修了表象的 PR 会被要求重做。
- **改在负责它的那一层。** 按上面的表格放代码：判定规则不写进画面脚本，平台差异用条件编译收在负责它的类里，构建与编辑器工具只放 `Editor/`。不要把一层的逻辑偷偷塞进另一层。
- **不加特例开关。** 不为某一首歌、某一张谱、某一台设备写 `if` 分支；不用吞掉异常、硬编码默认值、延时帧或重试来掩盖时序或数据问题；不用 `#pragma warning disable` 之类的方式让检查闭嘴，除非确有理由并在旁边写明。
- **不复制，复用或抽取。** 已有的类、组件、预制体能做的事不要再写一份；需要的东西相近但不同，就把共同部分整理出来。
- **契约两边一起改。** 游戏调用的 OurTaikoNet 接口、Multi-Enso 的 `multiplay.proto` 和 `.otanim` 格式由多个仓库共用：改动要和对应的后端或格式仓库一起做，并照顾已经发出去的旧版本游戏。
- **Unity 资源要干净。** 新增或移动资源时连同 `.meta` 一起提交，不手改 GUID；改场景、预制体只动需要的物体，提交前检查 diff 里没有无关的序列化变动；大文件按 `.gitattributes` 走 Git LFS。LFS 文件不存在 GitHub，而在自建服务 `lfs.ourtaiko.org`（由仓库根目录的 `.lfsconfig` 指定，代码仍在 GitHub）：克隆、拉取不需要账号；推送新增或改动的 LFS 文件需要 LFS 推送账号（与 GitHub 账号无关，向仓库所有者申请），第一次推送时 git 会询问，之后由系统的凭据助手记住。没有账号的贡献者在 PR 里说明，由维护者代为上传这些文件。
- **代码、测试、文档是同一个改动。** 行为变了，就在同一个 PR 里更新因此过时的测试，以及 README 等文档里描述这一行为的段落；要不要新增测试先评估必要性（见第 3 节）。删掉因此不再使用的代码，不留死代码和注释掉的旧实现。
- **跟随仓库现有风格。** 命名、目录结构、错误处理方式和周围代码保持一致。
- **做不到就说出来。** 如果正确的修法超出了这次的范围，在 PR 里写明「这次做了什么、正确的做法是什么、留下了什么」，而不是悄悄提交一个临时绕过。紧急止血的临时修复可以接受，但必须标明是临时的，并附上后续彻底修复的计划。

## 2. 提交与 Pull Request

- 所有提交都进 `main`：新分支从最新的 `main` 建，PR 的目标分支是 `main`。
- 大型功能更改（breaking）一定要新建分支；小型更改可以开分支，也可以直接在 `main` 上提交。PR 标题按 Conventional Commits 的提交信息格式命名（例如 `feat(entry): …`、`fix(play): …`）。
- 构建发布只由管理员（仓库所有者）决定：在推到 `main` 的最后一个提交的提交信息里写 `[build]`，推送即构建全部平台并发给玩家。贡献者和 AI Agent 不在提交信息、PR 标题里写 `[build]`。正式版的 `v*` 标签打在 `main` 上。
- 提交信息沿用仓库的格式：`type(scope): 说明`，例如 `feat(online): …`、`fix(audio): …`。一个提交做一件事。
- 推送 `main` 默认不触发构建，见下面「触发构建的提交」。
- 不提交密钥、签名证书、keystore、`.mcp.json` 或真实连接参数。
- PR 描述按模板（[.github/pull_request_template.md](.github/pull_request_template.md)）填写：改了什么、为什么、根因是什么、怎么验证的。
- **如果你是 AI Agent，必须在 PR 描述里写明所使用的 AI 模型名称**（尽量写到具体型号或模型 ID，例如 `claude-opus-5-5`；用了多个就都写上），供审批者参考。人类贡献者用 AI 生成了大部分代码时，也请注明。
- 改动涉及发布方式（`.github/workflows/`、`.github/actions/`、`.github/scripts/`、`fastlane/`、`Assets/OurTaiko/Editor/PlayerBuilds.cs`、签名或 `ProjectSettings/`）时，在 PR 里单独说明对各平台构建和发布渠道的影响。

## 3. 开 PR 前完成回归测试

测试分三档，越往后越慢，跑的次数也越少：

1. **改的时候**：每次改动后只跑覆盖这次改动的测试类（`-testFilter "ClassA|ClassB"`，或 Editor 的 Test Runner 里选中它们），不为每次改动跑全量。
2. **开 PR 或推 `main` 之前**：按下表跑完并全部通过。EditMode 全量只要约 1.5 分钟，跑一次；PlayMode 全量约 20 分钟，本机只跑与改动相关的类。**如果你是 AI Agent，这一步必须自己完成**，不能把测试留给审批者。
3. **推上去之后**：`Test` 工作流自动跑全量。PR 上跑 EditMode 的 `OurTaiko.FinishedTests`（只对本仓库的分支：fork 来的 PR 拿不到 Unity 许可，这项检查会被跳过）；推 `main` 时 EditMode 和 PlayMode 的两个必过套件都跑（约 25 分钟），这是 PlayMode 全量唯一固定会跑的地方。两处都排除 `AudioDevice` 类别，只改文档时不跑。它是信号，不是合并或构建的必要条件，构建不等测试；所以推 `main` 之后要回来看这次 `Test` 的结论，红了当作自己的事修掉，下一次开工前也先看 `main` 上最近一次 `Test` 是不是绿的。

| 改动范围 | 必须运行 |
|---|---|
| `Runtime/`、`Editor/` 的 C# 代码 | EditMode 测试，`OurTaiko.FinishedTests` 全量 |
| 场景、预制体、画面流程、音频、输入 | 以上之外，`OurTaiko.FinishedPlayModeTests` 里覆盖这次改动的测试类；拿不准覆盖范围、或改的是多个场景共用的部分（`SceneSwitcher`、载入、音频与输入的底层）时跑全量 |
| 留在 `OurTaiko.PlayModeTests` 里的测试覆盖到的部分 | 其中相关的测试 |
| 构建脚本、`Packages/`、`ProjectSettings/`、插件、平台相关代码 | 以上之外，至少在本机构建一个受影响的平台（菜单 **OurTaiko → Build**） |
| 画面上可见的改动 | 以上之外，在 Editor 里实际打开相关画面确认 |

在 Unity Editor 里用 Test Runner 运行即可；命令行（先关闭该项目的 Editor）：

```sh
Unity -batchmode -projectPath . -runTests -testPlatform EditMode \
  -assemblyNames OurTaiko.FinishedTests \
  -testResults TestResults/editmode.xml -logFile TestResults/editmode.log
```

PlayMode 把 `-testPlatform` 换成 `PlayMode`、程序集换成 `OurTaiko.FinishedPlayModeTests`（不要加 `-quit`）。分类 `AudioDevice` 的测试需要真实的音频设备，只能在本机跑。测试截的图写在 `TestResults/`；`Test` 工作流加了 `-noTestCaptures`，只渲染测试要检查的那几张，不写文件（软件渲染下每张约 1 秒，CI 也不保留这些图）。batchmode 结束后执行 `git checkout -- Assets/OurTaiko/Resources/UiFonts`，它会清空动态字体图集。也可以在 GitHub 上手动运行 `Test` 工作流，选择套件和模式；同一 PR 或 `main` 推了新的提交时，还在跑的那次会被取消，手动运行不受影响。

音符渲染的性能回归可以用同一台 120 Hz 设备、相同分辨率和同一段密集谱面自动演奏，对比改动前后的 Player。预热后记录帧间隔的第 99 百分位和超过 8.33 ms 的帧数，再用 Profiler 检查音符进出轨道时的 GC 分配和布局耗时。`SpriteLaneFlowTests` 检查音符和文字根节点的固定锚点，以及复用后精灵与渲染器的一致性，不能据此判断帧率。

随魂量变化的开销（舞台背景、舞者、咚酱、魂量表）用 `Tools/frame-probe` 量：带探针的 Development Player 把魂量表钉在各档位上逐帧记录，脚本汇总成分档的表，也能抓 Profiler 帧；用法见该目录的 README。

名牌的素材 `Tools/nameplate-samples/lumen/set` 不在仓库里。没有它时，要看名牌图的测试会被忽略（Ignored），不算通过；改到名牌时先取线上的那套（`python3 -I Tools/nameplate-samples/lumen/fetch.py Tools/nameplate-samples/lumen/set`，见该目录的 README）。`Test` 工作流会先取这套再跑。

演奏バトル（对战模式的系列 `Packages/org.ourtaiko.series.ensobattle`）的内容是单独的仓库（[OurTaiko/OurTaikoSeries-EnsoBattle](https://github.com/OurTaiko/OurTaikoSeries-EnsoBattle)），以 submodule 挂在 `Packages/org.ourtaiko.series.ensobattle/Runtime/Resources/EnsoBattle/`；`git clone --recurse-submodules` 或 `git submodule update --init --recursive` 会取它。没有取 submodule 时这个文件夹是空的，这也是受支持的状态（见该包的 `README.md`）：

- 游戏照常构建和运行，只是没有对战模式：Entry 上没有「ストーリー」的牌子，其余牌子依次接上；启动日志里有一行 Info 说这个系列没有装上，没有错误。
- 要用这个系列的测试报告为忽略（Ignored），原因写着 `The 演奏バトル content is not installed (its submodule was not fetched)`（`Tests/Shared/EnsoBattleContent.cs` 的 `[RequiresEnsoBattle]` 和 `EnsoBattleContent.Require()`）。EditMode 里是 `EnsoBattleTests` 中用到这个系列的 11 条和 `StoryScriptTests` 检查全部剧情的一条；`OurTaiko.FinishedPlayModeTests` 里是 `AudioLoopTests` 读这个系列音乐的 7 个用例。只用测试自己的系列（`LittleSeries`）的测试照常运行，忽略的不算通过。
- 改到对战、剧情或系列的代码时，没有内容就测不到这个系列本身；先取 submodule 再跑。

两个必过套件在本机（Apple Silicon，batchmode）的规模：`OurTaiko.FinishedTests` 约 1000 条、1.5 分钟，`OurTaiko.FinishedPlayModeTests` 约 240 条、20 分钟。

新测试直接写进 `Finished/`。EditMode 没有「未完成」的程序集；PlayMode 的 `OurTaiko.PlayModeTests` 只留下面这些，每个类开头写着原因，原因消除后搬进 `Finished/PlayMode`（连同 `.meta`）：

| 测试类 | 为什么不必过 |
|---|---|
| `LinuxAlsaAudioTests` | 只在 Linux 上运行，独占输出那条还要用 `OURTAIKO_TEST_ALSA_DEVICE` 指定空闲的 ALSA 硬件 |
| `MultiLiveServerTests` | 要本地的房间服务器（`OURTAIKO_MULTIPLAY_URL`、`OURTAIKO_MULTIPLAY_TOKEN`），没有时跳过 |
| `RemoteLiveServerTests` | 要本地的远程双人服务（`OURTAIKO_DUO_URL`、`OURTAIKO_DUO_TOKENS`、`OURTAIKO_DUO_SONG`），没有时跳过 |
| `WorldLiveServerTests` | 要本地的世界服务（`OURTAIKO_WORLD_URL`、`OURTAIKO_WORLD_TOKENS`、`OURTAIKO_WORLD_SONG`），没有时跳过 |
| `WorldSiteLiveTests` | 世界模式的端到端流程：要本地的整套真服务（网站、世界服务、账号中心）。`Tools/world-e2e/stack.sh setup` 建一套只在本机的，`start sso site world` 启动，`eval "$(Tools/world-e2e/stack.sh env)"` 给出环境变量；没有时跳过。改了 `Runtime/World`、座位流程或后端的 `internal/world` 时跑，量到的延迟写进 `TestResults/world-site.txt` |
| `WorldHallCostTests` | 只量，不判画面：满员大厅的帧耗、三角面、绘制次数，和进出十次的内存，写进 `TestResults/world-cost.txt`；改了大厅的模型、人物或绘制时跑 |

- **新增测试前先评估必要性，不是每个改动都要加测试。** 值得加的是：这处以后容易被别的改动碰坏、坏了不容易看出来、或者后果严重（判定、计分、存档、联网契约等）。读代码就能确认、不太会再坏的改动，以及已有测试已经覆盖到的行为，可以不加。PlayMode 测试慢，能并进同一场景已有流程测试的就并进去，不为每个可见的行为各写一条。
- 修 bug 时同样先评估：值得留一条回归测试的，先写出能复现它的测试，确认它在修复前失败、修复后通过；不值得的，用别的办法确认修好了（在 Editor 或真机里复现一遍、读日志等）。
- 决定不加测试时，在 PR 描述的「测试」一栏写明没有新增测试和理由，以及改动是怎么验证的。
- 不要为了让测试通过而修改或删除原有测试的断言，除非那条断言描述的行为本身就是这次要改的，并在 PR 里说明。
- 在 PR 描述的「测试」一栏写明实际运行了哪些命令、哪些测试类和结果；只跑了一部分类时不要写成整个套件通过。某项检查因环境限制无法运行时如实写出，不要声称通过。

## 4. 触发构建的提交

`Build` 工作流在推送 `main`、推送 `v*` 标签和手动运行时运行。推送 `main` 时，只有这次推送的**最后一个提交**的提交信息（标题或正文）里带 `[build]` 才构建全部平台、覆盖 nightly 并上传 TestFlight；改了哪些文件不影响这个判断，只改文档的提交带了 `[build]` 也会构建。不带 `[build]` 的推送在 Actions 里显示为一次全部跳过的运行。

- 一次推送多个提交时只看最后一个：前面的提交写了 `[build]` 而最后一个没写，不构建。
- 合并 PR 时看的是合并产生的那个提交：squash 合并就是 squash 提交的标题和正文。
- 构建的是推送后 `main` 的最新状态，包含之前所有没带 `[build]` 的提交。
- 正在构建发布时，新的带 `[build]` 的推送会取消它、由新的一次代替；不带的推送不影响它。

推送 `v*` 标签和手动运行不看提交信息，一律构建。

## 5. 许可

提交贡献即表示你同意它以本仓库的许可证（GNU GPL v3，见 [LICENSE](LICENSE) 与 [NOTICE](NOTICE)）发布。
