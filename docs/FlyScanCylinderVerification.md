# FlyScan 气缸仿真与 PLC HMI 离线回归

2026-12-05 在隔离 Windows 工作区使用仿真控制卡、OPC UA 回环和临时 MySQL 验证。

## 双作用气缸仿真

- 飞拍设备服务通过 `IMotionController` 访问气缸 IO。仿真使用专用组 2，DI0／DI1 为缩回／伸出输入，DO0／DO1 为缩回／伸出线圈。正式机型可通过设备服务提供实际 IO 映射，当前发布包使用仿真映射。
- 公共气缸参数页显示原始 DI、方向输出、完成、耗时和报警。气缸按钮及参数提交同时检查手动调试、有效反馈和当前账号权限。编辑弹窗打开后，提交时会复核操作上下文。
- 到位确认要求目标输入持续达到设定的到位延时。虚拟传感器开启时，用上位机的模拟时间产生到位，页面仍显示独立的原始 DI。可在仿真诊断中关闭「仿真气缸到位输入」复现不到位。
- 功能块互锁双向输出，完成或超时后撤销线圈。权限或反馈失效时终止待完成动作。断线恢复时重新确认线圈关闭，报警需显式复位。超时会在气缸页显示方向原因，并作为 `CYLINDER` 写入飞拍实时报警与历史。
- 本轮覆盖双作用气缸。到位延时、超时、模拟时间和虚拟传感器选项写入仿真数据目录中的 `cylinder-settings.json`。重启恢复参数，线圈保持关闭。无效配置提示并使用默认值，保存失败时继续使用当前参数。

## 气缸功能块首次接入离线结果

统一离线入口 **24 项全部通过**。两种产品均通过构建、包清单和架构检查。

| 检查 | 结果 |
| --- | --- |
| FlyScan 桌面仿真 | 133 项断言通过。覆盖气缸双向动作、互锁、到位延时、虚拟传感器、超时和复位、断线恢复与权限 |
| FlyScan 发布包恢复与历史复读 | 41 项断言通过 |
| PLC HMI OPC UA 回环、IO 重连、停止握手和账号操作 | 95 项断言通过 |
| PLC HMI 轴和气缸参数权限 | 265 项断言通过 |
| PLC HMI 调试、初始化和维护锁 | 141 项断言通过 |
| PLC HMI 启动、托盘、退出与重启 | 153 项断言通过 |

实机验收暂缓。

## 仿真参数保存复测

选择的 **22 项离线检查最终全部通过**。桌面仿真通过 138 项断言，验证保存、重启恢复、失效编辑拒绝、无效文件回退和写入失败。飞拍发布包恢复及复读通过 42 项断言，包含以预置气缸配置重新打开发布包。PLC HMI 回环和参数权限分别通过 95、265 项断言。首次回环测试在 PLC02 的 DI 显示断言上超时。同一 PLC HMI 候选包使用新的隔离夹具单独复跑后通过。

本次复测使用下方命令，省略 `--plc-mode-operations` 和 `--plc-lifecycle` 两个选项。

## 复跑

在交互式 Windows 会话准备 .NET 8 Windows Desktop、本机 NuGet 缓存、Python 依赖和 MySQL Server 8。以下输出目录应为新目录。

```powershell
$nugetSource = Join-Path $env:USERPROFILE '.nuget/packages'
python -B tools/package_release_candidates.py --restore-source $nugetSource --output C:/Temp/PrismCylinderCandidates
python -B tools/verify_release_candidates.py --desktop --flyscan-recovery --plc-opcua --plc-parameters --plc-mode-operations --plc-lifecycle --packages C:/Temp/PrismCylinderCandidates --output C:/Temp/PrismCylinderVerification --restore-source $nugetSource --mysql-bin 'C:/Program Files/MySQL/MySQL Server 8.0/bin'
```

统一入口生成 `report.json`，气缸断言见 `SharedControlPages.Smoke.log`。
