"""Deterministic Blender 5.3 generator for the Aibou EVE-fleet benchmark spaceships.

Builds four hard-surface sci-fi ship archetypes (interceptor, frigate, cruiser, dreadnought)
with bmesh, applies Bevel + Triangulate modifiers, bakes per-face panel vertex colors and
box-projected UVs, and exports each ship as a binary glTF into ``assets/fleet``.

Conventions (glTF space): +Z forward (nose), +Y up, +X right; ships are centered on their
bounds and scaled to a fixed bounding-sphere radius per class.

Usage:
    blender --background --factory-startup --python scripts/generate_fleet_assets.py [-- --output <dir>]
"""

import math
import os
import random
import sys

import bmesh
import bpy

HULL, ACCENT, GLOW = 0, 1, 2

SHIP_SPECS = {
    # name: (seed, bounding radius in meters, accent base color, glow color, glow strength)
    "interceptor": (101, 1.0, (0.78, 0.80, 0.84), (0.10, 0.85, 1.00), 14.0),
    "frigate": (202, 1.5, (0.74, 0.62, 0.44), (1.00, 0.52, 0.10), 14.0),
    "cruiser": (303, 2.2, (0.60, 0.66, 0.76), (0.22, 0.42, 1.00), 16.0),
    "dreadnought": (404, 3.0, (0.58, 0.57, 0.60), (0.45, 0.78, 1.00), 18.0),
}


# ---------------------------------------------------------------------------------------------
# Section helpers (all coordinates are glTF ship space: x right, y up, z forward)
# ---------------------------------------------------------------------------------------------

def oct_z(cx, cy, z, hw, hh, ch):
    """Chamfered rectangle (octagon) in the XY plane at depth z."""
    c = min(ch, hw * 0.9, hh * 0.9)
    return [
        (cx + hw, cy - hh + c, z), (cx + hw, cy + hh - c, z), (cx + hw - c, cy + hh, z), (cx - hw + c, cy + hh, z),
        (cx - hw, cy + hh - c, z), (cx - hw, cy - hh + c, z), (cx - hw + c, cy - hh, z), (cx + hw - c, cy - hh, z),
    ]


def rect_z(cx, cy, z, hw, hh):
    return [(cx + hw, cy - hh, z), (cx + hw, cy + hh, z), (cx - hw, cy + hh, z), (cx - hw, cy - hh, z)]


def rect_y(cx, y, cz, hw, hd):
    return [(cx + hw, y, cz - hd), (cx + hw, y, cz + hd), (cx - hw, y, cz + hd), (cx - hw, y, cz - hd)]


def ring_z(cx, cy, z, r, seg):
    return [(cx + r * math.cos(2.0 * math.pi * i / seg), cy + r * math.sin(2.0 * math.pi * i / seg), z) for i in range(seg)]


def wing_x(x, y, z0, z1, t):
    """Faceted airfoil section in the YZ plane at span position x (z0 = trailing, z1 = leading edge)."""
    c = z1 - z0
    return [
        (x, y, z1), (x, y + t * 0.5, z1 - 0.22 * c), (x, y + t * 0.35, z0 + 0.12 * c),
        (x, y, z0), (x, y - t * 0.35, z0 + 0.12 * c), (x, y - t * 0.5, z1 - 0.22 * c),
    ]


def fin_y(y, cx, z0, z1, t):
    """Faceted fin section in the XZ plane at height y."""
    c = z1 - z0
    return [(cx, y, z1), (cx + t * 0.5, y, z1 - 0.3 * c), (cx + t * 0.5, y, z0), (cx - t * 0.5, y, z0), (cx - t * 0.5, y, z1 - 0.3 * c)]


# ---------------------------------------------------------------------------------------------
# Ship builder
# ---------------------------------------------------------------------------------------------

class ShipBuilder:
    def __init__(self, seed):
        self.bm = bmesh.new()
        self.col = self.bm.loops.layers.float_color.new("Color")
        self.uv = self.bm.loops.layers.uv.new("UVMap")
        self.rng = random.Random(seed)

    def _vert(self, p):
        # glTF (x, y, z) -> Blender (x, -z, y); the exporter's +Y-up conversion maps it back exactly.
        return self.bm.verts.new((p[0], -p[2], p[1]))

    def _face(self, verts, mat, color):
        face = self.bm.faces.new(verts)
        face.material_index = mat
        j = 1.0 if mat == GLOW else self.rng.uniform(0.88, 1.0)
        c = (color[0] * j, color[1] * j, color[2] * j, 1.0)
        for loop in face.loops:
            loop[self.col] = c
        return face

    def loft(self, rings, mat=HULL, color=(1.0, 1.0, 1.0), cap_mat=None, cap_color=None, caps=(True, True)):
        """Closed loft through equally sized section rings; optional distinct material on the end cap."""
        vr = [[self._vert(p) for p in ring] for ring in rings]
        n = len(rings[0])
        for a, b in zip(vr, vr[1:]):
            for i in range(n):
                j = (i + 1) % n
                self._face([a[i], a[j], b[j], b[i]], mat, color)
        if caps[0]:
            self._face(list(reversed(vr[0])), cap_mat if cap_mat is not None else mat, cap_color or color)
        if caps[1]:
            self._face(vr[-1], mat, color)

    def box(self, cx, cy, cz, hx, hy, hz, mat=HULL, color=(1.0, 1.0, 1.0)):
        self.loft([rect_z(cx, cy, cz - hz, hx, hy), rect_z(cx, cy, cz + hz, hx, hy)], mat, color)

    def cylinder(self, cx, cy, profile, seg, mat=HULL, color=(1.0, 1.0, 1.0), rear_mat=None, rear_color=None):
        """Revolved z-axis profile [(z, r), ...] ordered rear to front."""
        self.loft([ring_z(cx, cy, z, r, seg) for z, r in profile], mat, color, cap_mat=rear_mat, cap_color=rear_color)

    def engine(self, cx, cy, z_rear, length, radius, seg, glow_color, flare=1.18):
        """Thruster bell with an inset emissive core disc facing aft."""
        self.cylinder(cx, cy, [
            (z_rear, radius * flare), (z_rear + length * 0.18, radius), (z_rear + length * 0.75, radius * 0.92),
            (z_rear + length, radius * 0.55)], seg, HULL, (0.55, 0.57, 0.62))
        self.cylinder(cx, cy, [(z_rear - 0.04 * radius, radius * 0.82), (z_rear + 0.05 * radius, radius * 0.82)],
                      seg, GLOW, glow_color, rear_mat=GLOW, rear_color=glow_color)

    def greebles(self, count, x_range, y, z_range, size, mat=ACCENT, color=(1.0, 1.0, 1.0), mirror=True):
        for _ in range(count):
            x = self.rng.uniform(*x_range)
            z = self.rng.uniform(*z_range)
            hx = self.rng.uniform(0.4, 1.0) * size
            hz = self.rng.uniform(0.6, 1.6) * size
            hy = self.rng.uniform(0.25, 0.6) * size
            self.box(x, y + hy * 0.5, z, hx, hy, hz, mat, color)
            if mirror:
                self.box(-x, y + hy * 0.5, z, hx, hy, hz, mat, color)


# ---------------------------------------------------------------------------------------------
# Archetypes
# ---------------------------------------------------------------------------------------------

def build_interceptor(b, glow):
    hull = (1.0, 1.0, 1.0)
    canopy = (0.05, 0.16, 0.22)
    # Dart fuselage tapering to a sharp nose.
    b.loft([oct_z(0, 0.00, -1.70, 0.30, 0.22, 0.08), oct_z(0, 0.02, -1.00, 0.40, 0.29, 0.11),
            oct_z(0, 0.04, -0.10, 0.36, 0.27, 0.10), oct_z(0, 0.03, 0.80, 0.22, 0.17, 0.07),
            oct_z(0, 0.00, 1.55, 0.09, 0.07, 0.03), oct_z(0, -0.02, 2.05, 0.02, 0.02, 0.006)], HULL, hull)
    # Cockpit canopy.
    b.loft([oct_z(0, 0.25, -0.55, 0.15, 0.05, 0.035), oct_z(0, 0.33, -0.10, 0.18, 0.10, 0.05),
            oct_z(0, 0.30, 0.35, 0.14, 0.08, 0.04), oct_z(0, 0.20, 0.85, 0.05, 0.03, 0.012)], ACCENT, canopy)
    # Dorsal spine stripe.
    b.box(0, 0.30, -1.05, 0.05, 0.04, 0.45, ACCENT)
    for s in (-1.0, 1.0):
        # Swept wings with dihedral droop.
        b.loft([wing_x(s * 0.30, -0.02, -1.30, 0.55, 0.10), wing_x(s * 0.95, -0.07, -1.45, -0.30, 0.07),
                wing_x(s * 1.70, -0.13, -1.62, -1.15, 0.04)], HULL, hull)
        # Wingtip accent blades and leading-edge strake.
        b.loft([fin_y(-0.30, s * 1.72, -1.75, -1.05, 0.05), fin_y(0.10, s * 1.74, -1.68, -1.20, 0.04)], ACCENT)
        b.loft([wing_x(s * 0.32, 0.02, -0.10, 0.95, 0.05), wing_x(s * 0.62, -0.02, -0.40, 0.10, 0.03)], ACCENT)
        # Twin rear engine pods with cyan emissive cores.
        b.cylinder(s * 0.58, -0.02, [(-1.70, 0.20), (-1.20, 0.22), (-0.50, 0.19), (-0.15, 0.08)], 12, HULL, hull)
        b.engine(s * 0.58, -0.02, -2.02, 0.36, 0.19, 12, glow)
        # Canted tail fins on the pods.
        b.loft([fin_y(0.12, s * 0.58, -1.65, -0.90, 0.05), fin_y(0.55, s * 0.68, -1.75, -1.35, 0.035)], HULL, hull)
        # Gun barrels under the wing roots.
        b.cylinder(s * 0.36, -0.20, [(-0.20, 0.035), (1.05, 0.035), (1.10, 0.02)], 6, ACCENT)


def build_frigate(b, glow):
    hull = (1.0, 1.0, 1.0)
    for s in (-1.0, 1.0):
        x = s * 0.62
        # Angular twin hulls.
        b.loft([oct_z(x, 0.00, -2.30, 0.34, 0.30, 0.10), oct_z(x, 0.02, -1.40, 0.42, 0.36, 0.13),
                oct_z(x, 0.02, 0.40, 0.40, 0.34, 0.13), oct_z(x, 0.00, 1.50, 0.30, 0.26, 0.10),
                oct_z(x, -0.04, 2.20, 0.14, 0.14, 0.05)], HULL, hull)
        # Armored prow plates (layered wedges).
        b.loft([oct_z(x, 0.10, 0.90, 0.46, 0.08, 0.03), oct_z(x, 0.06, 1.80, 0.34, 0.07, 0.03),
                oct_z(x, 0.00, 2.35, 0.12, 0.04, 0.015)], ACCENT)
        b.loft([oct_z(x + s * 0.40, 0.00, 0.20, 0.06, 0.26, 0.03), oct_z(x + s * 0.34, -0.02, 1.40, 0.05, 0.20, 0.03)], ACCENT)
        # Hull ribs.
        for k in range(5):
            z = -1.9 + k * 0.42
            b.box(x + s * 0.40, 0.0, z, 0.05, 0.28, 0.07, ACCENT)
        # Dual amber thruster bells.
        b.engine(x, 0.0, -2.75, 0.50, 0.28, 14, glow)
        # Ventral fins.
        b.loft([fin_y(-0.30, x, -2.20, -0.80, 0.08), fin_y(-0.80, x, -2.35, -1.70, 0.05)], HULL, hull)
    # Central spine connecting both hulls.
    b.loft([oct_z(0, 0.10, -1.80, 0.36, 0.16, 0.05), oct_z(0, 0.12, -0.40, 0.42, 0.20, 0.06),
            oct_z(0, 0.10, 0.80, 0.30, 0.16, 0.05)], HULL, hull)
    # Spinal railgun with accent coils.
    b.cylinder(0, 0.05, [(-1.20, 0.12), (1.20, 0.12), (2.90, 0.09), (3.10, 0.06)], 10, HULL, hull)
    for k in range(6):
        z = 0.2 + k * 0.42
        b.cylinder(0, 0.05, [(z, 0.16), (z + 0.12, 0.16)], 10, ACCENT)
    # Dorsal sensor mast with crossbars and dish.
    b.loft([rect_y(0, 0.20, -0.70, 0.10, 0.25), rect_y(0, 1.30, -0.80, 0.04, 0.08)], HULL, hull)
    b.box(0, 0.95, -0.75, 0.45, 0.025, 0.04, ACCENT)
    b.box(0, 1.18, -0.78, 0.30, 0.02, 0.03, ACCENT)
    b.cylinder(0, 1.38, [(-0.85, 0.20), (-0.80, 0.24), (-0.72, 0.05)], 12, ACCENT)
    b.cylinder(0, 1.38, [(-0.72, 0.03), (-0.55, 0.015)], 6, GLOW, glow)
    # Bridge block.
    b.loft([oct_z(0, 0.32, -1.50, 0.24, 0.12, 0.05), oct_z(0, 0.36, -0.95, 0.20, 0.10, 0.04)], ACCENT)
    b.greebles(4, (0.40, 0.85), 0.34, (-1.8, 1.2), 0.07)


def build_cruiser(b, glow):
    hull = (1.0, 1.0, 1.0)
    # Main broadside hull.
    b.loft([oct_z(0, 0.00, -3.00, 0.80, 0.50, 0.18), oct_z(0, 0.05, -2.00, 1.05, 0.62, 0.24),
            oct_z(0, 0.05, -0.20, 1.10, 0.64, 0.26), oct_z(0, 0.02, 1.40, 0.90, 0.50, 0.22),
            oct_z(0, -0.04, 2.60, 0.52, 0.32, 0.14), oct_z(0, -0.08, 3.30, 0.18, 0.14, 0.06)], HULL, hull)
    # Armored bow wedge plates.
    b.loft([oct_z(0, 0.38, 1.00, 0.95, 0.10, 0.04), oct_z(0, 0.28, 2.40, 0.60, 0.09, 0.04),
            oct_z(0, 0.10, 3.45, 0.16, 0.05, 0.02)], ACCENT)
    b.loft([oct_z(0, -0.42, 1.00, 0.85, 0.08, 0.03), oct_z(0, -0.32, 2.50, 0.50, 0.07, 0.03),
            oct_z(0, -0.14, 3.35, 0.14, 0.04, 0.015)], ACCENT)
    for s in (-1.0, 1.0):
        # Terraced hull ribs stepping down the flanks.
        for k in range(6):
            z = -2.6 + k * 0.80
            w = 1.10 - abs(z + 0.2) * 0.09
            b.box(s * (w + 0.05), 0.08, z, 0.07, 0.42 - k * 0.015, 0.14, ACCENT)
        # Broadside sponson turrets.
        for z in (-1.5, -0.3, 0.9):
            b.cylinder(s * 1.20, 0.10, [(z - 0.22, 0.18), (z + 0.22, 0.18)], 8, HULL, hull)
            b.cylinder(s * 1.30, 0.10, [(z - 0.05, 0.04), (z + 0.75, 0.035)], 10, ACCENT)
        # Drive nacelles flanking the plasma array.
        b.loft([oct_z(s * 0.95, -0.10, -3.40, 0.30, 0.30, 0.10), oct_z(s * 0.95, -0.08, -1.80, 0.32, 0.32, 0.11),
                oct_z(s * 0.95, -0.12, -0.90, 0.16, 0.16, 0.05)], HULL, hull)
        b.engine(s * 0.95, -0.10, -3.75, 0.45, 0.26, 10, glow)
    # Dorsal turret batteries (twin-barrel).
    for z in (-0.9, 0.3, 1.4):
        b.cylinder(0, 0.70, [(z - 0.32, 0.34), (z + 0.32, 0.34)], 10, HULL, hull)
        b.loft([oct_z(0, 0.88, z - 0.26, 0.26, 0.12, 0.05), oct_z(0, 0.88, z + 0.24, 0.22, 0.10, 0.04)], ACCENT)
        for bx in (-0.09, 0.09):
            b.cylinder(bx, 0.88, [(z + 0.20, 0.035), (z + 1.05, 0.03)], 6, ACCENT)
    # Command bridge.
    b.loft([oct_z(0, 0.78, -2.70, 0.55, 0.22, 0.08), oct_z(0, 0.82, -1.70, 0.42, 0.20, 0.07)], HULL, hull)
    b.loft([oct_z(0, 1.10, -2.50, 0.36, 0.14, 0.05), oct_z(0, 1.12, -1.90, 0.30, 0.12, 0.04)], ACCENT)
    b.box(0, 1.14, -1.86, 0.24, 0.025, 0.02, GLOW, glow)
    b.cylinder(0, 1.40, [(-2.30, 0.02), (-2.15, 0.02)], 6, ACCENT)
    # Blue plasma drive array (2x3 nozzles).
    for ex in (-0.40, 0.0, 0.40):
        for ey in (-0.18, 0.22):
            b.engine(ex, ey, -3.32, 0.35, 0.16, 10, glow)


def build_dreadnought(b, glow):
    hull = (1.0, 1.0, 1.0)
    # Tier 1: base armored hull.
    b.loft([oct_z(0, 0.00, -4.20, 1.30, 0.80, 0.30), oct_z(0, 0.05, -3.00, 1.65, 0.95, 0.38),
            oct_z(0, 0.05, 0.00, 1.75, 1.00, 0.40), oct_z(0, 0.00, 2.40, 1.45, 0.80, 0.34),
            oct_z(0, -0.10, 4.00, 0.80, 0.50, 0.20), oct_z(0, -0.15, 4.80, 0.30, 0.22, 0.09)], HULL, hull)
    # Tier 2 and tier 3 superstructure.
    b.loft([oct_z(0, 1.05, -3.60, 1.05, 0.30, 0.12), oct_z(0, 1.10, -1.80, 1.20, 0.34, 0.14),
            oct_z(0, 1.05, 1.60, 0.95, 0.28, 0.12), oct_z(0, 0.95, 3.00, 0.40, 0.16, 0.06)], HULL, hull)
    b.loft([oct_z(0, 1.55, -3.20, 0.70, 0.24, 0.10), oct_z(0, 1.58, -1.20, 0.76, 0.26, 0.10),
            oct_z(0, 1.50, 0.80, 0.50, 0.20, 0.08)], ACCENT)
    # Ventral keel blade.
    b.loft([fin_y(-0.70, 0, -3.80, 3.60, 0.60), fin_y(-1.50, 0, -3.20, 2.20, 0.34), fin_y(-1.85, 0, -2.40, 0.60, 0.16)], HULL, hull)
    # Bow armor.
    b.loft([oct_z(0, 0.62, 1.80, 1.40, 0.12, 0.05), oct_z(0, 0.48, 3.60, 0.85, 0.11, 0.05),
            oct_z(0, 0.20, 4.95, 0.26, 0.06, 0.02)], ACCENT)
    for s in (-1.0, 1.0):
        # Side launch bays with emissive bay lights.
        b.loft([oct_z(s * 1.95, -0.05, -2.60, 0.34, 0.62, 0.14), oct_z(s * 1.98, -0.05, 1.20, 0.36, 0.64, 0.15),
                oct_z(s * 1.90, -0.08, 2.20, 0.22, 0.42, 0.09)], HULL, hull)
        for k in range(4):
            z = -2.20 + k * 0.85
            b.box(s * 2.30, -0.05, z, 0.03, 0.36, 0.30, ACCENT, (0.05, 0.06, 0.08))
            b.box(s * 2.32, 0.34, z, 0.02, 0.025, 0.26, GLOW, glow)
        # Armor ribs along the flanks.
        for k in range(8):
            z = -3.80 + k * 1.00
            b.box(s * 1.70, 0.55, z, 0.12, 0.10, 0.18, ACCENT)
        # Broadside batteries on tier 2.
        for z in (-2.6, -1.2, 0.2, 1.4):
            b.cylinder(s * 1.05, 1.36, [(z - 0.22, 0.22), (z + 0.22, 0.22)], 10, HULL, hull)
            b.cylinder(s * 1.12, 1.46, [(z, 0.04), (z + 0.85, 0.035)], 6, ACCENT)
            b.cylinder(s * 0.98, 1.46, [(z, 0.04), (z + 0.85, 0.035)], 6, ACCENT)
    # Bridge tower.
    b.loft([rect_y(0, 1.70, -3.00, 0.42, 0.55), rect_y(0, 2.70, -3.10, 0.30, 0.40)], HULL, hull)
    b.loft([oct_z(0, 2.85, -3.55, 0.55, 0.16, 0.06), oct_z(0, 2.88, -2.60, 0.48, 0.14, 0.05)], ACCENT)
    b.box(0, 2.88, -2.58, 0.40, 0.03, 0.02, GLOW, glow)
    b.loft([rect_y(0, 3.00, -3.15, 0.05, 0.05), rect_y(0, 3.70, -3.15, 0.02, 0.02)], ACCENT)
    b.box(0, 3.35, -3.15, 0.30, 0.02, 0.02, ACCENT)
    # Quad reactor thrusters.
    for ex in (-0.75, 0.75):
        for ey in (-0.30, 0.45):
            b.engine(ex, ey, -4.85, 0.75, 0.40, 16, glow)
    b.greebles(10, (0.82, 1.00), 1.30, (-3.0, 1.0), 0.09)


BUILDERS = {
    "interceptor": build_interceptor,
    "frigate": build_frigate,
    "cruiser": build_cruiser,
    "dreadnought": build_dreadnought,
}


# ---------------------------------------------------------------------------------------------
# Materials, finishing, export
# ---------------------------------------------------------------------------------------------

def make_material(name, base, metallic, roughness, emission=None, strength=0.0):
    mat = bpy.data.materials.new(name)
    if not mat.node_tree:
        mat.use_nodes = True
    bsdf = next(n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    bsdf.inputs["Base Color"].default_value = (base[0], base[1], base[2], 1.0)
    bsdf.inputs["Metallic"].default_value = metallic
    bsdf.inputs["Roughness"].default_value = roughness
    if emission is not None:
        bsdf.inputs["Emission Color"].default_value = (emission[0], emission[1], emission[2], 1.0)
        bsdf.inputs["Emission Strength"].default_value = strength
    return mat


def box_project_uvs(bm, uv_layer, scale):
    for face in bm.faces:
        n = face.normal
        ax = max(range(3), key=lambda i: abs(n[i]))
        u_axis, v_axis = [(1, 2), (0, 2), (0, 1)][ax]
        for loop in face.loops:
            co = loop.vert.co
            loop[uv_layer].uv = (co[u_axis] * scale, co[v_axis] * scale)


def finish_ship(name, builder, radius):
    bm = builder.bm
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])

    # Center on bounds and normalize to the class bounding-sphere radius.
    lo = [min(v.co[i] for v in bm.verts) for i in range(3)]
    hi = [max(v.co[i] for v in bm.verts) for i in range(3)]
    center = [(lo[i] + hi[i]) * 0.5 for i in range(3)]
    for v in bm.verts:
        v.co.x -= center[0]
        v.co.y -= center[1]
        v.co.z -= center[2]
    r = max(v.co.length for v in bm.verts)
    k = radius / r
    for v in bm.verts:
        v.co *= k
    bm.normal_update()
    box_project_uvs(bm, builder.uv, 1.0 / radius)

    mesh = bpy.data.meshes.new(name)
    bm.to_mesh(mesh)
    bm.free()
    mesh.color_attributes.active_color = mesh.color_attributes["Color"]

    obj = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(obj)

    bevel = obj.modifiers.new("Bevel", "BEVEL")
    bevel.width = 0.012 * radius
    bevel.segments = 1
    bevel.limit_method = "ANGLE"
    bevel.angle_limit = math.radians(40.0)
    bevel.use_clamp_overlap = True
    tri = obj.modifiers.new("Triangulate", "TRIANGULATE")
    tri.quad_method = "BEAUTY"
    tri.ngon_method = "BEAUTY"

    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    for mod in list(obj.modifiers):
        bpy.ops.object.modifier_apply(modifier=mod.name)

    # Bevel UV interpolation can differ by 1 ulp between runs; quantize so exports are byte-identical.
    for layer in mesh.uv_layers:
        for d in layer.data:
            d.uv = (round(d.uv[0] * 4096.0) / 4096.0, round(d.uv[1] * 4096.0) / 4096.0)

    # Smooth across bevel chamfers, keep hard panel creases.
    for poly in mesh.polygons:
        poly.use_smooth = True
    if hasattr(mesh, "set_sharp_from_angle"):
        mesh.set_sharp_from_angle(angle=math.radians(32.0))
    else:
        for poly in mesh.polygons:
            poly.use_smooth = False
    return obj


def export_ship(obj, path):
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    kwargs = dict(
        filepath=path,
        export_format="GLB",
        use_selection=True,
        export_apply=True,
        export_yup=True,
        export_normals=True,
        export_texcoords=True,
        export_tangents=False,
        export_materials="EXPORT",
        export_animations=False,
        export_cameras=False,
        export_lights=False,
        export_extras=False,
    )
    try:
        bpy.ops.export_scene.gltf(export_vertex_color="ACTIVE", **kwargs)
    except TypeError:
        bpy.ops.export_scene.gltf(export_colors=True, **kwargs)


def parse_output_dir():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    if "--output" in argv:
        return os.path.abspath(argv[argv.index("--output") + 1])
    repo_root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    return os.path.join(repo_root, "assets", "fleet")


def main():
    out_dir = parse_output_dir()
    os.makedirs(out_dir, exist_ok=True)

    for name, (seed, radius, accent, glow, strength) in SHIP_SPECS.items():
        bpy.ops.wm.read_factory_settings(use_empty=True)
        materials = [
            make_material(f"{name}_Hull", (0.075, 0.082, 0.095), 0.90, 0.38),
            make_material(f"{name}_Accent", accent, 0.55, 0.30),
            make_material(f"{name}_EngineGlow", glow, 0.0, 0.25, glow, strength),
        ]
        builder = ShipBuilder(seed)
        BUILDERS[name](builder, glow)
        obj = finish_ship(name, builder, radius)
        for mat in materials:
            obj.data.materials.append(mat)
        path = os.path.join(out_dir, f"{name}.glb")
        export_ship(obj, path)
        tris = sum(len(p.vertices) - 2 for p in obj.data.polygons)
        print(f"[fleet] {name:<12} tris={tris:5d} verts={len(obj.data.vertices):5d} -> {path}")


if __name__ == "__main__":
    main()
