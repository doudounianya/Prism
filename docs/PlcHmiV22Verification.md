# PLC HMI InoProShop V2.2 离线验证

2026-12-04 在隔离 Windows 工作区复跑。使用 .NET SDK、本机 NuGet 缓存、回环 OPC UA、临时 MySQL 和 FlyScan 仿真。实机验收暂缓。

## 新点表适配

- 仓库模板中 PLC01 为文本「否」，OPC UA 端点指向回环，凭据引用为空，未使用的 Modbus IP 为占位符。18,103 条启用的映射均为只读。旧版测试工作簿与 `91652a3` 已发布的模板逐字节一致。
- 仓库模板和从当前符号导出重新生成的只读表各通过 16 项断言。两份工作簿的 ZIP 内部文件只有核心文档元数据不同。
- 校验覆盖模式与状态、IO、轴、气缸、报警、诊断分组和 14 班次的 168 个小时区间。验证了一维和二维 OPC UA 读取、产量滑动槽位更新以及旧点表兼容。
- 运行时与操作专项通过 78 项断言，覆盖独立停止、初始化、调试和维护请求，以及断线后原握手的处理。

## 轴与气缸控制

- 生成的联调点表在禁用 PLC01 时可加载，并通过内存中的启用配置校验。覆盖 32 个轴的绝对和相对位置 0～29 号槽位，以及使能成功和回原点完成的独立只读反馈。
- OPC UA 回环写入与读回通过 52 项断言，覆盖轴使能、回零、停止、点动、报警复位、位置运行和参数，以及气缸伸缩、复位、单作用、虚拟传感器和模拟时间。校验了轴位置 29 的写入对位置 28 的隔离。
- 气缸页读取实际 PLC 的状态、报警、线圈输出和动作次数。共享界面使用布尔参数选择，设备操作受手动调试与用户权限限制。

## 完整离线矩阵

以 `f47c32a` 为回退基线，从仅含本次两批改动的源码快照生成候选包。**29 项通过，0 项失败，0 项跳过**。PLC HMI 和 FlyScan 的发布包、共用界面和源文件指纹检查均通过。

| PLC HMI 回归 | 通过断言 |
| --- | ---: |
| 历史恢复与回退 | 58 |
| 桌面升级与回退 | 371 |
| OPC UA 模式反馈、断线重连和停止握手 | 72 |
| 轴气缸查看、权限、修改和操作 | 265 |
| 调试开关、初始化和维护锁 | 141 |
| 启动、退出和重启 | 153 |

飞拍流程、共享页面、仿真发布包恢复及跨版本回退均通过。

## 重跑

在 Windows 工程根目录使用可访问的 InoProShop 符号导出。生成器的输出路径应是新文件。符号导出与生成的联调点表保存在本地。

```powershell
$symbols = 'C:/Temp/Template.Device.Application.xml'
$template = (Get-ChildItem 'Applications/PlcHmi/Company.PlcHmi.Shell/Config/PLC' -Filter '*.xlsx').FullName
python -B tools/generate_inoproshop_v22_bindings.py $symbols C:/Temp/v22-component-writes.xlsx --capacity-time-encoding plc-local --allow-component-writes
dotnet run --project tests/PlcHmi.History.Smoke/PlcHmi.History.Smoke.csproj -c Release -- inoproshop-v22 $template tests/Fixtures/LegacyPlcBindings.xlsx
dotnet run --project tests/PlcHmi.History.Smoke/PlcHmi.History.Smoke.csproj -c Release -- inoproshop-v22-component-writes C:/Temp/v22-component-writes.xlsx
dotnet run --project tests/Runtime.Smoke/Runtime.Smoke.csproj -c Release
```

两种候选包以及完整矩阵的复跑方式见 [发布候选与离线复跑](G6ReleaseCandidates.md)。
