# 演奏バトル（Enso Battle）系列包

`org.ourtaiko.series.ensobattle` 是 OurTaikoPlay 对战模式的第一个系列（id `enso_battle`）：规则与关卡、对战和结算用的图和音效、剧情。游戏启动时它把自己注册进 `BattleSeriesCatalog`，引擎里没有任何地方点它的名字。

## 内容

| 路径 | 内容 |
|------|------|
| `Runtime/` | 程序集 `OurTaiko.Series.EnsoBattle`：`EnsoBattleSeries`（`Register` 在启动时注册系列；关卡、数值、剧情何时解锁与顺序）、`BattleBoss.cs`（对战里的 Boss，和它在登场剧情里的入场 `BattleBossEntrance`）、`BattleCutin.cs`（必杀技过场）、`Amitie.cs`（搭档）；`AssemblyInfo.cs` 让裁剪不把它整个去掉 |
| `Runtime/Resources/EnsoBattle/` | 系列的资源根目录（`ResourceRoot` 是 `"EnsoBattle/"`），引擎用 `Resources.Load("EnsoBattle/…")` 读：选曲、关卡、HUD、结算的图，`sound`／`result_sound` 的音效（编码过的 `.bytes`），Boss 拦截图样 `intercept/*.json` |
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

- `Assets/OurTaiko/Editor/BattleSceneAssets.cs` 的 `BattleTextureImport`：`Runtime/Resources/EnsoBattle/` 下贴图的导入选项（不压缩、无 mip map）；剧情图片除外，它们由同一文件里的 `StoryPictureImport` 导入成 Sprite，那条规则认的是任何 `Resources/…/story/art/`，不写这个包的路径。
- 根目录 `.gitattributes`：`Runtime/Resources/EnsoBattle/sound/*.bytes` 和 `Runtime/Resources/EnsoBattle/story/sound/*.bytes` 走 Git LFS（PNG 按全局的 `*.png` 规则）。

## 来源与许可

- 规则、对战与剧情的演出改编自 [YataiDON](https://github.com/Yonokid/YataiDON) 的 Enso Battle（Yono（Yonokid）及贡献者，修订 `e93a3bb7`），GPL-3.0，用 C# 和 JSON 重写。
- 选曲、关卡、HUD、结算和剧情的图、台词与音效从 PyTaikoGreen 皮肤（<https://ese.tjadataba.se/Yonokid/PyTaikoGreen>，修订 `e9a68f86`）导入，原作的图、台词和音频保留各自权利人的署名。

完整的署名和许可见 OurTaikoPlay 仓库根目录的 `NOTICE` 与 `LICENSE`（GNU GPL v3）。

## 重新导入素材

在 OurTaikoPlay 根目录运行（需要本机有 `lua`，用来把 Boss 拦截图样烘焙成 JSON）：

```sh
python3 Documentation/import-yataidon-enso.py <PyTaikoGreen 皮肤目录>
```

它写入本包的 `Runtime/Resources/EnsoBattle/`（剧情在其中的 `story/`）。上游播放器里属于本系列的东西（对话的角色表与气泡、路线、星星、Boss 的专用演出、各剧情按帧的音效）由它写进剧情脚本，游戏的播放器不再写死。几个剧情用到同名的图片或声音时只写一份；同一个名字在两个剧情里内容不同就报错停下。新文件的 `.meta` 由 Unity 导入时生成。详见 `Documentation/RpgPortCoverage.md`「系列的入口与剧情」。
