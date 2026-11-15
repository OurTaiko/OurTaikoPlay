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

| 项目 | 原版 | 当前实现 | 结论 |
| --- | --- | --- | --- |
| 普通技能 | 10 种，ID 0–9 | 默认 Spirit Saber 的演出和伤害流程 | 缺少其余 9 种的独立演出、声音与派发 |
| 三个技能槽 | 按非空槽轮流释放 | 有三槽选择 UI；战斗仅判断是否启用技能 | 缺少按槽顺序派发 |
| 随机 | 从已解锁技能中随机选择 | 选择器能显示 Random，但战斗未按解锁集合随机 | 未完成 |
| 解锁 | 9 项常规解锁序列，Hacchake 由活动奖励解锁 | 只允许 0、10、11；其余保存值会归回 0 | 未完成 |
| 伤害 | `attack × 20`，切入 1300 ms 后结算 | 已采用统一伤害和延迟 | 统一伤害本身不是缺陷；缺的是具体技能派发和演出 |

原版新增演出可直接对照 `Scripts/game/enso_skills.lua`：Leaf Storm、Thunderbolt、Earthquake、Hacchake、Bubble Launcher、Energy Cannon、Bloody Faust、Holy Ray、True Saber。当前导入器的 HUD 前缀只覆盖默认斩击相关素材，不能用技能预览图已导入来声称所有技能已实现。

证据：`Runtime/Battle/BattleProgress.cs` 的 `SkillAt`，`RpgSkillPicker.cs` 的 `Choices`，`BattleRound.cs` 的 `skillsEnabled`，`BattleView.cs` 的固定技能演出；上游 `src/objects/game/battle_match.h`、`src/scenes/battle.cpp`。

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

后续优先顺序：完成剩余选曲差异及多状态视觉验收 → 10 技能/三槽/随机/解锁 → 服务端成长与 orb 奖励 → 全部剧情、Boss 和独立 bundle 生命周期验收。
