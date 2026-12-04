# PLC HMI 与 FlyScan 依赖拆分验证

2026-12-04 在隔离 Windows 工作区验证。PLC HMI 使用回环 OPC UA 和临时 MySQL，FlyScan 使用仿真运动卡。实机验收待进行。

## 产品边界

- PLC HMI 的 Prism 装配覆盖平台服务、数据库、PLC 后台及历史持久化。移除了运动卡模块注册、退出适配器和对控制卡项目的引用。
- `Company.Shell` 继续按构建配置选择产品。PLC HMI 的独立解决方案和构建配置排除了运动控制项目。FlyScan 仍由 `SimulatedMachine` 创建和释放仿真驱动。
- PLC HMI 构建会清理旧输出中的运动卡产物。发布包检查拒绝运动卡和原生 SDK。历史回退工装只在显式提供的旧版基线和回退副本中接受历史包的四个运动依赖文件，并从原包解析依赖。

## 开发工作区验证

本地 PLC HMI Debug、Release 和 FlyScanDebug x64 构建通过。核对 PLC HMI 输出中的六个 Prism 模块、OPC UA 程序集和依赖清单。Debug、Release 运行配置及启动配置共 9 份文件的 SHA-256 在构建前后相同。

统一离线入口与针对性复跑合计 29 项通过。首次复跑发现旧包依赖解析及模式测试的调试请求别名检查有缺口。修正后，历史恢复与回退通过 58 项断言，桌面升级与回退通过 371 项，模式操作通过 141 项，启停与重启通过 153 项。

## 提交版复跑

以 `91652a3` 为基线，从本次暂存内容重新构建和打包。完整离线入口 **29 项通过，0 项失败，0 项跳过**。独立 PLC HMI Debug 构建通过，和完整矩阵中的 Debug、Release 一样，只有既有警告。

| 候选包 | 基线文件数 | 当前文件数 | 边界核对 |
| --- | ---: | ---: | --- |
| PLC HMI | 137 | 133 | 移除了 3 个运动控制程序集和 1 个汇川原生库，保留 6 个运行时 Prism 模块 |
| FlyScan 仿真 | 50 | 50 | 包含公共运动库和仿真驱动 |

文件数不含包清单。两包的发布输入指纹和共用界面程序集一致性检查通过。架构检查扫描了 26 个项目，发现 0 项依赖违规。飞拍流程、共享页面、发布包恢复及跨版本回退均通过。

| PLC HMI 回归 | 通过断言 |
| --- | ---: |
| 历史恢复与回退 | 58 |
| 桌面升级与回退 | 371 |
| OPC UA 模式反馈、IO 断线重连和停止握手 | 72 |
| 轴与气缸参数权限 | 211 |
| 调试开关、初始化和维护锁 | 141 |
| 启动、退出和重启 | 153 |

## 复跑方式

用 `91652a3` 生成基线包，用待验证版本生成当前候选包。在交互式 Windows 会话中准备本机 NuGet 缓存、MySQL Server 8 和 Python `openpyxl`。以下命令从当前候选源码目录运行，两个输出目录应为新目录。

```powershell
$nugetSource = Join-Path $env:USERPROFILE '.nuget/packages'
python tools/package_release_candidates.py --restore-source $nugetSource --output C:/Temp/PrismBoundaryCandidates
python tools/verify_release_candidates.py --full-offline --packages C:/Temp/PrismBoundaryCandidates --baseline-packages C:/Temp/PrismBoundaryBaseline --output C:/Temp/PrismBoundaryVerification --restore-source $nugetSource --mysql-bin 'C:/Program Files/MySQL/MySQL Server 8.0/bin'
```

复跑结果写入 `report.json`。候选包和基线包的生成说明见 [发布候选与离线复跑](G6ReleaseCandidates.md)。
