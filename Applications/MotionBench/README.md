# 两轴运动测试台

在解决方案里选 `MotionBenchDebug` 或 `MotionBenchRelease`，启动 `Company.Shell`。输出为 `Company.MotionBench.Shell.exe`。首次打开需手动点连接。默认使用 `Config/MotionBench.TwoAxis.json` 的两根仿真轴。

- 在「单轴测试」选择 X 或 Y，分别进行使能、回零、点动、绝对和相对定位。点动按住运行，松开后停止。
- 两轴使能、回零且停稳后，可以在「XY 直线插补」输入同一个终点并运行。两个坐标按配置中 `axes` 的顺序传给控制卡。页面显示两轴实际位置与坐标组状态。
- 「取消插补」用于撤销轨迹。「停止全部」同时停止单轴和插补。断开和退出前检查停止反馈。资源仍待释放时，可以重试退出。

## 汇川驱动配置

实机启动使用 `--inovance`。运行目录的 `Config` 下需提供两个本地文件。

| 文件 | 配置来源 |
| --- | --- |
| `MotionBench.Motion.local.json` | 从两轴仿真配置复制。按现场确认的轴号、总线、比例、软限位、速度、回零参数和空闲坐标系编号填写。核对后显式设置 `enabled` 和 `allowNativeHardware` 为 `true`。 |
| `MotionBench.Inovance.local.json` | 从 `MotionBench.Inovance.example.json` 复制。填写卡号。回零单位与二维插补协议分别现场核对后，才启用对应的确认项。 |

两轴测试台只使用通用运动库和公共轴参数页。业务配置随各自应用部署。FlyScan 可通过 `FlyScan.Station.local.json` 选择自身运动配置文件、三轴扫描组和旋转跟随关系。
