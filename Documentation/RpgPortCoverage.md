# YataiDON RPG 移植覆盖核对

核对日期：2026-11-15。对照本机 YataiDON 的 PyTaikoGreen 与 C++ 逻辑；运行端使用 C#、Unity Shader 和导出的 JSON/图片，不执行 Lua。检查对象是当前工作区，尚未提交。

## 选曲视觉

`RpgSongWheel` 使用原版贴图及 1280×720 坐标系：分类三段式板、顶签、分类插画、数量底板、阴影、九宫格黄板、难度条/塔、星星、皇冠、分歧标记、里谱牌、操作提示。新增分类 HSV 换色及按类别区分的文字描边；转换需处理 Unity 线性色彩空间。文字继续共用 Nijiiro UI SDF 字体图集，描边使用复用材质。

分类标题顶对齐竖排，展开标题位于顶签，数量位于板内左上。歌曲名称/副标题按原版在黄板右侧竖排。加入焦点停顿与展开、难度黄板扩张、子难度面板滑入/回弹/淡出；恢复底部名牌与 Don 角色层，并修正技能面板与子难度面板的先后关系。

这些变化不等同于整个选曲系统已经逐帧一致。仍应明确保留以下差异：

- 曲库继续采用 OurTaiko 的本地/服务器/分类结构，没有凭空创建原版 Favorites、Recommended、Recently Played 等集合。当前目录模型未提供原版 BOXCOLOR 多色渐变、定制图标/解释文案等元数据。
- 演奏选项仍使用现有 Nijiiro 选项面板。原版 RPG 会去掉 Auto 行，当前选项模型尚未作 RPG 专用调整。
- Don 使用原版剧情立绘，尚未接入原版完整角色装扮/骨骼动画系统。展开过渡已补齐主要阶段，但尚未通过逐帧图像差分验收全部转场。
- 无计时器；搜索、在线目录及其异常状态继续沿用 OurTaiko 的功能。

## 技能

2026-12-05 对齐（`BattleMoves.cs`、`BattleCutin.cs`、`BattleRound`、`BattleProgress`、`RpgSkillPicker`）。

| 项目 | 原版 | 当前实现 | 结论 |
| --- | --- | --- | --- |
| 普通技能 | 10 种，ID 0–9 | 10 种各自的切入色带、立绘、演出和音效，照 `enso_skills.lua` 与 `draw_cutin`／`draw_slash` 移植 | 已对齐；没有和原版逐帧对照，只核对了自己的截图 |
| 三个技能槽 | 按非空槽轮流释放 | `BattleMoves.SlotMove`，全空则不蓄力 | 已对齐 |
| 随机 | 从已解锁技能中随机选择 | 同上 | 已对齐 |
| 解锁 | 服务器按まほう石扣费解锁 9 项，Hacchake 由活动的 orb 解锁 | 本地：每 5 颗石头解锁下一项（数值是我们自己定的，原版的在它的服务器上）；Hacchake 有存档位但没有获得途径 | 规则对齐，数值待定 |
| 伤害 | `attack × 20`，切入 1300 ms 后结算 | 已采用统一伤害和延迟 | 已对齐 |
| 技能击杀数加算（`kill_skill_digits`） | 有 | 没有 | 未完成 |

## Boss 拦截演出

2026-12-05 对齐（`BattleIntercept.cs`）。六个 Boss（阶段 2、4、6、8、10、11）在自己的战斗里往轨道上扔东西，普通时段一套、GOGO 时段一套，按循环的时间表出现，换时段或曲终时淡出；魔王另有一张全程漂在轨道后的脸。

原版的图样是皮肤里的 Lua 代码（`enso_intercepts.lua`）。这里不在游戏里跑 Lua，而是导入时用 `Documentation/bake-enso-intercepts.lua` 把每个图样逐帧（60 帧每秒）画进记录器，写成 `Resources/EnsoBattle/intercept/intercept_<阶段>.json`（格式写在脚本开头，需要本机有 `lua`）；游戏只照 `draw_intercept` 的调度播放。所以画面与原版 60 帧时逐帧相同，原版改了脚本重新导入即可。Boss 出场语音（`vo_*_begin`）一并加上。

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

## 音乐

BGM 由一段前奏和一段反复的循环段组成（原版是 `NAME_start.ogg` 加 `NAME.ogg`）。这里是一个文件加两条 Vorbis 注释 `LOOPSTART`、`LOOPLENGTH`（单位是采样），`NativeAudioSample` 循环播放时只在这一段里转；工具和写法见 `Tools/audio-loop/loop_points.py`。对战和剧情的音乐已写入；`bgm_boss` 原版也没有前奏，整首循环。

## 剧情和战斗内容

| 项目 | 数量/状态 | 验证边界 |
| --- | --- | --- |
| 具体剧情定义 | 原版 54，导入 54，无缺失 ID；已移除非 YataiDON 测试剧情 | 按 ID 集合比对 |
| 剧情分类 | 对话 34、阶段揭示 4、Boss 揭示 6、奖励 5、介绍 5 | 读取导入 JSON 的 kind |
| 独立 bundle | 54 个原版剧情均有 macOS bundle | 文件存在；实际加载播放验证 chat_1_1，未逐包播放验收 |
| 场景背景 | 11 个阶段 | 运行代码有映射；未逐阶段视觉验收 |
| 普通敌人 | 5 组，共 31 种 | 运行代码有映射；未逐种验证行为与动画 |
| Boss | 阶段 2、4、6、8、10、11，共 6 个 | 有绘制分支；未逐 Boss 战斗验收 |
| 子难度 | 基于同一谱面运行时简化 | 有密集音符简化用例和 UI 流程；尚未穷举分歧/特殊音符 |
| 剧情演出 | JSON 图层播放器、对话、介绍、揭示 | 导入器对部分动态演出作了通用化，不是原脚本逐帧翻译 |
| 剧情入口 | Story.Room → CourseSelect.RPG | 原版是选曲内部的剧情覆盖层；当前入口存在结构差异 |
| 成长进度 | 本地 PlayerPrefs；本地经验/Boss HP 计算 | 尚未对接原版服务端 battle status/submit 语义 |
| 奖励 | 普通宝箱/石头及结算展示 | 活动 orb 宝箱、奖励解锁与活动进度尚不完整 |

剧情包独立分发方案已具备基本结构，但平台构建、服务端发布/删除、缓存更新、全部剧情触发条件的端到端验收仍需另做；不可由 bundle 文件存在推导出分发全链路已验证。

## 验证

Unity Editor PlayMode 选择以下测试组：EnsoBattleFlowTests、HitFaceFlowTests、NoteArcFlowTests。截图保存在 `TestResults/RpgCourseSelect.png`、`RpgSongBrowse.png`、`RpgDifficultySelect.png`、`RpgSupportLevels.png`、`RpgSpecialMoves.png`。最终回归 5/5 通过，结果见 `TestResults/Rpg-Visual-PlayMode.xml`。另有断言保证普通难度面板在 RPG 场景持续隐藏。它们验证核心流程和指定图层关系，不能替代所有语言、目录、Boss 和技能的覆盖验收。

后续优先顺序： 完成剩余选曲差异及多状态视觉验收 → 服务端成长与 orb 奖励 → 全部剧情、Boss 和独立 bundle 生命周期验收。
