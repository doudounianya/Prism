# 两轴插补、MotionBench 与 FlyScan 工位配置离线验证

验证日期为 2026 年 12 月 7 日。实机验收待进行。测试台未传入 `--inovance` 时使用仿真，汇川调用路径用模拟 SDK 验证。

## 工程内的完整离线验证

在本地完整工程执行发布包构建和统一离线复跑，33 项通过，0 项失败，0 项跳过。源快照包含 553 个文件，SHA-256 为 `ffb0b1f5eb9e0e31cce6385048796d88417e3b5367bca4a7e5d72cc54c75f0b7`。

| 范围 | 已验证行为 |
| --- | --- |
| MotionBench WPF | 从仿真连接，通过公共轴参数页分别使能和回零。XY 到位后显示两轴实际位置，停稳确认后关闭窗口。 |
| 两轴仿真 | 独立点动和定位、两轴沿同一条线推进、软限位、插补占用、取消后重跑及关闭。 |
| 汇川模拟 SDK | 二维坐标系按配置顺序使用两个实际轴，第三槽传 `-1`。发送 `IMC_CrdLineXY` 并回读位置。坐标系释放失败后可以重试。 |
| FlyScan | 切换为重新命名的逻辑轴组和同步关系后，示教和两组扫描仍能完成。发布包恢复、升级与回退通过。 |
| PLC HMI | 历史恢复、OPC UA 回环、参数权限、模式操作和生命周期通过。桌面及回退用例在释放 Windows 单实例锁后串行复测，371 项断言通过。 |

## GitHub 基线复核

提交基于 `2f55039e`，沿用该基线的运动层文件结构和 PLC HMI／FlyScan 组件。前述 33 项结果来自本地完整工程。当前基线复跑的结果见下表。

| 检查 | 结果 |
| --- | --- |
| `MotionBenchRelease` 解决方案构建 | 通过，0 个警告和 0 个错误 |
| `FlyScanDebug` 解决方案构建 | 通过，0 个错误，保留 `Company.Core` 的既有可空警告 |
| FlyScan Release 宿主构建 | 通过，0 个警告和 0 个错误。输出包含工位配置 |
| PLC HMI `Debug` 解决方案构建 | 通过，0 个错误。编译器报告 39 条警告 |
| `Motion.Configuration.Smoke` | 92 项通过 |
| `FlyScan.Cylinders.Smoke` | 37 项通过 |
| `FlyScan.Workflow.Smoke` | 193 项通过，含重新命名工位轴组及同步关系后的两组扫描 |
| `tools/verify_architecture.py` | 29 个项目、19 个后台库，0 处依赖违规 |
| `tests/test_verify_release_candidates.py` | 23 项通过，覆盖当前包必需工位配置及旧版回退兼容 |
| `tests/test_flyscan_h0.py` | 15 项通过 |

C# 项目目标为 .NET 8。基线的可执行测试在当前 Windows 验证环境使用 `DOTNET_ROLL_FORWARD=Major` 运行。本地配置由 `*.local.json` 提供，提交包含仿真及实机启用的配置样例。