"""Procedural keyframe animation for the Hallow characters.

Poses are described in *character space* (Blender axes, character facing -Y,
+X = the character's left, +Z up) as limb directions and IK targets, so the
same clip code drives every rig (RPM players, Mixamo walker, rebuilt tank and
the auto-rigged spitter / boss) whatever their rest pose is.
"""
import json
import math

import bpy
from mathutils import Matrix, Quaternion, Vector

FPS = 30
FWD = Vector((0.0, -1.0, 0.0))
UP = Vector((0.0, 0.0, 1.0))
LEFT = Vector((1.0, 0.0, 0.0))
SIDES = ("Left", "Right")
SIGN = {"Left": 1.0, "Right": -1.0}

AIM_CHILD = {
    "Spine": "Spine1", "Spine1": "Spine2", "Spine2": "Neck", "Neck": "Head",
}
for _s in SIDES:
    AIM_CHILD.update({
        f"{_s}Shoulder": f"{_s}Arm", f"{_s}Arm": f"{_s}ForeArm", f"{_s}ForeArm": f"{_s}Hand",
        f"{_s}Hand": f"{_s}HandMiddle1", f"{_s}UpLeg": f"{_s}Leg", f"{_s}Leg": f"{_s}Foot",
        f"{_s}Foot": f"{_s}ToeBase",
    })

KEYED = ["Hips", "Spine", "Spine1", "Spine2", "Neck", "Head"] + [
    f"{s}{p}" for s in SIDES for p in ("Shoulder", "Arm", "ForeArm", "Hand", "UpLeg", "Leg", "Foot", "ToeBase")]


def rx(deg):
    return Quaternion(LEFT, math.radians(deg))


def ry(deg):
    return Quaternion(Vector((0, 1, 0)), math.radians(deg))


def rz(deg):
    return Quaternion(UP, math.radians(deg))


def limb_dir(fwd_deg, out_deg, side, base_down=True):
    """Direction of a hanging limb: fwd_deg raises it forward (90 = horizontal forward,
    180 = straight up), out_deg swings it out to the side."""
    a, b = math.radians(fwd_deg), math.radians(out_deg)
    v = Vector((SIGN[side] * math.sin(b), -math.sin(a) * math.cos(b), -math.cos(a) * math.cos(b)))
    return v.normalized()


def up_dir(lean_fwd_deg, lean_side_deg=0.0):
    """Upward direction leaning forward (+) / back (-) and to the character's left (+)."""
    a, b = math.radians(lean_fwd_deg), math.radians(lean_side_deg)
    return Vector((math.sin(b), -math.sin(a) * math.cos(b), math.cos(a) * math.cos(b))).normalized()


def two_bone(root, target, l1, l2, pole):
    v = target - root
    d = max(min(v.length, l1 + l2 - 1e-4), abs(l1 - l2) + 1e-4)
    u = v.normalized() if v.length > 1e-6 else FWD.copy()
    a = (l1 * l1 - l2 * l2 + d * d) / (2.0 * d)
    h = math.sqrt(max(l1 * l1 - a * a, 0.0))
    pp = pole - u * pole.dot(u)
    if pp.length < 1e-6:
        pp = FWD - u * FWD.dot(u)
    pp.normalize()
    return root + u * a + pp * h


class Pose:
    def __init__(self):
        self.off = {}        # bone -> character-space translation (Hips)
        self.rot = {}        # bone -> character-space rotation applied before aiming
        self.dirs = {}       # bone -> absolute character-space direction
        self.foot = {}       # side -> ankle target (absolute)
        self.hand = {}       # side -> wrist target (absolute)
        self.hand_chest = {}  # side -> wrist offset from the chest, follows Spine2
        self.elbow_pole = {}  # side -> pole vector for the arm IK


class Rig:
    def __init__(self, arm):
        self.arm = arm
        bones = arm.data.bones
        self.bones = {b.name: b for b in bones}
        self.parent = {b.name: (b.parent.name if b.parent else None) for b in bones}
        self.rest = {b.name: b.matrix_local.copy() for b in bones}
        self.rel = {}
        for b in bones:
            if b.parent:
                self.rel[b.name] = b.parent.matrix_local.inverted() @ b.matrix_local
            else:
                self.rel[b.name] = b.matrix_local.copy()
        order, todo = [], [b.name for b in bones if b.parent is None]
        while todo:
            n = todo.pop(0)
            order.append(n)
            todo.extend(c.name for c in self.bones[n].children)
        self.order = order
        self.aim_local = {}
        for n in self.bones:
            c = AIM_CHILD.get(n)
            if c in self.bones and self.parent.get(c) == n and self.rel[c].translation.length > 1e-5:
                self.aim_local[n] = self.rel[c].translation.normalized()
            else:
                self.aim_local[n] = Vector((0, 1, 0))
        # measurements (character space)
        self.p = {n: self.rest[n].translation.copy() for n in self.bones}
        self.hip_h = self.p["Hips"].z
        self.thigh = {s: (self.p[f"{s}Leg"] - self.p[f"{s}UpLeg"]).length for s in SIDES}
        self.shin = {s: (self.p[f"{s}Foot"] - self.p[f"{s}Leg"]).length for s in SIDES}
        self.uarm = {s: (self.p[f"{s}ForeArm"] - self.p[f"{s}Arm"]).length for s in SIDES}
        self.farm = {s: (self.p[f"{s}Hand"] - self.p[f"{s}ForeArm"]).length for s in SIDES}
        self.ankle = {s: self.p[f"{s}Foot"].copy() for s in SIDES}
        self.leg = sum(self.thigh.values()) / 2 + sum(self.shin.values()) / 2
        self.height = max(self.p["Head"].z + 0.15, 1.0)
        self.chest = self.p["Spine2"].copy()
        self.shoulder = {s: self.p[f"{s}Arm"].copy() for s in SIDES}
        foot_vec = {}
        for s in SIDES:
            t = self.p.get(f"{s}ToeBase")
            v = (t - self.p[f"{s}Foot"]) if t is not None else FWD.copy()
            foot_vec[s] = v.normalized()
        self.foot_vec = foot_vec

    # -------------------------------------------------------------- solve
    def solve(self, pose):
        posed, out = {}, {}
        pending = {}
        for n in self.order:
            p = self.parent[n]
            m0 = posed[p] @ self.rel[n] if p else self.rest[n].copy()
            r0 = m0.to_quaternion()
            qw = pose.rot.get(n, Quaternion()).copy()
            d = pose.dirs.get(n, pending.get(n))

            side = next((s for s in SIDES if n.startswith(s)), None)
            if side and n == f"{side}UpLeg" and side in pose.foot:
                hip = m0.translation.copy()
                tgt = pose.foot[side]
                pole = FWD.copy()
                if "Hips" in posed:
                    pole = posed["Hips"].to_quaternion() @ self.rest["Hips"].to_quaternion().inverted() @ FWD
                    pole.z = 0
                    pole = pole.normalized() if pole.length > 1e-4 else FWD.copy()
                knee = two_bone(hip, tgt, self.thigh[side], self.shin[side], pole + Vector((0, 0, 0.05)))
                d = knee - hip
                pending[f"{side}Leg"] = tgt - knee
            if side and n == f"{side}Arm" and (side in pose.hand or side in pose.hand_chest):
                sh = m0.translation.copy()
                if side in pose.hand:
                    tgt = pose.hand[side]
                else:
                    ch = posed["Spine2"]
                    dq = ch.to_quaternion() @ self.rest["Spine2"].to_quaternion().inverted()
                    tgt = ch.translation + dq @ pose.hand_chest[side]
                pole = pose.elbow_pole.get(side, Vector((SIGN[side] * 0.5, 0.4, -1.0)))
                elbow = two_bone(sh, tgt, self.uarm[side], self.farm[side], pole)
                d = elbow - sh
                pending[f"{side}ForeArm"] = tgt - elbow

            if d is not None and d.length > 1e-6:
                c = (m0.to_3x3() @ self.aim_local[n]).normalized()
                c2 = qw @ c
                qw = c2.rotation_difference(d.normalized()) @ qw
            bq = r0.inverted() @ qw @ r0
            loc = Vector()
            if n in pose.off:
                loc = m0.to_3x3().inverted() @ pose.off[n]
            posed[n] = m0 @ (Matrix.Translation(loc) @ bq.to_matrix().to_4x4())
            out[n] = (loc, bq)
        return out, posed

    # ---------------------------------------------------------- helpers
    def stand_feet(self, pose, spread=0.0):
        for s in SIDES:
            a = self.ankle[s].copy()
            a.x += SIGN[s] * spread
            pose.foot[s] = a

    def flat_foot(self, side, pitch_down_deg=0.0, yaw_deg=0.0):
        return rz(yaw_deg) @ rx(pitch_down_deg) @ self.foot_vec[side]


# ------------------------------------------------------------ gait helpers

def gait_foot(rig, side, phase, stride, lift, stance=0.6, move=FWD, drag=False):
    """Ankle target and foot pitch for one leg. phase in [0,1)."""
    u = phase % 1.0
    base = rig.ankle[side].copy()
    m = move.normalized()
    if u < stance:
        k = u / stance
        off = m * (stride * 0.5 - stride * k)
        z = 0.0
        pitch = 0.0 if k < 0.7 else 25.0 * (k - 0.7) / 0.3
    else:
        k = (u - stance) / (1.0 - stance)
        s = 0.5 - 0.5 * math.cos(math.pi * k)
        off = m * (-stride * 0.5 + stride * s)
        z = lift * math.sin(math.pi * k)
        pitch = 25.0 * (1 - k) - 15.0 * math.sin(math.pi * min(k * 1.4, 1.0)) * (1 if k > 0.5 else 0)
        if drag:
            pitch = 35.0 * math.sin(math.pi * k)
    return base + off + Vector((0, 0, z)), pitch


def gait_speed(stride, period, stance):
    return stride / (stance * period)


# ------------------------------------------------------------ clip builder

class Clip:
    def __init__(self, name, seconds, fn, loop=True, speed=0.0, events=None):
        self.name, self.seconds, self.fn, self.loop = name, seconds, fn, loop
        self.speed = speed
        self.events = events or {}


def bake_clip(rig, clip):
    arm = rig.arm
    if arm.animation_data is None:
        arm.animation_data_create()
    act = bpy.data.actions.new(clip.name)
    act.use_fake_user = True
    arm.animation_data.action = act
    for pb in arm.pose.bones:
        pb.rotation_mode = "QUATERNION"
    frames = max(int(round(clip.seconds * FPS)), 1)
    keyed = [n for n in KEYED if n in rig.bones]
    prev = {}
    for f in range(frames + 1):
        t = f / frames
        if clip.loop and f == frames:
            t = 0.0
        pose = clip.fn(rig, t)
        out, _ = rig.solve(pose)
        for n in keyed:
            loc, q = out[n]
            if n in prev and prev[n].dot(q) < 0:
                q = -q
            prev[n] = q
            pb = arm.pose.bones[n]
            pb.rotation_quaternion = q
            pb.location = loc
            pb.scale = (1, 1, 1)
            pb.keyframe_insert("rotation_quaternion", frame=f, group=n)
            pb.keyframe_insert("location", frame=f, group=n)
    act.use_frame_range = True
    act.frame_start = 0
    act.frame_end = frames
    act.use_cyclic = clip.loop
    return act


def reset_pose(arm):
    for pb in arm.pose.bones:
        pb.rotation_mode = "QUATERNION"
        pb.rotation_quaternion = Quaternion()
        pb.location = (0, 0, 0)
        pb.scale = (1, 1, 1)


# ======================================================================
# Zombie clips
# ======================================================================

def _zombie_upper(rig, pose, t, lean=18.0, arms_fwd=75.0, arm_swing=6.0, head_tilt=14.0, w=1.0):
    two_pi = 2 * math.pi
    pose.dirs["Spine"] = up_dir(lean * 0.4, 2.0 * math.sin(two_pi * t) * w)
    pose.dirs["Spine1"] = up_dir(lean * 0.7)
    pose.dirs["Spine2"] = up_dir(lean)
    pose.dirs["Neck"] = up_dir(lean * 0.5)
    pose.dirs["Head"] = up_dir(-5.0 + 4 * math.sin(two_pi * t), head_tilt)
    for s in SIDES:
        ph = 0.0 if s == "Left" else math.pi
        fwd = arms_fwd + arm_swing * math.sin(two_pi * t + ph)
        pose.dirs[f"{s}Arm"] = limb_dir(fwd, 14.0, s)
        pose.dirs[f"{s}ForeArm"] = limb_dir(fwd + 12.0, 6.0, s)


def z_idle(rig, t):
    p = Pose()
    two_pi = 2 * math.pi
    p.off["Hips"] = Vector((0.015 * math.sin(two_pi * t), 0.0, -0.025 - 0.008 * math.sin(2 * two_pi * t)))
    p.rot["Hips"] = rz(4 * math.sin(two_pi * t))
    rig.stand_feet(p, 0.02)
    _zombie_upper(rig, p, t, lean=14.0, arms_fwd=22.0, arm_swing=5.0, head_tilt=20.0)
    for s in SIDES:
        p.dirs[f"{s}Foot"] = rig.flat_foot(s)
    return p


def make_walk(stride_k=0.40, period=1.05, stance=0.62, lift_k=0.07, limp=True, lean=20.0,
              arms_fwd=78.0, sway=0.035, bob=0.03, heavy=False):
    def fn(rig, t):
        p = Pose()
        two_pi = 2 * math.pi
        stride = stride_k * rig.leg * 2
        lift = lift_k * rig.leg * 2
        for s in SIDES:
            ph = t if s == "Left" else t + 0.5
            drag = limp and s == "Right"
            a, pitch = gait_foot(rig, s, ph, stride, lift * (0.45 if drag else 1.0), stance, FWD, drag)
            p.foot[s] = a
            p.dirs[f"{s}Foot"] = rig.flat_foot(s, pitch)
        dip = bob * (0.5 + 0.5 * math.cos(2 * two_pi * t))
        p.off["Hips"] = Vector((sway * math.sin(two_pi * t), 0.0, -0.04 * rig.leg - dip))
        p.rot["Hips"] = rz(8 * math.sin(two_pi * t)) @ ry(4 * math.sin(two_pi * t))
        _zombie_upper(rig, p, t, lean=lean, arms_fwd=arms_fwd, arm_swing=10.0 if not heavy else 4.0,
                      head_tilt=12.0)
        if heavy:
            for s in SIDES:
                ph = 0.0 if s == "Left" else math.pi
                p.dirs[f"{s}Arm"] = limb_dir(25 + 20 * math.sin(two_pi * t + ph), 25.0, s)
                p.dirs[f"{s}ForeArm"] = limb_dir(95 + 15 * math.sin(two_pi * t + ph), 10.0, s)
        return p
    return fn


def z_attack(rig, t):
    """Two-handed overhead swipe. Hit frame at t = 0.45."""
    p = Pose()
    rig.stand_feet(p, 0.04)
    lunge = math.sin(math.pi * min(t / 0.55, 1.0)) if t < 0.55 else max(0.0, 1 - (t - 0.55) / 0.45)
    p.off["Hips"] = Vector((0, -0.10 * lunge, -0.05 - 0.05 * lunge))
    # arms: raise (0..0.3), swipe down (0.3..0.5), recover
    if t < 0.3:
        k = t / 0.3
        fwd = 70 + 80 * k
    elif t < 0.5:
        k = (t - 0.3) / 0.2
        fwd = 150 - 110 * k
    else:
        k = (t - 0.5) / 0.5
        fwd = 40 + 35 * k
    lean = 10 + 25 * lunge
    p.dirs["Spine"] = up_dir(lean * 0.4)
    p.dirs["Spine1"] = up_dir(lean * 0.7)
    p.dirs["Spine2"] = up_dir(lean)
    p.dirs["Neck"] = up_dir(lean * 0.6)
    p.dirs["Head"] = up_dir(lean * 0.2, 6)
    for s in SIDES:
        p.dirs[f"{s}Arm"] = limb_dir(fwd, 18, s)
        p.dirs[f"{s}ForeArm"] = limb_dir(fwd + 15, 8, s)
        p.dirs[f"{s}Foot"] = rig.flat_foot(s)
    return p


def z_hit(rig, t):
    p = z_idle(rig, 0.0)
    k = math.sin(math.pi * t)
    lean = 14 - 30 * k
    p.dirs["Spine1"] = up_dir(lean * 0.7)
    p.dirs["Spine2"] = up_dir(lean)
    p.dirs["Neck"] = up_dir(lean * 0.6)
    p.dirs["Head"] = up_dir(lean - 10 * k, 20)
    p.off["Hips"] = Vector((0, 0.06 * k, -0.03))
    return p


def z_death(rig, t):
    """Knees buckle, then the body topples backwards onto the ground."""
    p = Pose()
    buckle = min(t / 0.35, 1.0)
    fall = 0.0 if t < 0.25 else min((t - 0.25) / 0.6, 1.0)
    fall = fall * fall * (3 - 2 * fall)
    theta = -86.0 * fall
    g = rx(theta)
    hip_h = rig.hip_h
    pivot = Vector((0, 0.05, 0))
    hip_rest = Vector((0, rig.p["Hips"].y, hip_h - 0.25 * buckle * (1 - fall)))
    hip_new = pivot + g @ (hip_rest - pivot)
    hip_new.z = max(hip_new.z, 0.12 * rig.leg)
    p.off["Hips"] = hip_new - rig.p["Hips"]
    p.rot["Hips"] = g
    slump = 25 * buckle * (1 - fall)
    for b, k in (("Spine", 0.4), ("Spine1", 0.7), ("Spine2", 1.0), ("Neck", 0.8)):
        p.dirs[b] = g @ up_dir(slump * k)
    p.dirs["Head"] = g @ up_dir(-30 * fall, 25 * fall)
    for s in SIDES:
        knee = 50 * buckle * (1 - fall) + 10 * fall
        p.dirs[f"{s}UpLeg"] = g @ limb_dir(knee + (12 if s == "Left" else 0) * fall, 6 + 6 * fall, s)
        p.dirs[f"{s}Leg"] = g @ limb_dir(-knee * 0.6, 4, s)
        p.dirs[f"{s}Foot"] = g @ rig.flat_foot(s, 30 * fall)
        p.dirs[f"{s}Arm"] = g @ limb_dir(20 + 60 * (1 - fall) * buckle + 80 * fall, 30 + 30 * fall, s)
        p.dirs[f"{s}ForeArm"] = g @ limb_dir(40 + 70 * fall, 20, s)
    return p


def z_spit(rig, t):
    """Spitter: rear back, then lunge the head and throw the right arm. Release at t = 0.55."""
    p = Pose()
    rig.stand_feet(p, 0.06)
    if t < 0.45:
        k = math.sin(0.5 * math.pi * t / 0.45)
        lean, throw = -12 * k, -40 * k
    elif t < 0.65:
        k = (t - 0.45) / 0.2
        lean, throw = -12 + 42 * k, -40 + 150 * k
    else:
        k = (t - 0.65) / 0.35
        lean, throw = 30 - 15 * k, 110 - 80 * k
    p.off["Hips"] = Vector((0, 0.03 * (lean < 0) - 0.04 * max(lean, 0) / 30, -0.05))
    p.dirs["Spine"] = up_dir(lean * 0.4)
    p.dirs["Spine1"] = up_dir(lean * 0.7)
    p.dirs["Spine2"] = up_dir(lean)
    p.dirs["Neck"] = up_dir(lean * 1.1)
    p.dirs["Head"] = up_dir(lean * 1.2)
    p.dirs["RightArm"] = limb_dir(throw, 20, "Right")
    p.dirs["RightForeArm"] = limb_dir(throw + 25, 10, "Right")
    p.dirs["LeftArm"] = limb_dir(35, 25, "Left")
    p.dirs["LeftForeArm"] = limb_dir(60, 15, "Left")
    for s in SIDES:
        p.dirs[f"{s}Foot"] = rig.flat_foot(s)
    return p


def b_slam(rig, t):
    """Boss: both fists overhead, then slam the ground. Impact at t = 0.55."""
    p = Pose()
    rig.stand_feet(p, 0.10)
    if t < 0.4:
        k = math.sin(0.5 * math.pi * t / 0.4)
        fwd, lean, dip = 70 + 105 * k, -12 * k, 0.0
    elif t < 0.55:
        k = (t - 0.4) / 0.15
        fwd, lean, dip = 175 - 130 * k, -12 + 62 * k, 0.28 * k
    else:
        k = (t - 0.55) / 0.45
        k = k * k * (3 - 2 * k)
        fwd, lean, dip = 45 + 15 * k, 50 - 40 * k, 0.28 * (1 - k)
    p.off["Hips"] = Vector((0, 0.05 * dip, -0.04 - dip))
    p.dirs["Spine"] = up_dir(lean * 0.4)
    p.dirs["Spine1"] = up_dir(lean * 0.7)
    p.dirs["Spine2"] = up_dir(lean)
    p.dirs["Neck"] = up_dir(lean * 0.5)
    p.dirs["Head"] = up_dir(lean * 0.2)
    for s in SIDES:
        p.dirs[f"{s}Arm"] = limb_dir(fwd, 12, s)
        p.dirs[f"{s}ForeArm"] = limb_dir(fwd + 8, 4, s)
        p.dirs[f"{s}Foot"] = rig.flat_foot(s)
    return p


def b_roar(rig, t):
    p = Pose()
    rig.stand_feet(p, 0.10)
    k = math.sin(math.pi * min(t / 0.8, 1.0)) if t < 0.8 else 0.0
    k = max(k, 0.0)
    shake = 3 * math.sin(2 * math.pi * 6 * t) * k
    p.off["Hips"] = Vector((0, 0.04 * k, -0.05))
    p.dirs["Spine"] = up_dir(-6 * k)
    p.dirs["Spine1"] = up_dir(-12 * k)
    p.dirs["Spine2"] = up_dir(-18 * k)
    p.dirs["Neck"] = up_dir(-10 * k)
    p.dirs["Head"] = up_dir(-35 * k + shake, shake)
    for s in SIDES:
        p.dirs[f"{s}Arm"] = limb_dir(40 + 30 * k, 25 + 50 * k, s)
        p.dirs[f"{s}ForeArm"] = limb_dir(60 + 60 * k, 35 + 30 * k, s)
        p.dirs[f"{s}Foot"] = rig.flat_foot(s)
    return p


# ======================================================================
# Player clips (rifle held with both hands, IK)
# ======================================================================

def _rifle_hands(rig, p, chest_drop=0.0, aim_low=0.0):
    sh_r = rig.shoulder["Right"]
    chest = rig.chest
    grip = Vector((sh_r.x + 0.06, sh_r.y - 0.24, sh_r.z - 0.20 - aim_low)) - chest
    fore = Vector((sh_r.x + 0.20, sh_r.y - 0.45, sh_r.z - 0.10 - aim_low)) - chest
    p.hand_chest["Right"] = grip + Vector((0, 0, -chest_drop))
    p.hand_chest["Left"] = fore + Vector((0, 0, -chest_drop))
    p.elbow_pole["Right"] = Vector((-1.0, 0.3, -0.8))
    p.elbow_pole["Left"] = Vector((0.6, 0.2, -1.0))


def p_idle(rig, t):
    p = Pose()
    two_pi = 2 * math.pi
    breathe = math.sin(two_pi * t)
    rig.stand_feet(p, 0.04)
    p.off["Hips"] = Vector((0.0, 0.0, -0.02 - 0.004 * breathe))
    p.dirs["Spine"] = up_dir(2)
    p.dirs["Spine1"] = up_dir(3 + 0.8 * breathe)
    p.dirs["Spine2"] = up_dir(4 + 1.2 * breathe)
    p.dirs["Neck"] = up_dir(2)
    p.dirs["Head"] = up_dir(-2)
    _rifle_hands(rig, p)
    for s in SIDES:
        p.dirs[f"{s}Foot"] = rig.flat_foot(s, 0, 8 * SIGN[s])
    return p


def make_run(move, period=0.66, stance=0.45, stride_k=0.55, lift_k=0.12, lean=10.0):
    def fn(rig, t):
        p = Pose()
        two_pi = 2 * math.pi
        stride = stride_k * rig.leg * 2
        lift = lift_k * rig.leg * 2
        mv = move.normalized()
        for s in SIDES:
            ph = t if s == "Left" else t + 0.5
            a, pitch = gait_foot(rig, s, ph, stride, lift, stance, mv)
            if abs(mv.x) > 0.5:  # strafing: keep the feet apart
                a.x += SIGN[s] * 0.05
            p.foot[s] = a
            p.dirs[f"{s}Foot"] = rig.flat_foot(s, pitch if mv.y < 0 else -pitch * 0.5)
        bob = 0.035 * (0.5 + 0.5 * math.cos(2 * two_pi * t))
        p.off["Hips"] = Vector((0.0, 0.0, -0.06 * rig.leg - bob))
        fwd_lean = lean * (-mv.y)
        side_lean = -6.0 * mv.x
        p.rot["Hips"] = rz(10 * math.sin(two_pi * t) * abs(mv.y))
        p.dirs["Spine"] = up_dir(fwd_lean * 0.5, side_lean * 0.5)
        p.dirs["Spine1"] = up_dir(fwd_lean * 0.8, side_lean)
        p.dirs["Spine2"] = up_dir(fwd_lean, side_lean)
        p.rot["Spine1"] = rz(-6 * math.sin(two_pi * t) * abs(mv.y))
        p.dirs["Neck"] = up_dir(fwd_lean * 0.3)
        p.dirs["Head"] = up_dir(-fwd_lean * 0.3)
        _rifle_hands(rig, p)
        return p
    return fn


def p_build(rig, t):
    """Crouched, hammering with the right hand (placing a turret)."""
    p = Pose()
    two_pi = 2 * math.pi
    rig.stand_feet(p, 0.10)
    p.foot["Left"] = p.foot["Left"] + Vector((0, -0.15, 0))
    p.off["Hips"] = Vector((0, 0.10, -0.42 * rig.leg))
    p.dirs["Spine"] = up_dir(25)
    p.dirs["Spine1"] = up_dir(35)
    p.dirs["Spine2"] = up_dir(40)
    p.dirs["Neck"] = up_dir(20)
    p.dirs["Head"] = up_dir(30)
    hammer = 0.5 + 0.5 * math.sin(2 * two_pi * t)
    base = Vector((rig.shoulder["Right"].x * 0.5, -0.45, 0.25 * rig.leg + 0.25 * hammer))
    p.hand["Right"] = base
    p.hand["Left"] = Vector((rig.shoulder["Left"].x * 0.6, -0.42, 0.18 * rig.leg))
    p.elbow_pole["Right"] = Vector((-1.0, 0.5, -0.3))
    p.elbow_pole["Left"] = Vector((1.0, 0.5, -0.3))
    for s in SIDES:
        p.dirs[f"{s}Foot"] = rig.flat_foot(s)
    return p


# ======================================================================
# Clip sets per character
# ======================================================================

def zombie_clips(kind):
    walk_t, walk_st = 1.05, 0.62
    clips = [
        Clip("Idle", 2.4, z_idle),
        Clip("Walk", walk_t, make_walk(period=walk_t, stance=walk_st), speed=-1),
        Clip("Attack", 1.0, z_attack, loop=False, events={"hit": 0.45}),
        Clip("Hit", 0.4, z_hit, loop=False),
        Clip("Death", 1.6, z_death, loop=False),
    ]
    if kind == "Spitter":
        clips.append(Clip("Spit", 1.0, z_spit, loop=False, events={"release": 0.55}))
    if kind == "Boss":
        clips[1] = Clip("Walk", 1.3, make_walk(stride_k=0.36, period=1.3, stance=0.6, lift_k=0.06, limp=False,
                                               lean=8.0, sway=0.06, bob=0.04, heavy=True), speed=-1)
        clips.append(Clip("Slam", 1.6, b_slam, loop=False, events={"hit": 0.55}))
        clips.append(Clip("Roar", 1.5, b_roar, loop=False))
    return clips


def player_clips():
    period, stance, stride_k = 0.66, 0.45, 0.55
    return [
        Clip("Idle", 2.5, p_idle),
        Clip("RunForward", period, make_run(FWD, period, stance, stride_k), speed=-1),
        Clip("RunBackward", 0.75, make_run(-FWD, 0.75, 0.5, 0.42, lean=6.0), speed=-1),
        Clip("StrafeLeft", 0.7, make_run(LEFT, 0.7, 0.5, 0.36, 0.09), speed=-1),
        Clip("StrafeRight", 0.7, make_run(-LEFT, 0.7, 0.5, 0.36, 0.09), speed=-1),
        Clip("Build", 1.0, p_build),
        Clip("Death", 1.6, z_death, loop=False),
    ]


def ground_speed(rig, clip):
    """Measure how fast the stance foot slides backwards = speed the body must move."""
    if not clip.loop or clip.speed != -1:
        return 0.0
    n = 60
    best = 0.0
    for s in SIDES:
        pts = []
        for i in range(n):
            pose = clip.fn(rig, i / n)
            if s in pose.foot:
                pts.append(pose.foot[s])
        if len(pts) < 2:
            continue
        # stance = frames where the ankle is at rest height; take the slide distance
        zs = min(p.z for p in pts)
        st = [p for p in pts if p.z < zs + 0.005]
        if len(st) > 1:
            dist = (st[0] - st[-1]).length
            dur = clip.seconds * len(st) / n
            best = max(best, dist / max(dur, 1e-4))
    return best


def bake_all(arm, clips, meta_path=None, extra_meta=None):
    rig = Rig(arm)
    meta = {"clips": {}}
    for c in clips:
        bake_clip(rig, c)
        meta["clips"][c.name] = {
            "seconds": c.seconds, "loop": c.loop, "events": c.events,
            "groundSpeed": round(ground_speed(rig, c), 3),
        }
    reset_pose(arm)
    if extra_meta:
        meta.update(extra_meta)
    meta["height"] = round(rig.height, 3)
    meta["legLength"] = round(rig.leg, 3)
    if meta_path:
        with open(meta_path, "w", encoding="utf-8") as fh:
            json.dump(meta, fh, indent=2)
    return meta
