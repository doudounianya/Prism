# 分层与依赖约定

本工程采用同一进程内的模块化应用。WPF/Prism 负责桌面界面和装配，硬件、PLC 后台、存储实现不依赖桌面运行时。PLC HMI、FlyScan 和两轴测试台经由同一 WPF 项目 `Company.Shell` 构建，各自的应用装配和桌面源码留在 `Applications` 内。

## 当前项目职责

| 层次 | 项目 | 允许依赖 |
| --- | --- | --- |
| 基础设施与契约 | Company.Core、Company.Logger、Company.Database、Company.Platform.Shared | .NET、JSON、日志库；平台事件仅使用无界面的 Prism.Events |
| 公共平台服务 | Company.Platform.Services | 基础库、公共契约和账户存储契约；不依赖应用、ORM 或桌面框架 |
| 桌面适配 | Company.Desktop、Company.UI | 基础层、WPF、Prism、桌面控件库 |
| 设备能力及驱动 | Hardware 下全部项目 | 无界面的基础设施、硬件契约和厂商 SDK |
| PLC 应用契约 | Company.PlcHmi.Shared | 平台公共契约 |
| PLC 后台 | Company.PlcHmi.Plc、Company.PlcHmi.Persistence | 应用契约、基础设施、设备能力或存储适配 |
| 应用界面 | Main、Login、Menu、Configuration、Startup | 桌面适配、应用契约、相应应用服务 |
| PLC HMI 装配 | Company.PlcHmi.Composition | 桌面注册工具、PLC 后台、持久化、数据库及平台服务 |
| 宿主 | Company.Shell | WPF 入口与构建时产品选择。每个产物只引用选中产品的应用项目 |

依赖方向由引用决定。基础层不得引用 Hardware 或 Applications；Hardware 不得引用 Applications 或 Company.Shell；应用项目不得反向引用 Company.Shell；共享契约不得引用应用实现；后台项目不得经直接或间接引用获得 WPF/桌面项目。

## PLC HMI 与 FlyScan 的控制分层

两种产品共用设备操作页面和工作台顶栏 `WorkspaceHeader`。顶栏负责产品标题、导航承载、账号区和运行状态布局。PLC HMI 为顶栏提供 Prism 菜单、登录操作和 PLC 反馈，FlyScan 提供产品页签、仿真身份和运动卡反馈。公共页面用逻辑名称展示设备状态，并把操作意图交给当前产品。PLC HMI 通过 PLC 通讯读写，FlyScan 由上位机协调设备并调用运动控制卡。两个产品由 `Company.Shell` 根据产品配置装配和构建。

| 层 | 归属 | 职责 |
| --- | --- | --- |
| 公共界面 | `Applications/Shared/Company.Hmi.Presentation` | 设备监控、模式图、IO 监控、轴参数、气缸参数和账号界面。负责显示、输入、这一页的交互状态和错误提示。 |
| 页面契约 | `Applications/Shared/Company.Hmi.Contracts` | 定义视图所需的反馈、可操作状态和操作入口。现有 `IModeControlPage`、`IAxisParameterPage`、`ICylinderParameterPage`、`IIoMonitor` 对应四类页面。 |
| 产品页面适配 | `Applications/PlcHmi` 和 `Applications/FlyScan` | 实现页面契约。把选中的设备、轴、气缸和页面请求转换为产品服务使用的逻辑对象。把服务反馈转换为界面绑定数据。 |
| 产品运行与业务 | `Company.PlcHmi.Plc` 及 PLC HMI 应用服务、`Company.FlyScan.Runtime`、`Company.FlyScan.Device` | PLC HMI 管理点表、采集、重连、写入握手和权限，设备动作时序由 PLC 执行。FlyScan 管理控制卡会话、逻辑轴、IO、气缸功能块和设备状态，由 C# 编排示教、配方、机器人、视觉和扫描。 |
| 硬件能力与驱动 | `Hardware/Company.Hardware.PLC.*`、`Hardware/Company.Hardware.ControlCard.*` | 提供通讯、会话、快照和硬件操作。运动库通过 `IMotionController` 提供单轴、坐标、轨迹和数字 IO。专用能力按驱动实现和验证状态开放。 |

`Applications/Shared` 承载两种产品共用的应用界面和页面契约。公共界面引用页面契约和基础框架，两个产品分别实现契约并引用各自的设备接口。登录、改密、用户管理共用 WPF 视图，由各产品提供操作入口和权限策略。运行时由产品装配选择实现。公共页面只通过适配器发起操作，产品服务在执行前重新检查账户权限、设备模式、反馈有效性和资源占用。

```text
公共页面 → 页面契约 ← 产品页面适配
                         ├─ PLC HMI → PLC 应用服务 → OPC UA → PLC 程序
                         └─ FlyScan → 上位机设备服务 → 运动控制接口 → 仿真或厂商驱动
```

相关入口见[页面操作契约](Applications/Shared/Company.Hmi.Contracts/ControlPages.cs)、[只读 IO 契约](Applications/Shared/Company.Hmi.Contracts/IoMonitor.cs)和[运动控制器接口](Hardware/Company.Hardware.ControlCard/Contracts/IMotionController.cs)。

### FlyScan 项目目录

```text
Applications/FlyScan/
├─ Company.FlyScan.Device/     设备服务，只通过 IMotionController 访问设备
├─ Company.FlyScan.Runtime/    应用时序、设备状态、页面适配和仿真装配
└─ Company.FlyScan.Shell/      飞拍桌面源码，由公共入口 Company.Shell 编译
```

`Company.FlyScan.Device` 由 `Company.FlyScan.Runtime` 引用，设备项目只引用 `Company.Hardware.ControlCard`。运行层的仿真装配注入 `NoneControlCard`，页面通过已有的应用适配读取设备反馈。运动驱动项目仍位于 `Hardware`。解决方案的 `Applications/FlyScan` 下显示 Device 和 Runtime，飞拍构建配置编译这两个项目。

### 通用运动控制与两轴测试台

`Hardware/Company.Hardware.ControlCard` 按配置解析逻辑轴、物理轴与插补组。两轴组执行 XY 直线，三轴组沿用现有 XYZ 轨迹。设备专有能力由驱动实现和确认，例如汇川二维直线使用 `IMC_CrdLineXY`。

`Applications/MotionBench` 与 `FlyScan`、`PlcHmi` 同级。`Company.MotionBench.Runtime` 装配测试会话和公共轴参数页的数据绑定。桌面源码由 `Company.Shell` 的 `MotionBenchDebug` 或 `MotionBenchRelease` 编译。测试台独立配置两根轴和一组 XY 坐标，不引用飞拍运行层。

FlyScan 在 `FlyScan.Station.json` 指定自己的运动配置、三轴扫描组和 1:1 旋转跟随。仿真装配读取这三个绑定，示教、机器人到位、视觉 Ready 和位置触发仍由飞拍流程负责。

### FlyScan 控制卡准备和设备初始化

1. **启动控制卡会话。** FlyScan 读取设备配置，选择驱动，核对卡、总线和轴组映射，调用驱动开卡。需要下载控制卡配置或下发系统参数时，由对应厂商驱动执行和报告结果。上位机根据驱动结果及首次有效的轴和 IO 反馈判断设备层是否就绪。
2. **执行设备初始化。** 操作员从公共模式页发起初始化。PLC HMI 按既有握手向 PLC 提出请求。FlyScan 在上位机运行设备初始化流程，按产品配置完成回原点、必要的机构检查和就绪确认。工作台可分别显示「控制卡就绪」和「设备初始化完成」。
3. **管理运行与退出。** FlyScan 设备服务负责后台采集、手动请求与自动时序的协调、断线处置和退出收尾。界面消费反馈快照。停止和资源释放由设备服务根据有效反馈确认，重连后从新会话重新检查状态。

FlyScan 默认使用 `SimulatedMachine`。包含汇川驱动的 FlyScan 构建可通过本机配置打开独占 EtherCAT 会话。公共气缸页与显式启用的轴参数、IO 监控共用该会话。后台轮询轴和 DI／DO，页面读取快照。轴操作与气缸调参使用同一现场手动调试许可 DI 和 Windows 授权组。轴参数页提供使能、回原点、按住点动和停止，IO 监控只读显示板卡位值。飞拍流程和模式工作台仍使用仿真。 [公共轴参数页适配](Applications/FlyScan/Company.FlyScan.Runtime/FlyScanAxisPage.cs) · [汇川会话调度](Applications/FlyScan/Company.FlyScan.Runtime/NativeFlyScanWorkbench.cs)

### 轴回原点

公共轴参数页使用 `IAxisParameterPage` 提交回原点请求。PLC HMI 根据逻辑轴查点表，写入回原点请求，随后读取 PLC 的回原点完成反馈。FlyScan 根据逻辑轴找到控制卡上的轴，经设备服务调用 `IMotionController.HomeAxis`，随后通过轴状态读取回原点结果。

两个适配器都根据有效反馈发布命令接受、执行中、完成、失败或反馈未知。收到写入回执或运动卡接受指令时记录请求结果，回原点完成以独立反馈确认。通讯中断或反馈过期时，界面显示未知，后台根据当前会话和设备状态决定后续处置。

### IO 和气缸

- **IO 监控。** `IIoMonitor` 为两种产品提供 DI、DO、数据质量和更新时间。PLC HMI 读取 PLC 点表，FlyScan 读取控制卡快照。
- **输出控制。** FlyScan 通过设备服务执行允许手动操作的 DO。服务校验模式、权限、点位配置和占用。由气缸功能块或自动时序持有的输出，通过对应设备的操作入口请求。
- **气缸控制。** 公共气缸页通过 `ICylinderParameterPage` 发出伸出、缩回、复位等请求。PLC HMI 写入 PLC 气缸请求并读取 PLC 功能块的状态。FlyScan 的 `CylinderFunctionBlock` 由设备服务通过控制器契约访问 IO，在上位机处理双作用气缸的方向互锁、到位延时、超时与虚拟传感器。公共页面显示原始 DI、到位结果和到位来源。调试权限和反馈有效性由应用校验。 仿真的到位延时、超时、模拟时间和虚拟传感器选项按气缸编号保存在本机。修改点位后重启加载，参数和报警记录仍按原编号关联。

### 飞拍时序的接入点

飞拍自动流程调用同一套 FlyScan 设备服务，并按任务占用轴、轴组及 IO。机器人到位、视觉 Ready、示教配方和异常恢复由飞拍应用协调。连续插补及位置比较的执行由具备相应能力的控制器完成。页面通过进度和反馈观察流程，机型扩展可在 FlyScan 中添加专用页面或步骤。

离线验证从仿真环境检查页面反馈、手动调试权限、单轴和 IO，再覆盖气缸方向互锁、到位和超时。产品回归包括 PLC HMI 回环、FlyScan 仿真和两份独立发布包。实卡的配置下载、接线和动作反馈在现场验收。

## Company.Core 与 Company.Desktop

Company.Core 保留配置、缓存、JSON/文件工具、基础模型、语言契约以及无容器依赖的服务标记元数据，目标为 net8.0。

Company.Desktop 承载对话框、语言资源操作、PrismProvider、服务注册扩展及原 CoreModule。CoreModule 现在由桌面层扫描基础程序集和桌面程序集，确保配置、缓存、语言服务继续按原单例和初始化时机注册。

本轮保留移动类型的 Company.Core 命名空间，避免顺带改动现有界面、配置键及调用方。程序集边界已经变化：使用这些桌面类型的项目必须显式引用 Company.Desktop；仅引用 Company.Core 无法获得它们。新桌面 BAML 位于 Company.Desktop。后续新增桌面 API 使用 Company.Desktop 命名空间。

## 后台与装配

Company.PlcHmi.Composition 包含数据库、PLC 后台、持久化、公共平台服务四个 Prism 模块。PLC 注册扫描真实后台程序集。宿主通过 DirectoryModuleCatalog 发现装配程序集和五个独立界面模块，并显式加入 CoreModule。

运动控制库在 Hardware 下。飞拍仿真入口注册 SimulatedMachine，由它创建和释放仿真运动卡。MotionControllerFactory 可由使用方提供解析函数，在消费方按驱动复用实例。

重新编译 PLC HMI 时，构建会迁出旧 Modules 中的数据库、PLC 和持久化模块副本，并清理 PLC HMI 输出中的旧运动卡驱动与 SDK。PLC HMI 发布包按同一边界检查文件。

## 本轮保留的应用边界

PLC 的采集、重连、权限联锁、维护锁、报警和产能处理仍位于原应用。账户、会话、角色授权和登录偏好实现已提取至 Company.Platform.Services；PLC 条件通过应用策略注入。未新增工作流引擎或高级运动功能，密码摘要和数据库结构保持兼容。

操作请求和后台生命周期已统一：Company.Core.Runtime 提供无界面协调器；应用各服务在模块加载阶段登记启动与退出步骤。IPlcWriteService 的原便捷 API 统一委托 ExecuteAsync，由 PlcOperationPolicy 在入队及真正发送前复核权限、模式和原连接。退出先关新操作入口，处理本入口持有的原按住/调试请求，再收尾历史保存与 PLC 通讯。详见 [LifecycleOperations.md](LifecycleOperations.md)。

现有 PrismProvider 静态入口仅留在桌面层，供已有界面兼容使用；新后台代码通过构造参数接收依赖。现有事件语义保留。

## 校验

```powershell
python tools/verify_architecture.py
dotnet build PrismFramework.sln -c Debug -m:1
dotnet build PrismFramework.sln -c Release -m:1
dotnet build PrismFramework.sln -c FlyScanDebug -m:1
dotnet run --project tests/Headless.Smoke/Headless.Smoke.csproj
```

Directory.Build.props/targets 在编译时阻止后台项目启用 WPF/WinForms 或引用桌面包/装配项目。架构脚本进一步检查项目引用闭包、反向依赖、循环及 PLC HMI 的运动卡依赖；Headless.Smoke 在普通控制台中验证仿真运动、工厂生命周期及配置兼容，不加载 WPF 和厂商 SDK。更完整的本轮回归结果见 LayeringReport.md。
