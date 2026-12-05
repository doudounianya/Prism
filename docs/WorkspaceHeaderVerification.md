# 工作台顶栏共用离线验证

2026-12-05 在隔离 Windows 工作区验证。PLC HMI 使用回环 OPC UA 和临时 MySQL，FlyScan 使用仿真控制卡。

PLC HMI 和 FlyScan 共用公共 WPF 控件 WorkspaceHeader。PLC HMI 提供 Prism 菜单、账号命令和 PLC 状态，FlyScan 提供设备页签、仿真账号、运动卡状态与手动调试提示。

统一离线入口选择的 **20 项检查全部通过**。发布与验证采用同一份源码输入，SHA-256 为 `9c27f0c632581abe00dbeb2b4022fe3935d512402a7aa32a58c3ba070c32c009`。

| 检查 | 结果 |
| --- | --- |
| 构建与发布 | Debug、Release、FlyScanDebug 均通过。两个候选包通过清单检查，公共界面程序集 SHA-256 一致 |
| 项目分层 | 26 个项目、16 个后台库，0 项依赖违规 |
| PLC HMI 工作台 | 显示公共顶栏，Prism 导航和账号操作正常。包内 OPC UA 回环共通过 95 项断言，覆盖模式反馈、IO 重连、停止握手、账号管理和正常退出 |
| FlyScan 工作台 | 公共顶栏随运动卡连接、模式、状态和手动调试权限更新，页签导航和公共控制页测试通过 |

实机验收暂缓。

## 复跑

在交互式 Windows 会话中准备本机 NuGet 缓存、.NET 8 Windows Desktop、Python 依赖和 MySQL Server 8。以下输出目录应为新目录。

```powershell
$nugetSource = Join-Path $env:USERPROFILE '.nuget/packages'
python -B tools/package_release_candidates.py --restore-source $nugetSource --output C:/Temp/Prism-header-candidates
python -B tools/verify_release_candidates.py --desktop --plc-opcua --packages C:/Temp/Prism-header-candidates --output C:/Temp/Prism-header-verification --restore-source $nugetSource --mysql-bin 'C:/Program Files/MySQL/MySQL Server 8.0/bin'
```

结果写入复跑输出目录的 report.json，详细断言保存在各测试日志中。
