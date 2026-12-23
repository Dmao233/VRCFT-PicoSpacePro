#!/usr/bin/env python3
"""Read-only UDP face-tracking packet sniffer & channel profiler for PICO Space Pro (PICO Connect 20.x)."""

from __future__ import annotations

import argparse
import json
import math
import os
import select
import socket
import statistics
import struct
import sys
import time
from datetime import datetime
from pathlib import Path
from typing import Any

# Exact 52-slot PICO wire order (aligned with UnifiedPicoModule Core/Contracts.cs)
PICO_SHAPES: list[str] = [
    "EyeLookDownL", "NoseSneerL", "EyeLookInL", "BrowInnerUp", "BrowDownR", "MouthClose",
    "MouthLowerDownR", "JawOpen", "MouthUpperUpR", "MouthShrugUpper", "MouthFunnel",
    "EyeLookInR", "EyeLookDownR", "NoseSneerR", "MouthRollUpper", "JawRight", "BrowDownL",
    "MouthShrugLower", "MouthRollLower", "MouthSmileL", "MouthPressL", "MouthSmileR",
    "MouthPressR", "MouthDimpleR", "MouthLeft", "JawForward", "EyeSquintL", "MouthFrownL",
    "EyeBlinkL", "CheekSquintL", "BrowOuterUpL", "EyeLookUpL", "JawLeft", "MouthStretchL",
    "MouthPucker", "EyeLookUpR", "BrowOuterUpR", "CheekSquintR", "EyeBlinkR", "MouthUpperUpL",
    "MouthFrownR", "EyeSquintR", "MouthStretchR", "CheekPuff", "EyeLookOutL", "EyeLookOutR",
    "EyeWideR", "EyeWideL", "MouthRight", "MouthDimpleL", "MouthLowerDownL", "TongueOut",
]

LR_PAIRS: list[tuple[str, str]] = [
    ("EyeBlinkL", "EyeBlinkR"),
    ("EyeWideL", "EyeWideR"),
    ("EyeSquintL", "EyeSquintR"),
    ("EyeLookUpL", "EyeLookUpR"),
    ("EyeLookDownL", "EyeLookDownR"),
    ("EyeLookInL", "EyeLookInR"),
    ("EyeLookOutL", "EyeLookOutR"),
    ("BrowDownL", "BrowDownR"),
    ("BrowOuterUpL", "BrowOuterUpR"),
    ("CheekSquintL", "CheekSquintR"),
    ("NoseSneerL", "NoseSneerR"),
    ("MouthSmileL", "MouthSmileR"),
    ("MouthFrownL", "MouthFrownR"),
    ("MouthDimpleL", "MouthDimpleR"),
    ("MouthStretchL", "MouthStretchR"),
    ("MouthPressL", "MouthPressR"),
    ("MouthUpperUpL", "MouthUpperUpR"),
    ("MouthLowerDownL", "MouthLowerDownR"),
]

SAMPLE_STAGES: list[tuple[str, str, str]] = [
    ("neutral", "放松静息", "目视正前方，完全放松面部、自然闭嘴"),
    ("blink_squint", "闭眼与眯眼", "先自然闭眼 1 秒，再用力眯眼"),
    ("eye_wide", "睁大眼睛", "尽量睁大双眼"),
    ("brow_up", "挑眉", "用力向上抬起双眉"),
    ("brow_down", "皱眉", "用力向下皱紧双眉"),
    ("eye_gaze", "眼球四向转动", "眼球依次向上、下、左、右看到极限"),
    ("jaw_open", "张大嘴", "大幅度张开下巴（发“啊”音）"),
    ("smile", "微笑/大笑", "用力微笑、嘴角向两侧上方拉起"),
    ("pucker_puff", "撅嘴与鼓腮", "先用力嘟嘴/撅嘴，再鼓起双颊"),
    ("tongue_misc", "吐舌与抿嘴", "用力伸出舌头，最后轻抿双唇"),
]

PORTS_DEFAULT = (29765, 29763)


def sanitize_addr(ip: str, port: int) -> str:
    if ip in ("127.0.0.1", "::1"):
        return f"loopback:{port}"
    return f"peer:{port}"


def parse_body(body: bytes) -> dict[str, Any]:
    face_ts = struct.unpack_from("<q", body, 0)[0]
    shapes_72 = struct.unpack_from("<72f", body, 8)
    validity_10 = struct.unpack_from("<10f", body, 296)
    laughing = struct.unpack_from("<f", body, 336)[0]
    emotion_10 = struct.unpack_from("<10f", body, 340)
    reserved = body[380:892]

    nonzero_reserved = [(i, b) for i, b in enumerate(reserved) if b != 0]
    return {
        "face_ts": face_ts,
        "shapes": [v if math.isfinite(v) else None for v in shapes_72[:52]],
        "extra_visemes": [v if math.isfinite(v) else None for v in shapes_72[52:72]],
        "validity": [v if math.isfinite(v) else None for v in validity_10],
        "laughing": laughing if math.isfinite(laughing) else None,
        "emotion": [v if math.isfinite(v) else None for v in emotion_10],
        "reserved_nonzero_count": len(nonzero_reserved),
        "reserved_first_nonzero": nonzero_reserved[:16],
    }


def parse_datagram(port: int, data: bytes, recv_mono: float, sender_tag: str) -> dict[str, Any]:
    length = len(data)
    rec: dict[str, Any] = {
        "t": recv_mono,
        "port": port,
        "len": length,
        "sender": sender_tag,
    }
    if port == 29765 and length >= 908:
        sc1, sc2, ttype, subtype, mpack, cidx, ver, transport_ts = struct.unpack_from("<BBBBBBHQ", data, 0)
        rec["format"] = "StreamingHeader16"
        rec["header"] = {
            "hex16": data[:16].hex(" "),
            "startCode1": sc1,
            "startCode2": sc2,
            "trackingType": ttype,
            "subType": subtype,
            "multiPack": mpack,
            "currentIndex": cidx,
            "version": ver,
            "transportTs": transport_ts,
        }
        rec["trailing_hex"] = data[908:].hex(" ") if length > 908 else ""
        if ttype == 2:
            rec["body"] = parse_body(data[16:908])
    elif port == 29763 and length == 892:
        rec["format"] = "StreamingBodyOnly"
        rec["body"] = parse_body(data[:892])
    else:
        rec["format"] = "Unknown"
        rec["head32_hex"] = data[:32].hex(" ")
    return rec


def open_sockets(ports: tuple[int, ...]) -> list[tuple[int, socket.socket]]:
    socks: list[tuple[int, socket.socket]] = []
    for p in ports:
        s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        s.setblocking(False)
        try:
            # PICO Connect sends to this PC only. Loopback also avoids the Windows Firewall prompt.
            s.bind(("127.0.0.1", p))
        except OSError as exc:
            for _, opened in socks:
                opened.close()
            raise RuntimeError(
                f"无法绑定 UDP 端口 {p}（可能被 VRCFaceTracking 或其他面捕模块占用，请先关闭 VRCFT 后重试）: {exc}"
            ) from exc
        socks.append((p, s))
    return socks


def drain_packets(socks: list[tuple[int, socket.socket]], timeout: float) -> list[dict[str, Any]]:
    rs = [s for _, s in socks]
    sock_to_port = {s: p for p, s in socks}
    ready, _, _ = select.select(rs, [], [], timeout)
    out: list[dict[str, Any]] = []
    for s in ready:
        p = sock_to_port[s]
        while True:
            try:
                data, addr = s.recvfrom(4096)
            except BlockingIOError:
                break
            now = time.monotonic()
            out.append(parse_datagram(p, data, now, sanitize_addr(addr[0], addr[1])))
    return out


def summarize_packets(
    records: list[dict[str, Any]],
    stage_map: dict[str, list[dict[str, Any]]] | None = None,
) -> dict[str, Any]:
    total = len(records)
    if total == 0:
        return {"total_packets": 0}

    t0 = records[0]["t"]
    t1 = records[-1]["t"]
    duration = max(t1 - t0, 1e-6)
    dts_ms = [(records[i]["t"] - records[i - 1]["t"]) * 1000.0 for i in range(1, total)]

    formats: dict[str, int] = {}
    lengths: dict[int, int] = {}
    ports: dict[int, int] = {}
    headers_seen: dict[str, int] = {}
    trailing_seen: dict[str, int] = {}
    tracking_types: dict[int, int] = {}

    shape_vals: list[list[float]] = [[] for _ in range(52)]
    extra_max = [0.0] * 20
    extra_nonzero = [0] * 20
    validity_nonzero = [0] * 10
    validity_max = [0.0] * 10
    emotion_nonzero = [0] * 10
    emotion_max = [0.0] * 10
    laughing_max = 0.0
    reserved_any_nonzero = 0
    reserved_sample: list[tuple[int, int]] = []
    face_ts_list: list[int] = []

    for r in records:
        fmt = r.get("format", "Unknown")
        formats[fmt] = formats.get(fmt, 0) + 1
        lengths[r["len"]] = lengths.get(r["len"], 0) + 1
        ports[r["port"]] = ports.get(r["port"], 0) + 1
        if "header" in r:
            h8 = " ".join(r["header"]["hex16"].split()[:8])
            headers_seen[h8] = headers_seen.get(h8, 0) + 1
            tt = r["header"]["trackingType"]
            tracking_types[tt] = tracking_types.get(tt, 0) + 1
        if r.get("trailing_hex"):
            th = r["trailing_hex"]
            trailing_seen[th] = trailing_seen.get(th, 0) + 1
        body = r.get("body")
        if not body:
            continue
        face_ts_list.append(body["face_ts"])
        for i, v in enumerate(body["shapes"]):
            if v is not None:
                shape_vals[i].append(v)
        for i, v in enumerate(body["extra_visemes"]):
            if v is not None and abs(v) > 1e-6:
                extra_nonzero[i] += 1
                if abs(v) > extra_max[i]:
                    extra_max[i] = abs(v)
        for i, v in enumerate(body["validity"]):
            if v is not None and abs(v) > 1e-6:
                validity_nonzero[i] += 1
                if abs(v) > validity_max[i]:
                    validity_max[i] = abs(v)
        for i, v in enumerate(body["emotion"]):
            if v is not None and abs(v) > 1e-6:
                emotion_nonzero[i] += 1
                if abs(v) > emotion_max[i]:
                    emotion_max[i] = abs(v)
        if body["laughing"] is not None and abs(body["laughing"]) > laughing_max:
            laughing_max = abs(body["laughing"])
        if body["reserved_nonzero_count"] > 0:
            reserved_any_nonzero += 1
            if not reserved_sample:
                reserved_sample = body["reserved_first_nonzero"]

    channel_stats: dict[str, dict[str, float]] = {}
    for idx, name in enumerate(PICO_SHAPES):
        vs = shape_vals[idx]
        if vs:
            channel_stats[name] = {
                "min": round(min(vs), 5),
                "max": round(max(vs), 5),
                "mean": round(statistics.fmean(vs), 5),
                "std": round(statistics.pstdev(vs), 5) if len(vs) > 1 else 0.0,
                "range": round(max(vs) - min(vs), 5),
            }
        else:
            channel_stats[name] = {"min": 0.0, "max": 0.0, "mean": 0.0, "std": 0.0, "range": 0.0}

    dead_channels = [n for n, s in channel_stats.items() if s["max"] <= 1e-5]
    weak_channels = [n for n, s in channel_stats.items() if 1e-5 < s["max"] < 0.15]

    dts_sorted = sorted(dts_ms)
    def pct(arr: list[float], p: float) -> float:
        if not arr:
            return 0.0
        k = min(len(arr) - 1, max(0, int(round((len(arr) - 1) * p))))
        return round(arr[k], 2)

    ts_monotonic_breaks = 0
    ts_duplicates = 0
    for i in range(1, len(face_ts_list)):
        if face_ts_list[i] < face_ts_list[i - 1]:
            ts_monotonic_breaks += 1
        elif face_ts_list[i] == face_ts_list[i - 1]:
            ts_duplicates += 1

    stage_summary: dict[str, Any] = {}
    neutral_drift: list[dict[str, Any]] = []
    if stage_map:
        for key, recs in stage_map.items():
            per_ch: dict[str, list[float]] = {n: [] for n in PICO_SHAPES}
            for r in recs:
                b = r.get("body")
                if not b:
                    continue
                for idx, v in enumerate(b["shapes"]):
                    if v is not None:
                        per_ch[PICO_SHAPES[idx]].append(v)
            stats_s = {}
            for n, vs in per_ch.items():
                if vs:
                    stats_s[n] = {
                        "mean": round(statistics.fmean(vs), 4),
                        "max": round(max(vs), 4),
                        "min": round(min(vs), 4),
                    }
            top10 = sorted(stats_s.items(), key=lambda kv: kv[1]["max"], reverse=True)[:10]
            stage_summary[key] = {
                "packets": len(recs),
                "top10": [{"channel": k, **v} for k, v in top10],
            }
            if key == "neutral":
                for n, v in stats_s.items():
                    if v["mean"] >= 0.03:
                        neutral_drift.append({"channel": n, **v})
                neutral_drift.sort(key=lambda x: x["mean"], reverse=True)

    asymmetry: list[dict[str, Any]] = []
    for left, right in LR_PAIRS:
        lm = channel_stats[left]["max"]
        rm = channel_stats[right]["max"]
        diff = abs(lm - rm)
        if max(lm, rm) > 0.05 and diff >= 0.12:
            asymmetry.append({
                "pair": f"{left} / {right}",
                "left_max": lm,
                "right_max": rm,
                "abs_diff": round(diff, 4),
            })
    asymmetry.sort(key=lambda x: x["abs_diff"], reverse=True)

    return {
        "total_packets": total,
        "duration_sec": round(duration, 2),
        "avg_hz": round((total - 1) / duration, 2) if total > 1 else 0.0,
        "dt_ms": {
            "p50": pct(dts_sorted, 0.50),
            "p95": pct(dts_sorted, 0.95),
            "p99": pct(dts_sorted, 0.99),
            "max": round(dts_sorted[-1], 2) if dts_sorted else 0.0,
        },
        "ports": ports,
        "formats": formats,
        "lengths": lengths,
        "header_first8_hex": headers_seen,
        "tracking_types": tracking_types,
        "trailing_bytes_hex": trailing_seen,
        "face_ts_stats": {
            "samples": len(face_ts_list),
            "min": min(face_ts_list) if face_ts_list else 0,
            "max": max(face_ts_list) if face_ts_list else 0,
            "duplicates": ts_duplicates,
            "monotonic_breaks": ts_monotonic_breaks,
        },
        "extra_visemes_nonzero": [
            {"slot": 52 + i, "nonzero_frames": extra_nonzero[i], "max_abs": round(extra_max[i], 5)}
            for i in range(20) if extra_nonzero[i] > 0
        ],
        "validity_nonzero": [
            {"idx": i, "nonzero_frames": validity_nonzero[i], "max_abs": round(validity_max[i], 5)}
            for i in range(10) if validity_nonzero[i] > 0
        ],
        "emotion_nonzero": [
            {"idx": i, "nonzero_frames": emotion_nonzero[i], "max_abs": round(emotion_max[i], 5)}
            for i in range(10) if emotion_nonzero[i] > 0
        ],
        "laughing_max": round(laughing_max, 5),
        "reserved_nonzero_frames": reserved_any_nonzero,
        "reserved_first_nonzero_sample": reserved_sample,
        "dead_channels": dead_channels,
        "weak_channels": weak_channels,
        "neutral_drift": neutral_drift,
        "asymmetry_alerts": asymmetry,
        "stages": stage_summary,
        "channels": channel_stats,
    }


def render_markdown(summary: dict[str, Any], mode: str, ts_str: str) -> str:
    if summary.get("total_packets", 0) == 0:
        return f"# PICO Space Pro 面捕抓包报告（{mode} / {ts_str}）\n\n未收到任何 UDP 29765 / 29763 数据报。\n"

    lines = [
        f"# PICO Space Pro 面捕协议与通道体检报告（{mode} / {ts_str}）",
        "",
        "## 1. 协议与传输体检",
        f"- **总包数 / 时长 / 平均帧率**：`{summary['total_packets']}` 包 / `{summary['duration_sec']} s` / **`{summary['avg_hz']} Hz`**",
        f"- **帧间隔 (ms)**：P50=`{summary['dt_ms']['p50']}`，P95=`{summary['dt_ms']['p95']}`，P99=`{summary['dt_ms']['p99']}`，Max=`{summary['dt_ms']['max']}`",
        f"- **端口分布**：`{summary['ports']}`",
        f"- **格式与包长**：`{summary['formats']}` / `{summary['lengths']}`",
        f"- **Header 前 8 字节**：`{summary['header_first8_hex']}`",
        f"- **908 字节后的尾部字节**：`{summary['trailing_bytes_hex'] or '无'}`",
        f"- **faceTimestamp**：samples=`{summary['face_ts_stats']['samples']}`, duplicates=`{summary['face_ts_stats']['duplicates']}`, breaks=`{summary['face_ts_stats']['monotonic_breaks']}`",
        "",
        "## 2. 隐藏/扩展字段扫描",
        f"- **ExtraVisemes (52..71) 非零**：`{summary['extra_visemes_nonzero'] or '全 0'}`",
        f"- **validity (10 floats) 非零**：`{summary['validity_nonzero'] or '全 0'}`",
        f"- **emotion (10 floats) 非零**：`{summary['emotion_nonzero'] or '全 0'}`",
        f"- **laughing 最大值**：`{summary['laughing_max']}`",
        f"- **reserved (512 bytes) 非零帧数**：`{summary['reserved_nonzero_frames']}`（样本：`{summary['reserved_first_nonzero_sample']}`）",
        "",
        "## 3. 通道异常摘要",
        f"- **全程恒为 0 通道（{len(summary['dead_channels'])} 个）**：`{', '.join(summary['dead_channels']) or '无'}`",
        f"- **极弱通道（0 < max < 0.15，共 {len(summary['weak_channels'])} 个）**：`{', '.join(summary['weak_channels']) or '无'}`",
    ]
    if summary.get("neutral_drift"):
        lines.append("- **静息零点漂移（neutral 均值 >= 0.03）**：")
        for d in summary["neutral_drift"]:
            lines.append(f"  - `{d['channel']}`: mean=`{d['mean']}`, min=`{d['min']}`, max=`{d['max']}`")
    if summary.get("asymmetry_alerts"):
        lines.append("- **左右峰值不对称（差值 >= 0.12）**：")
        for a in summary["asymmetry_alerts"]:
            lines.append(f"  - `{a['pair']}`: L=`{a['left_max']}`, R=`{a['right_max']}`, diff=`{a['abs_diff']}`")

    if summary.get("stages"):
        lines.append("")
        lines.append("## 4. 各标准动作 Top 10 激活通道")
        stage_names = {k: title for k, title, _ in SAMPLE_STAGES}
        for key, st in summary["stages"].items():
            lines.append(f"### {stage_names.get(key, key)}（`{key}`，{st['packets']} 包）")
            lines.append("| 通道 | 峰值 (max) | 均值 (mean) | 最小 (min) |")
            lines.append("|---|---:|---:|---:|")
            for item in st["top10"]:
                lines.append(f"| `{item['channel']}` | {item['max']:.4f} | {item['mean']:.4f} | {item['min']:.4f} |")

    lines.append("")
    lines.append("## 5. 全 52 通道总览（按峰值降序）")
    lines.append("| 通道 | 峰值 (max) | 均值 (mean) | 最小 (min) | 跨度 (range) |")
    lines.append("|---|---:|---:|---:|---:|")
    for ch, s in sorted(summary["channels"].items(), key=lambda kv: kv[1]["max"], reverse=True):
        lines.append(f"| `{ch}` | {s['max']:.4f} | {s['mean']:.4f} | {s['min']:.4f} | {s['range']:.4f} |")
    lines.append("")
    return "\n".join(lines)


def save_outputs(
    out_dir: Path,
    mode: str,
    records: list[dict[str, Any]],
    summary: dict[str, Any],
) -> tuple[Path, Path, Path]:
    out_dir.mkdir(parents=True, exist_ok=True)
    ts = datetime.now().strftime("%Y%m%d_%H%M%S")
    jsonl_path = out_dir / f"{mode}_{ts}.jsonl"
    json_path = out_dir / f"{mode}_{ts}.summary.json"
    md_path = out_dir / f"{mode}_{ts}.report.md"

    with jsonl_path.open("w", encoding="utf-8") as f:
        for r in records:
            f.write(json.dumps(r, ensure_ascii=False) + "\n")
    json_path.write_text(json.dumps(summary, ensure_ascii=False, indent=2), encoding="utf-8")
    md_path.write_text(render_markdown(summary, mode, ts), encoding="utf-8")
    return md_path, json_path, jsonl_path


def wait_for_first_packet(socks: list[tuple[int, socket.socket]], wait_sec: float) -> list[dict[str, Any]]:
    print(f"[等待首包] 正在只读监听 UDP {PORTS_DEFAULT}（最长等待 {int(wait_sec)} 秒）...")
    print("           请确认头显已通过 PICO Connect 连接且开启面捕，VRCFT 已关闭。")
    deadline = time.monotonic() + wait_sec
    last_dot = 0.0
    while time.monotonic() < deadline:
        pkts = drain_packets(socks, 0.25)
        if pkts:
            p0 = pkts[0]
            print(f"[已收到首包] 端口={p0['port']} 包长={p0['len']}B 格式={p0['format']}")
            return pkts
        now = time.monotonic()
        if now - last_dot >= 3.0:
            rem = max(0, int(deadline - now))
            print(f"  ... 等待面捕数据包（剩余 {rem}s）", flush=True)
            last_dot = now
    return []


def cmd_probe(args: argparse.Namespace) -> int:
    socks = open_sockets(PORTS_DEFAULT)
    try:
        records = wait_for_first_packet(socks, args.wait)
        if not records:
            print("[结果] 超时未收到任何面捕 UDP 包。请检查 PICO Connect 是否开启面捕及头显是否已串流。")
            return 2
        print(f"[抓包中] 将持续采集 {args.seconds} 秒，期间请随意眨眼、转眼、张嘴、微笑、吐舌...")
        end_t = time.monotonic() + args.seconds
        while time.monotonic() < end_t:
            records.extend(drain_packets(socks, 0.05))
        summary = summarize_packets(records)
        md_path, json_path, jsonl_path = save_outputs(Path(args.out), "probe", records, summary)
        print("\n=== 快速体检摘要 ===")
        print(f"包数: {summary['total_packets']} | 帧率: {summary['avg_hz']} Hz | 包长: {summary['lengths']}")
        print(f"Header前8字节: {summary['header_first8_hex']} | 尾部字节: {summary['trailing_bytes_hex'] or '无'}")
        print(f"ExtraVisemes非零: {len(summary['extra_visemes_nonzero'])} | validity非零: {len(summary['validity_nonzero'])} | reserved非零帧: {summary['reserved_nonzero_frames']}")
        print(f"全程为0通道({len(summary['dead_channels'])}): {', '.join(summary['dead_channels'][:10])}{'...' if len(summary['dead_channels'])>10 else ''}")
        print(f"报告已保存: {md_path}")
        print(f"原始录包:   {jsonl_path}")
        return 0
    finally:
        for _, s in socks:
            s.close()


def wait_for_enter() -> bool:
    """Let the user move the window and look straight ahead before the neutral stage. False when stdin is closed."""
    print("\n请先将窗口移至屏幕正前方并放松平视，准备好后按 Enter 开始 10 步采样。")
    print("Move this window straight ahead of you, relax and look forward, then press Enter to start.", flush=True)
    try:
        input()
    except EOFError:
        print("[结果] 无法读取键盘输入。自动化调用请加 --no-wait-enter。/ No keyboard input; use --no-wait-enter.")
        return False
    return True


def cmd_sample(args: argparse.Namespace) -> int:
    socks = open_sockets(PORTS_DEFAULT)
    try:
        first = wait_for_first_packet(socks, args.wait)
        if not first:
            print("[结果] 超时未收到任何面捕 UDP 包。")
            return 2
        if not args.no_wait_enter and not wait_for_enter():
            return 2
        drain_packets(socks, 0.0)  # discard packets queued while waiting

        all_records: list[dict[str, Any]] = []
        stage_map: dict[str, list[dict[str, Any]]] = {}

        print("\n=== 开始 10 步标准表情采样（自动倒计时，之后无需碰键盘）===")
        for idx, (key, title, tip) in enumerate(SAMPLE_STAGES, 1):
            print(f"\n[{idx}/{len(SAMPLE_STAGES)}] 下一动作：{title} —— {tip}", flush=True)
            prep_end = time.monotonic() + args.prep
            last_sec = -1
            while time.monotonic() < prep_end:
                drain_packets(socks, 0.05)  # discard prep packets
                rem = int(math.ceil(prep_end - time.monotonic()))
                if rem != last_sec and rem > 0:
                    print(f"  准备倒计时: {rem}...", flush=True)
                    last_sec = rem
            print(f"  >>> 开始采样（保持动作 {args.hold:.1f} 秒）...", flush=True)
            buf: list[dict[str, Any]] = []
            hold_end = time.monotonic() + args.hold
            while time.monotonic() < hold_end:
                pkts = drain_packets(socks, 0.05)
                for p in pkts:
                    p["stage"] = key
                buf.extend(pkts)
            stage_map[key] = buf
            all_records.extend(buf)
            print(f"  <<< 完成 {title}：采集 {len(buf)} 包", flush=True)

        summary = summarize_packets(all_records, stage_map=stage_map)
        md_path, json_path, jsonl_path = save_outputs(Path(args.out), "sample", all_records, summary)
        print("\n=== 10 步标准采样完成 ===")
        print(f"总包数: {summary['total_packets']} | 帧率: {summary['avg_hz']} Hz | 包长: {summary['lengths']}")
        print(f"静息零点漂移通道数: {len(summary['neutral_drift'])} | 全程为0通道数: {len(summary['dead_channels'])} | 极弱通道数: {len(summary['weak_channels'])}")
        print(f"完整体检报告: {md_path}")
        print(f"结构化摘要:   {json_path}")
        print(f"原始回放录包: {jsonl_path}")
        print("\n[社区校准数据征集 / Community Calibration Contribution (Optional)]")
        print("  欢迎将上述 summary.json 与 report.md（以及可选压缩的 .jsonl）发送至：gucenfang@icloud.com")
        print("  You may optionally email the generated summary.json + report.md (and optional zipped .jsonl) to: gucenfang@icloud.com")
        print("  说明：文件仅包含 52+20 数值表情权重与脱敏时间标签，不含任何图像/音视频/IP/设备信息，仅用于改进本模块默认预设。")
        print("  Privacy: numeric blendshapes only (no images/audio/IP/machine info), used solely for calibrating this open-source module.")
        return 0
    finally:
        for _, s in socks:
            s.close()


def cmd_selftest(args: argparse.Namespace) -> int:
    # Build 5 synthetic 912-byte StreamingHeader16 packets and verify decode + summary
    records: list[dict[str, Any]] = []
    base_t = time.monotonic()
    for i in range(5):
        hdr = struct.pack("<BBBBBBHQ", 0x00, 0x33, 2, 1, 0, 1, 1, 1000 + i * 14)
        shapes = [0.0] * 72
        shapes[7] = 0.2 * (i + 1)   # JawOpen
        shapes[28] = 0.8            # EyeBlinkL
        shapes[38] = 0.5            # EyeBlinkR
        body = (
            struct.pack("<q", 50000 + i * 14000)
            + struct.pack("<72f", *shapes)
            + struct.pack("<10f", *([0.0] * 10))
            + struct.pack("<f", 0.0)
            + struct.pack("<10f", *([0.0] * 10))
            + bytes(512)
        )
        pkt = hdr + body + b"\x00\x00\x00\x00"
        assert len(pkt) == 912
        records.append(parse_datagram(29765, pkt, base_t + i * 0.014, "loopback:50000"))
    summary = summarize_packets(records, stage_map={"neutral": records})
    assert summary["total_packets"] == 5
    assert summary["channels"]["JawOpen"]["max"] == 1.0
    assert summary["channels"]["EyeBlinkL"]["max"] == 0.8
    print("SELFTEST_OK:", json.dumps({
        "packets": summary["total_packets"],
        "avg_hz": summary["avg_hz"],
        "jaw_max": summary["channels"]["JawOpen"]["max"],
        "asymmetry_alerts": len(summary["asymmetry_alerts"]),
    }, ensure_ascii=False))
    return 0


def main() -> int:
    parser = argparse.ArgumentParser(description="PICO Space Pro Read-Only Face Tracking Probe")
    sub = parser.add_subparsers(dest="cmd", required=True)

    p_probe = sub.add_parser("probe", help="快速只读探包体检")
    p_probe.add_argument("--wait", type=float, default=60.0, help="等待首包超时秒数")
    p_probe.add_argument("--seconds", type=float, default=15.0, help="收到首包后持续抓取秒数")
    p_probe.add_argument("--out", default=str(Path(__file__).resolve().parent / "captures"), help="输出目录")
    p_probe.set_defaults(func=cmd_probe)

    p_sample = sub.add_parser("sample", help="10 步引导式标准表情采样")
    p_sample.add_argument("--wait", type=float, default=90.0, help="等待首包超时秒数")
    p_sample.add_argument("--prep", type=float, default=3.0, help="每步准备倒计时秒数")
    p_sample.add_argument("--hold", type=float, default=3.5, help="每步采样持续秒数")
    p_sample.add_argument("--no-wait-enter", action="store_true", help="收到首包后不等待回车，直接开始（自动化调用）")
    p_sample.add_argument("--out", default=str(Path(__file__).resolve().parent / "captures"), help="输出目录")
    p_sample.set_defaults(func=cmd_sample)

    p_test = sub.add_parser("selftest", help="离线协议解码自检")
    p_test.set_defaults(func=cmd_selftest)

    args = parser.parse_args()
    return args.func(args)


if __name__ == "__main__":
    sys.exit(main())
