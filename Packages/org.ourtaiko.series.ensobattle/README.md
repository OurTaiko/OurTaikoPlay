# 演奏バトル（Enso Battle）系列包

`org.ourtaiko.series.ensobattle` 是 OurTaikoPlay 对战模式的第一个系列（id `enso_battle`）：规则与关卡、对战和结算用的图和音效、剧情。游戏启动时它把自己注册进 `BattleSeriesCatalog`，引擎里没有任何地方点它的名字。

代码（`Runtime/*.cs`）在游戏的公开仓库里；**内容**（`Runtime/Resources/EnsoBattle/` 整个文件夹：图、声音、烘焙的图样、剧情脚本）是一个单独的私有仓库，作为 git submodule 挂在这个位置：

> 内容仓库：<https://github.com/OurTaiko/OurTaikoSeries-EnsoBattle>（私有，git submodule，地址写在根目录 `.gitmodules`）。普通的克隆和 `git submodule update --init --recursive` 不取它（`.gitmodules` 里它是 `update = none`），所以没有权限的人照常克隆不会出错；有权限时用 `git submodule update --init --checkout Packages/org.ourtaiko.series.ensobattle/Runtime/Resources/EnsoBattle` 取，之后更新也用这条命令

## 没有内容时

没有权限的贡献者、fork 和 CI 拿到的这个文件夹是空的。这是正常、受支持的状态：

- 系列只在内容装好、而且版本对得上时才注册（见下「内容的清单与版本」）。没有内容时启动日志里只有一行 Info：`[Battle] Battle series enso_battle is not installed: …`，不报错。
- 游戏里于是没有任何系列，也就没有对战模式：Entry 上没有「ストーリー」的牌子，其余的牌子按原来的顺序接上（ゲーム設定 仍在最后），`Story.Room`、`CourseSelect.RPG`、`Play.RPG`、`Result.RPG` 都进不去（`SceneSwitcher.Offers`）。其余的游戏照常构建、运行。
- 需要这些内容的测试报告为忽略（Ignored），原因是 `The 演奏バトル content is not installed (private submodule)`；只用测试自己的系列（`PocketSeries`、`LittleSeries`）的测试照常运行。见 `CONTRIBUTING.md`。

## 内容的清单与版本

内容文件夹的根上有一个清单 `content.json`：

```json
{"series": "enso_battle", "version": 1}
```

代码在 `EnsoBattleSeries.ContentVersion` 写明它对应的内容版本，启动时用 `BattleSeriesCatalog.RegisterWithContent` 注册：清单在、`series` 是 `enso_battle`、`version` 等于 `ContentVersion` 才注册，并记一行 Info `Battle series enso_battle registered, content version 1`。清单不在：当作没有内容（上一节）。清单在但版本或系列不对：这是代码和内容两个仓库走岔了，记一条 Error 说明代码要的版本和清单写的版本，系列不注册。读清单和核对的部分是引擎的（`BattleSeriesContent`），任何系列都可以这样做；资源跟着代码走的系列不需要清单，直接 `Register`。

代码和内容必须一起改的时候（例如代码开始读一个新的资源文件、或者改了某个 JSON 的格式）：

1. 内容仓库里做内容的改动，并把 `content.json` 的 `version` 加一（用导入脚本重新导入时改 `Documentation/import-yataidon-enso.py` 的 `CONTENT_VERSION`，它会写出清单）；
2. 游戏仓库里做代码的改动，把 `EnsoBattleSeries.ContentVersion` 改成同一个数，并让 submodule 指向内容仓库的那个提交；
3. 两边一起合并。只更新了其中一边时，系列不注册，日志里的 Error 会说出两边各是哪个版本。

只改内容、代码不需要跟着改的时候（换一张图、修一句台词）不用改版本。

在 Editor 里，内容在 Editor 开着时被检出或删掉（`git submodule update` 等）、或者首次导入时比注册晚到，`BattleSeriesContentImport`（`Assets/OurTaiko/Editor/BattleSceneAssets.cs`）会在导入后让目录重新核对（`BattleSeriesCatalog.CheckContent`），不用等下一次编译。

## 内容

| 路径 | 内容 |
|------|------|
| `Runtime/` | 程序集 `OurTaiko.Series.EnsoBattle`：`EnsoBattleSeries`（`Register` 在启动时注册系列；关卡、数值、剧情何时解锁与顺序）、`BattleBoss.cs`（对战里的 Boss，和它在登场剧情里的入场 `BattleBossEntrance`）、`BattleCutin.cs`（必杀技过场）、`Amitie.cs`（搭档）；`AssemblyInfo.cs` 让裁剪不把它整个去掉 |
| `Runtime/Resources/EnsoBattle/` | 系列的资源根目录（`ResourceRoot` 是 `"EnsoBattle/"`；私有的内容仓库，见上），引擎用 `Resources.Load("EnsoBattle/…")` 读：清单 `content.json`，选曲、关卡、HUD、结算的图，`sound`／`result_sound` 的音效（编码过的 `.bytes`），Boss 拦截图样 `intercept/*.json` |
| `Runtime/Resources/EnsoBattle/story/` | 54 个剧情：`scripts/<id>.json` 每个剧情一个脚本，脚本点到的图片 `art/<名字>.png` 和声音 `sound/<名字>.bytes`（编码过的音频），同名的只存一份、所有剧情共用。剧情随游戏发布（`StoryPack`、`StoryService`） |

## 系列要提供什么、从游戏得到什么

一个系列就是一个这样的包：一个程序集里一个 `BattleSeries` 的子类（启动时 `BattleSeriesCatalog.Register`），加上它 `ResourceRoot` 下的资源。

系列提供：

- **规则与数值**：关卡数、哪些是 Boss 关、羁绊、攻击力曲线、必杀技的门槛与解锁顺序、敌人、活动（`BattleSeries` 的各个成员）。
- **自己画的角色**：对战里的 Boss（`CreateBoss` → `IBattleBoss`）、Boss 在登场剧情里怎么入场（`CreateBossEntrance` → `IBattleBossEntrance`，不给就不画 Boss）、必杀技的过场（`CreateCutin` → `IBattleCutin`）、搭档（`Partner` → `IBattlePartner`）。它们画在游戏给的 `BattlePainter` 上，可以用 `BattleMath` 的计时工具。
- **剧情**：哪些剧情何时解锁、排在哪里（`StoryUnlocked`、`StoryOrder`），以及资源里的脚本、图片、声音（`story/scripts`、`story/art`、`story/sound`）。脚本里写这个剧情自己的东西：上游的场景表 `scene`，图片位置 `layout`、文字 `words`、按帧的音效 `cues`，以及各种剧情各自的数据（对话的左右角色与气泡 `cast`、路线 `route`、阶段名横幅 `banner`、片尾闪光 `endingSparkles`；介绍和致谢卡的星星 `twinkles`；Boss 登场的影子 `shadow`、火焰 `flames`、`finalTitle`、王座震动 `quake`）。脚本 `pages` 那一页列出要预先读进来的全部图片和声音。
- **资源**：引擎按固定的文件夹名读（`hud`、`stage`、`arc`、`lane`、`sound`、`intercept`、`select`、`wheel`、`guide`、`support`、`result`、`result_sound`、`story`）和 `Additive` 材质。

系列从游戏得到：

- 对战、选曲、结算、存档与站点同步、剧情列表与剧情画面，全部按上面那些答案运转，引擎不点任何系列的名字。
- **五种剧情的播放器**：对话 `chat`、介绍 `intro`、新阶段 `stage`、Boss 登场 `boss`、奖励 `reward`（`Assets/OurTaiko/Runtime/Story/`）。系列不写代码就能播这五种，只要脚本的 `kind` 是其中之一、带 `scene`。播放器画的是这种剧情的外观，用到的这些图名由系列按需提供，缺哪张就不画哪张：提示条 `hint_face`、`hint_rim`；对话的 `talk_band`、`talk_floor`、路线的 `route_streak`、`route_seal`、`route_seal_aura`、`route_pillar`、`route_ring`、`route_sparkle`、`route_cursor`，片尾的 `ending_art`、`ending_panel`、`ending_sparkle`；介绍的 `prologue_world`、`prologue_frame`、`twinkle`、`page_arrow`、`rules_sparkle_purple`／`_teal`／`_blue`；新阶段的 `stage_lines_white`、`stage_lines_green`；Boss 登场的 `boss_vignette`、`boss_lines`、`boss_title_band`、`boss_title_line`；奖励的 `reward_tint`、`reward_band`、`reward_beam`、`reward_glow`、`reward_streak`、`reward_shadow`、`reward_panel`、`reward_sparkle`、`bond_max_panel`。背景用系列 `stage` 文件夹里的图（对话按 `"stage_" + Backdrop(关卡)`），Boss 的骨架用 `hud` 里的图。
- 想要别的样子或别的种类时，系列在 `StoryPlayers` 里按 kind 给自己的播放器（继承 `StoryReveal`）：和游戏同名的 kind 用系列自己的，新的 kind 就是新增；都没有、或脚本没有 `scene` 时按脚本的 `pages` 播（`StoryPresentationPlayer`）。不带 `visual` 的普通对话脚本（只有 `lines`）由 `ChatPlayer` 逐字播。

本系列不登记任何剧情播放器，全部用游戏的。

## 依赖

这个包**只能在 OurTaikoPlay 里用**：程序集按名字引用游戏的引擎程序集 `OurTaiko.Runtime` 和 `OurTaiko.Core`，它们在游戏的 `Assets/` 里，不是包，所以 `package.json` 里写不出这层依赖。`package.json` 只列包得到的依赖（`com.unity.ugui` 带 TextMeshPro，`com.unity.nuget.newtonsoft-json`）。

游戏这边与包的路径有关的设置：

- `Assets/OurTaiko/Editor/BattleSceneAssets.cs` 的 `BattleTextureImport`：`Runtime/Resources/EnsoBattle/` 下贴图的导入选项（不压缩、无 mip map）；剧情图片除外，它们由同一文件里的 `StoryPictureImport` 导入成 Sprite，那条规则认的是任何 `Resources/…/story/art/`，不写这个包的路径。这些规则只在导入贴图时起作用，文件夹是空的时候什么也不做，Editor 也不会往这个文件夹里写任何东西。
- 内容仓库不用 Git LFS，图片和声音都是普通的 git 对象；游戏仓库根目录的 `.gitattributes` 管不到 submodule 里面。

## 来源与许可

- 规则、对战与剧情的演出改编自 [YataiDON](https://github.com/Yonokid/YataiDON) 的 Enso Battle（Yono（Yonokid）及贡献者，修订 `e93a3bb7`），GPL-3.0，用 C# 和 JSON 重写。
- 选曲、关卡、HUD、结算和剧情的图、台词与音效从 PyTaikoGreen 皮肤（<https://ese.tjadataba.se/Yonokid/PyTaikoGreen>，修订 `e9a68f86`）导入，原作的图、台词和音频保留各自权利人的署名。

完整的署名和许可见 OurTaikoPlay 仓库根目录的 `NOTICE` 与 `LICENSE`（GNU GPL v3）。

## 重新导入素材

在 OurTaikoPlay 根目录运行（需要本机有 `lua`，用来把 Boss 拦截图样烘焙成 JSON）：

```sh
python3 Documentation/import-yataidon-enso.py <PyTaikoGreen 皮肤目录>
```

它写入本包的 `Runtime/Resources/EnsoBattle/`（剧情在其中的 `story/`，清单 `content.json` 写的是脚本里的 `CONTENT_VERSION`），结果提交到内容仓库。上游播放器里属于本系列的东西（对话的角色表与气泡、路线、星星、Boss 的专用演出、各剧情按帧的音效）由它写进剧情脚本，游戏的播放器不再写死。几个剧情用到同名的图片或声音时只写一份；同一个名字在两个剧情里内容不同就报错停下。新文件的 `.meta` 由 Unity 导入时生成。详见 `Documentation/RpgPortCoverage.md`「系列的入口与剧情」。
