# FlyScan 设备服务拆分离线验证

2026-12-05 在隔离 Windows 工作区验证。PLC HMI 使用回环 OPC UA 和临时 MySQL，FlyScan 使用仿真控制卡。

Company.FlyScan.Device 通过 IMotionController 管理控制器会话、轴、轨迹和数字 IO。Company.FlyScan.Runtime 提供仿真装配、页面适配和业务时序。公共轴参数页和 IO 监控页消费应用反馈。

统一离线入口选择的 **21 项检查全部通过**。发布与验证采用同一份源码输入，SHA-256 为 `3a1d62ba8664408272008351fdaf3a608e21fb62045d7fd69dc07af7d1c7fd70`。

| 检查 | 结果 |
| --- | --- |
| 构建与发布 | Debug、Release、FlyScanDebug 均通过。两个候选包通过清单检查，公共界面程序集 SHA-256 一致 |
| 项目分层 | 27 个项目、17 个后台库，0 项依赖违规 |
| 轴参数页 | 一根仿真轴先移离原点，再通过公共页回原点，读回位置 0 并显示「已回原点」 |
| IO 监控页 | 验证 16 点 DI／DO 分组、离线注入与读回、邻位保持、非调试状态和断线时拒绝写入，以及重连后复核与复位 |
| FlyScan 流程 | 双组飞拍仿真通过。候选包中断后的备份与恢复通过 41 项断言 |
| PLC HMI 回归 | 候选包检查确认 PLC HMI 不含 FlyScan 设备程序集。使用临时 MySQL 和 OPC UA 回环通过 95 项断言 |

实机验收暂缓。

## 复跑

在交互式 Windows 会话中准备本机 NuGet 缓存、.NET 8 Windows Desktop、Python 依赖和 MySQL Server 8。以下输出目录应为新目录。

```powershell
$nugetSource = Join-Path $env:USERPROFILE '.nuget/packages'
python -B tools/package_release_candidates.py --restore-source $nugetSource --output C:/Temp/Prism-device-candidates
python -B tools/verify_release_candidates.py --desktop --plc-opcua --flyscan-recovery --packages C:/Temp/Prism-device-candidates --output C:/Temp/Prism-device-verification --restore-source $nugetSource --mysql-bin 'C:/Program Files/MySQL/MySQL Server 8.0/bin'
```

结果写入复跑输出目录的 report.json，详细断言保存在各测试日志中。
