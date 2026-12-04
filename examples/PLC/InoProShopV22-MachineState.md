# InoProShop V2.2 模式控制接口

## PLC 符号

InoProShop 已在 `System` GVL 中导出 `st_ModeStatusD : ST_ModeStatus`。PLC 通过 `FB_ModeStatus` 更新状态反馈，HMI 按只读点位读取。导出中的 `E_Mode` 和 `E_Status` 底层类型均为 `INT`。

如需另行启用 HMI 操作，可定义独立的请求结构。

```iecst
TYPE ST_HmiRequest_Data :
STRUCT
    bStop        : BOOL; // 停止请求 / Stop request
    bDebug       : BOOL; // 调试请求 / Debug request
    bInit        : BOOL; // 初始化请求 / Initialize request
    bMaintenance : BOOL; // 维护请求 / Maintenance request
END_STRUCT
END_TYPE
```

```iecst
VAR_GLOBAL
    st_HmiRequest    : ST_HmiRequest_Data;   // 上位机操作请求 / HMI operation requests
END_VAR
```

将请求实例放在 `Unit` GVL 中。PLC 使用自己的物理输入和授权条件处理请求。停止反馈 `bButtonStop` 应报告物理停止或 HMI 停止被接纳后的有效停止输入。HMI 松开时只清除它自己的 `bStop`。PLC 对短时请求和调试保持位负责通讯丢失后的处理。维护上锁继续由人员锁管理，通讯丢失不能解除已生效的维护锁。

| PLC 字段 | 方向 | 行为 |
|---|---|---|
| `System.st_ModeStatusD.eMode` | PLC → HMI | 手动 0，维护 10，自动 20 |
| `System.st_ModeStatusD.eStatus` | PLC → HMI | 停止 0，故障 10，暂停 20，调试 30，初始化 40，运行 50，维护 60，急停 70 |
| `bButtonSelector`、`bButtonStart`、`bButtonPause`、`bButtonStop` | PLC → HMI | 旋钮和按钮的实时反馈 |
| `bButtonDebug`、`bButtonInit`、`bButtonMaintenance` | PLC → HMI | 当前有效命令反馈，实际是否进入相应状态以 `eStatus` 为准 |
| `bSignalInitDone`、`bSignalPause`、`bSignalFault`、`bSignalRunMatch`、`bSignalEStop` | PLC → HMI | 初始化完成、暂停、故障、运行条件、急停。急停 TRUE 为已触发 |
| `st_HmiRequest.bStop`、`bInit` | HMI → PLC | Bool，按下置位，松开清零 |
| `st_HmiRequest.bDebug` | HMI → PLC | Bool，保持 TRUE 进入调试，退出时清零 |
| `st_HmiRequest.bMaintenance` | HMI → PLC | Bool，人员锁流程进入／退出。退出后由有效反馈确认 |

PLC 工程当前未定义复位按钮和单次任务完成的统一反馈，本接口保留对应 HMI 项为未知。

## 点表和验收

启用正式写入前，将新导出交给 `generate_inoproshop_v22_bindings.py`，使用 `--allow-plc-writes` 生成独立点表。工具会校验模式字段和独立请求区。新点表中的设备依旧停用，便于先核对端点、类型、联锁与 PLC 端通讯丢失行为。

现场只读核对发现现有 PLC 已发布新版 IO、轴、气缸、报警、产能和诊断符号。小时产量整块返回 14 × 12 的 UInt32 矩阵。服务器拒绝该矩阵的 `IndexRange`。逐点核对了 168 个小时元素及 32 个诊断点，156 个历史小时的元素值与矩阵一致。14 个班次覆盖 08:00／20:00 交接边界。班次枚举回读为 Int16，`DATE_AND_TIME` 按北京时间解释。

当前符号导出已包含 `System.st_ModeStatusD`，尚未包含 `Unit.st_HmiRequest`。模式控制页打开后订阅模式、状态和布尔反馈，顶部状态栏使用同一批采集值。
