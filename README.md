# LuaWAG 蓝图控制台

[LuaWAG](https://github.com/LingChingicecraft/LuaWAG) 的 Windows 桌面诊断控制台，使用 **C# / .NET 8 / WPF** 编写。

它读取 LuaWAG 引擎导出的诊断文件，把错误、校验、容器池、性能、光照、热重载和结点跳转集中到一个窗口里。它不参与引擎渲染，也不改变引擎的正常运行逻辑。

---

## 定位

```text
引擎日志的只读查看器
开发期显式命令的前端
离线校验与结点检查器的使用界面
```

它不依赖引擎启动，也不会在后台修改引擎状态。即使引擎关闭，控制台仍可正常运行。

---

## 功能

| 功能 | 作用 |
|---|---|
| 启动引擎 | 从控制台以调试参数启动 `LuaWAG.exe`，自动连接 `debug/` |
| 关闭引擎 | 只关闭本控制台启动的进程；先弹非模态确认窗口 |
| 错误 | 错误、L2–L4、terminate 遗言、调用栈和详情 |
| 校验 | 对 `debug` 目录执行整文件离线校验 |
| 容器 | 池占槽、容量、预警和满池状态 |
| 性能 | 帧耗时曲线；线性 / 根号 / 对数纵轴 |
| 光照 | 光照八格、预算曲线、逐灯、事件、CPU 分段耗时 |
| 热重载 | 发送 `reload scripts`，读取预检与提交状态 |
| 结点 | 读取检查器清单、显示当前结点、发送跳转 |
| 选项 | 全局偏好；浅色 / 深色主题 |

相关使用流程见 [TUTORIAL.md](TUTORIAL.md)。

---

## 环境要求

```text
运行：Windows 10 / 11，自包含发布包不需要安装 .NET SDK
构建：.NET 8 SDK
引擎侧：支持 OpenGL 3.3 的显卡
```

开发采用 VS Code + CLI，编译不需要 Visual Studio。

---

## 构建与运行

开发构建：

```powershell
dotnet build .\LuaWAGBluePrintController.csproj -c Release
dotnet run --project .\LuaWAGBluePrintController.csproj -c Release
```

发布自包含版本：

```powershell
dotnet publish .\LuaWAGBluePrintController.csproj -c Release `
  -r win-x64 --self-contained true
```

产物：

```text
bin\Release\net8.0-windows\win-x64\publish\
```

自包含包内含 .NET 运行时，**只需构建时安装 SDK**；最终用户运行不需要安装 .NET SDK。

选好引擎 exe 后，点“启动引擎”即可。控制台会注入：

```text
--diagnostics
--control=<控制台 exe 所在目录>
--no-focus-pause
```

不需要再手动写命令行。引擎运行中，同一个按钮显示“关闭引擎”；关闭前会弹出非模态确认窗口，只关闭本控制台启动的进程。

手动以这些参数启动引擎仍然可用，完整步骤见 [TUTORIAL.md](TUTORIAL.md)。

---

## 数据边界

| 文件 | 位置 | 方向 |
|---|---|---|
| `perf_log.jsonl` | 引擎 `debug/` | 引擎 → 控制台 |
| `errors.jsonl` | 引擎 `debug/` | 引擎 → 控制台 |
| `pool_log.jsonl` | 引擎 `debug/` | 引擎 → 控制台 |
| `session.json` | 引擎 `debug/` | 引擎 → 控制台 |
| `state.json` | 引擎 `debug/` | 引擎 → 控制台 |
| `reload_status.json` | 引擎 `debug/` | 引擎 → 控制台 |
| `command.txt` | 控制台目录 | 控制台 → 引擎 |
| `*.previous.jsonl` | 引擎 `debug/` | 引擎归档日志；控制台只提示，不读取、不合并 |

控制台不写引擎日志，也不改引擎 `debug/` 下的文件。

---

## 目录结构

```text
Protocol/    日志解析、Schema、校验、会话与 GPU 读取
ViewModels/  各页面状态与命令
Views/       WPF 页面、自绘图表、主题字典
tests/       单元测试
```

---

## 测试

```powershell
dotnet test .\tests\LuaWAGBluePrintController.Tests\LuaWAGBluePrintController.Tests.csproj -c Release
```

---

## 明确不做

以下不是待办列表，而是产品边界：

```text
不提供控制台重启引擎
不提供任意 Lua 执行
不做资产热更
不画结点图
不读 scan.json 的 edges / issues
不做逐灯 GPU 时间 / 阴影 / 剔除
不自动监视日志或 scan.json
不做自动更新
```

当前只发行 Windows x64 版本；主题只提供浅色 / 深色两套。

---

## 相关文档

```text
TUTORIAL.md
NOTICE.md
```

---

## 许可证

本项目使用 Apache License 2.0，详见 `LICENSE` 与 `NOTICE.md`。
