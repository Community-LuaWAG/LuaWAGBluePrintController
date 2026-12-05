# NOTICE

## 1. 项目与许可

本项目为 **LuaWAG 蓝图控制台**（LuaWAG BluePrint Controller）。

```text
Copyright © 2026 LuaWAG contributors
Licensed under the Apache License, Version 2.0
```

完整许可文本见仓库根目录的 `LICENSE`。

Apache License 2.0 允许使用、修改和分发；分发修改后的版本时，必须保留许可证和本 NOTICE 中的相关声明。

---

## 2. 与 LuaWAG 引擎的边界

本仓库是**控制台**，不是 LuaWAG 引擎本身。

```text
引擎：C++ / LuaJIT，负责渲染、脚本、容器、热重载事务
控制台：C# / WPF，负责读取日志、显示状态、写入显式命令
```

控制台不包含 LuaWAG 引擎的源代码或运行时。  
引擎可以独立运行，不依赖控制台存在。

---

## 3. 文件协议与所有权

控制台遵守以下文件边界：

| 文件 | 所有者 | 控制台行为 |
|---|---|---|
| `perf_log.jsonl` | 引擎 | 只读 |
| `errors.jsonl` | 引擎 | 只读 |
| `pool_log.jsonl` | 引擎 | 只读 |
| `session.json` | 引擎 | 只读 |
| `state.json` | 引擎 | 只读 |
| `reload_status.json` | 引擎 | 只读 |
| `command.txt` | 控制台 | 只追加显式命令 |
| `settings.json` | 控制台 | 读写自身设置 |

控制台**不写入**引擎的 `debug/` 目录。

### 控制通道

```text
command.txt 位于控制台目录
--control=<目录> 由引擎启动参数指定
reload_status.json / state.json 位于引擎 debug/
```

当前控制台只发送：

```text
reload scripts
jump <node-id>
```

它不提供任意字符串执行通道，也不是远程控制协议。

---

## 4. 运行前提

诊断数据需要引擎以 `--diagnostics` 启动。  
热重载与结点跳转需要引擎以 `--control=<控制台目录>` 启动。

没有这些开关时：

```text
控制台仍可启动
但没有对应数据或命令不会被消费
```

这是显式运行时开关，不是隐式依赖。

---

## 5. 数据与隐私

诊断日志可能包含：

```text
项目相对路径
脚本行号
Lua 错误文本
会话/进程标识
```

这些数据用于本地开发诊断。  
不要把包含个人路径、项目源码或未公开内容的日志直接发布到公开仓库。

控制台不主动上传任何数据，不包含遥测或远程上报逻辑。

---

## 6. 第三方组件

本项目使用 .NET 8 / WPF 提供的框架组件，包括：

```text
System.Text.Json
System.Diagnostics.PerformanceCounter
Windows Presentation Foundation
```

这些组件按各自随 .NET / Windows 提供的许可使用。  
当前仓库没有额外 vendored 的第三方源代码或二进制运行时。

如果以后加入第三方库，应在本 NOTICE 中补充名称、版本、许可证和来源。

---

## 7. 名称与商标

LuaWAG、Luminosa 及相关项目名称仅用于说明项目来源和兼容性。

本 NOTICE 不授予任何商标使用权。

---

## 8. 无担保

本项目按“现状”提供，不附带任何明示或默示担保。  
使用控制台进行热重载、结点跳转或诊断时，请自行确认开发环境与数据备份。
