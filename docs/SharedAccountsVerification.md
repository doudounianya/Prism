# 公共账号界面与 Applications/Shared 离线验证

2026-12-05 在隔离 Windows 工作区验证。以 `9a83b5e` 为基线，仅加入公共账号界面提取、`Applications/Shared` 迁移及其测试。

## 验证范围

- `Company.Hmi.Contracts` 和 `Company.Hmi.Presentation` 移入 `Applications/Shared`。主解决方案、PLC HMI 专用解决方案和各引用项目均采用新路径，公共程序集名称保持一致。
- 启动登录、工作台登录、修改密码和用户管理由公共 WPF 项目提供。PLC HMI 的 Prism 模块绑定现有 ViewModel 和权限策略。FlyScan 仿真验证四个视图均能加载。
- PLC HMI 使用新候选包、临时 MySQL 和回环 OPC UA，验证登录与注销、原密码校验、改密后重新登录、创建用户、重置密码和删除用户。

## 结果

统一离线入口选择的 **20 项检查全部通过**。发布包和验证工作区的发布输入指纹一致，SHA-256 为 `2b5680eab42a36f40b0c33c55088b8fb7aedeaa00b8a4b710bf628a6c1d9c76a`。

| 检查 | 结果 |
| --- | --- |
| 解决方案构建 | 主解决方案的 Debug、Release、FlyScanDebug 及 PLC HMI 专用解决方案的 Release 均通过 |
| 项目分层 | 检查 26 个项目和 16 个后台库，0 项依赖违规 |
| 打包 | PLC HMI 发布候选包与 FlyScan 仿真包校验通过，两个包的公共界面程序集 SHA-256 一致 |
| FlyScan 公共页面 | `SharedControlPages.Smoke` 加载四个账号视图并通过共享页面回归 |
| PLC HMI 桌面 | OPC UA 回环共通过 94 项断言，覆盖登录、改密、用户管理、模式反馈、IO 重连和停止握手。改密前的密码及已删除账号均无法登录 |

实机验收暂缓。

## 复跑

在交互式 Windows 会话中准备 .NET SDK、.NET 8 Windows Desktop、本机 NuGet 缓存、Python 依赖和 MySQL Server 8。以下输出目录应为新目录。

```powershell
$nugetSource = Join-Path $env:USERPROFILE '.nuget/packages'
dotnet build Applications/PlcHmi/PlcHmi.sln -c Release -m:1 -p:SkipPlcHmiConfigurationSeed=true -p:NuGetAudit=false "-p:RestoreSources=$nugetSource"
python -B tools/package_release_candidates.py --restore-source $nugetSource --output C:/Temp/PrismSharedCandidates
python -B tools/verify_release_candidates.py --desktop --plc-opcua --packages C:/Temp/PrismSharedCandidates --output C:/Temp/PrismSharedVerification --restore-source $nugetSource --mysql-bin 'C:/Program Files/MySQL/MySQL Server 8.0/bin'
```

统一入口将构建、包检查和测试结果写入 `report.json`，账号操作明细写入 `plc-opcua/opcua.log`。
