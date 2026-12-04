"""Generate an optional PLC HMI workbook from the InoProShop V2.2 symbol export."""

import argparse
from collections import Counter
from copy import copy
from io import BytesIO
from pathlib import Path
import re
from xml.etree import ElementTree as ET

from openpyxl import load_workbook
from openpyxl.utils.cell import get_column_letter, range_boundaries


SYMBOL = "{http://www.3s-software.com/schemas/Symbolconfiguration.xsd}"
LEGACY_TEMPLATE = Path(__file__).resolve().parents[1] / "tests/Fixtures/LegacyPlcBindings.xlsx"
NATIVE_TYPES = {
    "BOOL": "Bool", "INT": "Int16", "UINT": "UInt16", "DINT": "Int32",
    "UDINT": "UInt32", "DWORD": "UInt32", "LREAL": "Double", "DATE_AND_TIME": "DateTime",
}

# Keys are the old worksheet member paths. Values retain the exported PLC names.
V22_MEMBERS = {
    "Axis.st_Axis": ("Axis.st_AxisD", {
        "st_Status.i_ActPos": "lrActPos", "st_Status.i_ActVel": "lrActVel", "st_Status.i_ActTrq": "lrActTrq",
        "st_Status.i_SetPos": "lrSetPos", "st_Status.i_SetVel": "lrSetVel", "st_Status.i_AxisState": "nAxisState",
        "st_Status.b_Power_Done": "bPowerDone", "st_Status.b_Home_OK": "bHomeOK", "st_Status.b_Error": "bError",
        "st_Status.i_ErrorID": "dwErrorID", "st_Status.b_P": "bP", "st_Status.b_N": "bN",
        "st_Status.b_Home": "bHome", "st_Status.b_Touch": "bTouch",
        "st_Action.b_Power_Execute": "bPowerExecute", "st_Action.b_Reset_Execute": "bResetExecute",
        "st_Action.b_Stop_Execute": "bStopExecute", "st_Action.b_Home_On": "bHomeOn",
        "st_Action.b_Halt_On": "bHaltOn", "st_Action.b_Forward_On": "bForwardOn",
        "st_Action.b_Backward_On": "bBackwardOn", "st_Action.b_MoveVelocity_On": "bMoveVelocityOn",
        "st_Action.b_MoveFeed_On": "bMoveFeedOn", "st_Action.b_Keep": "bKeep",
        "st_Action.b_Abs_On": "abAbsOn", "st_Action.b_Rel_On": "abRelOn",
        "st_AbsDone.b_Abs_Done": "abAbsDone", "st_AbsRecord.b_Abs_Done": "abAbsRecordDone",
        "st_Time.i_Abs": "adiAbs", "st_Time.i_Rel": "adiRel", "st_Time.i_MoveFeed": "diMoveFeed",
        "st_Time.i_Home": "diHome", "st_Alarm.i_Alarm": "uiAlarm", "st_Alarm.b_Alarm": "abAlarm",
    }),
    "Axis.st_Parameter_Axis": ("Axis.st_AxisP", {
        "i_Jerk": "lrJerk", "i_Stop_Dec": "lrStopDec", "i_Halt_Dec": "lrHaltDec",
        "i_Jog_Vel": "lrJogVel", "i_Jog_Acc": "lrJogAcc", "i_Jog_Dec": "lrJogDec",
        "i_Abs_Pos": "alrAbsPos", "i_Abs_Vel": "alrAbsVel", "i_Abs_Acc": "alrAbsAcc", "i_Abs_Dec": "alrAbsDec",
        "i_Rel_Pos": "alrRelPos", "i_Rel_Vel": "alrRelVel", "i_Rel_Acc": "alrRelAcc", "i_Rel_Dec": "alrRelDec",
        "i_Abs_Range": "lrAbsRange", "i_Move_Pos": "lrMovePos", "i_Move_Vel": "lrMoveVel",
        "i_Move_Acc": "lrMoveAcc", "i_Move_Dec": "lrMoveDec",
        "i_MoveFeed_Dis": "lrMoveFeedDis", "i_MoveFeed_Vel": "lrMoveFeedVel",
        "i_MoveVelocity_Acc": "lrMoveVelocityAcc", "i_MoveVelocity_Dec": "lrMoveVelocityDec",
        "i_MoveVelocity_VelH": "lrMoveVelocityVelH", "i_MoveVelocity_VelL": "lrMoveVelocityVelL",
        "i_MoveVelocity_Vel": "lrMoveVelocityVel",
    }),
    "Cylinder.st_Cylinder": ("Cylinder.st_CylinderD", {
        "st_Action.b_Forward_On": "bExtCmd", "st_Action.b_Backward_On": "bRetCmd",
        "st_Action.b_Reset_Execute": "bReset", "st_In.b_Forward_IO": "bExtSensor",
        "st_In.b_Backward_IO": "bRetSensor", "st_Status.b_Forward_OK": "bAtExt", "st_Status.b_Backward_OK": "bAtRet",
        "st_Time.i_Forward": "diExtTime", "st_Time.i_Backward": "diRetTime",
    }),
    "Cylinder.st_Parameter_Cylinder": ("Cylinder.st_CylinderP", {
        "i_Ok_Forward": "tExtTimeAt", "i_Ok_Backward": "tRetTimeAt",
        "i_Alarm_Forward": "tExtTimeOut", "i_Alarm_Backward": "tRetTimeOut",
    }),
    "IO.st_HMI_DI": ("IO.st_HMI_DI", {"b_Index": "abIndex"}),
    "IO.st_HMI_DO": ("IO.st_HMI_DO", {"b_Index": "abIndex"}),
}
MEMBER = re.compile(r"(?P<root>\w+\.\w+)(?:\[(?P<instance>\d+)\])?\.(?P<member>[\w.]+)")
CAPACITY_ROOT = "Capacity.st_CapacityD"
POSITION_PARAMETERS = {
    "alrAbsPos", "alrAbsVel", "alrAbsAcc", "alrAbsDec", "alrRelPos", "alrRelVel", "alrRelAcc", "alrRelDec",
}
POSITION_REQUESTS = {"abAbsOn", "abRelOn"}
POSITION_ARRAYS = POSITION_PARAMETERS | POSITION_REQUESTS | {"abAbsDone", "abAbsRecordDone", "adiAbs", "adiRel"}
COMPONENT_COMMANDS = {
    "Axis.st_AxisD": {
        "bPowerExecute", "bResetExecute", "bStopExecute", "bHomeOn", "bForwardOn", "bBackwardOn",
    } | POSITION_REQUESTS,
    "Cylinder.st_CylinderD": {"bExtCmd", "bRetCmd", "bReset"},
}
COMPONENT_PARAMETERS = {"Axis.st_AxisP", "Cylinder.st_CylinderP"}
CYLINDER_FEEDBACK = (
    ("Alarm", "bAlarm", "Bool", "气缸报警"),
    ("AlarmCode", "nCode", "Int16", "报警代码"),
    ("PlcState", "nState", "Int16", "PLC 状态"),
    ("Extend.Output", "bOutExt", "Bool", "伸出线圈输出"),
    ("Retract.Output", "bOutRet", "Bool", "缩回线圈输出"),
    ("ActionCount", "diActTimes", "Int32", "累计动作次数"),
)
CYLINDER_SETTINGS = (
    ("Parameters.SingleAct", "bSingleAct", "Bool", "单作用气缸"),
    ("Parameters.VirtualSensor", "bVirtualSensor", "Bool", "虚拟传感器"),
    ("Parameters.Extend.SimulationTime", "tSimExtTime", "Int32", "模拟伸出时间"),
    ("Parameters.Retract.SimulationTime", "tSimRetTime", "Int32", "模拟缩回时间"),
)
DIAGNOSTICS = {
    "Gantry": ("Axis.st_GantryD", ("bReady", "bHomeOK", "bBothPowerDone", "bStandstill", "lrGap", "uiAlarm")),
    "EtherCAT": ("System.st_EtherCatD", ("bConfigDone", "bAllSlavesOp", "bRecovering", "uiSlaveCount",
                                       "uiErrorCount", "uiFirstError", "uiRecoverCount", "uiAlarm", "bBusRestarted")),
    "RTC": ("System.st_RtcD", ("uiYear", "uiMonth", "uiDay", "uiHour", "uiMinute", "uiSecond", "bSetDone", "bSetErr")),
    "TcpClient": ("Network.st_TcpClientD", ("bConnectOn", "bSendExecute", "uiAlarm")),
    "TcpServer": ("Network.st_TcpServerD", ("bOpenListenOn", "bSendExecute", "uiAlarm")),
    "Udp": ("Network.st_UdpD", ("bOpenListenOn", "bSendExecute", "uiAlarm")),
}
MODE_DATA = "System.st_ModeStatusD"
MODE_REQUEST = "Unit.st_HmiRequest"
MODE_FEEDBACK = {
    "Mode": "eMode", "Status": "eStatus", "Action[0]": "bButtonSelector",
    "Action[1]": "bButtonStart", "Action[2]": "bButtonPause", "Action[3]": "bButtonStop",
    "Action[6]": "bButtonDebug", "Action[7]": "bButtonInit", "Action[8]": "bButtonMaintenance",
    "Signal[0]": "bSignalInitDone", "Signal[1]": "bSignalPause", "Signal[2]": "bSignalFault",
    "Signal[4]": "bSignalRunMatch", "Signal[5]": "bSignalEStop",
}
MODE_COMMANDS = {
    "Request.Stop": ("bStop", "握手请求"), "Request.Debug": ("bDebug", "保持请求"),
    "Request.Initialize": ("bInit", "握手请求"), "Request.Maintenance": ("bMaintenance", "保持请求"),
}


class ExportedSymbols:
    def __init__(self, path):
        root = ET.parse(path).getroot()
        self.types = {item.attrib["name"]: item for item in root.find(SYMBOL + "TypeList")}
        self.nodes = {}
        self.writable_roots = set()
        application = root.find(f"{SYMBOL}NodeList/{SYMBOL}Node[@name='Application']")
        for group in application.findall(SYMBOL + "Node"):
            for node in group.findall(SYMBOL + "Node"):
                if node.get("access") in ("Read", "ReadWrite"):
                    path = f"{group.attrib['name']}.{node.attrib['name']}"
                    self.nodes[path] = node.attrib["type"]
                    if node.get("access") == "ReadWrite":
                        self.writable_roots.add(path)

    def array_element(self, type_name, index):
        declaration = self.types[type_name]
        dimensions = declaration.findall(SYMBOL + "ArrayDim")
        indexes = index if isinstance(index, tuple) else (index,)
        if len(dimensions) != len(indexes):
            raise ValueError(f"PLC array {type_name}: incorrect index count")
        for dimension, value in zip(dimensions, indexes):
            first, last = int(dimension.attrib["minrange"]), int(dimension.attrib["maxrange"])
            if first != 0 or not isinstance(value, int) or not first <= value <= last:
                raise ValueError(f"PLC array {type_name}: invalid index {index}")
        return declaration.attrib["basetype"]

    def data_type(self, path, element_index):
        match = MEMBER.fullmatch(path)
        if match:
            structure = self.nodes[match["root"]]
            if match["instance"] is not None:
                structure = self.array_element(structure, int(match["instance"]))
            member = self.types[structure].find(f"{SYMBOL}UserDefElement[@iecname='{match['member']}']")
            if member is None:
                raise ValueError(f"PLC member is missing: {path}")
            type_name = member.attrib["type"]
        else:
            type_name = self.nodes[path]
        if element_index is not None:
            type_name = self.array_element(type_name, element_index)
        if self.types[type_name].get("typeclass") == "Enum":
            type_name = self.types[type_name].attrib["basetype"]
        return NATIVE_TYPES[self.types[type_name].attrib["iecname"]]


def table_rows(sheet):
    table, = sheet.tables.values()
    # Use the Excel table boundary, as the HMI loader does, to exclude footnotes.
    first_column, first_row, last_column, last_row = range_boundaries(table.ref)
    header = {cell.value: cell.column for cell in sheet[first_row][first_column - 1:last_column]}
    return header, range(first_row + 1, last_row + 1 - int(table.totalsRowCount or 0))


def grow_table(table, added):
    left, top, right, bottom = range_boundaries(table.ref)
    table.ref = f"{get_column_letter(left)}{top}:{get_column_letter(right)}{bottom + added}"
    if table.autoFilter is not None:
        table.autoFilter.ref = table.ref


def new_address(old_address):
    prefix, marker, path = str(old_address or "").partition(".Application.")
    if not marker or not prefix.startswith("s=|var|"):
        return None
    if path == "Alarm.b_Warn":
        return prefix + marker, path
    match = MEMBER.fullmatch(path)
    if match is None or match["instance"] is None or match["root"] not in V22_MEMBERS:
        return None
    new_root, members = V22_MEMBERS[match["root"]]
    member = members.get(match["member"])
    return (prefix + marker, f"{new_root}[{match['instance']}].{member}") if member else None


def bind_capacity(sheet, symbols, time_encoding):
    columns, rows = table_rows(sheet)
    rows = [row for row in rows
            if str(sheet.cell(row, columns["HMI变量标识"]).value).startswith("Capacity[0].Shift[")]
    if not rows:
        raise ValueError("Legacy capacity template has no shift bindings")
    namespace = sheet.cell(rows[0], columns["命名空间URI"]).value
    old_node = str(sheet.cell(rows[0], columns["节点标识"]).value or "")
    prefix, marker, _ = old_node.partition(".Application.")
    if not namespace or not marker or not prefix.startswith("s=|var|"):
        raise ValueError("Legacy capacity sheet has no OPC UA namespace or symbol prefix")
    points = []
    for slot in range(14):
        shift = f"Capacity[0].Shift[{slot}]"
        points.extend((f"{shift}.{role}", field, slot)
                      for role, field in (("Start", "adtShiftStart"), ("End", "adtShiftEnd"),
                                          ("Name", "aeShift"), ("Quantity", "audShiftTotal")))
        points.extend((f"{shift}.Hour[{hour}].Quantity", "audShiftHour", (slot, hour))
                      for hour in range(12))
    if len(points) > len(rows):
        raise ValueError("Capacity bindings exceed the legacy Excel table")
    device = sheet.cell(rows[0], columns["PLC编号"]).value
    for row in rows:
        for column in columns.values():
            sheet.cell(row, column).value = None
    for row, (logical_id, member, index) in zip(rows, points):
        path = f"{CAPACITY_ROOT}.{member}"
        data_type = symbols.data_type(path, index)
        notes = None
        if data_type == "DateTime":
            notes = {
                "plc-local": "TimeEncoding=PlcLocalDateTime;TimeZone=Asia/Shanghai",
                "utc": "TimeEncoding=UtcDateTime",
                "unix-seconds": "TimeEncoding=UnixSecondsUtc",
            }[time_encoding]
            if time_encoding == "unix-seconds":
                data_type = "UInt32"
        if isinstance(index, tuple):
            # Inovance publishes scalar element nodes but rejects IndexRange on this matrix.
            path += f"[{index[0]},{index[1]}]"
            indexes = None
        else:
            indexes = index
        values = {
            "启用": "是", "HMI变量标识": logical_id, "界面名称": member, "构件编号": "Capacity[0]",
            "PLC编号": device, "数据类型": data_type, "访问权限": "R", "采集组": "BG.Production",
            "比例": 1, "偏移": 0, "布尔取反": "否", "写入方式": "只读", "备注": notes,
            "命名空间URI": namespace, "节点标识": prefix + marker + path, "OPC UA数组索引": indexes,
        }
        for name, value in values.items():
            sheet.cell(row, columns[name]).value = value
    return len(points)


def extend_axis_positions(sheet, symbols, columns, rows):
    templates = {}
    for row in rows:
        def value(name):
            return sheet.cell(row, columns[name]).value

        if value("启用") != "是":
            continue
        member = value("节点标识").rsplit(".", 1)[-1]
        if member not in POSITION_ARRAYS:
            continue
        index = value("OPC UA数组索引")
        logical = value("HMI变量标识")
        marker = f"[{index}]"
        before, separator, after = logical[len(value("构件编号")):].partition(marker)
        if not separator:
            raise ValueError(f"Axis position has no matching logical index: {logical}")
        key = value("构件编号") + before + "[]" + after
        existing = templates.setdefault(key, {})
        if index in existing:
            raise ValueError(f"Duplicate axis position: {logical}")
        existing[index] = row

    table, = sheet.tables.values()
    left, top, right, bottom = range_boundaries(table.ref)
    if bottom != sheet.max_row or table.totalsRowCount:
        raise ValueError("Axis table must end at the last data row before adding position slots")
    added = 0
    for key, existing in templates.items():
        source = existing[max(existing)]
        node = sheet.cell(source, columns["节点标识"]).value
        path = node.partition(".Application.")[2]
        for index in sorted(set(range(30)) - existing.keys()):
            symbols.data_type(path, index)
            added += 1
            destination = bottom + added
            for column in range(left, right + 1):
                original = sheet.cell(source, column)
                new = sheet.cell(destination, column, original.value)
                new._style = copy(original._style)
            sheet.cell(destination, columns["HMI变量标识"], key.replace("[]", f"[{index}]"))
            sheet.cell(destination, columns["界面名称"], f"{node.rsplit('.', 1)[-1]}[{index}]")
            sheet.cell(destination, columns["OPC UA数组索引"], index)
            if sheet.cell(source, columns["位置编号"]).value is not None:
                sheet.cell(destination, columns["位置编号"], index)

    grow_table(table, added)
    return added


def bind_diagnostics(sheet, symbols, node_prefix, namespace, device):
    columns, rows = table_rows(sheet)
    table, = sheet.tables.values()
    if rows.stop - 1 != sheet.max_row or table.totalsRowCount:
        raise ValueError("Diagnostics require an appendable process-parameter table")
    inserted = 0
    for phase, (root, fields) in DIAGNOSTICS.items():
        for member in fields:
            path = f"{root}.{member}"
            row = rows.stop + inserted
            values = {
                "启用": "是", "HMI变量标识": f"W01.P01.Recipe.Diagnostics.{phase}.{member}",
                "界面名称": member, "构件编号": "Diagnostics", "PLC编号": device,
                "数据类型": symbols.data_type(path, None), "访问权限": "R", "采集组": "PAGE.Active",
                "比例": 1, "偏移": 0, "布尔取反": "否", "写入方式": "只读",
                "命名空间URI": namespace, "节点标识": node_prefix + path,
                "配方编号": "Diagnostics", "阶段": phase, "参数类别": "运行数据",
            }
            for name, value in values.items():
                sheet.cell(row, columns[name]).value = value
            inserted += 1
    grow_table(table, inserted)
    return inserted


def bind_mode(sheet, symbols, node_prefix, namespace, device, allow_writes):
    columns, rows = table_rows(sheet)
    table, = sheet.tables.values()
    existing = {sheet.cell(row, columns["HMI变量标识"]).value: row for row in rows}
    total = added = 0
    bindings = [(suffix, f"{MODE_DATA}.{member}", "R", "只读") for suffix, member in MODE_FEEDBACK.items()]
    if allow_writes:
        bindings += [(suffix, f"{MODE_REQUEST}.{member}", "W", mode)
                     for suffix, (member, mode) in MODE_COMMANDS.items()]
    for suffix, path, access, write_mode in bindings:
        logical_id = "UnitMode[0]." + suffix
        data_type = symbols.data_type(path, None)
        expected = {"Int16", "Int32"} if suffix in ("Mode", "Status") else {"Bool"}
        if data_type not in expected:
            raise ValueError(f"Mode binding type is invalid: {path}")
        row = existing.get(logical_id)
        if row is None:
            if rows.stop - 1 != sheet.max_row - added or table.totalsRowCount:
                raise ValueError("Mode control table must support appended request rows")
            row = rows.stop + added
            added += 1
        values = {
            "启用": "是", "HMI变量标识": logical_id, "界面名称": path.rsplit(".", 1)[-1],
            "构件编号": "UnitMode[0]", "PLC编号": device, "数据类型": data_type, "访问权限": access,
            "采集组": "PAGE.Active" if access == "R" else None,
            "比例": 1, "偏移": 0, "布尔取反": "否", "写入方式": write_mode,
            "命名空间URI": namespace, "节点标识": node_prefix + path, "OPC UA数组索引": None,
        }
        for name, value in values.items():
            sheet.cell(row, columns[name]).value = value
        total += 1
    if added:
        grow_table(table, added)
    return total


def bind_cylinder_fields(sheet, symbols, allow_writes):
    columns, rows = table_rows(sheet)
    table, = sheet.tables.values()
    if rows.stop - 1 != sheet.max_row or table.totalsRowCount:
        raise ValueError("Cylinder table must support appended feedback and settings rows")

    def read(row, column):
        return sheet.cell(row, columns[column]).value

    existing = {(read(row, "PLC编号"), read(row, "HMI变量标识")): row for row in rows}
    added = total = 0
    for row in rows:
        component = read(row, "构件编号")
        if read(row, "启用") != "是" or read(row, "HMI变量标识") != f"{component}.Extend.CommandFeedback":
            continue
        device = read(row, "PLC编号")
        prefix, _, path = read(row, "节点标识").partition(".Application.")
        match = MEMBER.fullmatch(path)
        if not match or match["root"] != "Cylinder.st_CylinderD" or match["instance"] is None:
            continue
        index = int(match["instance"])
        for root, fields, editable in (("Cylinder.st_CylinderD", CYLINDER_FEEDBACK, False),
                                       ("Cylinder.st_CylinderP", CYLINDER_SETTINGS, True)):
            if root not in symbols.nodes:
                continue
            writable = editable and allow_writes and root in symbols.writable_roots
            structure = symbols.types[symbols.array_element(symbols.nodes[root], index)]
            names = {member.attrib["iecname"] for member in structure.findall(SYMBOL + "UserDefElement")}
            for suffix, member, expected_type, label in fields:
                if member not in names:
                    continue
                path = f"{root}[{index}].{member}"
                if symbols.data_type(path, None) != expected_type:
                    raise ValueError(f"Cylinder binding type is invalid: {path}")
                logical_id = f"{component}.{suffix}"
                target = existing.get((device, logical_id))
                if target is None:
                    target = rows.stop + added
                    added += 1
                timed = suffix.endswith(".SimulationTime")
                cells = {
                    "启用": "是", "HMI变量标识": logical_id, "界面名称": label,
                    "构件编号": component, "PLC编号": device, "数据类型": expected_type,
                    "访问权限": "RW" if writable else "R", "采集组": "PAGE.Active",
                    "比例": 1, "偏移": 0, "布尔取反": "否", "写入方式": "参数暂存" if writable else "只读",
                    "命名空间URI": read(row, "命名空间URI"), "节点标识": f"{prefix}.Application.{path}",
                    "OPC UA数组索引": None, "单位": "ms" if timed else "次" if suffix == "ActionCount" else None,
                    "最小值": 0 if timed else None, "最大值": None,
                }
                for name, value in cells.items():
                    sheet.cell(target, columns[name]).value = value
                total += 1
    if added:
        grow_table(table, added)
    return total


def component_write_mode(symbols, member, access, mode):
    if member is None or member["root"] not in symbols.writable_roots:
        return None
    if access == "W" and mode in ("握手请求", "保持请求") and member["member"] in COMPONENT_COMMANDS.get(member["root"], ()):
        return ("W", mode)
    if member["root"] in COMPONENT_PARAMETERS and access == "RW" and mode == "参数暂存":
        return ("RW", mode)
    if member["root"] == "Axis.st_AxisP" and access == "R" and member["member"] in POSITION_PARAMETERS:
        return ("RW", "参数暂存")
    return None


def use_scalar_position_nodes(sheet, columns):
    # Keep the read alias and write alias on the same scalar element. A write
    # then touches one slot, with no whole-array read/modify/write.
    _, rows = table_rows(sheet)
    for row in rows:
        index = sheet.cell(row, columns["OPC UA数组索引"])
        if index.value is None:
            continue
        node = sheet.cell(row, columns["节点标识"])
        if str(node.value).rsplit(".", 1)[-1] in POSITION_PARAMETERS | POSITION_REQUESTS:
            node.value = f"{node.value}[{index.value}]"
            index.value = None


def generate(symbol_path, output, time_encoding, allow_writes=False, allow_component_writes=False):
    if output.exists():
        raise FileExistsError("Generate to a new file so the deployed or legacy workbook is preserved")
    symbols = ExportedSymbols(symbol_path)
    if allow_writes and (MODE_DATA not in symbols.nodes or MODE_REQUEST not in symbols.writable_roots):
        raise ValueError(f"PLC write generation requires exported {MODE_DATA} and writable {MODE_REQUEST}")
    component_writes = allow_writes or allow_component_writes
    if component_writes:
        missing = (COMPONENT_PARAMETERS | COMPONENT_COMMANDS.keys()) - symbols.writable_roots
        if missing:
            raise ValueError("PLC component write roots must be exported ReadWrite: " + ", ".join(sorted(missing)))
    counts = Counter()
    book = load_workbook(LEGACY_TEMPLATE)
    try:
        instructions = book["使用说明"]
        instructions["B34"] = "新版示例按北京时间08:00／20:00分班。产能跟随新版14班次数组，小时区间按班次开始时间推导。"
        access_note = ("本文件含轴、气缸及模式操作绑定。" if allow_writes else
                       "本文件含轴和气缸操作绑定，模式反馈为只读。" if component_writes else "映射点位均为只读。")
        instructions["B39"] = ("InoProShop V2.2 符号导出。设备默认停用。" + access_note +
                               "小时计数采用 OPC UA 元素节点 audShiftHour[班次,小时]。")
        devices = book["设备连接"]
        columns, rows = table_rows(devices)
        for row in rows:
            if devices.cell(row, columns["PLC编号"]).value:
                devices.cell(row, columns["启用"], "否")
                devices.cell(row, columns["协议"], "OpcUa")
                devices.cell(row, columns["变量Sheet后缀"], "_OpcUa")
        alarm = book["报警_OpcUa"]
        alarm_columns, alarm_rows = table_rows(alarm)
        first_alarm = alarm_rows.start
        namespace = alarm.cell(first_alarm, alarm_columns["命名空间URI"]).value
        device = alarm.cell(first_alarm, alarm_columns["PLC编号"]).value
        alarm_prefix, marker, _ = str(alarm.cell(first_alarm, alarm_columns["节点标识"]).value).partition(".Application.")
        if not namespace or not device or not marker or not alarm_prefix.startswith("s=|var|"):
            raise ValueError("The alarm sheet lacks a reference namespace, device or symbol prefix")
        node_prefix = alarm_prefix + marker
        for sheet in book.worksheets:
            if not sheet.title.endswith("_OpcUa"):
                continue
            if sheet.title == "产能_OpcUa":
                counts[sheet.title] = bind_capacity(sheet, symbols, time_encoding)
                continue
            columns, rows = table_rows(sheet)
            for row in rows:
                def cell(name):
                    return sheet.cell(row, columns[name])

                if not cell("HMI变量标识").value:
                    continue
                target = new_address(cell("节点标识").value)
                access = cell("访问权限").value
                member = MEMBER.fullmatch(target[1]) if target else None
                write = (component_write_mode(symbols, member, access, cell("写入方式").value)
                         if component_writes and sheet.title in ("轴_OpcUa", "气缸_OpcUa") else None)
                if target is None or (access not in ("R", "RW") and write is None):
                    cell("启用").value = "否"
                    cell("节点标识").value = None
                    cell("命名空间URI").value = None
                    cell("OPC UA数组索引").value = None
                    continue
                prefix, path = target
                index = cell("OPC UA数组索引").value
                if isinstance(index, str) and index.strip().isascii() and index.strip().isdecimal():
                    index = int(index)
                    cell("OPC UA数组索引").value = index
                try:
                    data_type = symbols.data_type(path, index)
                except (ValueError, KeyError) as error:
                    raise ValueError(f"{sheet.title}:{row}: cannot map {path}") from error
                cell("节点标识").value = prefix + path
                cell("数据类型").value = data_type
                cell("访问权限").value, cell("写入方式").value = write or ("R", "只读")
                if write and write[0] == "W":
                    cell("采集组").value = None
                cell("启用").value = "是"
                counts[sheet.title] += 1
            if sheet.title == "轴_OpcUa":
                counts[sheet.title] += extend_axis_positions(sheet, symbols, columns, rows)
                if component_writes:
                    use_scalar_position_nodes(sheet, columns)
            if sheet.title == "气缸_OpcUa":
                counts[sheet.title] += bind_cylinder_fields(sheet, symbols, component_writes)
            if sheet.title == "工艺参数_OpcUa":
                counts[sheet.title] += bind_diagnostics(sheet, symbols, node_prefix, namespace, device)
            if sheet.title == "设备状态_OpcUa" and MODE_DATA in symbols.nodes:
                counts[sheet.title] += bind_mode(sheet, symbols, node_prefix, namespace, device, allow_writes)

        workbook_bytes = BytesIO()
        book.save(workbook_bytes)
        with output.open("xb") as stream:
            stream.write(workbook_bytes.getbuffer())
    finally:
        book.close()
    return counts


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("symbols", type=Path, help="InoProShop symbol configuration export (.Device.Application.xml)")
    parser.add_argument("output", type=Path, help="New .xlsx file. Existing files are never overwritten.")
    parser.add_argument("--capacity-time-encoding", choices=("plc-local", "utc", "unix-seconds"), required=True,
                        help="How the PLC OPC UA server supplies the DATE_AND_TIME fields")
    parser.add_argument("--allow-plc-writes", action="store_true",
                        help="Include operation bindings only after the dedicated PLC mode request structure is exported")
    parser.add_argument("--allow-component-writes", action="store_true",
                        help="Include axis and cylinder writes with read-only machine state feedback")
    args = parser.parse_args()
    if args.output.suffix.lower() != ".xlsx":
        parser.error("output must have the .xlsx extension")
    counts = generate(args.symbols, args.output, args.capacity_time_encoding,
                      args.allow_plc_writes, args.allow_component_writes)
    for sheet, count in sorted(counts.items()):
        print(f"{sheet}: {count}")


if __name__ == "__main__":
    main()
