#!/usr/bin/env python3
"""Build seamless upscaled Stage 1/2 floor maps from original arcade tiles."""
from __future__ import annotations

import base64
import json
from pathlib import Path

import brotli
import numpy as np
from PIL import Image

ROOT = Path(__file__).resolve().parents[1]
ARCADE = ROOT / "GoldenAxe" / "Assets" / "GoldenAxe"
OUT1 = ROOT / "GoldenAxe" / "Assets" / "3D" / "environment" / "stage1" / "textures"
OUT2 = ROOT / "GoldenAxe" / "Assets" / "3D" / "environment" / "stage2" / "textures"
PREVIEW = Path("/tmp/floor-inspect/generated")
NATIVE = 256
SIZE = 1024
# Stage 1 walkable UVs run V=0 at the camera-facing front to V~0.63 at the back.
WALK_FRONT = 0.0
WALK_BACK = 0.625


def load_json(name: str):
    packed = ARCADE / f"{name}.br"
    raw = brotli.decompress(packed.read_bytes()) if packed.exists() else (ARCADE / name).read_bytes()
    return json.loads(raw)


def decode_words(b64: str) -> np.ndarray:
    return np.frombuffer(base64.b64decode(b64), dtype="<u4")


def read_pens() -> np.ndarray:
    tiles = np.array(Image.open(ARCADE / "tiles.png").convert("RGBA"))
    pens = np.zeros(tiles.shape[:2], np.uint8)
    opaque = tiles[..., 3] != 0
    pens[opaque] = np.rint(tiles[..., 0][opaque] / 32.0).astype(np.uint8)
    return pens


def read_layer(layer):
    w, h = layer["w"], layer["h"]
    if "tiles24" in layer:
        raw = base64.b64decode(layer["tiles24"])
        cells = np.empty(w * h, np.uint32)
        for i in range(w * h):
            o = i * 3
            cell = raw[o] | (raw[o + 1] << 8) | (raw[o + 2] << 16)
            cells[i] = 0xFFFFFFFF if cell == 0xFFFFFF else cell
    else:
        cells = decode_words(layer["cells"])
    return w, h, cells


def render_layer(area: int, palette: str, which: str, pens: np.ndarray) -> np.ndarray:
    level = load_json(f"level{area + 1}.json")
    colors = decode_words(level["palettes"][palette])
    w, h, cells = read_layer(level[which])
    img = np.zeros((h * 8, w * 8, 3), np.uint8)
    for ty in range(h):
        for tx in range(w):
            cell = int(cells[ty * w + tx])
            if cell == 0xFFFFFFFF:
                continue
            tile = cell & 0xFFFF
            group = ((cell >> 16) & 127) * 8
            for py in range(8):
                for px in range(8):
                    pen = int(pens[(tile // 128 * 8 + py), (tile % 128 * 8 + px)])
                    if which == "fg" and pen == 0:
                        continue
                    rgb = int(colors[group + pen])
                    img[ty * 8 + py, tx * 8 + px] = ((rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255)
    return img


def crop(img: np.ndarray, x: int, y: int, w: int, h: int) -> np.ndarray:
    patch = img[y : y + h, x : x + w].copy()
    if patch.shape[0] != h or patch.shape[1] != w:
        raise RuntimeError(f"crop out of bounds {(x, y, w, h)} vs {img.shape}")
    if int(patch.max()) == 0:
        raise RuntimeError(f"crop {(x, y, w, h)} is empty")
    return patch


def fill_holes(img: np.ndarray) -> np.ndarray:
    out = img.copy()
    mask = out.max(axis=2) == 0
    if not mask.any() or mask.all():
        return out
    mean = np.rint(out[~mask].mean(axis=0)).astype(np.uint8)
    out[mask] = mean
    return out


def min_cut(err: np.ndarray) -> np.ndarray:
    h, w = err.shape
    cost = err.astype(np.float64).copy()
    back = np.zeros((h, w), np.int32)
    for y in range(1, h):
        prev = cost[y - 1]
        for x in range(w):
            best_x = x
            best = prev[x]
            if x > 0 and prev[x - 1] < best:
                best = prev[x - 1]
                best_x = x - 1
            if x + 1 < w and prev[x + 1] < best:
                best = prev[x + 1]
                best_x = x + 1
            cost[y, x] += best
            back[y, x] = best_x - x
    x = int(np.argmin(cost[-1]))
    path = np.zeros(h, np.int32)
    for y in range(h - 1, -1, -1):
        path[y] = x
        x = int(np.clip(x + back[y, x], 0, w - 1))
    return path


def heal_vertical(img: np.ndarray, seam: int, overlap: int) -> np.ndarray:
    h, w = img.shape[:2]
    overlap = max(4, min(overlap, w // 4))
    a = np.take(img, np.arange(seam - overlap, seam) % w, axis=1).astype(np.float32)
    b = np.take(img, np.arange(seam, seam + overlap) % w, axis=1).astype(np.float32)
    cut = min_cut(np.sum((a - b) ** 2, axis=2))
    out = img.copy()
    for y in range(h):
        c = int(cut[y])
        for i in range(overlap):
            src = a[y, i] if i < c else b[y, i]
            if i == c:
                src = a[y, i] * 0.5 + b[y, i] * 0.5
            out[y, (seam - overlap + i) % w] = np.clip(src, 0, 255)
    return out.astype(np.uint8)


def heal_horizontal(img: np.ndarray, seam: int, overlap: int) -> np.ndarray:
    return np.transpose(heal_vertical(np.transpose(img, (1, 0, 2)), seam, overlap), (1, 0, 2))


def make_seamless(src: np.ndarray, overlap: int = 10) -> np.ndarray:
    """Heal wrap edges in place so the join stays on the tile border, not a center seam."""
    healed = heal_vertical(src, 0, overlap)
    return heal_horizontal(healed, 0, overlap)


def wrap_error(img: np.ndarray) -> tuple[float, float]:
    wrap_x = float(np.mean(np.abs(img[:, 0].astype(np.int16) - img[:, -1].astype(np.int16))))
    wrap_y = float(np.mean(np.abs(img[0].astype(np.int16) - img[-1].astype(np.int16))))
    return wrap_x, wrap_y


def band_from_region(region: np.ndarray, size: int, offset: int) -> np.ndarray:
    rh, rw = region.shape[:2]
    if rw >= size:
        x = offset % (rw - size + 1)
        return region[:, x : x + size]
    reps = int(np.ceil((size + rw) / rw)) + 1
    tiled = np.tile(region, (1, reps, 1))
    shift = offset % rw
    return tiled[:, shift : shift + size]


def stitch_below(upper: np.ndarray, lower: np.ndarray, overlap: int) -> np.ndarray:
    overlap = max(4, min(overlap, upper.shape[0], lower.shape[0]))
    a = upper[-overlap:].astype(np.float32)
    b = lower[:overlap].astype(np.float32)
    cut = min_cut(np.sum((np.transpose(a, (1, 0, 2)) - np.transpose(b, (1, 0, 2))) ** 2, axis=2))
    head = upper[:-overlap]
    mid = np.empty((overlap, upper.shape[1], 3), np.uint8)
    for x in range(upper.shape[1]):
        c = int(cut[x])
        for y in range(overlap):
            src = a[y, x] if y < c else b[y, x]
            if y == c:
                src = a[y, x] * 0.5 + b[y, x] * 0.5
            mid[y, x] = np.clip(src, 0, 255)
    return np.concatenate([head, mid, lower[overlap:]], axis=0)


def quilt_region(img: np.ndarray, x0: int, y0: int, x1: int, y1: int, size: int = NATIVE) -> np.ndarray:
    """Fill a native square from unique original arcade pixels, then heal the wrap."""
    region = crop(img, x0, y0, x1 - x0, y1 - y0)
    black = float((region.max(axis=2) == 0).mean())
    if black > 0.04:
        raise RuntimeError(f"crop {(x0, y0, x1, y1)} has {black:.1%} empty pixels")
    region = fill_holes(region)
    rh, rw = region.shape[:2]
    if rh >= size and rw >= size:
        best = None
        best_err = 1e9
        for y in range(0, rh - size + 1, 4):
            for x in range(0, rw - size + 1, 4):
                patch = region[y : y + size, x : x + size]
                err = sum(wrap_error(patch))
                if err < best_err:
                    best_err, best = err, patch
        canvas = best
    else:
        overlap = min(12, max(6, rh // 4))
        canvas = band_from_region(region, size, 0)
        step = 0
        while canvas.shape[0] < size + overlap:
            step += 1
            nxt = band_from_region(region, size, step * 73 + 19)
            canvas = stitch_below(canvas, nxt, overlap)
        canvas = canvas[:size]
        if canvas.shape[0] < size:
            canvas = np.concatenate([canvas, canvas[: size - canvas.shape[0]]], axis=0)
    wrap_x, wrap_y = wrap_error(canvas)
    if wrap_x < 2.5 and wrap_y < 2.5:
        return canvas
    return make_seamless(canvas, overlap=10)


def tile_period(img: np.ndarray, x0: int, y0: int, period: int, y1: int, size: int = NATIVE) -> np.ndarray:
    """Repeat an exact arcade period, then heal the wrap onto a native square."""
    tile = crop(img, x0, y0, period, y1 - y0)
    black = float((tile.max(axis=2) == 0).mean())
    if black > 0.01:
        raise RuntimeError(f"period tile {(x0, y0, period, y1)} has {black:.1%} empty pixels")
    reps_y = int(np.ceil(size / tile.shape[0])) + 1
    reps_x = int(np.ceil(size / tile.shape[1])) + 1
    canvas = np.tile(tile, (reps_y, reps_x, 1))[:size, :size]
    return make_seamless(canvas, overlap=10)


def scale2x(img: np.ndarray) -> np.ndarray:
    p = np.pad(img, ((1, 1), (1, 1), (0, 0)), mode="wrap")
    b, d = p[:-2, 1:-1], p[1:-1, :-2]
    e, f, h = p[1:-1, 1:-1], p[1:-1, 2:], p[2:, 1:-1]
    same = lambda a, c: np.all(a == c, axis=2)
    db, bf, dh, hf = same(d, b), same(b, f), same(d, h), same(h, f)
    block = same(b, h) | same(d, f)
    e0 = np.where((db & ~block)[..., None], d, e)
    e1 = np.where((bf & ~block)[..., None], f, e)
    e2 = np.where((dh & ~block)[..., None], d, e)
    e3 = np.where((hf & ~block)[..., None], f, e)
    out = np.empty((img.shape[0] * 2, img.shape[1] * 2, 3), np.uint8)
    out[0::2, 0::2] = e0
    out[0::2, 1::2] = e1
    out[1::2, 0::2] = e2
    out[1::2, 1::2] = e3
    return out


def upscale(img: np.ndarray, size: int) -> np.ndarray:
    cur = img
    while cur.shape[0] * 2 <= size and cur.shape[1] * 2 <= size:
        cur = scale2x(cur)
    if cur.shape[0] != size or cur.shape[1] != size:
        cur = np.array(Image.fromarray(cur).resize((size, size), Image.NEAREST))
    return cur


def stamp_verge(floor: np.ndarray, grass: np.ndarray, rock: np.ndarray | None, v0: float, v1: float) -> np.ndarray:
    """Seat original grass and rock along the back of a Stage 1 walkable atlas."""
    out = floor.copy()
    h, w = floor.shape[:2]
    y0 = int(round(v0 * h))
    y1 = int(round(v1 * h))
    band = max(1, y1 - y0)
    grass_t = np.array(Image.fromarray(grass).resize((w, band), Image.NEAREST))
    rock_t = None if rock is None else np.array(Image.fromarray(rock).resize((w, band), Image.NEAREST))
    gmask = (grass_t[..., 1] > grass_t[..., 0] + 6) & (grass_t[..., 1] > 40)
    rmask = None
    if rock_t is not None:
        rmask = (rock_t.max(axis=2) > 24) & (np.abs(rock_t[..., 0].astype(np.int16) - rock_t[..., 1].astype(np.int16)) < 36)
    for i, y in enumerate(range(y0, y1)):
        t = i / max(1, band - 1)
        edge = 0.35 + 0.65 * t
        for x in range(w):
            tuft = ((x * 3 + y * 5) % 7) < 3 + int(t * 3)
            if gmask[i, x] and tuft:
                mix = 0.35 + 0.55 * t
                src = grass_t[i, x].astype(np.float32)
                dst = out[y, x].astype(np.float32)
                out[y, x] = np.clip(dst * (1.0 - mix) + src * mix, 0, 255)
            elif rmask is not None and rmask[i, x] and t > 0.55 and edge > 0.7 and ((x + y) & 3) == 0:
                out[y, x] = rock_t[i, x]
    return out


def darken(albedo: np.ndarray, scale: float) -> np.ndarray:
    return np.clip(np.rint(albedo.astype(np.float32) * scale), 0, 255).astype(np.uint8)


def height_from_albedo(albedo: np.ndarray) -> np.ndarray:
    lum = albedo.astype(np.float32) @ np.array([0.299, 0.587, 0.114], np.float32)
    lo, hi = float(np.percentile(lum, 4)), float(np.percentile(lum, 96))
    return np.clip((lum - lo) / max(1.0, hi - lo), 0, 1)


def normal_map(height: np.ndarray, strength: float) -> np.ndarray:
    dx = np.roll(height, -1, 1) - np.roll(height, 1, 1)
    dy = np.roll(height, -1, 0) - np.roll(height, 1, 0)
    nx, ny, nz = -dx * strength, dy * strength, np.ones_like(height)
    inv = 1.0 / np.sqrt(nx * nx + ny * ny + nz * nz)
    rgb = np.stack([(nx * inv) * 0.5 + 0.5, (ny * inv) * 0.5 + 0.5, (nz * inv) * 0.5 + 0.5], axis=-1)
    return np.clip(np.rint(rgb * 255), 0, 255).astype(np.uint8)


def roughness_map(height: np.ndarray) -> np.ndarray:
    rough = np.clip(0.90 + (0.5 - height) * 0.04, 0.86, 0.93)
    rgb = np.zeros(height.shape + (3,), np.uint8)
    rgb[..., 1] = np.rint(rough * 255).astype(np.uint8)
    return rgb


def save_maps(folder: Path, stem: str, albedo: np.ndarray, nrm: float):
    folder.mkdir(parents=True, exist_ok=True)
    PREVIEW.mkdir(parents=True, exist_ok=True)
    height = height_from_albedo(albedo)
    Image.fromarray(albedo).save(folder / f"{stem}_albedo.png")
    Image.fromarray(normal_map(height, nrm)).save(folder / f"{stem}_normal.png")
    Image.fromarray(roughness_map(height)).save(folder / f"{stem}_roughness.png")
    Image.fromarray(np.tile(albedo, (2, 2, 1))).resize((640, 640), Image.NEAREST).save(PREVIEW / f"{stem}_tile.png")
    print("wrote", folder.parent.name, stem, "mean", np.round(albedo.mean(axis=(0, 1)), 1),
          "black", float((albedo.max(axis=2) == 0).mean()),
          "wrap", tuple(round(v, 2) for v in wrap_error(albedo[::4, ::4])))


def atlas(walk: np.ndarray, rim: np.ndarray) -> np.ndarray:
    """Stage 1 ground UVs: V=0 front walkable, V~0.63 back, V=1 front rim."""
    split = int(round(SIZE * WALK_BACK))
    top = walk[:split]
    bot = rim[: SIZE - split]
    out = np.concatenate([top, bot], axis=0)
    blend = 10
    for i in range(blend):
        t = (i + 1) / (blend + 1)
        y = split - blend // 2 + i
        src_top = top[min(split - 1, split - blend // 2 + i)].astype(np.float32)
        src_bot = bot[min(bot.shape[0] - 1, i)].astype(np.float32)
        out[y] = np.clip(src_top * (1 - t) + src_bot * t, 0, 255)
    return out.astype(np.uint8)


def build(img: np.ndarray, x0: int, y0: int, x1: int, y1: int) -> np.ndarray:
    native = quilt_region(img, x0, y0, x1, y1, NATIVE)
    return upscale(native, SIZE)


def main():
    PREVIEW.mkdir(parents=True, exist_ok=True)
    pens = read_pens()
    s1fg = render_layer(0, "1", "fg", pens)
    s1bg0 = render_layer(0, "0", "bg", pens)
    s2bg = render_layer(1, "0", "bg", pens)

    grass = crop(s1bg0, 8, 88, 288, 16)
    rock = crop(s1fg, 16, 148, 288, 16)

    wild_alb = build(s1fg, 8, 168, 520, 224)
    village_alb = build(s1fg, 1184, 176, 1464, 224)
    bridge_alb = build(s1fg, 760, 66, 1048, 96)
    cliff_alb = build(s1fg, 748, 112, 1040, 146)
    grass_alb = upscale(quilt_region(s1bg0, 8, 88, 296, 104), SIZE)
    rock_alb = upscale(quilt_region(s1fg, 16, 140, 304, 164), SIZE)
    wild_back = stamp_verge(wild_alb, grass, rock, WALK_BACK - 0.12, WALK_BACK)

    plateau_alb = build(s2bg, 16, 172, 312, 218)
    village2_alb = upscale(tile_period(s2bg, 1296, 200, 48, 240), SIZE)
    shell_alb = build(s2bg, 930, 302, 1170, 322)
    rim_alb = build(s2bg, 930, 312, 1170, 326)
    ledge_alb = village2_alb
    cliff2_alb = build(s2bg, 208, 238, 336, 290)
    lower_alb = darken(shell_alb, 0.74)

    save_maps(OUT1, "wilderness", wild_alb, 1.4)
    save_maps(OUT1, "village", village_alb, 2.0)
    save_maps(OUT1, "cracked", village_alb, 2.2)
    save_maps(OUT1, "bridge", bridge_alb, 2.4)
    save_maps(OUT1, "cliff", cliff_alb, 2.2)
    save_maps(OUT1, "grass", grass_alb, 1.2)
    save_maps(OUT1, "wilderness_ground", atlas(wild_back, wild_alb), 1.6)
    save_maps(OUT1, "village_ground", atlas(village_alb, village_alb), 2.0)
    save_maps(OUT1, "bridge_ground", atlas(bridge_alb, cliff_alb), 2.3)

    save_maps(OUT2, "plateau", plateau_alb, 2.1)
    save_maps(OUT2, "village", village2_alb, 1.4)
    save_maps(OUT2, "shell", shell_alb, 2.0)
    save_maps(OUT2, "rim", rim_alb, 2.2)
    save_maps(OUT2, "ledge", ledge_alb, 1.5)
    save_maps(OUT2, "cliff", cliff2_alb, 1.8)
    save_maps(OUT2, "lower", lower_alb, 1.8)
    _ = grass_alb, rock_alb


if __name__ == "__main__":
    main()
