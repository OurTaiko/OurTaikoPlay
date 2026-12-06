# 演奏バトル（Enso Battle）系列包

`org.ourtaiko.series.ensobattle` 是 OurTaikoPlay 对战模式的第一个系列（id `enso_battle`）：规则与关卡、对战和结算用的图和音效、剧情。游戏启动时它把自己注册进 `BattleSeriesCatalog`，引擎里没有任何地方点它的名字。

## 内容

| 路径 | 内容 |
|------|------|
| `Runtime/` | 程序集 `OurTaiko.Series.EnsoBattle`（`EnsoBattleSeries.Register` 在启动时注册系列；`AssemblyInfo.cs` 让裁剪不把它整个去掉） |
| `Runtime/Resources/EnsoBattle/` | 系列的资源根目录（`ResourceRoot` 是 `"EnsoBattle/"`），引擎用 `Resources.Load("EnsoBattle/…")` 读：选曲、关卡、HUD、结算的图，`sound`／`result_sound` 的音效（编码过的 `.bytes`），Boss 拦截图样 `intercept/*.json` |
| `Stories/` | 剧情源目录：`series.json`（`{"series": "enso_battle"}`）和每个剧情一个文件夹（`story.json`、PNG、`.bytes` 音频）。剧情不进游戏本体，打成 AssetBundle 由站点分发 |

## 依赖

这个包**只能在 OurTaikoPlay 里用**：程序集按名字引用游戏的引擎程序集 `OurTaiko.Runtime` 和 `OurTaiko.Core`，它们在游戏的 `Assets/` 里，不是包，所以 `package.json` 里写不出这层依赖。`package.json` 只列包得到的依赖（`com.unity.ugui` 带 TextMeshPro，`com.unity.nuget.newtonsoft-json`）。

游戏这边与包的路径有关的设置：

- `Assets/OurTaiko/Editor/BattleSceneAssets.cs` 的 `BattleTextureImport`：`Runtime/Resources/EnsoBattle/` 下贴图的导入选项（不压缩、无 mip map）。
- `Assets/OurTaiko/Editor/StoryBundles.cs`：找出项目里（`Assets` 和 `Packages`）所有 `…/Stories/series.json` 来打包，`StoryPictureImport` 设置剧情图片的导入选项；不写这个包的路径。
- 根目录 `.gitattributes`：`Stories/**/*.bytes` 和 `Runtime/Resources/EnsoBattle/sound/*.bytes` 走 Git LFS（PNG 按全局的 `*.png` 规则）。

## 来源与许可

- 规则、对战与剧情的演出改编自 [YataiDON](https://github.com/Yonokid/YataiDON) 的 Enso Battle（Yono（Yonokid）及贡献者，修订 `e93a3bb7`），GPL-3.0，用 C# 和 JSON 重写。
- 选曲、关卡、HUD、结算和剧情的图、台词与音效从 PyTaikoGreen 皮肤（<https://ese.tjadataba.se/Yonokid/PyTaikoGreen>，修订 `e9a68f86`）导入，原作的图、台词和音频保留各自权利人的署名。

完整的署名和许可见 OurTaikoPlay 仓库根目录的 `NOTICE` 与 `LICENSE`（GNU GPL v3）。

## 重新导入素材

在 OurTaikoPlay 根目录运行（需要本机有 `lua`，用来把 Boss 拦截图样烘焙成 JSON）：

```sh
python3 Documentation/import-yataidon-enso.py <PyTaikoGreen 皮肤目录>
```

它写入本包的 `Stories/` 和 `Runtime/Resources/EnsoBattle/`。新文件的 `.meta` 由 Unity 导入时生成。

## 打剧情包

改了 `Stories/` 之后要重新打包，游戏才看得到：Unity 菜单 OurTaiko › Stories › Build Bundles (Active Platform)，或

```sh
Unity -batchmode -quit -projectPath . -buildTarget <target> \
  -executeMethod OurTaiko.Editor.StoryBundles.BuildFromCommandLine [-storyPacks <dir>]
```

输出 `Build/StoryBundles/enso_battle/<平台>/story_<id>` 和 `Build/StoryPacks/enso_battle/`（`catalog.json`、`<id>/<平台>.bundle`），后者就是站点 `internal/story/packs` 的布局。详见 `Documentation/RpgPortCoverage.md`「系列的入口与剧情包」。
