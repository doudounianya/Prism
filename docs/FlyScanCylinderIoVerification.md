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

## 汇川 EtherCAT DI／DO 接入

- 仿真和汇川气缸会话共用 `FlyScan.Cylinders.json` 的解析和点位模型。汇川会话先检查点位是否在配置的输入、输出组内，开卡时驱动再核对实际 EtherCAT IO 资源。每组 16 位，DO 单点写入索引为 `bank × 16 + bit`。同一气缸允许把 DI 和 DO 分别配置在不同分组。
- 飞拍设备项目持有气缸功能块。汇川装配项目提供 `InovanceCylinders.Open`，实机宿主传入现场运动配置、共用点位文件和各气缸的时间参数。该入口独占控制卡会话。宿主周期调用 `Tick(allowMotion)`，按编号读取反馈并提交伸出、缩回和复位请求。准入结果由宿主根据实时模式、权限和设备互锁提供。当前 FlyScan 桌面使用仿真装配。
- 配置点位首次读回有效且方向 DO 均为 OFF 时，会话才允许启动。EtherCAT 主站不在 OP 时，读取结果为未知并拒绝新的置位请求。停止和关闭会尝试撤销已配置的气缸输出。关闭需要读回全部气缸 DO 为 OFF，通信恢复后可重试。
- 实机装配使用经现场确认的映射和资源范围。样例点位用于离线复跑。验收还需核对现场接线、输出极性、到位传感器及负载行为，实机验收暂缓。

统一离线复跑新增 `FlyScan.Cylinders.Smoke`。它通过汇川驱动和模拟 SDK 重放两个气缸的操作，使用与桌面仿真相同的点位文件。单独重放可运行以下命令。

```powershell
dotnet run --project tests/FlyScan.Cylinders.Smoke/FlyScan.Cylinders.Smoke.csproj -c Release -- examples/Motion/FlyScan.Cylinders.json
```

### 双气缸仿真结果

2026-12-07 选定的 **24 项离线检查全部通过**。Debug、Release、FlyScanDebug 构建通过。两份候选包的源码指纹与验证报告一致。分层检查覆盖 28 个项目，零违规。

| 检查 | 结果 |
| --- | --- |
| 汇川驱动与模拟 SDK | 27 项断言通过。核对线圈索引、独立伸缩、异组 DI 到位、超时隔离、断线禁止置位及恢复后关闭 |
| FlyScan 桌面仿真 | 159 项断言通过。覆盖公共气缸页、双缸操作和报警、参数恢复及改点位后读取 |

### PLC HMI 离线回归结果

| 检查 | 通过断言 |
| --- | ---: |
| OPC UA 回环、模式反馈和 IO 重连、停止握手 | 95 |
| 轴、气缸参数和操作权限 | 265 |
| 调试、初始化和维护人员锁 | 141 |
| 托盘、断线、退出及重启 | 153 |

```powershell
$nugetSource = Join-Path $env:USERPROFILE '.nuget/packages'
python -B tools/package_release_candidates.py --restore-source $nugetSource --output C:/Temp/PrismInovanceCylinderCandidates
python -B tools/verify_release_candidates.py --desktop --plc-opcua --plc-parameters --plc-mode-operations --plc-lifecycle --packages C:/Temp/PrismInovanceCylinderCandidates --output C:/Temp/PrismInovanceCylinderVerification --restore-source $nugetSource --mysql-bin 'C:/Program Files/MySQL/MySQL Server 8.0/bin'
```

## 公共气缸参数页切换驱动

没有本机后端配置时默认仿真。仿真构建和含汇川驱动的构建均支持仿真。部署实机气缸调试功能时，单独发布包含汇川驱动的 FlyScan。

```powershell
dotnet publish Company.Shell/Company.Shell.csproj -c Release -p:CompanyProduct=FlyScan -p:FlyScanNativeCylinders=true --self-contained false -o C:/Temp/PrismFlyScanInovance
```

- 将[后端配置样例](../examples/Motion/FlyScan.CylinderBackend.example.json)复制到安装目录的 `Config/FlyScan.CylinderBackend.local.json`。填写现场卡号、Windows 气缸调试组 SID 及手动调试许可 DI 的 `bank`、`bit` 和 `activeLevel`，再将 `backend` 改为 `inovance`。
- `motionProfile` 指向安装目录 `Config` 中的现场运动配置，例如 `FlyScan.CylinderMotion.local.json`。该文件需要显式设置 `enabled` 和 `allowNativeHardware`，并提供现场轴、DI 和 DO 资源范围。两个驱动读取同名的 `Config/FlyScan.Cylinders.json`，现场点位须按接线确认。手动调试许可 DI 不能与任一到位 DI 重叠。
- 页面进入后可以只读查看。操作和调参同时依赖有效的现场手动调试许可 DI、有效的气缸反馈和启动应用的 Windows 用户令牌。变更 Windows 授权后，以相应账号重新登录并重启应用。实机气缸使用实际到位 DI，独立保存每缸延时参数。工作台顶栏标明当前启用的设备调试范围。
- 仿真包内没有汇川 SDK、本机后端配置或本机运动配置。启用汇川后，配置或开卡错误会提示启动失败。正常关闭窗口时先撤销气缸输出并确认 DO 读回，再释放会话。

### 公共气缸页验证

统一入口使用模拟 SDK 启动配置为汇川的 FlyScan 桌面宿主。测试从公共气缸参数页操作，核对模拟 SDK 中的输出和页面反馈。实机验收暂缓。

2026-12-07 统一复跑 **26 项通过，0 项失败，0 项未运行**。Debug、Release 和 FlyScanDebug 构建均通过。

| 检查 | 结果 |
| --- | --- |
| 汇川公共气缸页 | 15 项断言通过。覆盖默认仿真、显式选汇川、双缸到位与超时隔离、授权及许可撤销、参数分开保存、退出撤销线圈 |
| 汇川驱动与模拟 SDK | 27 项断言通过 |
| FlyScan 桌面仿真 | 159 项断言通过 |
| FlyScan 发布包恢复 | 42 项断言通过 |
| 含汇川驱动的发布构建 | 发布成功。发布目录包含汇川驱动和 x64 SDK，本机配置留在安装端 |

### PLC HMI 离线回归

| 检查 | 通过断言 |
| --- | ---: |
| OPC UA 模式反馈、IO 重连和停止握手 | 95 |
| 轴及气缸参数和操作权限 | 265 |
| 调试开关、初始化和维护人员锁 | 141 |
| 托盘、断线、退出和重启 | 153 |

```powershell
$nugetSource = Join-Path $env:USERPROFILE '.nuget/packages'
python -B tools/package_release_candidates.py --restore-source $nugetSource --output C:/Temp/PrismCylinderPageCandidates
python -B tools/verify_release_candidates.py --desktop --flyscan-recovery --plc-opcua --plc-parameters --plc-mode-operations --plc-lifecycle --packages C:/Temp/PrismCylinderPageCandidates --output C:/Temp/PrismCylinderPageVerification --restore-source $nugetSource --mysql-bin 'C:/Program Files/MySQL/MySQL Server 8.0/bin'
```

## 公共轴参数页和 IO 监控

- 在已配置的汇川会话上设置 `enableAxisAndIo: true`，即可把公共轴参数页和 IO 监控接到同一张卡。默认仿真。已有的实机气缸配置如果缺少该字段，轴和 IO 页继续用仿真。
- 轴列表、轴号、DI／DO 分组来自同一份现场运动配置。确认标准回零参数的轴单位、速度和加速度单位后，可显式设置 `homingAxisUnitsPerSecondConfirmed: true`。回原点完成以控制器读回为准。
- 使用现有手动调试许可 DI 和 Windows 授权组控制使能、回原点、按住点动和停止。松手、离开页面或撤销许可会停止原点动轴。关窗时检查未完成的轴停止和气缸输出，确认后释放会话。实机轴参数页提供手动调试，定位目标编辑留在仿真页。
- IO 监控显示当前汇川 DI／DO 分组，保持只读。通讯异常时当前位显示未知，详情保留最后一次有效值。飞拍流程和模式工作台继续使用仿真，实机验收暂缓。

### 双轴和 IO 模拟验证

| 检查 | 结果 |
| --- | --- |
| 汇川设备公共页面 | 36 项断言通过。双轴独立使能、回原点、正反点动、停止，松手和切页释放，撤销许可停止，DI／DO 读回及断线恢复，同时回归双气缸 |
| 汇川驱动与模拟 SDK | 27 项断言通过 |
| FlyScan 默认桌面仿真 | 159 项断言通过 |
| FlyScan 发布包恢复 | 42 项断言通过 |

使用模拟 SDK 从公共页面复跑。含汇川驱动的独立构建已完成发布检查。

### PLC HMI 离线回归

2026-12-07 统一离线复跑 **26 项通过，0 项失败，0 项未运行**。Debug、Release 和 FlyScanDebug 构建均通过。

| 检查 | 通过断言 |
| --- | ---: |
| OPC UA 模式反馈、IO 重连和停止握手 | 95 |
| 轴及气缸参数权限 | 265 |
| 调试开关、初始化和维护人员锁 | 141 |
| 托盘、断线、退出和重启 | 153 |

```powershell
$nugetSource = Join-Path $env:USERPROFILE '.nuget/packages'
python -B tools/package_release_candidates.py --restore-source $nugetSource --output C:/Temp/PrismAxisIoCandidates
python -B tools/verify_release_candidates.py --desktop --flyscan-recovery --plc-opcua --plc-parameters --plc-mode-operations --plc-lifecycle --packages C:/Temp/PrismAxisIoCandidates --output C:/Temp/PrismAxisIoVerification --restore-source $nugetSource --mysql-bin 'C:/Program Files/MySQL/MySQL Server 8.0/bin'
```
