# FlyScan 气缸 IO 配置与双气缸验证

2026-12-07 在隔离 Windows 工作区使用仿真控制卡、回环 OPC UA 和临时 MySQL 验证。

## 配置与操作

- FlyScan 从程序目录的 `Config/FlyScan.Cylinders.json` 读取气缸列表。每个气缸配置固定编号、名称、缩回输入、伸出输入、缩回输出和伸出输出。每个点位分别填写 `bank` 和 `bit`。部署样例见 [FlyScan.Cylinders.json](../examples/Motion/FlyScan.Cylinders.json)。
- 仿真组 0 和 1 用于扫描握手和通用 IO。气缸点位使用其他分组，位号为 0～15。清单拒绝重复编号、重复 DI、重复 DO 及越界配置。明确提供空清单时，气缸参数页显示待配置。
- 公共气缸参数页的选择器决定当前操作、反馈和调参目标。「仿真气缸到位输入」作用于当前选中的气缸。两个气缸各自维护动作、到位、报警、复位和参数。变更点位后重启加载。
- 气缸编号是参数文件和报警的稳定标识。编号 1 继续使用 `cylinder-settings.json` 和 `CYLINDER`，编号 2 使用 `cylinder-settings.02.json` 和 `CYLINDER.02`。调整列表顺序或点位时保留编号即可延续关联。

## 离线结果

最终选定的 **23 项离线检查全部通过**。构建、发布包清单和架构检查均通过。

| 检查 | 结果 |
| --- | --- |
| FlyScan 桌面仿真 | 159 项断言通过。验证双缸独立动作、反馈、报警、复位和参数，以及点位冲突拒绝和修改点位后的反馈 |
| FlyScan 发布包恢复与历史复读 | 42 项断言通过 |
| FlyScan 使用旧版候选包升级与回退 | 48 项断言通过 |
| PLC HMI 回环通信、IO 重连和账号回归 | 95 项断言通过 |
| PLC HMI 轴和气缸参数权限 | 265 项断言通过 |

首次离线运行在恢复夹具中遇到名称遮蔽错误。修正测试工具后，使用同一批候选包完成了离线复跑。

实机验收暂缓。

## 复跑

在交互式 Windows 会话准备 .NET 8 Windows Desktop、本机 NuGet 缓存、Python 依赖和 MySQL Server 8。旧版 FlyScan 候选包使用 `4301780` 生成，以下输出目录应为新目录。

```powershell
$nugetSource = Join-Path $env:USERPROFILE '.nuget/packages'
python -B tools/package_release_candidates.py --restore-source $nugetSource --output C:/Temp/PrismCylinderIoCandidates
python -B tools/verify_release_candidates.py --desktop --plc-opcua --plc-parameters --flyscan-recovery --flyscan-baseline C:/Temp/PrismCylinderBaseline/FlyScan-Simulation.zip --packages C:/Temp/PrismCylinderIoCandidates --output C:/Temp/PrismCylinderIoVerification --restore-source $nugetSource --mysql-bin 'C:/Program Files/MySQL/MySQL Server 8.0/bin'
```

统一入口生成 `report.json`，双气缸检查和点位校验见 `SharedControlPages.Smoke.log`。
