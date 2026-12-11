"""Joint landmarks for the two models that come without a skeleton.

Coordinates are metres in the normalised pose (feet at z=0, facing -Y,
+X = the character's left). First guesses were measured from ruler renders;
refine() snaps them to the middle of the mesh around each joint.
"""
import numpy as np

from rig_static import mirror_landmarks, slab_centroid, sphere_centroid

SPITTER = mirror_landmarks({
    "hips": (0.0, 0.02, 0.95), "spine": (0.0, 0.02, 1.05), "spine1": (0.0, 0.01, 1.18),
    "spine2": (0.0, 0.0, 1.31), "neck": (0.0, -0.01, 1.50), "head": (0.0, -0.03, 1.58),
    "head_top": (0.0, -0.03, 1.80),
    "L_clav": (0.05, 0.0, 1.46), "L_shoulder": (0.20, 0.0, 1.42), "L_elbow": (0.44, 0.02, 1.20),
    "L_wrist": (0.59, -0.01, 1.04), "L_hand_end": (0.65, -0.02, 0.95),
    "L_hip": (0.12, 0.02, 0.92), "L_knee": (0.14, 0.0, 0.51), "L_ankle": (0.155, 0.05, 0.14),
    "L_ball": (0.16, -0.10, 0.04), "L_toe_end": (0.16, -0.19, 0.03),
})

BOSS = {
    "hips": (0.0, 0.07, 1.00), "spine": (0.0, 0.08, 1.12), "spine1": (0.0, 0.08, 1.27),
    "spine2": (0.0, 0.08, 1.42), "neck": (-0.02, 0.07, 1.63), "head": (-0.03, 0.06, 1.72),
    "head_top": (-0.03, 0.06, 1.99),
    "L_clav": (0.05, 0.08, 1.57), "L_shoulder": (0.24, 0.08, 1.57), "L_elbow": (0.33, 0.18, 1.37),
    "L_wrist": (0.52, 0.10, 1.50), "L_hand_end": (0.71, 0.07, 1.60),
    "R_clav": (-0.06, 0.08, 1.57), "R_shoulder": (-0.26, 0.08, 1.58), "R_elbow": (-0.40, 0.0, 1.36),
    "R_wrist": (-0.58, -0.15, 1.50), "R_hand_end": (-0.71, -0.23, 1.62),
    "L_hip": (0.11, 0.06, 0.95), "L_knee": (0.20, 0.03, 0.62), "L_ankle": (0.27, 0.10, 0.15),
    "L_ball": (0.29, 0.0, 0.04), "L_toe_end": (0.30, -0.08, 0.03),
    "R_hip": (-0.12, 0.06, 0.95), "R_knee": (-0.24, 0.03, 0.60), "R_ankle": (-0.40, 0.10, 0.15),
    "R_ball": (-0.42, 0.0, 0.04), "R_toe_end": (-0.43, -0.08, 0.03),
}

TORSO = ("hips", "spine", "spine1", "spine2", "neck", "head")


def _foot(verts, side_x, half_w=0.12):
    """(ankle_y, ball_y, toe_y, foot_x) from the vertices of one foot near the floor."""
    m = (verts[:, 2] < 0.10) & (np.abs(verts[:, 0] - side_x) < half_w)
    if not m.any():
        return None
    f = verts[m]
    toe_y, heel_y = f[:, 1].min(), f[:, 1].max()
    return heel_y, toe_y, float(f[:, 0].mean())


def refine(lm, verts, arm_sphere=0.06, report=None):
    out = dict(lm)
    for k in TORSO:
        x, y, z = lm[k]
        c = slab_centroid(verts, 0.0, z, dx=0.16, dz=0.02)
        if c is not None:
            out[k] = (x, float(c[1]), z)
    for s in ("L", "R"):
        for j in ("knee", "ankle"):
            x, y, z = lm[f"{s}_{j}"]
            c = slab_centroid(verts, x, z, dx=0.09, dz=0.02)
            if c is not None:
                out[f"{s}_{j}"] = (float(c[0]), float(c[1]), z)
        x, y, z = lm[f"{s}_hip"]
        out[f"{s}_hip"] = (x, out["hips"][1], z)
        for j in ("elbow", "wrist"):
            c = sphere_centroid(verts, lm[f"{s}_{j}"], arm_sphere)
            if c is not None:
                out[f"{s}_{j}"] = tuple(float(v) for v in c)
        ft = _foot(verts, out[f"{s}_ankle"][0])
        if ft is not None:
            heel_y, toe_y, fx = ft
            ay = out[f"{s}_ankle"][1]
            ay = min(max(ay, toe_y + 0.6 * (heel_y - toe_y)), heel_y - 0.03)
            out[f"{s}_ankle"] = (out[f"{s}_ankle"][0], ay, out[f"{s}_ankle"][2])
            out[f"{s}_ball"] = (fx, toe_y + 0.3 * (heel_y - toe_y), lm[f"{s}_ball"][2])
            out[f"{s}_toe_end"] = (fx, toe_y + 0.02, lm[f"{s}_toe_end"][2])
    if report is not None:
        for k in sorted(out):
            a, b = lm[k], out[k]
            d = sum((a[i] - b[i]) ** 2 for i in range(3)) ** 0.5
            report.append(f"{k:12s} guess=({a[0]:+.3f},{a[1]:+.3f},{a[2]:.3f}) -> ({b[0]:+.3f},{b[1]:+.3f},{b[2]:.3f}) moved {d:.3f}")
    return out
