import math
import os
import numpy as np
from PIL import Image, ImageFilter

PHOTO_PATH = "wilson-castaway-volleyball-e1583975473748-2987348573.jpg"
OUT_DIR = "WilsonMod"
TEX_W = 2048
TEX_H = 1024


def detect_ball_circle(rgb):
    """Exact center (cx, cy) and radius R of the Cast Away volleyball in the reference photo."""
    # Photo is 483x478: ball spans x=[68, 400] (cx=234, rx=166), y=[62, 394] (cy=228, ry=166).
    # Horizontal seams on photo sit at y~188 (through eyes) and y~275 (through mouth), center ~231.
    cx, cy, R = 236.0, 228.0, 166.0
    print(f"Using calibrated ball circle: cx={cx:.1f}, cy={cy:.1f}, R={R:.1f}")
    return cx, cy, R


def panel_distance_and_height(nx, ny, nz):
    """
    Compute 18-panel volleyball seam distance & panel cushion height for unit sphere normals (nx, ny, nz).
    Standard 18-panel volleyball cube projection:
      6 cube faces, each divided into 3 parallel strips:
        Front/Back (±Z): horizontal strips (divided along Y)
        Left/Right (±X): vertical strips (divided along Z)  -- matches photo!
        Top/Bottom (±Y): strips divided along X             -- matches photo!
    We use gnomonic / spherical-angle cube coordinates (atan(a/c) / (pi/4) in [-1, 1])
    so strips have uniform arc width across the sphere just like a real volleyball!
    """
    ax = np.abs(nx)
    ay = np.abs(ny)
    az = np.abs(nz)

    # Which cube face dominates?
    is_z = (az >= ax) & (az >= ay)
    is_x = (~is_z) & (ax >= ay)
    is_y = (~is_z) & (~is_x)

    # Normalized spherical cube coords u_f, v_f in [-1, 1] on each face
    # Using (4/pi)*atan(coord / dominant) gives equal angular width on the sphere
    inv_pi4 = 4.0 / math.pi
    u_f = np.zeros_like(nx)
    v_f = np.zeros_like(nx)

    # ±Z faces: strips are horizontal -> v_f is the strip-dividing axis (Y), u_f is along strip (X)
    denom_z = np.where(is_z, np.maximum(az, 1e-6), 1.0)
    u_f = np.where(is_z, np.arctan2(nx, denom_z) * inv_pi4, u_f)
    v_f = np.where(is_z, np.arctan2(ny, denom_z) * inv_pi4, v_f)

    # ±X faces: strips are vertical -> v_f is the strip-dividing axis (Z), u_f is along strip (Y)
    denom_x = np.where(is_x, np.maximum(ax, 1e-6), 1.0)
    u_f = np.where(is_x, np.arctan2(ny, denom_x) * inv_pi4, u_f)
    v_f = np.where(is_x, np.arctan2(nz, denom_x) * inv_pi4, v_f)

    # ±Y faces: strips divided along X -> v_f is strip-dividing axis (X), u_f is along strip (Z)
    denom_y = np.where(is_y, np.maximum(ay, 1e-6), 1.0)
    u_f = np.where(is_y, np.arctan2(nz, denom_y) * inv_pi4, u_f)
    v_f = np.where(is_y, np.arctan2(nx, denom_y) * inv_pi4, v_f)

    # Distance to cube-face border (at |u_f| = 1 or |v_f| = 1)
    d_border_u = 1.0 - np.abs(u_f)
    d_border_v = 1.0 - np.abs(v_f)

    # Distance to internal 3-strip dividers at v_f = -1/3 and v_f = +1/3
    d_strip1 = np.abs(v_f - (1.0 / 3.0))
    d_strip2 = np.abs(v_f + (1.0 / 3.0))

    # Minimum distance to ANY seam (in normalized face units; 1 unit = 45 degrees = pi/4 rad)
    d_seam = np.minimum(np.minimum(d_border_u, d_border_v), np.minimum(d_strip1, d_strip2))

    # Convert to radians approximately
    d_rad = d_seam * (math.pi / 4.0)

    # Panel cushion height: flat-ish inside panel, dips cleanly into V-groove near seam
    # Groove half-width ~ 0.018 rad (~1 degree)
    groove_w = 0.022
    t = np.clip(d_rad / groove_w, 0.0, 1.0)
    # Smoothstep groove profile
    groove = t * t * (3.0 - 2.0 * t)

    # Subtle overall pillow bulge per panel
    # Within each strip, distance from strip center
    v_strip = ((v_f + 1.0) * 1.5) % 1.0  # 0..1 across strip
    cushion_v = np.sin(np.clip(v_strip, 0.0, 1.0) * math.pi)
    cushion_u = np.sin(np.clip((u_f + 1.0) * 0.5, 0.0, 1.0) * math.pi)
    cushion = 0.25 * (cushion_v * 0.7 + cushion_u * 0.3)

    height = groove * 0.85 + cushion * 0.15

    # Stitch pattern along seams (tiny repeating dimples right beside seams)
    along = np.where(d_border_u < np.minimum(d_border_v, np.minimum(d_strip1, d_strip2)), v_f, u_f)
    stitch_band = np.exp(-((d_rad - 0.016) / 0.0055) ** 2)
    stitch_wave = 0.5 + 0.5 * np.cos(along * 120.0)
    stitch = stitch_band * (stitch_wave ** 3)

    # Slight per-panel color variation ID
    panel_id = np.where(is_z, 0, np.where(is_x, 3, 6)) + np.clip(((v_f + 1.0) * 1.5).astype(np.int32), 0, 2)
    panel_sign = np.where(is_z, np.where(nz >= 0, 0, 9), np.where(is_x, np.where(nx >= 0, 0, 9), np.where(ny >= 0, 0, 9)))
    panel_id = panel_id + panel_sign

    return d_rad, height, stitch, panel_id


def build_textures():
    im = Image.open(PHOTO_PATH).convert("RGB")
    photo = np.array(im, dtype=np.float32) / 255.0
    H_p, W_p, _ = photo.shape

    cx, cy, R = detect_ball_circle(photo * 255.0)

    # Estimate smooth white-leather lighting across the photo ball using only non-red bright leather pixels
    # So when we extract Wilson's face, we divide out the photo's ambient shadow gradient!
    r_p, g_p, b_p = photo[:, :, 0], photo[:, :, 1], photo[:, :, 2]
    redness_p = r_p - 0.5 * (g_p + b_p)
    lum_p = 0.299 * r_p + 0.587 * g_p + 0.114 * b_p

    yy_p, xx_p = np.mgrid[0:H_p, 0:W_p]
    dist_p = np.sqrt((xx_p - cx) ** 2 + (yy_p - cy) ** 2) / R
    leather_mask = (dist_p < 0.90) & (redness_p < 0.06) & (lum_p > 0.45)

    # Fit a smooth quadratic surface to the white leather R, G, B across the ball
    nx_p = (xx_p - cx) / R
    ny_p = -(yy_p - cy) / R
    feats = np.stack([
        np.ones_like(nx_p), nx_p, ny_p, nx_p * nx_p, nx_p * ny_p, ny_p * ny_p
    ], axis=-1)
    A = feats[leather_mask]
    lighting_fit = np.zeros_like(photo)
    for c in range(3):
        coeff, _, _, _ = np.linalg.lstsq(A, photo[:, :, c][leather_mask], rcond=None)
        lighting_fit[:, :, c] = np.clip(np.tensordot(feats, coeff, axes=([-1], [0])), 0.25, 1.0)

    # Unlit albedo of photo (white leather becomes ~1.0, blood stays rich deep crimson!)
    photo_unlit = np.clip(photo / lighting_fit, 0.0, 1.15)

    # Build equirectangular grid (TEX_H x TEX_W)
    # Unity standard spherical mapping:
    # u = 0.5 -> +Z (front face where Wilson's face goes!)
    # v = 0 at top of image -> +Y (north pole), v = 1 at bottom -> -Y (south pole)
    u = (np.arange(TEX_W, dtype=np.float32) + 0.5) / TEX_W
    v = (np.arange(TEX_H, dtype=np.float32) + 0.5) / TEX_H
    uu, vv = np.meshgrid(u, v)

    # Longitude phi: u=0.5 -> phi=0 (+Z), u=0.75 -> +X, u=0.25 -> -X
    phi = (uu - 0.5) * 2.0 * math.pi
    theta = vv * math.pi  # 0 at +Y, pi at -Y

    sin_t = np.sin(theta)
    nx = sin_t * np.sin(phi)
    ny = np.cos(theta)
    nz = sin_t * np.cos(phi)

    d_rad, height, stitch, panel_id = panel_distance_and_height(nx, ny, nz)

    # Procedural leather pebble grain (seamless in 3D space using multi-freq trig hash)
    rng = np.random.default_rng(42)
    grain = np.zeros((TEX_H, TEX_W), dtype=np.float32)
    for freq, amp in [(95.0, 0.45), (165.0, 0.35), (260.0, 0.20)]:
        d1 = rng.normal(size=3); d1 /= np.linalg.norm(d1)
        d2 = rng.normal(size=3); d2 /= np.linalg.norm(d2)
        d3 = rng.normal(size=3); d3 /= np.linalg.norm(d3)
        p1 = rng.uniform(0, 2 * math.pi)
        p2 = rng.uniform(0, 2 * math.pi)
        p3 = rng.uniform(0, 2 * math.pi)
        grain += amp * (
            np.sin((nx * d1[0] + ny * d1[1] + nz * d1[2]) * freq + p1)
            * np.sin((nx * d2[0] + ny * d2[1] + nz * d2[2]) * freq + p2)
            * np.cos((nx * d3[0] + ny * d3[1] + nz * d3[2]) * freq + p3)
        )
    # Low-frequency weathering / island dirt smudges
    dirt = np.zeros((TEX_H, TEX_W), dtype=np.float32)
    for freq, amp in [(3.5, 0.5), (7.0, 0.3), (14.0, 0.2)]:
        d1 = rng.normal(size=3); d1 /= np.linalg.norm(d1)
        d2 = rng.normal(size=3); d2 /= np.linalg.norm(d2)
        dirt += amp * np.sin((nx * d1[0] + ny * d1[1] + nz * d1[2]) * freq + rng.uniform(0, 6.28)) \
                     * np.cos((nx * d2[0] + ny * d2[1] + nz * d2[2]) * freq + rng.uniform(0, 6.28))

    # Base volleyball leather albedo: weathered ivory/off-white (matches photo)
    base_col = np.array([0.88, 0.875, 0.84], dtype=np.float32)
    albedo = np.ones((TEX_H, TEX_W, 3), dtype=np.float32) * base_col[None, None, :]

    # Slight panel-to-panel tonal variation + weathering dirt
    panel_var = ((panel_id * 37) % 11 - 5.0) * 0.004
    albedo += panel_var[:, :, None]
    albedo -= np.clip(dirt, -0.5, 1.0)[:, :, None] * np.array([0.04, 0.042, 0.055])[None, None, :]
    albedo += grain[:, :, None] * 0.015

    # Darken seam crevices + tiny stitch marks (subtle natural leather seam depth)
    seam_dark = np.exp(-((d_rad / 0.0085) ** 2))
    albedo *= (1.0 - 0.52 * seam_dark[:, :, None])
    albedo *= (1.0 - 0.12 * stitch[:, :, None])

    # Project the authentic Wilson bloody handprint face from the photo onto the +Z front hemisphere!
    # Align the photo's two horizontal front-panel seams (y~188 and y~275, half-spacing ~43.5px)
    # directly onto our 3D seams at v_f = +-1/3 (ny = +-sin(pi/12) = +-0.2588 -> 43.5 / 0.2588 = 168px).
    front_mask = nz > 0.20
    px = cx + nx * (R * 1.03) + 6.0
    py = cy - ny * (R * 1.03) + 2.0

    # Bilinear sample from photo_unlit
    px_c = np.clip(px, 0, W_p - 1.001)
    py_c = np.clip(py, 0, H_p - 1.001)
    x0 = np.floor(px_c).astype(np.int32)
    y0 = np.floor(py_c).astype(np.int32)
    fx = (px_c - x0)[:, :, None]
    fy = (py_c - y0)[:, :, None]

    sample = (
        photo_unlit[y0, x0] * (1 - fx) * (1 - fy)
        + photo_unlit[y0, x0 + 1] * fx * (1 - fy)
        + photo_unlit[y0 + 1, x0] * (1 - fx) * fy
        + photo_unlit[y0 + 1, x0 + 1] * fx * fy
    )

    # Also sample raw redness and darkness to build a clean decal alpha mask
    s_r, s_g, s_b = sample[:, :, 0], sample[:, :, 1], sample[:, :, 2]
    s_redness = s_r - 0.5 * (s_g + s_b)
    s_lum = 0.299 * s_r + 0.587 * s_g + 0.114 * s_b

    # Handprint region mask covering fingers (+0.90) down through full palm base (-0.70)
    ell = ((nx - 0.00) / 0.56) ** 2 + ((ny - 0.08) / 0.88) ** 2
    region_fade = np.clip(1.0 - np.clip((ell - 0.65) / 0.35, 0.0, 1.0), 0.0, 1.0)

    # Blood alpha from redness (picks up deep red palm, fingers, and soft smeared edges!)
    blood_alpha = np.clip((s_redness - 0.042) / 0.14, 0.0, 1.0)

    # Nose hole & dark face details right inside the face center
    nose_region = (((nx - 0.01) / 0.32) ** 2 + ((ny - 0.00) / 0.42) ** 2) < 1.0
    dark_detail = np.where(nose_region, np.clip((0.52 - s_lum) / 0.25, 0.0, 1.0), 0.0)

    decal_alpha = np.clip(np.maximum(blood_alpha, dark_detail), 0.0, 1.0) * region_fade * front_mask.astype(np.float32)

    # Rich, vivid dried-blood color (keep photo's exact crimson-rust character)
    blood_color = np.clip(sample * base_col[None, None, :] * 0.94, 0.0, 1.0)
    blood_color *= (1.0 - 0.48 * seam_dark[:, :, None])

    albedo = albedo * (1.0 - decal_alpha[:, :, None]) + blood_color * decal_alpha[:, :, None]
    albedo = np.clip(albedo, 0.0, 1.0)

    albedo_img = Image.fromarray((albedo * 255.0).astype(np.uint8), mode="RGB")
    albedo_path = os.path.join(OUT_DIR, "wilson_albedo.png")
    albedo_img.save(albedo_path)
    print(f"Saved {albedo_path}")

    # Build tangent-space normal map from height + grain + stitches
    total_h = height * 1.0 + grain * 0.035 - stitch * 0.10
    # Finite differences in equirectangular UV (wrap X, clamp Y)
    dh_du = (np.roll(total_h, -1, axis=1) - np.roll(total_h, 1, axis=1)) * 0.5
    dh_dv = np.zeros_like(total_h)
    dh_dv[1:-1, :] = (total_h[2:, :] - total_h[:-2, :]) * 0.5

    # Compensate for pole compression along U
    sin_safe = np.maximum(sin_t, 0.15)
    strength = 4.5
    nx_t = -dh_du / sin_safe * strength
    ny_t = dh_dv * strength  # Unity standard normal map Y
    nz_t = np.ones_like(total_h)
    inv_len = 1.0 / np.sqrt(nx_t * nx_t + ny_t * ny_t + nz_t * nz_t)
    nmap = np.stack([
        (nx_t * inv_len * 0.5 + 0.5),
        (ny_t * inv_len * 0.5 + 0.5),
        (nz_t * inv_len * 0.5 + 0.5),
    ], axis=-1)
    normal_img = Image.fromarray((np.clip(nmap, 0.0, 1.0) * 255.0).astype(np.uint8), mode="RGB")
    normal_path = os.path.join(OUT_DIR, "wilson_normal.png")
    normal_img.save(normal_path)
    print(f"Saved {normal_path}")

    return albedo, total_h


def build_obj_sphere(segs_u=64, segs_v=40, radius=0.5):
    """
    Build a smooth UV-mapped sphere OBJ with subtle 3D panel seam indentation baked right into the mesh!
    Front face (+Z) maps to u = 0.5, matching wilson_albedo.png.
    """
    verts = []
    uvs = []
    norms = []

    for iv in range(segs_v + 1):
        v_frac = iv / segs_v  # 0 at top (+Y), 1 at bottom (-Y)
        theta = v_frac * math.pi
        sin_t = math.sin(theta)
        cos_t = math.cos(theta)
        for iu in range(segs_u + 1):
            u_frac = iu / segs_u
            phi = (u_frac - 0.5) * 2.0 * math.pi
            nx = sin_t * math.sin(phi)
            ny = cos_t
            nz = sin_t * math.cos(phi)

            # Subtle physical seam groove indentation on the 3D vertices
            _, h_arr, _, _ = panel_distance_and_height(
                np.array([nx], dtype=np.float32),
                np.array([ny], dtype=np.float32),
                np.array([nz], dtype=np.float32),
            )
            r_local = radius * (1.0 - 0.016 * (1.0 - float(h_arr[0])))
            verts.append((nx * r_local, ny * r_local, nz * r_local))
            # Unity OBJ loader: v=1 at top of texture, v=0 at bottom
            uvs.append((u_frac, 1.0 - v_frac))
            norms.append((nx, ny, nz))

    faces = []
    stride = segs_u + 1
    for iv in range(segs_v):
        for iu in range(segs_u):
            a = iv * stride + iu + 1
            b = a + 1
            c = (iv + 1) * stride + iu + 1
            d = c + 1
            # Outward winding (in Unity left-handed coords, check winding carefully!)
            if iv != 0:
                faces.append((a, c, b))
            if iv != segs_v - 1:
                faces.append((b, c, d))

    obj_path = os.path.join(OUT_DIR, "wilson.obj")
    with open(obj_path, "w", encoding="ascii") as f:
        f.write("# Wilson Cast Away Volleyball (18-panel 3D mesh)\n")
        for x, y, z in verts:
            f.write(f"v {x:.5f} {y:.5f} {z:.5f}\n")
        for u, v in uvs:
            f.write(f"vt {u:.5f} {v:.5f}\n")
        for x, y, z in norms:
            f.write(f"vn {x:.5f} {y:.5f} {z:.5f}\n")
        for i1, i2, i3 in faces:
            f.write(f"f {i1}/{i1}/{i1} {i2}/{i2}/{i2} {i3}/{i3}/{i3}\n")
    print(f"Saved {obj_path} ({len(verts)} verts, {len(faces)} tris)")


def render_preview(albedo):
    """Software-render 4 angles (Front, 3/4 Left, 3/4 Right, Back) of the 3D ball to visually verify."""
    size = 320
    angles = [0.0, -40.0, 45.0, 180.0]
    panels = []

    yy, xx = np.mgrid[0:size, 0:size]
    sx = (xx - size * 0.5) / (size * 0.44)
    sy = -(yy - size * 0.5) / (size * 0.44)
    r2 = sx * sx + sy * sy
    inside = r2 <= 1.0
    sz = np.sqrt(np.maximum(0.0, 1.0 - r2))

    # Key light from upper-right-front + soft fill
    L1 = np.array([0.45, 0.55, 0.70], dtype=np.float32); L1 /= np.linalg.norm(L1)
    L2 = np.array([-0.6, -0.2, 0.5], dtype=np.float32); L2 /= np.linalg.norm(L2)

    for deg in angles:
        rad = math.radians(deg)
        c, s = math.cos(rad), math.sin(rad)
        # Rotate view ray into object space around Y
        ox = sx * c + sz * s
        oy = sy
        oz = -sx * s + sz * c

        phi = np.arctan2(ox, oz)
        theta = np.arccos(np.clip(oy, -1.0, 1.0))
        u = (phi / (2.0 * math.pi) + 0.5) % 1.0
        v = theta / math.pi

        ui = np.clip((u * (TEX_W - 1)).astype(np.int32), 0, TEX_W - 1)
        vi = np.clip((v * (TEX_H - 1)).astype(np.int32), 0, TEX_H - 1)
        col = albedo[vi, ui]

        ndotl1 = np.maximum(0.0, sx * L1[0] + sy * L1[1] + sz * L1[2])
        ndotl2 = np.maximum(0.0, sx * L2[0] + sy * L2[1] + sz * L2[2])
        shade = 0.22 + 0.78 * ndotl1 + 0.16 * ndotl2
        lit = np.clip(col * shade[:, :, None], 0.0, 1.0)

        bg = np.array([0.14, 0.15, 0.17], dtype=np.float32)
        img = np.where(inside[:, :, None], lit, bg[None, None, :])
        panels.append((img * 255.0).astype(np.uint8))

    grid = np.concatenate(panels, axis=1)
    out = os.path.join(OUT_DIR, "preview_wilson.png")
    Image.fromarray(grid, mode="RGB").save(out)
    print(f"Saved 3D preview to {out}")


if __name__ == "__main__":
    albedo, _ = build_textures()
    build_obj_sphere()
    render_preview(albedo)
