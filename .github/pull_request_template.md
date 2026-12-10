## 改了什么、为什么

<!-- 这次改动解决什么问题，玩家能看到什么变化；关联的 issue 写 Fixes #编号 -->

## 根因与做法

<!-- 问题的根因是什么；为什么在这一层、以这种方式解决（见 CONTRIBUTING.md「做最佳实践，不打补丁」）。如果是临时修复，写明正确的做法和后续计划 -->

## 测试

<!-- 实际运行的命令和结果；无法运行的检查如实说明 -->

- [ ] EditMode：`OurTaiko.FinishedTests`
- [ ] PlayMode：`OurTaiko.FinishedPlayModeTests`
- [ ] 其他（相关的开发中测试、本机构建的平台、在 Editor 或真机上实际试玩等）：
- [ ] 没有修改 AOCI 文件（`aoci*.txt`、`.aoci/`）；只有 AOCI 维护 PR 才改它们，且只改它们

## 发布影响

<!-- PR 合进 main；之后推到 main 的提交信息带 [build] 时，就构建全部平台并发布 nightly、RhythmHub nightly 与 TestFlight。是否涉及 workflows、fastlane、PlayerBuilds、ProjectSettings、Packages、签名，或与 OurTaikoNet 共用的接口、multiplay.proto、.otanim 格式？没有就写「无」 -->

## AI 使用

<!-- AI Agent 开的 PR 必填：所用模型的名称（尽量写到型号或模型 ID，例如 claude-opus-5-5；多个都列出）。人类贡献者用 AI 生成了大部分代码时也请注明；未使用写「无」 -->

- 模型：
