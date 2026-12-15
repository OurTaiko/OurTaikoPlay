# 皮肤包（Skin Packs）

皮肤包是玩家放在 `Skins` 文件夹里的一个文件夹，里面的图片和声音按「键」替换游戏自带的。皮肤包没有的文件，仍然用游戏自带的。

## 给玩家和皮肤作者

`Skins` 文件夹和歌曲文件夹在同一处（`GamePaths.Root`）：Windows、Linux 在可执行文件旁边，macOS 在 `.app` 里，iOS 在「文件」App 的本游戏目录，Android 和 Editor 在 `persistentDataPath`。游戏第一次用到它时会建好文件夹并留下 `README.txt`。

```
Skins/
  我的皮肤/
    skin.json                      可选：{ "name": "…", "author": "…", "version": "…" }
    Graphics/game/lane/drum.png    替换游戏的 game/lane/drum
    Sounds/hit_sounds/0/don.ogg    替换游戏的 hit_sounds/0/don（也可以是 .wav、.mp3）
```

- **键**就是这个文件在游戏里的位置：图片是它在 `Assets/OurTaiko/DefaultSkin/Graphics/` 下的路径（不带扩展名），声音是它在 `Assets/OurTaiko/DefaultSkin/Sounds/` 下的路径。
- **图片尺寸必须和被替换的原图一致。** 画面是按这些尺寸排版的；尺寸不同的图片不会被使用，日志里会写明它的尺寸和应有的尺寸。一张图里切了多个精灵（例如 `game/notes/notes_atlas`）时，整张图按原来的切法使用。
- 在「设置 → 通用 → 皮肤包」里选择，**下次启动游戏时生效**。设置保存的是文件夹名（`settings.json` 的 `general.skin`）。
- 想知道全部的键和每张图的尺寸：在 Unity 里用菜单 **OurTaiko → Skin → Export The Game's Art As A Pack…**，它把游戏自带的图片和声音按皮肤包的目录结构导出，导出的文件夹本身就是一个可用的皮肤包，改其中的文件即可。

### 一个文件用在多个键上

游戏里有些位置各有各的键，但一套皮肤未必想为每个都画一张（例如段位结果的九个流派横幅 `dan_result/background/genre_banner/0`–`8`）。`skin.json` 可以写明「这个键用那个文件」：

```json
{
  "name": "我的皮肤",
  "pictures": {
    "dan_result/background/genre_banner/1": "dan_result/background/genre_banner/0",
    "result/gauge/rainbow_easy": "game/gauge/rainbow_easy"
  },
  "sounds": { "ka": "don" }
}
```

- 冒号左边是游戏的键，右边是皮肤包里那个文件自己的键（不带扩展名）。没写的键仍然用同名文件；写了的键不再找它自己名字的文件。
- 被用到的文件，尺寸仍然要和每个用它的位置的原图一致。
- 几个键用同一个文件时，这张图只解码一次；打包的皮肤包里也只存一份。
- 键只能是皮肤包文件夹里的相对路径；带 `..`、反斜杠或盘符的条目不会被使用，日志里会写明。


散文件的皮肤包不需要 Unity，但图片是运行时解码的 PNG：不压缩，占内存多，也不在图集里。发给玩家的成品可以在 Unity 里打包（`Editor/SkinPackBuild`），图片按导入设置压缩并保留图集：

```
Skins/
  Nijiiro/
    skin.json
    Graphics.macos.bundle          这个平台的全部图片（windows、macos、linux、android、ios 各一个）
    Sounds/…                       声音原样
```

- 菜单 **OurTaiko → Skin → Pack A Skin Folder For This Platform…**（选一个皮肤文件夹）或 **Pack The Game's Skin For This Platform…**（游戏自带的那份）；命令行是 `-buildTarget <平台> -executeMethod OurTaiko.Editor.SkinPackBuild.PackBatch -skinSource <皮肤文件夹> -skinOutput <输出文件夹>`，不写 `-skinSource` 就打包游戏自带的。各平台打到同一个输出文件夹即可合成一个多平台的包。
- 项目外的皮肤不需要 `.meta`：每张图按游戏里同一个键的图片导入（同样的切法、压缩和图集），所以**尺寸必须和游戏的那张相同**，不同的会被跳过并写警告；游戏里没有的键不会被打包。
- 一个包可以同时有 bundle 和散文件：**同一个键散文件优先**，所以改一张图不必重新打包。bundle 里没有的图片仍然用游戏自带的。
- bundle 只能被用同一个 Unity 版本构建的游戏打开；打不开时日志里会写明，游戏照常用自带的图片。
- bundle 里的精灵必须和游戏里同名、同尺寸，否则这一个精灵用游戏自带的并写日志。只有一个精灵的图只看尺寸，这样 `skin.json` 里映射到别的文件的键也能用。
- 打包时 `skin.json` 原样带进皮肤包，映射在游戏里生效；被映射掉的键不需要有自己的文件。

### 游戏自带的皮肤是一个子模块

游戏自带的图片和声音不在本仓库里，而是一个单独的仓库，挂在 `Assets/OurTaiko/DefaultSkin`（`Graphics/`、`Sounds/`、`skin.json`，连同 Unity 的 `.meta`）。场景、预制体、动画片段和图集按 `.meta` 里的 GUID 找到每张图，并从 `.meta` 读它的切法，所以**换一份自带皮肤时文件名和 `.meta` 必须保持不变**，只换文件内容。字体（`Assets/OurTaiko/Fonts`）、图集配置（`Assets/OurTaiko/Atlases`）和游戏自己的声音（`Assets/OurTaiko/Sounds`，例如开场喊出游戏名字的 `presented/ourtaiko.ogg`）留在本仓库；后者不属于任何皮肤，皮肤包不能替换它。

`Tools/blank-skin/make_blank_skin.py` 从一份皮肤生成「空白皮肤」：文件和 `.meta` 都一样，每张图是同尺寸的全透明图。把它放在 `Assets/OurTaiko/DefaultSkin` 构建，得到的就是一个不带任何美术的客户端，画面完全由玩家安装的皮肤包提供。

目前皮肤包不能改的：位置与排版、代码里写的颜色和程序画出来的面板（设置界面、毛玻璃面板）、字体、动画时间线，以及演奏背景（`Stage`）、角色和名牌——后三者各有自己的自定义方式。

## 给开发者：它是怎么接上的

游戏的场景、预制体和动画片段引用的都是游戏自带的精灵。皮肤包生效时，这些引用在画面醒来之前被换成皮肤包的精灵（`Runtime/Skin`）：

| 类 | 职责 |
|---|---|
| `SkinPack`、`SkinLibrary` | 一个皮肤包文件夹；玩家的 `Skins` 文件夹和当前使用的皮肤包（启动时读一次设置） |
| `SkinTable` | 一个场景（或 `Resources` 下的预制体、美术集）用到的游戏图片及其键、尺寸、采样设置。玩家版本里没有别的办法知道一个精灵来自哪个文件，所以由 Editor 写出 |
| `Skin` | `Resolve`：游戏的精灵或贴图 → 皮肤包里同键的那一个，切法相同（矩形、轴心、九宫格边、每单位像素）；没有就返回原样。负责解码、按持有者计数和释放 |
| `SkinReferences` | 找出场景里存放图片的地方并替换：`Image`、`RawImage`、`SpriteRenderer`、`SpriteMask`，以及本项目组件的序列化字段（精灵、贴图、它们的数组和列表、可序列化的嵌套类型、美术集） |
| `SkinBinder` | 每个用到游戏美术的场景里都有一个，执行顺序最先；在场景里其他组件 `Awake` 之前完成替换，并在场景存在期间持有它的图片 |

接入点：

- **场景**：`SkinBinder` 存在场景文件里（**OurTaiko → Skin → Add Binders To Scenes**；少了的话 `SkinPackTests.EverySceneThatDrawsTheGamesArtHasABinder` 会指出是哪个场景，构建也会失败）。场景文件里不存表：构建玩家版本时由 `Editor/SkinTableBuild` 写进去，Editor 里在它醒来时现算，所以表不会落后于场景。
- **按需加载的图片**：构建时，选曲分类背景和大气球各帧分别生成独立的 `Resources/DeferredSkin/<键>` 表。场景副本会清空对应的精灵数组元素和预览图，源场景保留引用。选曲首次访问分类时加载背景并缓存到离开选曲，演奏在准备含大气球的谱面时一次加载全部气球帧。两组图都由场景的 `SkinBinder` 管理皮肤替换，文件名须与数组下标对应，不能合进同一张图集。
- **`Resources` 下的预制体和美术集**：用 `Skin.Load<T>` 代替 `Resources.Load<T>`，预制体用 `Skin.Instantiate` 生成，美术集用 `Skin.Bound` 取得一份替换过的副本（不改资产本身）。场景里引用的预制体同样用 `Skin.Instantiate` 生成。
- **动画片段**：片段的精灵关键帧写的是游戏自带的精灵，`ClipSampler` 每次采样后通过 `Image.overrideSprite` 显示皮肤包的那一个。
- **声音**：所有声音都经 `AudioAssetCatalog.Read(clip)` 交给 BASS，它先看皮肤包里有没有同键的文件。

新增画面时要注意的只有两点：新场景要有 `SkinBinder`（测试会提醒）；从 `Resources` 取用到游戏美术的预制体或美术集时走 `Skin.Load`／`Skin.Instantiate`／`Skin.Bound`。组件在 `Awake` 之后自己算出来的东西（裁出来的格子、缓存）都来自已经替换过的字段，不需要另外处理。

### 已知限制

- 散文件的图片是运行时解码的未压缩贴图（RGBA32），而游戏自带的是压缩过的。整套替换时占用的内存明显更多，手机上尤其要注意；图片按场景持有，离开场景并进入下一个场景后释放。被替换的精灵也不再属于原来的精灵图集，对应画面的合批会变差。打包的皮肤包没有这两个问题。
- 换皮肤包要重启游戏：已经建好的画面（包括常驻的场景切换器和设置界面）保留着建它们时的图片。
- 皮肤包里损坏的声音文件会在播放它的地方报错，和游戏自带声音损坏时一样；图片损坏或尺寸不对则只是不被使用。
