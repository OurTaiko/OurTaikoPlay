# 演奏帧时间探针

量「魂量表在不同档位时，演奏一帧要多久」的可重复测试：一个带探针的 Development Player 自己进演奏、把魂量表钉在各个档位上、逐帧记录，再由脚本汇总成表。用来查演奏里随魂量变化的开销（舞台背景、舞者、咚酱、HUD），也用来比较改动前后。

探针是 `Assets/OurTaiko/Tests/Player/ClearFrameTimeProbe.cs`，整份在 `OURTAIKO_FRAME_PROBE` 之下，只有本目录说的这种构建才编进去；发布的游戏里没有它。

## 构建

```bash
/Applications/Unity/Hub/Editor/<版本>/Unity.app/Contents/MacOS/Unity -batchmode -quit -projectPath "$PWD" -buildTarget StandaloneOSX -executeMethod OurTaiko.Editor.FrameProbeBuild.Build -customBuildPath "$PWD/Builds/FrameProbe/OurTaikoPlay.app" -logFile Builds/FrameProbe/build.log
```

得到一个 Development Player（Deep Profile 关），玩家数据在 `.app` 自己的文件夹里，不碰本机游戏的数据。要比较两个版本时，各在自己的检出里构建一次。

## 运行

```bash
Tools/frame-probe/run.sh Builds/FrameProbe/OurTaikoPlay.app Tools/frame-probe/tiers-pool.json Builds/FrameProbe/runs/tiers-pool 900 "$HOME/Library/Application Support/OurTaiko/OurTaikoPlay/Resources/Stage"
```

参数依次是 Player、配置、输出文件夹、时限（秒，到时杀掉）、已下载的舞台 bundle 文件夹（第一次运行时拷进 Player 自己的数据里，之后可省略；只用自带的 `common_0` 时不需要）。运行期间游戏窗口要留在前台、不被遮住：失去焦点时演奏会暂停，被别的窗口盖住时系统几乎停止刷新（帧数不到 `frameRate` 的一半），这样的窗记为 `spoiled` 并重测。探针全程把 BASS 静音。

探针做的事：

- 自己生成一张无声、密度均匀的谱（BPM 160，每小节同一句，30 分钟），自动演奏，时间照常走。
- 魂量表：给每条分轨一个共享的 `SoulGauge` 并直接写它的点数，HUD、咚酱、舞台都跟着这个值；谱面和判定不受影响。
- 舞台由探针每帧调用 `StageView.Show`，`modes` 决定哪些部件跟着档位走，其余的锁在 `baseTier`：`all`、`stage`（HUD 以外）、`hud`、`dancers`、`header`、`scene`、`crowd`、`none`。
- 每个 `case` 是一套舞台部件（`header`／`scene`／`clear`／`troupe`／`footer`／`crowd`／`renda` 的名字）。先测跨线（`crossings` 次上、下各 2 秒），再测稳态：`tiers` 里每档先等 `settle` 秒再记 `measure` 秒，重复 `reps` 遍，各遍顺序不同（升序、降序、打乱）。`hold` 是把一个档位一直钉着记整段；`profile` 是在给定档位各抓 `profileFrames` 帧的 Profiler 数据（`.raw`），`profileCrossing` 是连跨线一起抓。`rebuilds` 是在给定档位各数 `rebuildFrames` 帧里 uGUI 重建了哪些图形，不计时。
- `frame.json` 看的是演奏的一整帧（自带的 `common_0`，三个档位，另有抓帧和重建各一次），其余配置看的是舞台随魂量的变化。

## 输出与汇总

输出文件夹里：`windows.jsonl`（每个测量窗：档位、种类、帧数、舞者数、层数、顶点数等）、`frames.bin`（每窗每帧每列一个 float32）、`columns.txt`、`run.log`、`player.log`，`.raw`（Profiler 抓帧），以及 `<case>-<档位>.rebuilds.tsv`（每个被重建的图形平均每帧几次）。

```bash
python3 Tools/frame-probe/analyze.py <输出文件夹> --columns busy,gpu,Stage.Band,Otanim.Sample --stats p50,p95,p99
```

```bash
python3 Tools/frame-probe/analyze.py <修复后的输出文件夹> --against <基线的输出文件夹> --columns busy,Stage.Band,Otanim.Sample
```

```bash
python3 Tools/frame-probe/crossings.py <输出文件夹>
```

`.raw` 可以在编辑器的 Profiler 窗口里打开，也可以转成表（每个标记的自身时间、总时间、调用数、分配，最慢几帧的标记，逐帧的工作量和分配）：

```bash
/Applications/Unity/Hub/Editor/<版本>/Unity.app/Contents/MacOS/Unity -batchmode -quit -projectPath "$PWD" -executeMethod OurTaiko.Editor.FrameProbeProfile.Dump -profile <文件.raw> -profileOut <文件夹> -logFile <文件夹>/dump.log
```

## 读数时要知道的

- `busy` 是主线程一帧里自己干活的时间（Player 循环里演奏用到的几个阶段之和），不含等显示器的时间。显示同步的机器上（这台 Mac 的 120 Hz 屏）帧间隔恒为一个刷新周期，`dt` 看不出快慢，只看得出有没有迟到的帧（表里的 `>12.50ms`、`>16.67ms`）。
- `gpu` 取自 `FrameTimingManager`，只有 p50 可信，p95 以上是两峰分布。
- 负载很轻时系统会降频或换核，同一段代码的绝对毫秒数会整体伸缩（所有标记一起变）；比较要看同一次运行里各档之间的差，以及相邻两次运行。比较两个版本时，两边交替各跑至少三次，运行期间另开一个占满单核的空转进程（`yes > /dev/null`，测完停掉）能让频率稳得多。
- Development 构建每 10 秒有一行 `[Play] At … s` 的调试日志，那一帧长 20 ms 以上，与档位无关，发布构建里没有；看 `dt` 的最大值时要认得它。
