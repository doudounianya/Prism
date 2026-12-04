# PLC HMI

打开 `PlcHmi.sln`，启动项目选择 `Company.Shell`。

| 项目 | 职责 |
| --- | --- |
| `Company.Shell` | 公共应用入口。PLC HMI 的窗口、主题、托盘、关闭流程和模块目录发现源码位于本应用的 `Company.PlcHmi.Shell` 目录 |
| `Company.PlcHmi.Composition` | 平台服务、数据库、PLC 后台和历史存储的 Prism 装配入口 |
| `Company.PlcHmi.Startup` | PLC 应用初始化模块，编排启动与界面准备 |
| `Company.PlcHmi.Main` | 设备监控、模式控制、IO、参数、报警、生产数据及操作日志 |
| `Company.PlcHmi.Persistence` | PLC 历史存储、查询和事务检查点 |
| `Company.PlcHmi.Plc` | PLC 连接、采集、重连、写入及持久化相关服务 |
| `Company.PlcHmi.Login` | 认证、账户维护、会话实现及访问服务 |
| `Company.PlcHmi.Menu` | 菜单及导航 |
| `Company.PlcHmi.Configuration` | 软件配置和系统设置 |
| `Company.PlcHmi.Shared` | PLC 契约、运行状态、历史/产能模型、导航名及 PLC 授权联锁 |

通用账户/角色、会话、授权、软件配置和事件契约位于 `../../Framework/Company.Platform.Shared`，实现位于 `Company.Platform.Services`。HMI 专用的 `IUserAccessService`、页面规则、维护与调试条件位于本应用共享项目；Login/Services/UserAccessService 仅适配公共授权服务。PlcHmiPlatformModule 在登录模块之前注册公共单例、HMI 策略与旧密文保护用途。

维护上锁、调试授权、手动初始化按下/松开、断线重连及报警/产能/操作历史仍使用迁移前实现。没有改动现场 PLC 标签、扫描配置和角色权限条件。

`ConfigurationProfiles/Debug` 和 `ConfigurationProfiles/Release` 是各自运行配置的迁移快照；应用运行时使用宿主输出目录下的 `Config`。启动前确认使用的构建配置，避免误把另一套现场绑定当作当前绑定。

本次迁移保留原目录和压缩备份，详情见根目录 `MigrationReport.md`。

PLC 存储契约在 `Company.PlcHmi.Shared/Persistence`，实现与原有 SQL 脚本在 `Company.PlcHmi.Persistence`；公共账户数据库接口在 `Framework/Company.Database/Accounts`。重构未执行现场数据库迁移。

Shared、Plc 和 Persistence 均已移除桌面框架依赖。原 PlcHmiPlcModule、PlcHmiPersistenceModule 等类型移至 Composition，命名空间和模块名称保留。后台初始化扫描后台程序集，初始化时机和顺序保持不变。构建会将旧 Modules 中的数据库、PLC 和持久化模块副本迁至 RetiredModules，并从 PLC HMI 输出清除旧运动卡产物。

## InoProShop V2.2 PLC 接入

[标准启动点表](Company.PlcHmi.Shell/Config/PLC/CRT_HMI_PLC变量绑定配置.xlsx)包含 IO、轴、气缸、报警和 14 班次产能。仓库模板中的设备均停用，已映射点位均为只读。PLC 地址逐字采用导出名称，例如 `IO.st_HMI_DI[0].abIndex`、`Axis.st_AxisD[0].lrActPos`、`Axis.st_AxisP[0].alrAbsPos`、`Cylinder.st_CylinderP[0].tRetTimeAt`。HMI 的逻辑标识继续用于页面绑定及既有权限策略。

在 Windows 上从解决方案根目录生成新点表。生成器使用 `openpyxl`，根据符号导出校验字段类型和数组边界，并写入一个新文件。

```powershell
python -B tools/generate_inoproshop_v22_bindings.py $exportXml export-v22.xlsx --capacity-time-encoding plc-local
```

现场 AC810 的 `DATE_AND_TIME` 表示北京时间墙上值，虽然 OPC UA 将值标为 UTC。此控制器使用 `plc-local`。如果其他服务器实际返回 UTC 日期或 Unix 秒，可以分别选择 `utc` 或 `unix-seconds`。HMI 采用北京时间 08:00 和 20:00 作为交班边界。新版按班次开始时间推导 12 个一小时区间，小时产量读取 `audShiftHour[班次,小时]` 的标量元素节点。

标准启动读取输出目录的 `Config/PLC/CRT_HMI_PLC变量绑定配置.xlsx`。本机 Debug 可通过被 Git 忽略的 `ConfigurationProfiles/Debug/PLC` 提供现场点表，生成时补齐输出目录中的缺失文件。在单独进程中可用 `CRT_HMI_PLC_BINDINGS` 指定其他点表进行验收。启用 PLC01 前应通过现场 OPC UA 只读浏览确认命名空间、节点标识、日期类型及 `aeShift` 的类型。

轴和气缸联调可生成包含写入绑定的点表。PLC01 默认停用，模式控制反馈保持只读。在现场 Debug 点表启用对应设备，并将该次启动的 `CRT_HMI_PLC_WRITES` 设为 `1`。操作仍要求已授权用户、PLC 手动模式／调试状态、调试反馈有效且急停未触发。

```powershell
python -B tools/generate_inoproshop_v22_bindings.py $exportXml component-writes.xlsx --capacity-time-encoding plc-local --allow-component-writes
dotnet run --project tests/PlcHmi.History.Smoke/PlcHmi.History.Smoke.csproj -- inoproshop-v22-component-writes component-writes.xlsx
```

轴的绝对、相对位置参数和运行位采用单元素节点，覆盖每轴 0～29 号位置。气缸方向操作先清相反命令再置位，时间参数使用 PLC 导出中的 `DINT` 毫秒值并保留点表限值。

气缸页显示 PLC 的状态、报警、线圈输出和累计动作次数。启用虚拟传感器时，到位来源标记为定时模拟，输入灯仍显示原始传感器。单作用、虚拟传感器和两个模拟时间参数遵循同一手动调试权限。发布点表只读时，也可以查看这些设置。

诊断入口位于「工艺参数 → W01.P01 → Diagnostics」。按阶段查看龙门、EtherCAT、RTC、TCP 客户端／服务端和 UDP 运行数据。

新版模式与请求的 PLC 声明、字段方向、实机只读核对及写入验收条件见 [V2.2 模式接口](../../examples/PLC/InoProShopV22-MachineState.md)。支持按导出的符号生成单独的写入点表。模式和状态从 `System.st_ModeStatusD.eMode`、`System.st_ModeStatusD.eStatus` 采集。仓库点表中的设备默认停用，模式反馈点位为只读。

可离线复跑点表加载、标量元素和二维范围读取、14 班次投影、班次轮转和诊断目录验证。此检查在内存构造采样帧。

```powershell
$legacy = 'tests/Fixtures/LegacyPlcBindings.xlsx'
$v22 = 'Applications/PlcHmi/Company.PlcHmi.Shell/Config/PLC/CRT_HMI_PLC变量绑定配置.xlsx'
dotnet run --project tests/PlcHmi.History.Smoke/PlcHmi.History.Smoke.csproj -- inoproshop-v22 $v22 $legacy
```

`LegacyPlcBindings.xlsx` 是生成器和旧版离线回归仍使用的测试输入。它随测试源码维护。
