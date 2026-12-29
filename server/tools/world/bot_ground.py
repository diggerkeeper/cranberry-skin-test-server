"""Derive where the roads and the water are, for the bots that drive and wade.

INPUT   Z2.zone placements of the road and water meshes and those meshes, from an
        installed August client (read only), and Data/Loot/z2-terrain.bin.
OUTPUT  Data/Bots/z2-ground.bin - no client asset: a 4 m raster of the map saying road
        or not, how high its surface lies, and how high the water stands.

    python bot_ground.py --assets <client>/Resources/Assets
    python bot_ground.py --extracted <dir with Z2.zone and m/*.adr, *.dme>

LAYOUT (little endian, the whole body gzip-compressed)
    "CBGRND2\\0", then 2048 x 2048 cells, z major from (-4096, -4096):
    i16[] road surface in 1/32 m, then i16[] water surface in 1/16 m; -32768 = none
"""
from __future__ import annotations

import argparse
import gzip
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

import numpy as np

from bot_structures import HERE, ROOT, triangles, zoneread

SIDE, METRES, DRY = 2048, 4, -32768
ROADS = ("_Structures_Road_", "RoadPieces", "Dam_Structures_Road", "City_Structures_Bridge", "Z2_Parking_")
NOT_ROADS = ("Walkway",)


def points(tri, step):
    """Points on every triangle, close enough together that no 4 m cell is missed, and the area each stands for."""
    a, b, c = tri[:, 0:3], tri[:, 3:6], tri[:, 6:9]
    longest = np.sqrt(np.maximum(((b - a) ** 2).sum(1), np.maximum(((c - b) ** 2).sum(1), ((a - c) ** 2).sum(1))))
    n = np.clip(np.ceil(longest / step).astype(int), 1, 400)
    area = np.linalg.norm(np.cross(b - a, c - a), axis=1) / 2
    out, share = [], []
    for k in np.unique(n):
        pick = n == k
        i, j = np.meshgrid(np.arange(k + 1), np.arange(k + 1))
        use = i + j <= k
        u, v = i[use] / k, j[use] / k
        p = a[pick][:, None] + (b - a)[pick][:, None] * u[None, :, None] + (c - a)[pick][:, None] * v[None, :, None]
        out.append(p.reshape(-1, 3))
        share.append(np.repeat(area[pick] / use.sum(), use.sum()))
    return np.concatenate(out), np.concatenate(share)


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    where = parser.add_mutually_exclusive_group(required=True)
    where.add_argument("--assets", type=Path)
    where.add_argument("--extracted", type=Path)
    parser.add_argument("--output", type=Path, default=ROOT / "src/Cranberry.Zone/Data/Bots/z2-ground.bin")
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
    from vehicle_geometry import axes_for
    pieces = []
    water = np.full((SIDE, SIDE), DRY, np.int16)
    shapes, absent, roads, lakes = {}, set(), 0, 0
    for item in zoneread.iter_objects(zone, zoneread.read_header(zone), len(zone)):
        model = item.model
        wet = "Props_Water_Lake" in model
        if not wet and (not any(part in model for part in ROADS) or any(part in model for part in NOT_ROADS)):
            continue
        if model not in shapes:
            shapes[model] = None
            try:
                tri = triangles(read(ET.fromstring(read(model)).find("Base").get("fileName")))
                if not wet:
                    # The surface, not the skirts and kerb faces.
                    n = np.cross(tri[:, 3:6] - tri[:, 0:3], tri[:, 6:9] - tri[:, 0:3])
                    tri = tri[np.abs(n[:, 1]) > 0.8 * np.linalg.norm(n, axis=1)]
                shapes[model] = tri
            except (KeyError, FileNotFoundError):
                absent.add(model)
        if shapes[model] is None:
            continue
        p, share = points(shapes[model] * np.tile(np.asarray(item.scale[:3], np.float32), 3), 1.5)
        ax, ay, az = axes_for(item.rotation)
        x, y, z = (item.position[k] + ax[k] * p[:, 0] + ay[k] * p[:, 1] + az[k] * p[:, 2] for k in range(3))
        i, j = np.floor((x + 4096) / METRES).astype(int), np.floor((z + 4096) / METRES).astype(int)
        ok = (i >= 0) & (j >= 0) & (i < SIDE) & (j < SIDE)
        if wet:
            np.maximum.at(water, (j[ok], i[ok]), np.round(y[ok] * 16).astype(np.int16))
            lakes += 1
        else:
            pieces.append(np.stack([j[ok] * SIDE + i[ok], y[ok], share[ok]]))
            roads += 1
    # Where one road crosses another the upper one counts, but the rail of a bridge is no road: the highest
    # layer that covers a good part of the cell, as its mean height.
    road = np.full(SIDE * SIDE, DRY, "<i2")
    cell, y, share = np.concatenate(pieces, axis=1)
    order = np.lexsort((-y, cell))
    cell, y, share = cell[order].astype(int), y[order], share[order]
    starts = np.flatnonzero(np.r_[True, cell[1:] != cell[:-1]])
    for a, b in zip(starts, np.r_[starts[1:], len(cell)]):
        h, w = y[a:b], share[a:b]
        for k in range(len(h)):
            layer = (h <= h[k]) & (h > h[k] - 0.6)
            if w[layer].sum() >= 4:
                road[cell[a]] = round(float((h[layer] * w[layer]).sum() / w[layer].sum()) * 32)
                break
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_bytes(b"CBGRND2\0" + gzip.compress(road.tobytes() + water.astype("<i2").tobytes(), 9, mtime=0))
    print(f"{args.output}: {roads} road pieces on {int((road != DRY).sum())} cells, {lakes} waters on {int((water != DRY).sum())}, "
          f"{args.output.stat().st_size / 1e3:.0f} kB; absent {sorted(absent)}")


if __name__ == "__main__":
    main()
