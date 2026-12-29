"""Derive the coarse obstacle map the combat bots see and walk by.

INPUT   Z2.zone placements and the static DMOD v4 meshes of every placed actor that
        authors CollisionData, from an installed August client (read only).
OUTPUT  Data/Bots/z2-structures.bin - no client asset: per model, only which 0.25 m
        columns hold something and between which heights (1/16 m), then the placements.

The mesh cannot be rebuilt from it. It is a planning aid for server-side bots, not the
client's PhysX scene. SpeedTree trees and boulders live in the compressed terrain chunks
and are NOT part of it.

    python bot_structures.py --assets <client>/Resources/Assets
    python bot_structures.py --extracted <dir with Z2.zone and m/*.adr, *.dme>

LAYOUT (little endian, the whole body gzip-compressed)
    "CBBOTS1\\0", u32 blockCount, u32 instanceCount
    block:    u8 flags, i16 x0, i16 z0 (columns), u8 width, u8 depth, then per column
              (z major) u8 spans and per span i16 low, i16 high in 1/16 m
    instance: u16 block, 3 f32 position, 3 f32 heading/pitch/roll, 3 f32 scale
    flags     1 glass or mesh: stops a body, neither sight nor bullets
              2 a road, floor or pavement: no obstacle to a car
"""
from __future__ import annotations

import argparse
import ctypes
import gzip
import struct
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET
from pathlib import Path

import numpy as np

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
sys.path[:0] = [str(HERE.parent / "zone"), str(HERE.parent / "pack")]
import zoneread

CELL, BLOCK, STEP = 0.25, 128, 16
SKIP = ("ItemSpawner", "NPCSpawner")
SEE_THROUGH = ("GlassWindow", "TintedWindow", "ChainLinkFence", "Windows01", "RailPlatform", "Railing", "Catwalk_Pieces01_Rail")
# Water has no top to stand on; painted lines and the like carry no body.
NOT_SOLID = ("Water_", "_Lines_", "Wires")


def triangles(data):
    if data[:4] != b"DMOD" or struct.unpack_from("<I", data, 4)[0] != 4:
        raise ValueError("expected static DMOD v4")
    offset = 12 + struct.unpack_from("<I", data, 8)[0] + 24
    count = struct.unpack_from("<I", data, offset)[0]
    offset += 4
    parts = []
    for _ in range(count):
        streams, index_size, index_count, vertex_count = struct.unpack_from("<4I", data, offset + 16)
        offset += 32
        for stream in range(streams):
            stride = struct.unpack_from("<I", data, offset)[0]
            offset += 4
            if stream == 0:
                points = np.frombuffer(data, "<f4", vertex_count * stride // 4, offset).reshape(vertex_count, -1)[:, :3]
            offset += stride * vertex_count
        index = np.frombuffer(data, "<u2" if index_size == 2 else "<u4", index_count, offset)
        offset += index_count * index_size
        parts.append(points[index.astype(np.int64)].reshape(-1, 9))
    return np.concatenate(parts).astype(np.float32)


def native():
    out = Path(tempfile.mkdtemp()) / "bot_structures.so"
    subprocess.run(["gcc", "-O2", "-shared", "-fPIC", "-o", str(out), str(HERE / "bot_structures.c"), "-lm"], check=True)
    lib = ctypes.CDLL(str(out))
    lib.columns.restype = ctypes.c_long
    lib.columns.argtypes = [ctypes.c_void_p, ctypes.c_long] + [ctypes.c_double] * 3 + [ctypes.c_int] * 2 + [ctypes.c_double]
    return lib


def spans(lib, tri):
    x0, z0 = (int(np.floor(tri[:, a::3].min() / CELL)) for a in (0, 2))
    x1, z1 = (int(np.floor(tri[:, a::3].max() / CELL)) for a in (0, 2))
    width, depth = x1 - x0 + 1, z1 - z0 + 1
    tri = np.ascontiguousarray(tri)
    n = lib.columns(tri.ctypes.data, len(tri), CELL, x0 * CELL, z0 * CELL, width, depth, 0.3)
    col, lo, hi = np.empty(n, np.int32), np.empty(n, np.float32), np.empty(n, np.float32)
    lib.take(*(a.ctypes.data_as(ctypes.c_void_p) for a in (col, lo, hi)))
    return x0, z0, width, depth, col, np.floor(lo * STEP).astype(int), np.ceil(hi * STEP).astype(int)


def blocks(shape, flags):
    x0, z0, width, depth, col, lo, hi = shape
    xs, zs = col % width, col // width
    for bz in range(0, depth, BLOCK):
        for bx in range(0, width, BLOCK):
            take = (xs >= bx) & (xs < bx + BLOCK) & (zs >= bz) & (zs < bz + BLOCK)
            if not take.any():
                continue
            left, near = xs[take].min(), zs[take].min()
            w, d = int(xs[take].max() - left + 1), int(zs[take].max() - near + 1)
            body = bytearray(struct.pack("<BhhBB", flags, x0 + left, z0 + near, w, d))
            local = (zs[take] - near) * w + xs[take] - left
            low, high = lo[take], hi[take]
            starts = np.searchsorted(local, np.arange(w * d + 1))
            for c in range(w * d):
                a, b = starts[c], min(starts[c + 1], starts[c] + 255)
                body.append(b - a)
                for i in range(a, b):
                    body += struct.pack("<hh", low[i], max(high[i], low[i] + 1))
            yield bytes(body)


def off_the_ground(shape, item, terrain):
    """The one-off country roads follow the terrain for kilometres; only where they stand out of it are they worth keeping."""
    from vehicle_geometry import axes_for
    x0, z0, width, depth, col, lo, hi = shape
    ax, ay, az = axes_for(item.rotation)
    x, y, z = (x0 + col % width + 0.5) * CELL * item.scale[0], hi / STEP * item.scale[1], (z0 + col // width + 0.5) * CELL * item.scale[2]
    wx, wy, wz = (item.position[k] + ax[k] * x + ay[k] * y + az[k] * z for k in range(3))
    keep = np.zeros(len(col), bool)
    for i in range(len(col)):
        px, pz = int(wx[i]), int(wz[i])
        if terrain.minimum <= px < terrain.maximum and terrain.minimum <= pz < terrain.maximum:
            keep[i] = wy[i] - terrain.sample(px, pz)[0] > 0.08
    return x0, z0, width, depth, col[keep], lo[keep], hi[keep]


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    where = parser.add_mutually_exclusive_group(required=True)
    where.add_argument("--assets", type=Path)
    where.add_argument("--extracted", type=Path)
    parser.add_argument("--output", type=Path, default=ROOT / "src/Cranberry.Zone/Data/Bots/z2-structures.bin")
    args = parser.parse_args()
    if args.assets:
        import packread
        entries, _ = packread.build_index(packread.find_packs(args.assets))
        index = {e.name.lower(): e for e in entries}
        read = lambda name: packread.read_asset_bytes(index[name.lower()])
        zone = read("Z2.zone")
    else:
        read = lambda name: (args.extracted / "m" / name).read_bytes()
        zone = (args.extracted / "Z2.zone").read_bytes()
    lib = native()
    header = zoneread.read_header(zone)
    from vehicle_terrain import VehicleTerrain
    made, out_blocks, out_rows, skipped, terrain = {}, [], [], 0, None
    for item in zoneread.iter_objects(zone, header, len(zone)):
        model = item.model
        if model.startswith(SKIP) or any(part in model for part in NOT_SOLID):
            continue
        if model not in made:
            made[model] = ()
            try:
                actor = ET.fromstring(read(model))
                if actor.find("CollisionData") is not None:
                    tri = triangles(read(actor.find("Base").get("fileName")))
                    size = tri.reshape(-1, 3).max(0) - tri.reshape(-1, 3).min(0)
                    # Low things are clutter to step over, but a floor, a pavement or a road is what one stands on.
                    if size[1] >= 0.35 and size.max() >= 0.6 or min(size[0], size[2]) >= 0.75:
                        # 1: seen through; 2: a surface wheels roll over, never an obstacle to them.
                        flags = int(any(part in model for part in SEE_THROUGH)) | (2 if size[1] < 0.35 or "RoadPieces" in model else 0)
                        first = len(out_blocks)
                        shape = spans(lib, tri)
                        if "RoadPieces" in model:
                            terrain = terrain or VehicleTerrain()
                            shape = off_the_ground(shape, item, terrain)
                        out_blocks += blocks(shape, flags)
                        made[model] = range(first, len(out_blocks))
            except (KeyError, FileNotFoundError):
                skipped += 1
        for block in made[model]:
            out_rows.append(struct.pack("<H9f", block, *item.position[:3], *item.rotation[:3], *item.scale[:3]))
    if len(out_blocks) > 65535:
        raise ValueError("too many blocks")
    body = struct.pack("<II", len(out_blocks), len(out_rows)) + b"".join(out_blocks) + b"".join(out_rows)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_bytes(b"CBBOTS1\0" + gzip.compress(body, 9, mtime=0))
    print(f"{args.output}: {sum(1 for v in made.values() if v)} models, {len(out_blocks)} blocks, "
          f"{len(out_rows)} placements, {args.output.stat().st_size / 1e6:.1f} MB packed, {len(body) / 1e6:.1f} MB; {skipped} actors absent")


if __name__ == "__main__":
    main()
