# YataiDON RPG 移植覆盖核对

首次核对：2026-11-15；此后各节标有对齐日期。对照本机 YataiDON 的 PyTaikoGreen 与 C++ 逻辑；运行端使用 C#、Unity Shader 和导出的 JSON/图片，不执行 Lua。

**对照的是绿版皮肤 PyTaikoGreen，不是 Nijiiro。** 演奏バトル在上游只存在于 PyTaikoGreen：上游的 Nijiiro 皮肤在 `Graphics/skin_config.json` 里写着 `disable_enso_battle: true`，也没有对战和剧情的脚本（上游提交 `9fd762a4`「gate enso battle」）。所以这个模式是把绿版的一整套（选曲、演奏叠加、结算、剧情）嵌进我们 Nijiiro 风格的游戏里，「上游 Nijiiro 怎么做」在这里没有答案。

## 有意保留的结构差异

以下不是待办，是定下来的做法（2026-12-05 与仓库所有者确认）：

- **剧情入口**：上游的剧情是对战选曲界面里的覆盖层，只播放待看的剧情。我们从 Entry 的剧情牌进独立场景 `Story.Room`，再进对战选曲 `CourseSelect.RPG`。保留的理由：`Story.Room` 还承担剧情列表（可回看）、进入对战的入口和开头的来源声明（来自 Yonokid/YataiDON、遵循 GPL），覆盖层放不下这些；剧情的内容和演出两种结构下相同。
- **曲库**：沿用 OurTaiko 的本地／服务器／分类结构，不做上游的「收藏」「推荐」「最近游玩」合集。
- **演奏选项的 Auto 行**：上游拿掉这一行，我们保留并置灰。
- **成长进度由游戏结算，服务器只存档**（2026-12-06，仓库所有者让我定）：上游由服务器结算（游戏上报打了多少，经验、Boss 血量、奖励都由服务器算）。我们的对战是单人内容、没有排行榜，游客和离线也要能玩，所以结算留在游戏里；登录玩家的进度另存一份在 OurTaikoNet（`BattleSaves`，`GET`／`PUT /api/v2/game/battle/{series}`），换设备时接着玩。它不防作弊。

各关的羁绊等级和对话出现的等级（2026-12-06 对齐）：上游把它们放在服务器上，游戏里没有；最初移植时写的数（Boss 关 13、28、40、52、64，对话每两级一段）没有依据。现在按街机原版：Boss 关在 14、26、38、50、62 级开，其后的原野关至少从 14、29、41、53 级开始（`EnsoBattleSeries.StageBonds`）；对话的等级是一张表（`ChatBonds`），第 1、3 关按 [太鼓の達人 譜面とか Wiki 的记录](https://wikiwiki.jp/taiko-fumen/作品/新AC/演奏バトル)（3、7、9、11、13 与 16、18、20、22、24），第 5、7、9 关按上游对话脚本里「下次在羁绊 N 级」的数；每关第一段没有明文，随该关开放。`EnsoBattleTests.StagesAndTalksOpenAtTheArcadeGamesBonds` 核对这张表与脚本里的数一致。まほう石的花费同日也按该 wiki 对齐：第二个技能 70 颗、第三个 100 颗、之后每个 140 颗（`EnsoBattleSeries.MoveStones`），解锁后手里的石头清零，一首歌至多解锁一个。白宝箱（ふしぎ玉）同日也按该 wiki 改为进到第 2 关才出（`BattleEvent.FromStage`）：第 1 关不掉白宝箱，演奏画面不显示ふしぎ玉的计数，选曲和结算也不显示ふしぎ玉一栏。与该 wiki 仍有出入、仓库所有者 2026-12-06 决定保留的两处（「剩下两处就留着吧」）：ふしぎ玉领奖后 wiki 是清零，我们扣掉所需的数、余数留给下一档；满级致谢 wiki 是羁绊到 65 级就出现，我们还要求打倒过 EX 关的マオウ（`bond_max`）。

以下是自己定的数值（上游的在它的服务器上，没有公开），还没有与仓库所有者确认：每个宝箱 20 颗まほう石（`EnsoBattleSeries.ChestStones`；原版每个宝箱开出多少没有记录，按 20 颗算解锁全部技能约需 51 个宝箱）；每个白宝箱 10 个ふしぎ玉（`BattleProgress.ChestOrbs`）；マオウ活动一直开着，直到两档奖励都发完。活动每档 100 个ふしぎ玉是上游的数（它的活动说明剧情里写着）。

## 选曲视觉

`RpgSongWheel` 使用原版贴图及 1280×720 坐标系：分类三段式板、顶签、分类插画、数量底板、阴影、九宫格黄板、难度条/塔、星星、皇冠、分歧标记、里谱牌、操作提示。新增分类 HSV 换色及按类别区分的文字描边；转换需处理 Unity 线性色彩空间。文字继续共用 Nijiiro UI SDF 字体图集，描边使用复用材质。

分类标题顶对齐竖排，展开标题位于顶签，数量位于板内左上。歌曲名称/副标题按原版在黄板右侧竖排。加入焦点停顿与展开、难度黄板扩张、子难度面板滑入/回弹/淡出；恢复底部名牌与 Don 角色层，并修正技能面板与子难度面板的先后关系。

这些变化不等同于整个选曲系统已经逐帧一致。仍应明确保留以下差异：

- 曲库继续采用 OurTaiko 的本地/服务器/分类结构，没有凭空创建原版 Favorites、Recommended、Recently Played 等集合。当前目录模型未提供原版 BOXCOLOR 多色渐变、定制图标/解释文案等元数据。
- 演奏选项仍使用现有 Nijiiro 选项面板。原版 RPG 会去掉 Auto 行；这里按用户的决定（2026-12-05）保留这一行但置灰、显示为关，对战也不带自动演奏（玩家自己的设置不动，回到普通模式照旧）。
- Don 是玩家自己的 3D 小咚（2026-12-06）：和上游一样用选曲画面本来的那只，站在同伴旁边靠转盘的一侧（720p 下离她 130 像素，同伴压住它的一点边，像小咚身边的 puchichara；地面线 y 610），距离是照用户给的原作画面量的。PyTaikoGreen `skin_config.json` 写的 x（1P 110、2P 1160）会让它整个躲在同伴身后（2026-12-06 用户指出挡住了），所以没用那个数；YataiDON 实机是什么样没有运行核对。同伴和她的卡片画在它前面；选项板升降时它跟着做动作。原先另画的一张剧情立绘已拿掉。展开过渡已补齐主要阶段，但尚未通过逐帧图像差分验收全部转场。
- 无计时器；搜索、在线目录及其异常状态继续沿用 OurTaiko 的功能。

## 技能

2026-12-05 对齐（`BattleMoves.cs`、`BattleCutin.cs`、`BattleRound`、`BattleProgress`、`RpgSkillPicker`）。

| 项目 | 原版 | 当前实现 | 结论 |
| --- | --- | --- | --- |
| 普通技能 | 10 种，ID 0–9 | 10 种各自的切入色带、立绘、演出和音效，照 `enso_skills.lua` 与 `draw_cutin`／`draw_slash` 移植 | 已对齐；没有和原版逐帧对照，只核对了自己的截图 |
| 三个技能槽 | 按非空槽轮流释放 | `BattleMoves.SlotMove`，全空则不蓄力 | 已对齐 |
| 随机 | 从已解锁技能中随机选择 | 同上 | 已对齐 |
| 解锁 | 服务器按まほう石扣费解锁 9 项，Hacchake 由活动的 orb 解锁 | 本地：花费按街机原版（70、100、之后每个 140 颗，解锁后清零）；每个宝箱 20 颗是我们自己定的；Hacchake 是マオウ活动的第一档奖励（见「マオウ活动」） | 规则与花费对齐，宝箱内容自定 |
| 伤害 | `attack × 20`，切入 1300 ms 后结算 | 已采用统一伤害和延迟 | 已对齐 |
| 技能击杀数加算（`kill_skill_digits`） | 有 | `BattleCounters.DrawSkillAdd` | 已对齐 |

## Boss 拦截演出

2026-12-05 对齐（`BattleIntercept.cs`）。六个 Boss（阶段 2、4、6、8、10、11）在自己的战斗里往轨道上扔东西，普通时段一套、GOGO 时段一套，按循环的时间表出现，换时段或曲终时淡出；魔王另有一张全程漂在轨道后的脸。

原版的图样是皮肤里的 Lua 代码（`enso_intercepts.lua`）。这里不在游戏里跑 Lua，而是导入时用 `Documentation/bake-enso-intercepts.lua` 把每个图样逐帧（60 帧每秒）画进记录器，写成 `Packages/org.ourtaiko.series.ensobattle/Runtime/Resources/EnsoBattle/intercept/intercept_<阶段>.json`（格式写在脚本开头，需要本机有 `lua`）；游戏只照 `draw_intercept` 的调度播放。所以画面与原版 60 帧时逐帧相同，原版改了脚本重新导入即可。Boss 出场语音（`vo_*_begin`）一并加上。

## Boss 本体与曲终

2026-12-05 对齐（`BattleBoss.cs`、`BattleEnding.cs`，共用的换算在 `BattleDraw.cs`）。

| 项目 | 原版 | 当前实现 |
| --- | --- | --- |
| 六个 Boss 的出场、待机、受击 | `enso_stages.lua` 各自的 `draw` | 逐个移植（树妖的小鸡与发光、巴西利斯克的鼻息、斯库拉的泡泡与受击表情、凤凰的悬浮、龙王的头翼爪骨架与吐息、魔王的拇指／转头／手指循环与哭泣姿态） |
| 被技能击退 | `boss_knock`：飞出画面、落回、落地压扁，配音效和 Boss 的受击语音 | 已对齐；击退期间不画打击火花 |
| 被打倒 | `draw_boss_dead`：曲终后抖动、爆散、发光 | 已对齐 |
| 终结演出 | `draw_finish`：封印、两道斩击、封印碎裂、胜利横幅 | 已对齐 |
| 曲终横幅 | `draw_end_banner`：横带、「バトル終了！」，没打倒的 Boss 发笑 | 已对齐，非 Boss 战也用它 |
| フルコンボ | `draw_fc_text`，代替两种横幅上的字 | 已对齐 |
| Boss 血条 | `draw_boss_gauge`：剩余量靠右、此前已损失的部分、低于三分之一和十分之一时的警示、受击时跳动 | 已对齐（原先画的是靠左的一段） |
| 曲终到结算 | 8533 ms | 同（原先 2.1 秒，演出放不完） |

没验证：打倒 Boss 但没有全连时的胜利横幅字样（自动演奏必然全连，流程测试只走到了フルコンボ那一支）。

## 计数、杂兵与宝箱

2026-12-05 对齐（`BattleCounters.cs`、`BattleEnemies.cs`）。

| 项目 | 原版 | 当前实现 |
| --- | --- | --- |
| 击杀数 | 每 250 ms 跳一次、变了的数字弹一下，旁边出「+N」 | 已对齐（原先直接显示总数） |
| 技能击杀 | 不立刻计数：每个被击倒的敌人飞出三颗火花，到了才计入，另有一种「+N」和一团光 | 已对齐 |
| 战力数字 | 变了的数字弹一下；首次超过自己最高战力时出「自己ベスト更新！」横幅 | 已对齐；最高战力取本地存档 |
| 必杀技槽 | 充能条是整条压扁，蓄满后闪光加流光帧 | 已对齐（原先是裁切） |
| 宝箱 | 技能落地时从光柱里掉下、带光晕和光环；左侧图标常驻，计数弹动 | 已对齐；掉落是 25% 的随机，流程测试没有强制走到，只核对了图标与计数 0 |
| 杂兵 | 找空位出场、落地压一下、待机起伏、受击歪头抖动、曲终跑开；连续出场各隔 120 ms | 已对齐（原先是固定的两排位置和简化的动作）；开场那一排直接站好 |
| 贴图自带偏移 | 皮肤的 `texture.json` 里的 x、y 叠加在绘制位置上 | `Layer.Sprite` 已叠加 |

白宝箱（2026-12-06）：活动开着时，技能先按 10% 掉白宝箱，没掉再按 25% 掉普通宝箱，各自最多 3 个（`BattleRound`，与 `battle.cpp` 相同）；左侧计数在宝箱徽章下面多一个白宝箱的徽章。场上掉落的画面没有截图验证（掉落是随机的，流程测试走不到）。

## マオウ活动（ふしぎ玉）

2026-12-06 做成本地的（`BattleProgress`）。上游由服务器开关活动、记录和发奖；这里没有服务器，进度和其他成长一样存在本机。

| 项目 | 原版 | 当前实现 |
| --- | --- | --- |
| ふしぎ玉 | 白宝箱里开出，数量由服务器定 | 每个白宝箱 10 个（自己定的） |
| 第一档（100 个） | 必杀技 ハッチャケファイヤー | 相同；技能选择里多出这一项 |
| 第二档（再 100 个） | 歌曲「マオウのショウタイム」，并开放 EX 关（对决!マオウ） | 开放 EX 关；不发歌曲（曲库是我们自己的），奖励窗口写关卡名 |
| EX 关的开放 | 第二档奖励 | 相同：打倒第 10 关的龙王之后留在第 10 关重打（满血），第二档到手才进第 11 关。此前是打倒龙王就直接进第 11 关 |
| 活动期间 | 服务器定 | 一直开着，两档发完后白宝箱不再掉 |
| 选曲画面 | 石头的代币上移，下面多一行ふしぎ玉「持有／所需」，发完后是完成图 | 已对齐；石头那一行也补上了「／所需」和完成图（原先只有持有数） |
| 结算画面 | 石头栏换成ふしぎ玉栏，白宝箱逐个打开，够数时弹奖励窗口 | 已对齐 |
| 活动说明剧情 `event` | 服务器定什么时候播 | 进到第 2 关、活动开始以后自动播一次（宝箱和石头在羁绊 3 级讲解过了） |
| 结局剧情 `epilogue` | 服务器定 | 打倒第 10 关的龙王之后（原先是进入第 11 关时） |

一首歌最多发一档奖励，多出来的ふしぎ玉留到下一首。

## 结算画面

2026-12-05 照 `battle_result.lua` 重写（`RpgResultScene.cs`）。

| 项目 | 原版 | 当前实现 |
| --- | --- | --- |
| 羁绊条 | 逐级填满，每升一级有闪光、发光条、「レベルアップ」和火花 | 已对齐（原先只有填充和一行字） |
| 战力、击杀数／Boss 伤害 | 依次计数，各有音效；超过最高战力时冒出「+N」气泡 | 已对齐 |
| Boss | 血条从此前剩余降到现在，之后是「ボスをたおした！」或「もう一度」的横幅 | 已对齐 |
| 宝箱与石头 | 宝箱逐个打开、跳出石头，下面是持有数／下一个技能所需数 | 已对齐；本地每箱固定 1 颗，所以只用小宝箱那一套图 |
| 新技能 | 石头够了弹出窗口：光柱、「新しいごほうびをゲット！」、技能名、去哪里设置的提示；全部解锁时盖「コンプリート」章 | 已对齐 |
| 结果音乐与台词 | 打倒 Boss、进入新阶段、刷新最高战力时各有一段音乐和咚酱的一句话 | 已对齐 |
| 跳过 | 第一次按键跳到计数结束（之后的音效不补放），第二次离开；10 秒不按自动离开 | 已对齐 |
| 自动演奏 | 不计入进度，结算只显示战力和战果，没有羁绊动画和奖励栏 | 已对齐 |

打倒 Boss 的奖励（2026-12-06）：上游由它的服务器在结算回答里给出歌曲／服装／称号。这里由站点的发放规则给：OurTaikoNet 的规则新增一种 `battle_boss`（系列 id 加关卡号），管理员在网站上给某个称号或小咚部件建这样的规则；玩家的存档带着「打倒过这一关的 Boss」到站点时判定并发放。没有歌曲奖励（曲库没有「拥有某首歌」的概念）。

- 游戏在曲终（`BattleMode.Finished`）发现是首次打倒就问一次（`Online.BossPrizes.Ask`）：立刻同步存档，并把这条规则给的奖励从未读奖励里留给结算板（`RewardInbox.Hold`，按奖励里的 `earned`：`kind`、`series`、`stage` 认）。站点的回答里从不说发了什么，奖励一律走未读奖励通道（`X-Pending-Rewards`）。
- 结算板的奖励窗口是最后一段，到它的时刻才决定（`RpgResultScene.DecidePrize`）：奖励已到就开窗、标为已读；没到就不开窗并放手，奖励之后像别的奖励一样由 `RewardOverlay` 展示。为此 `Story.Room` 的剧情列表也能出奖励浮层（播放剧情、选系列时不出）。
- 存档没传到（离线、超时）：本机进度里那一关已打倒，下次同步时站点照样判定发放。游客没有站点存档，也不会并入之后登录的账号，所以游客打倒的 Boss 没有奖励。
- 不防作弊：站点只存档，改存档就能拿到这些奖励。
- 一个 Boss 有多条规则时窗口只显示先到的一个，其余走浮层。

名牌（2026-12-06）：玩家的名牌摆在面板左上角（上游 `nameplate_pos` 的 `285,157`），随面板淡入。

奖励窗口比面板右半边大、右缘伸出面板，两侧的光柱也画在窗口之外：保持和上游一致（2026-12-06 仓库所有者定；把上游的 `battle_result.lua` 带一个称号奖励离线跑了一遍，位置相同）。

Boss 伤害框右上角的黑色区域保持和上游一致（2026-12-06 仓库所有者定）：把上游的 `battle_result.lua` 原样离线跑了一遍、用它的贴图合成画面，那里同样是黑的。

结算用的音效放在 `Packages/org.ourtaiko.series.ensobattle/Runtime/Resources/EnsoBattle/result_sound`，和对战的 `sound` 分开：两边有同名但内容不同的文件（`vo_boss_win`）。

## 剧情的演出

2026-12-06 起，五种剧情各有自己的播放器，照上游的同名脚本逐帧移植；公共部分（`put`、文字、徽章、提示条、图层与裁剪、音效、星星闪烁）在 `StoryReveal.cs`。五个播放器是游戏的（引擎程序集 `OurTaiko.Runtime`，`Assets/OurTaiko/Runtime/Story/`），每个系列都用：哪个系列都不用自己写就能播这五种剧情，本系列也不再登记任何播放器。系列仍可以用 `BattleSeries.StoryPlayers` 给某种剧情配自己的播放器：同一种 kind 系列自己的优先、替换游戏的；别的 kind 就是新增的种类（`StoryReveal.For`）。

| 种类 | 上游 | 播放器（都在 `Runtime/Story/`） | 内容 | 原先写死在播放器里、本系列特有的东西去了哪里 |
| --- | --- | --- | --- | --- |
| 对话 `chat` | `chat.lua` | `StoryChat.cs` | 阶段牌、路线与五个小标题、标记走到这一段、对话窗、左右立绘及其动作、气泡、片尾卡、「下次在羁绊 N 级」 | 脚本：左右两边的姿势（阿米蒂与客串角色、咚的动作）和气泡表 `cast`，台词按边写 `right`／`left`（原来叫 `amitie`／`don`），第一句写明姿势、没写气泡的写明 `don`；路线的图（最后一关有自己的路、没有岛顶和结界字）和各节点的 x `route`，路线的三声音效进 `cues`；阶段名横幅还是胶囊 `banner`；片尾画上闪光的位置 `endingSparkles`。系列：背景按对战的 `"stage_" + Backdrop(stage)`。没有 `route` 的对话不画路线、直接开始 |
| 介绍 `intro` | `intro.lua` | `StoryIntro.cs` | 开场（讲述加图片，或世界闪烁）、可前后翻的规则页、每页各自的小动画、页码点 | 脚本：世界图上星星的位置 `twinkles`，魔法石页宝箱的四张图（条目的 `pop` 写明图名，原来是 `true`），讲解语音进 `cues` |
| 新阶段 `stage` | `stage.lua` | `StoryStageReveal.cs` | 速度线与标语、背景交替、敌人跳入、阶段牌与名称 | 脚本：环境音、阿米蒂的语音、敌人落地声进 `cues`；其余原本就在 `scene` 里 |
| Boss 登场 `boss` | `boss.lua` | `StoryBossReveal.cs` | 标语、背景变暗、Boss 入场、名称与徽记、龙王与魔王的专用版式 | 系列接口：Boss 怎么入场（砸下、落下、龙王从影子里现身、魔王跳出）归 Boss，`BattleSeries.CreateBossEntrance` 给出 `IBattleBossEntrance`（本系列是 `BattleBoss.cs` 里的 `BattleBossEntrance`，用对战的 `BattleBoss` 骨架），没有的系列不画 Boss。脚本：各入场的音效和语音 `cues`，龙王的影子 `shadow`、火焰 `flames`、「最终决战」`finalTitle`（徽章的「ステージN」按关卡号），魔王王座的震动 `quake` |
| 奖励 `reward` | `reward.lua` | `StoryReward.cs` | 光带与光束、奖励面板与三个跳动的词；羁绊满级的致谢卡 | 脚本：致谢卡上星星的位置 `twinkles`，光束、闪光、语音进 `cues` |

留在播放器里的是每个系列都一样的东西：动画的帧与曲线、文字与版式、提示条，以及组成这种剧情外观的图名（`hint_face`、`talk_band`、`boss_lines`、`reward_panel`、`prologue_world`、`ending_art`、`route_seal` 之类，见包的 `README.md`）。系列有这些图就画，没有就空着；路线上下的高度、印章的位置这类条带布局属于对话的外观，节点沿路线的 x 属于那张路线图，进了脚本。

剧情脚本（`story/scripts/<id>.json`）里是上游的场景表（`scene`，对话的台词按边改了名），加上图片在皮肤布局里的位置（`layout`）、皮肤的文字（`words`）、对话所在阶段五段的标题（`nodeTitles`）、按帧播放的音效（`cues`，`StoryReveal` 替每个播放器播）和上面表里各种剧情各自的数据；这些都由 `Documentation/import-yataidon-enso.py` 写出，54 个脚本按它重新生成。`pages` 只剩一页，用来列出这个剧情用到的图片和声音（播放前按它一次读进来），不再用于绘制。

**操作与上游一致**：对话里鼓边（咔）到下一句、鼓面（咚）在最后一句结束；介绍里鼓边前后翻页、鼓面在最后一页结束；登场和奖励演出放完后鼓面结束。原先咚也能推进对话。

触屏（2026-12-06，上游没有）：上游的剧情靠鼓边翻页、鼓面结束，触屏点击原先只等于鼓面，对话和介绍页中途点不动。现在没有键盘的触屏上（`StoryScene.ByTouch`）点击任意处就是「往下走」（还有下一句或下一页时等于鼓边，到最后等于鼓面，`ChatPlayer.Forward`）；左右滑动翻页，点左侧五分之一退回上一页；右上角的「跳过」按钮等于返回键（剧情保持未看）；剧情列表和系列选择也可以滑动翻页。这时各播放器自己的鼓面／鼓边提示不显示（`StoryReveal.DrumHints`），改由画面底部一行说明。接了键盘的平板和桌面端不变（桌面端鼠标点击同样是「往下走」）。

与上游的出入：文字用我们的 UI 字体，带色描边按字体材质做，没有上游的「粗描边当光晕」那种厚度；「下次在羁绊 N 级」的卡片上游只在一次播放的最后一段显示，这里每段有 `next_bond` 的都显示；翻页和确认的鼓声由剧情场景自己播，没有照上游在播放器里播。

`ChatPlayer` 是剧情画面（`StoryScene.Player`）播放任何剧情的入口：有 `scene` 的剧情交给它那种 kind 的播放器；没有 `visual` 的普通对话脚本（只有 `lines`，左右立绘和气泡，测试的 `PocketSeries` 的三个对话就是这种）由 `ChatPlayer` 自己逐字打出。唯一的兜底是图层播放器 `StoryPresentationPlayer`：有 `visual` 但没有 `scene`，或者 kind 既不是游戏的五种、系列也没给播放器时，按脚本的 `pages` 播；本系列的 54 个剧情都用不到它。

剧情随游戏一起发布，是系列资源的一部分，改了直接在 Editor 里就能看到，不用打包。目录结构见下「系列的入口与剧情」。

## 音乐

BGM 由一段前奏和一段反复的循环段组成（原版是 `NAME_start.ogg` 加 `NAME.ogg`）。这里是一个文件加两条 Vorbis 注释 `LOOPSTART`、`LOOPLENGTH`（单位是采样），`NativeAudioSample` 循环播放时只在这一段里转；工具和写法见 `Tools/audio-loop/loop_points.py`。对战和剧情的音乐已写入；`bgm_boss` 原版也没有前奏，整首循环。

## 剧情和战斗内容

| 项目 | 数量/状态 | 验证边界 |
| --- | --- | --- |
| 具体剧情定义 | 原版 54，导入 54，无缺失 ID；已移除非 YataiDON 测试剧情 | 按 ID 集合比对 |
| 剧情分类 | 对话 34、阶段揭示 4、Boss 揭示 6、奖励 5、介绍 5 | 读取导入 JSON 的 kind |
| 剧情资源 | 54 个剧情脚本，图片 200 张、声音 59 个，每个名字只存一份（原先各剧情文件夹里共 1466 份副本） | `StoryScriptTests` 检查每个脚本点到的图片和声音都在、资源里没有没人用的文件；`StoryRevealFlowTests` 播放其中 14 个 |
| 场景背景 | 11 个阶段 | 运行代码有映射；未逐阶段视觉验收 |
| 普通敌人 | 5 组，共 31 种 | 运行代码有映射；未逐种验证行为与动画 |
| Boss | 阶段 2、4、6、8、10、11，共 6 个 | 有绘制分支；未逐 Boss 战斗验收 |
| 子难度 | 基于同一谱面运行时简化 | 有密集音符简化用例和 UI 流程；尚未穷举分歧/特殊音符 |
| 剧情演出 | JSON 图层播放器、对话、介绍、揭示 | 导入器对部分动态演出作了通用化，不是原脚本逐帧翻译 |
| 剧情入口 | Story.Room → CourseSelect.RPG | 有意保留的结构差异，见文首 |
| 成长进度 | 本机 PlayerPrefs，游戏自己结算；每个系列各一份；登录玩家按账号分槽并与站点同步（见下「进度存档」），游客按 1P／2P 分槽、只在本机 | 后端接口在 OurTaikoNet 的 `feat/story` 分支，还没合并、没上线：线上现在会回 404，游戏当作没有存档继续 |
| 奖励 | 普通宝箱/石头、マオウ活动的白宝箱与两档奖励及结算展示；打倒 Boss 的称号/服装由站点的规则发放 | 站点那一半在 OurTaikoNet 的 `feat/story`，没合并、没上线；线上还没有任何 `battle_boss` 规则 |

### 进度存档（2026-12-06）

- 进了ストーリー画面（`StoryService.ListAsync`）先同步一次，离开时再发一次：读站点上的那份，合并进本机，合并结果与站点不同就写回去。写入带着读到的版本号；别的设备先写了就被拒绝（409），重读、重新合并再写，最多三轮。
- 合并（`BattleProgress.Merge`）：哪一边走得更远（先比关卡，再比羁绊等级，再比经验），关卡、羁绊、经验、石头、ふしぎ玉、Boss 血量和技能槽就取哪一边的；最高战力、已解锁技能数、活动奖励档数取两边的大者，打倒过的 Boss 和看过的剧情取并集。两台设备各自玩出来的东西不会丢，但同一段进度在两台设备上各打一遍不会相加。
- 同步不会让画面失败：游客、站点连不上、站点没有这个接口，都按本机的进度继续，下次再同步。
- 看过的剧情现在记在进度里（`.seen`），不再是每个剧情一个键。
- 按系列分开（2026-12-06）：本机的键是 `Battle.v1.<系列 id>.<玩家>.<字段>`（`BattleProgress.Prefix`；玩家是 `account.<UserId>` 或 `P1`／`P2`，字段是 `stage`、`bond`、`exp`、`power`、`hp`、`stones`、`moves`、`beaten`、`orbs`、`orbRewards`、`skill.0`–`skill.2`、`seen`）；站点上每个用户每个系列一份，`GET`／`PUT /api/v2/game/battle/<系列 id>`，回答 `{"revision", "state"}`（没有存档时 `revision` 为 0、`state` 为 null），写入发 `{"revision", "state"}`。`BattleSaves.Sync` 同步调用处给的系列（现在是 `BattleProgress.For(side).Series`）。系列 id 必须是 1–32 个 `a-z`、`0-9`、`_`（站点只收这样的路径；`BattleSeriesCatalog.Register` 拒绝别的）。站点按系列无关的宽松上限校验（stage 1–99、bond 1–999、moves 1–10、orbRewards 0–9、beaten 0–2147483647、skills 3 个 0–11），合法范围由游戏按系列自己夹住。之前的 `EnsoBattle.v1.<玩家>.*` 键和不带系列的接口都没有发布过，不做迁移。

### 系列的入口与剧情（2026-12-06）

- **选哪个系列**：`BattleSeriesCatalog.All` 列出注册的全部系列，按 id 的序数顺序（各程序集注册的先后不固定，列表和默认项不能随之变）。每个玩家玩的系列记在本机 `Battle.Series.v1.<玩家>`（`BattleSeriesCatalog.ChoiceKey`，玩家与存档键相同：`account.<UserId>` 或 `P1`／`P2`；不在任何系列的 `Battle.v1.<系列 id>.` 之下）。`CurrentFor(玩家)` 取记住的那个，没选过或那个系列已不在游戏里时取第一个；`Choose(玩家, 系列)` 记下；`Current` 是领头玩家的。`BattleProgress.For(side)`、`new BattleProgress(玩家)` 不给系列时取该玩家的当前系列。`Unregister` 只给测试撤掉自己注册的系列。游戏里可以一个系列都没有（内容没装，见下）：这时 `Any` 为 false，`Current`、`CurrentFor` 为 null，这是「没有」的唯一约定；只有对战的几个画面读当前系列，而它们在没有系列时进不去，`BattleProgress`、`BattleRound` 离开系列不存在，没有系列时构造就抛异常。
- **系列的展示**：`BattleSeries.Names`（ja／en／zh）和 `Name(语言)`（缺了按英文、日文，最后用 id）；`CardPicture` 是资源根目录下的一张图（`Card` 读出来，没有就只写名字）。本系列叫「演奏バトル」（Enso Battle／演奏对战），卡面是第一关的背景 `stage/stage_plains`。剧情列表里去对战的按钮写的就是当前系列的名字（原先是场景里写死的同一组文字）。
- **Story.Room 里选**：注册的系列多于一个时，来源声明的卡之后出现选系列的画面（`StoryScene.Phase.Series`，用 `PlateUi` 画，一页三个；咔左右、咚确定、Back 回 Entry），焦点在上次选的那个；选定后才同步那个系列的存档、列出它的剧情。从对战选曲或结算回到 Story.Room 时不再问。剧情列表里多一个「シリーズ／Series／系列」按钮回到这个画面（回去之前把当前系列的存档发给站点，同离开时一样）。只有一个系列时这个画面和按钮都不出现，同步存档仍在卡片显示期间开始，流程与之前相同。界面文字在 `Story.csv` 的 `series.*`。
- **系列是一个 Unity 包，内容另放**（2026-12-06）：本系列住在嵌入式包 `Packages/org.ourtaiko.series.ensobattle/`：`Runtime/` 是程序集 `OurTaiko.Series.EnsoBattle`（按名字引用游戏 `Assets/` 里的 `OurTaiko.Runtime`、`OurTaiko.Core`，所以离开 OurTaikoPlay 用不了）和资源根目录 `Runtime/Resources/EnsoBattle/`（剧情也在里面，见下）；说明见包里的 `README.md`。程序集里只有系列自己的东西：`EnsoBattleSeries`（关卡、数值、剧情何时解锁与顺序）、对战里的 Boss 和它在登场剧情里的入场（`BattleBoss.cs`）、必杀技的过场（`BattleCutin.cs`）、搭档阿米蒂（`Amitie.cs`）；剧情的五个播放器是游戏的（见上「剧情的演出」），系列不再带播放器。再做一个系列就是再加一个这样的包。代码留在游戏的仓库；资源根目录整个是另一个仓库（OurTaiko/OurTaikoSeries-EnsoBattle，2026-12-06 建为私有，当天按仓库所有者的要求改为公开），以 submodule 挂在原处，没有取 submodule 时是空文件夹。所以**系列只在它的内容装上时才在游戏里**：内容根上的清单 `content.json`（`{"series", "version"}`）由导入脚本写出，代码写明它对应的版本（`EnsoBattleSeries.ContentVersion`），启动时（`SubsystemRegistration`，Editor 里 `InitializeOnLoadMethod`，导入之后由 `BattleSeriesContentImport` 再核对一次）用 `BattleSeriesCatalog.RegisterWithContent` 注册：没有清单就不注册、只记一行 Info；版本或系列不对记一条 Error、也不注册。读清单的部分是引擎的 `BattleSeriesContent`，任何系列都能用，资源随代码走的系列（如测试的 `PocketSeries`）直接 `Register`。没有系列时游戏没有对战模式：Entry 没有「ストーリー」的牌子，其余牌子依次接上，四个对战画面进不去（`SceneSwitcher.Offers`）；要用这个系列的测试报告为忽略（`Tests/Shared/EnsoBattleContent.cs`）。游戏这边仍写着它路径的只有 Editor 的贴图导入规则 `BattleTextureImport`（`BattleSceneAssets.cs`，文件夹空时不起作用）、根目录 `.gitattributes` 的两条 LFS 规则和 `AudioLoopTests` 读的几首音乐。
- **剧情是系列的资源**（2026-12-06 起；之前每个剧情一个文件夹、打成 AssetBundle 由站点或本机的包目录提供，发布的游戏里实际没有剧情）：在系列的资源根目录 `ResourceRoot` 下，`story/scripts/<id>.json` 每个剧情一个脚本，脚本点到的图片和声音放在 `story/art/<名字>.png`、`story/sound/<名字>.bytes`，同名的只存一份、所有剧情共用。剧情跟着游戏发布，不要登录、不要联网，游客也一样。
- **列表**：`StoryService.Catalog(系列)` 读系列的全部脚本，只取 id（文件名）和各语言的标题（`StoryScript.TitleOf` 读到 `title` 就停）；`StoryService.List(进度)` 按系列的 `StoryUnlocked` 留下已到达的、按 `StoryOrder` 排好，没看过的就是待播的。看没看过来自进度（`BattleProgress.HasSeen`），看完一个就记进进度（`MarkSeen`），离开画面时随存档同步给站点。登录玩家进画面时先同步存档（`BattleSaves.Sync`），所以别的设备上看过的不会再播；同步失败也照样按本机进度列出。
- **播放**：`StoryPack.Open(系列, id)` 读脚本，并把脚本点到的图片（Sprite）和声音一次读进来再开始播；`Unload` 时放掉这些资源（`Resources.UnloadAsset`），下一个剧情用到同一张图时再读。剧情坏了（脚本读不了）时不算看过，列表上方提示「剧情数据无法读取」。
- **图片导入**：`StoryPictureImport`（`BattleSceneAssets.cs`）把任何 `Resources/…/story/art/` 下的图导入成 Sprite（单张、无 mip map、不压缩、最大 4096），与原先剧情文件夹里的设置相同；不认系列的名字。`BattleTextureImport` 跳过这些图。剧情脚本原先的 `borders`（九宫格边距）没有剧情用过，图共用之后也无从按剧情指定，已去掉。
- **另一个系列**照同样的结构把剧情放在自己的资源根目录下即可，引擎不认任何系列。EditMode 测试里的 `LittleSeries` 就带着三个对话剧情（`Tests/Fixtures/Editor/Resources/PocketBattle/story/`，放在 `Editor` 下所以只在 Editor 里有）。
- **站点**：游戏不再调用 `/api/v1/game/story`（列表、下载包、标记已看），剧情的去留只看进度存档。

## 验证

对战与剧情的 PlayMode 流程测试（EnsoBattle*FlowTests、Story*FlowTests）从未进入必过套件，2026-12-13 已删除，等对战模式稳定后按 `Finished/` 的标准重写；当时的验证为 Unity Editor PlayMode 选择以下测试组：EnsoBattleFlowTests、HitFaceFlowTests、NoteArcFlowTests。截图保存在 `TestResults/RpgCourseSelect.png`、`RpgSongBrowse.png`、`RpgDifficultySelect.png`、`RpgSupportLevels.png`、`RpgSpecialMoves.png`。最终回归 5/5 通过，结果见 `TestResults/Rpg-Visual-PlayMode.xml`。另有断言保证普通难度面板在 RPG 场景持续隐藏。它们验证核心流程和指定图层关系，不能替代所有语言、目录、Boss 和技能的覆盖验收。

后续优先顺序： 完成剩余选曲差异及多状态视觉验收 → 服务端成长（进度、ふしぎ玉和奖励搬到 OurTaikoNet） → 全部剧情、Boss 验收。
