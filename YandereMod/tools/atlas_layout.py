"""Shared constants for paint_atlas.py (system Python + Pillow) and build_yumi.py (Blender)."""
import math

SIZE_W, SIZE_H = 2048, 3072

# name: (x0, y0, x1, y1) in PNG pixels, top-left origin
REGIONS = {
    "face_sweet": (0, 0, 512, 512),
    "face_pout": (512, 0, 1024, 512),
    "face_smirk": (1024, 0, 1536, 512),
    "face_unhinged": (1536, 0, 2048, 512),
    "hair": (0, 512, 512, 1024),
    "skirt": (512, 512, 1024, 1024),
    "cardigan": (1024, 512, 1536, 1024),
    "blade": (1536, 512, 2048, 768),
    "handle": (1536, 768, 1792, 1024),
    "steel": (1792, 768, 2048, 1024),
    "slip": (0, 1024, 512, 1536),
    "bodice": (512, 1024, 1024, 1536),
    "apron": (1024, 1024, 1536, 1536),
    "leg": (1536, 1024, 1792, 1536),
    "sleeve": (1792, 1024, 2048, 1536),
    "skin": (0, 1536, 256, 1792),
    "white": (256, 1536, 512, 1792),
    "ribbon": (512, 1536, 768, 1792),
    "heart": (768, 1536, 1024, 1792),
    "blood": (1024, 1536, 1536, 2048),
    "shoe": (1536, 1536, 1792, 1792),
    "waist": (1792, 1536, 2048, 1792),
    "sole": (0, 1792, 256, 2048),
    "pearl": (256, 1792, 512, 2048),
    "tie": (512, 1792, 768, 2048),
    "lace": (768, 1792, 1024, 2048),
    "trim": (1536, 1792, 1792, 2048),   # cardigan ribbed bands
    "blush": (1792, 1792, 2048, 2048),
    # gore overlays: same layout as their clean source region, with splatter painted on top
    "bodice_bl1": (0, 2048, 512, 2560),     # light
    "bodice_bl2": (512, 2048, 1024, 2560),  # heavy
    "slip_bl": (1024, 2048, 1536, 2560),
    "hair_bl": (1536, 2048, 2048, 2560),
    "arm_bl": (0, 2560, 256, 3072),
}

# face decal planar projection window (metres, Blender x = her left, z = up)
FACE_X0, FACE_X1 = -0.095, 0.095
FACE_Z0, FACE_Z1 = 1.278, 1.468

# bodice (torso) texture window
BODY_Z0, BODY_Z1 = 0.76, 1.235

# leg texture window and sock top
LEG_Z1 = 0.83
SOCK_TOP = 0.535

SKIN_RGB = (255, 224, 208)


def neckline_z(theta):
    """Height of the slip-dress neckline at angle theta (0 = front). Modest, high scoop."""
    a = min(1.0, abs(theta) / math.radians(62))
    front = 1.170 + 0.058 * a ** 1.8
    if abs(theta) > math.radians(120):
        front = 1.208
    return front
