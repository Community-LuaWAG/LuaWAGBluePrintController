# LuaWAG 蓝图控制台使用教程

本文按“启动引擎 → 绑定控制台 → 各页面使用”的顺序说明。运行自包含包只需 Windows 10/11 和 LuaWAG 引擎；只有构建/开发才需要 .NET 8 SDK。结点页另需 `LuminosaGraphNodeInspector`。

## 1. 构建、运行与启动引擎

开发构建并运行控制台：

```powershell
dotnet build .\LuaWAGBluePrintController.csproj -c Release
dotnet run --project .\LuaWAGBluePrintController.csproj -c Release
```

发布给最终用户时使用自包含版本，运行方不需要安装 .NET SDK：

```powershell
dotnet publish .\LuaWAGBluePrintController.csproj -c Release `
  -r win-x64 --self-contained true
```

产物在 `bin\Release\net8.0-windows\win-x64\publish\`。开发采用 VS Code + CLI，编译不需要 Visual Studio。

打开控制台，点右上角“选引擎 exe…”，选择 `LuaWAG.exe`，然后点“启动引擎”。控制台会以调试模式启动引擎并自动注入：

```text
--diagnostics
--control=<控制台 exe 所在目录>
--no-focus-pause
```

`--control` 指向**控制台目录**，不是引擎 `debug/`。控制台向该目录追加 `command.txt`；`reload_status.json` 和 `state.json` 仍在引擎 `debug/`。

启动后控制台自动读取同级 `debug/`。顶部显示工程、引擎版本、pid、启动时间和运行状态；显示“已终止”表示引擎已退出，实时指标会变为“—”，历史错误仍可查看。顶部“窗口置顶”复选框只控制当前窗口是否置顶，不写入设置。

引擎运行中，同一个按钮显示“关闭引擎”。点击后会弹出非模态确认窗口；确认后先请求正常关闭，超时才结束进程。只允许关闭由本控制台启动的引擎；外部启动的引擎只连接，不提供关闭动作。关闭控制台本身不会终止引擎。

如果不想从控制台启动，也可以手动执行等价命令：

```powershell
LuaWAG.exe --diagnostics --control="C:\Tools\LuaWAGBluePrintController" --no-focus-pause
```

控制台检测到 `*.previous.jsonl` 归档日志时会提示一次；归档不会被读取或合并。

## 2. 页面用法

### 错误

数据源只有 `errors.jsonl`。列表显示时间、级别（L2/L3/L4）、重复次数、句子、where 和文件位置；L1 不进入页面，L4 的 terminate 会置顶为“引擎遗言”。选中一行后右侧显示完整详情：实际抛错点、你写的代码、引擎判定（where/got/want/frame）以及调用栈。引擎退出后已写入的历史仍保留。

### 校验

点“运行完整校验”，对当前 `debug/` 做一次整文件离线检查，显示错误/警告/文件/行数、文件列表和 Issue 列表，可按严重度与文件过滤。校验不依赖引擎继续运行，但它是文件快照：校验开始时捕获引擎状态与会话，顶部提示区分“引擎运行中 / 上一次运行留下的文件 / 引擎未连接”，运行信息也会显示校验时引擎状态、会话和“对象：文件快照”。

### 容器

读取 1 Hz 的 `pool_log.jsonl`，显示池名、占槽/容量、占槽率、观测峰值和状态；80% 预警，100% 满。顶部总览显示池数、总占槽、最高占用、预警/满池数，支持搜索、隐藏空池和按引擎顺序/名称/占槽率排序。没有 `pool_log` 或引擎退出时统计显示“—”；只有存在 `pool_log` 且确实没有池时，才显示“池 0 个 / 占槽 0 / 0”。

### 性能

显示帧耗时、容器数、绘制调用和声明目标，下方是逐帧 `frame_ms` 曲线。右上角“性能设置…”打开右侧抽屉，可切换 15/30/60/120 秒窗口和纵轴：线性 `0–133.3 ms`、根号 `0–144 ms`、对数 `0.01–1000 ms`（≤0.01 压平）。保存立即生效并关闭抽屉，取消丢弃面板内的改动。线性适合看预算与尖峰，根号适合看低耗时抖动，对数把 0.1–10 ms 的变化放大得最明显。引擎退出或无样本时卡片显示“—”、曲线清空；只有真实样本为 0 才显示 0。

### 光照

三个子标签：**概览**显示八格（峰值光源、遮挡者、合成次数、预算状态、曝光、带、逐灯数据、填充率）、30 秒预算曲线、CPU 分段（`light_cpu_ms` / `light_mask_ms` / `light_composite_ms`）和整进程 GPU 占用；**逐灯**显示表格、详情、颜色块、快照、快照时间/年龄，并支持冻结快照；**事件**显示进行中/已完成的超预算区间，可按光源/合成/填充过滤。GPU 读不到时显示“—”，它不代表 light pass 的 GPU 时间。

### 热重载

前提是引擎以 `--control` 启动。点“重载脚本”向控制台目录的 `command.txt` 追加 `reload scripts`，引擎完成预检、提交和 Lua 重建；控制台读取 `reload_status.json`，显示 `preflight`、`rejected`、`ready`、`committing`、`committed`、`runtime_failed`，以及 reload_id、scope、预检进度和错误总数/截断。`rejected` 表示旧状态仍在运行，`committed` 只表示新状态已装载，运行时错误去错误页看。引擎失联会禁用重载；`committing` 超过 5 秒无更新会提示“可能卡住”，但控制台不会杀进程或重启引擎。

### 结点

先选择 `LuminosaGraphNodeInspector.exe`，控制台读取同目录 `scan.json`，显示 id/kind/cluster/入口/终点，支持搜索、选中、双击或手动 ID 跳转。跳转会写入 `jump <id>` 并等待 `state.json` 约 1 秒：到达则提示“已到达”，否则提示“未到达”。当前结点行会高亮，并显示状态年龄；不在清单中时提示清单可能过期。`format` 必须是 1，否则拒绝加载并保留旧清单。

### 选项

提供浅色/深色主题，切换后立即写入 `settings.json` 并生效。性能窗口、纵轴等局部设置不在这里，位于性能页抽屉。

## 3. 关键规则

**没数据与真实 0**：引擎未连接/退出、无样本或缺字段时，实时值显示“—”，曲线清空；引擎运行且样本确实为 0 时才显示 0。错误历史、校验结果、事件历史属于档案，不因引擎退出被抹掉。

**文件边界**：`perf_log.jsonl`、`errors.jsonl`、`pool_log.jsonl`、`session.json`、`state.json`、`reload_status.json` 都由引擎写，控制台只读；`command.txt` 由控制台写；`settings.json` 由控制台读写。控制台不写引擎 `debug/`。

**控制台不负责**：重启引擎、杀进程、执行任意 Lua、资产热更、画结点图、读 `scan.json` 的 `edges/issues`、逐灯 GPU/阴影/剔除、自动监视文件。

## 4. 常见问题

| 现象 | 检查 |
|---|---|
| 完全没有数据 | 引擎是否带 `--diagnostics`；选中的 exe 是否正确；`debug/` 是否存在；顶部是否“已终止” |
| 热重载按钮无效 | 引擎是否带 `--control`；`--control` 是否指向控制台目录；`reload_status.json` 是否在引擎 `debug/` |
| 结点跳转无反应 | 引擎是否运行且带 `--control`；`scan.json` 是否有效；目标 ID 是否存在；`state.json` 是否变化 |
| GPU 显示“—” | 计数器不可用、进程无 GPU 活动或引擎已退出；这是正常降级 |
| 主题有白块 | 记录页面、控件和截图；自定义控件应跟随主题资源 |

## 5. 安全建议

不要在公开场合上传包含真实路径的 `debug` 日志；热重载会重置当前游戏状态；结点跳转会改变游戏状态；不要在玩家环境默认开启 `--control`。
