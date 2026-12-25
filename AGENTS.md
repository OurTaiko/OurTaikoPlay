# OurTaikoPlay：AI Agent 工作说明

本文件写给在这个仓库里工作的 AI 编程助手（AI Agent）。完整的贡献规则见 [CONTRIBUTING.md](CONTRIBUTING.md)，这里列出 Agent 必须遵守的要点；两者冲突时以更严格的一方为准。

**开发在 `main` 上进行，构建发布由提交信息决定。** 推送 `main` 默认不构建；只有推送的最后一个提交的提交信息里带 `[build]` 时，CI 才构建全部平台并发给玩家：GitHub 的 `nightly` 预发布、RhythmHub 启动器的 nightly 频道（Windows、macOS）和 TestFlight（iOS）。推送 `v*` 标签发布正式版。

- Agent 不在提交信息、PR 标题或合并提交里写 `[build]`，也不打标签、不手动运行 `Build` 工作流；只有用户明确要求这一次构建发布时才做，并在回复里说明它会触发构建发布。
- 只在用户明确要求时提交、推送或开 PR。新分支从最新的 `main` 建，PR 的目标分支是 `main`。
- 大型功能更改（breaking）一定要新建分支；小型更改可以开分支，也可以直接在 `main` 上提交。PR 标题按 Conventional Commits 的提交信息格式命名（例如 `feat(entry): …`、`fix(play): …`）。
- 直接推 `main` 之前同样要完成第 3 节的回归测试。

## 1. 修改代码时做最佳实践，不打补丁

- 先找到并说明根因，在产生问题的地方修，不在症状处绕过。
- 改在负责它的那一层：玩法与判定在 `Assets/OurTaiko/Runtime/Play`、`Core`，音频在 `Audio`，输入在 `Input`，联网在 `Online`，联机在 `Multi`，画面逻辑在 `Scenes`；编辑器与构建工具只放 `Assets/OurTaiko/Editor`。不把一层的逻辑塞进另一层。`Core` 是单独的程序集 `OurTaiko.Core`，不能引用上层：它需要的东西由调用方传入，不要为了绕过编译错误把上层的服务塞回 `Core`。
- 不写针对某首歌、某张谱、某台设备的特例分支；不靠吞异常、硬编码、`WaitForSeconds`／延时、重试或关掉警告来让问题消失。平台差异用现有的条件编译（`#if UNITY_IOS` 等）收在负责它的类里。
- 复用已有代码，不复制粘贴；与 OurTaikoNet 共享的契约（`/api/` 回答、Multi-Enso 的 `multiplay.proto`、`.otanim` 格式）两边一起改并保持兼容，已发布的游戏版本还在用旧接口。
- Unity 资源与它的 `.meta` 一起提交，不手改 GUID；改场景、预制体只动需要的物体，提交前用 `git diff` 确认没有夹带无关的序列化变动。
- 行为变了，因此过时的测试和文档在同一个改动里一起更新，删掉不再使用的代码。要不要新增测试见第 3 节。
- 正确的修法超出本次范围时，向用户和审批者说明，而不是悄悄提交临时绕过。

## 2. 开 PR 时写明使用的 AI 模型

PR 描述中必须写明本次工作所使用的 AI 模型名称（尽量写到具体型号或模型 ID，例如 `claude-opus-5-5`；多个模型都列出），供审批者参考。按 [.github/pull_request_template.md](.github/pull_request_template.md) 填写。

## 3. 测试：改的时候跑相关的，推之前跑 EditMode 全量，PlayMode 全量看 CI

测试分三档（命令和细节见 CONTRIBUTING.md「开 PR 前完成回归测试」）：

- **每次改动后**只跑覆盖这次改动的测试类（`-testFilter "ClassA|ClassB"`），不为每次改动跑全量套件。
- **新增测试前先评估必要性**，不是每个改动、每个 bug 都要加测试。值得加的是以后容易被碰坏、坏了不容易看出来或后果严重的地方；读代码就能确认、不太会再坏的，以及已有测试覆盖到的，可以不加。PlayMode 测试慢，能并进已有流程测试的就并进去。修 bug 时决定要留回归测试的，先写出能复现它的测试，确认修前失败、修后通过。决定不加时，在回复和 PR 的「测试」一栏说明没有新增测试、理由和改动是怎么验证的。
- **开 PR 或推 `main` 之前**按改动范围跑完并通过：
  - 改了 `Runtime/` 或 `Editor/` 的代码：EditMode `OurTaiko.FinishedTests` 全量，一次（约 1.5 分钟）；
  - 改了场景、预制体、画面流程、音频或输入：再加 `OurTaiko.FinishedPlayModeTests` 里覆盖这次改动的测试类。全量约 13 分钟，本机不必跑；拿不准覆盖范围、或改的是多个场景共用的部分时才跑全量；
  - 改了构建脚本、`Packages/`、`ProjectSettings/` 或平台相关代码：至少在本机构建一个受影响的平台。
- **推上去之后**由 `Test` 工作流跑全量：PR 上是 EditMode 的 `OurTaiko.FinishedTests`（只对本仓库的分支，fork 来的 PR 拿不到 Unity 许可），推 `main` 时是 EditMode 和 PlayMode 两个必过套件（约 25 分钟）；都排除 `AudioDevice` 类别，只改文档时不跑。它是信号，不挡合并，构建也不等它。所以推 `main` 之后要看这次 `Test` 的结论，红了就修；每次开工前先看 `main` 上最近一次 `Test`（`gh run list --workflow Test --branch main --limit 1`），红着的话先告诉用户。

用户开着 Unity Editor 时 batchmode 打不开同一个项目：改用 Editor 内的测试通道（`~/.unity/bin/unity command --project-path . run_tests …`），或请用户关掉 Editor。batchmode 的运行要定死时限，不放在后台无限期地跑。每次 batchmode 之后 `git checkout -- Assets/OurTaiko/Resources/UiFonts`（batchmode 会把动态字体图集清空），再 `git status` 确认只有预期的文件变了。

在 PR 描述的「测试」一栏写明实际运行的命令、测试类和结果；只跑了一部分类时不要写成整个套件通过，无法运行的检查如实说明。

## 4. 触发构建的提交

`Build` 工作流在推送 `main`、推送 `v*` 标签和手动运行时运行。推送 `main` 时，只有这次推送的最后一个提交（`head_commit`）的提交信息里带 `[build]` 才构建发布，改了哪些文件不影响这个判断；不带的推送在 Actions 里是一次全部跳过的运行。推送 `v*` 标签和手动运行一律构建。不带 `[build]` 的推送也不会取消正在进行的构建发布。改这条规则时同步修改 `.github/workflows/build.yml` 里 `version` 任务的 `if`、`concurrency` 的 `group`（两处是同一个条件）和 CONTRIBUTING.md。
