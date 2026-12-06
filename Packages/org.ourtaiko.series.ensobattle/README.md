# 演奏バトル（Enso Battle）系列包

`org.ourtaiko.series.ensobattle` 是 OurTaikoPlay 对战模式的第一个系列（id `enso_battle`）：规则与关卡、对战和结算用的图和音效、剧情。游戏启动时它把自己注册进 `BattleSeriesCatalog`，引擎里没有任何地方点它的名字。

## 内容

| 路径 | 内容 |
|------|------|
| `Runtime/` | 程序集 `OurTaiko.Series.EnsoBattle`（`EnsoBattleSeries.Register` 在启动时注册系列；`AssemblyInfo.cs` 让裁剪不把它整个去掉） |
| `Runtime/Resources/EnsoBattle/` | 系列的资源根目录（`ResourceRoot` 是 `"EnsoBattle/"`），引擎用 `Resources.Load("EnsoBattle/…")` 读：选曲、关卡、HUD、结算的图，`sound`／`result_sound` 的音效（编码过的 `.bytes`），Boss 拦截图样 `intercept/*.json` |
| `Runtime/Resources/EnsoBattle/story/` | 54 个剧情：`scripts/<id>.json` 每个剧情一个脚本，脚本点到的图片 `art/<名字>.png` 和声音 `sound/<名字>.bytes`（编码过的音频），同名的只存一份、所有剧情共用。剧情随游戏发布（`StoryPack`、`StoryService`） |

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

它写入本包的 `Runtime/Resources/EnsoBattle/`（剧情在其中的 `story/`）。几个剧情用到同名的图片或声音时只写一份；同一个名字在两个剧情里内容不同就报错停下。新文件的 `.meta` 由 Unity 导入时生成。详见 `Documentation/RpgPortCoverage.md`「系列的入口与剧情」。
