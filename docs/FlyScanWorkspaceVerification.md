# FlyScan 页面驻留与启动预热离线验证

2026-12-05 在隔离 Windows 工作区使用飞拍仿真、回环 OPC UA 和临时 MySQL 验证。

## 行为

- FlyScan 主导航和参数、报警、生产子页只切换可见性。切回页面时保留筛选草稿、当前子页、已查询结果和选中行。IO 和实时报警仍读取当前反馈，按信号标识恢复有效的选中行。
- 首帧之后，WPF 在低优先级逐页完成隐藏布局，历史数据使用独立的 SQLite 只读连接后台预读。预热不切换到其他页面，也不显示加载窗口。
- 首次打开历史页会使用与当前数据版本一致的预读结果。提前打开或数据发生变化时走原有查询入口。切回历史页保留原结果，点击查询或下钻时更新内容。

## 离线结果

统一离线入口选择的 **24 项检查全部通过**。PLC HMI 与 FlyScan 构建和打包通过，架构检查无依赖违规。

| 检查 | 结果 |
| --- | --- |
| FlyScan 桌面仿真 | 100 项断言通过。设备监控先显示，预读和隐藏布局在首开前完成。往返切页保留报警筛选和选中行、生产子页与日期、日志筛选及 IO 通道 |
| 飞拍候选包恢复及历史复读 | 41 项断言通过 |
| PLC HMI 回环、重连、停止握手及账号操作 | 95 项断言通过 |
| PLC HMI 轴和气缸参数权限 | 265 项断言通过 |
| PLC HMI 调试、初始化和维护锁 | 141 项断言通过 |
| PLC HMI 托盘、退出和重启 | 153 项断言通过 |

实机验收暂缓。

## 复跑

在交互式 Windows 会话准备 .NET 8 Windows Desktop、本机 NuGet 缓存、Python 依赖和 MySQL Server 8。以下输出目录应为新目录。

```powershell
$nugetSource = Join-Path $env:USERPROFILE '.nuget/packages'
python -B tools/package_release_candidates.py --restore-source $nugetSource --output C:/Temp/PrismWorkspaceCandidates
python -B tools/verify_release_candidates.py --desktop --flyscan-recovery --plc-opcua --plc-parameters --plc-mode-operations --plc-lifecycle --packages C:/Temp/PrismWorkspaceCandidates --output C:/Temp/PrismWorkspaceVerification --restore-source $nugetSource --mysql-bin 'C:/Program Files/MySQL/MySQL Server 8.0/bin'
```

统一入口会将结果写入 `report.json`。飞拍首开和往返切页的断言见 `SharedControlPages.Smoke.log`。
