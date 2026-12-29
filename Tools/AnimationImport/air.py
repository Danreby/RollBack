"""Pulos e queda do player: poses que seguem a velocidade vertical, em vez de um clipe com tempo próprio.

A-Jump e A-RunJump não tocam no relógio: o quadro sai da fase do pulo (0 = saindo do chão, 0,5 = ponto mais
alto, 1 = caindo na velocidade da saída), então o corpo recolhe no alto e abre para pousar em qualquer altura
de pulo. A-Fall é um laço para quedas longas: os braços procuram equilíbrio e as pernas pedalam devagar.

Fontes: Quaternius UAL1/UAL2 e Mesh2Motion (CC0). Uso: python3 air.py
"""
import os
import sys
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import parkour as pk                    # noqa: E402
from parkour import basis, blend, smooth, turn  # noqa: E402

UP, RIGHT, FORWARD = np.eye(3)[1], np.eye(3)[0], np.eye(3)[2]
UAL1, UAL2 = 'UAL1_Standard.glb', 'UAL2_Source_RM.glb'
FRAMES = 41


def centered(p, y=None):
    p = p.copy()
    p.hips = np.array([0.0, p.hips[1] if y is None else y, 0.0])
    return p


def arm(p, side, up, forward, out, bend=None, palm=(-0.15, -0.75, 0.55), flex=-14):
    """Aponta o braço: 'up', 'forward' e 'out' são a direção da mão vista do ombro. palm: para onde a palma olha (x para
    fora do corpo). flex: graus que a mão dobra para a palma.

    A mão segue o antebraço. Guardar a rotação que ela tinha no clipe de origem, com o braço em outro lugar, dobraria o
    pulso em mais de 90 graus."""
    s = -1.0 if side == 'L' else 1.0
    P = p.fk()[1]
    shoulder = P[f'B_{side}_UpperArm']
    length = np.linalg.norm(P[f'B_{side}_Forearm'] - shoulder) + np.linalg.norm(P[f'B_{side}_Hand'] - P[f'B_{side}_Forearm'])
    aim = np.array([s * out, up, forward])
    aim = aim / np.linalg.norm(aim) * length * (0.86 if bend is None else bend)
    p.hand(side, shoulder + aim, pole=np.array([s * 0.5, -0.6, -0.8]))
    names = [f'B_{side}_{b}' for b in ('UpperArm', 'Forearm', 'Hand')]
    P = p.fk()[1]
    shoulder, elbow, wrist = (P[n] for n in names)
    line = (wrist - shoulder) / np.linalg.norm(wrist - shoulder)
    hinge = (elbow - shoulder) - ((elbow - shoulder) @ line) * line     # para onde o cotovelo aponta
    side_out = np.array([s, 0.0, 0.0])
    upper = basis(elbow - shoulder, -hinge) @ basis(side_out, FORWARD).T
    fore = basis(wrist - elbow, -hinge) @ basis(side_out, FORWARD).T
    held = basis(wrist - elbow, [s * palm[0], palm[1], palm[2]]) @ basis(side_out, -UP).T
    rel = fore.T @ held
    twist = np.clip(np.degrees(np.arctan2(rel[2, 1] - rel[1, 2], rel[1, 1] + rel[2, 2])), -70, 70)
    # a torção se divide com o antebraço: sozinha no pulso ela estrangularia a malha
    for name, d in zip(names, (upper, fore @ turn(RIGHT, 0.6 * twist), fore @ turn(RIGHT, twist) @ turn(FORWARD, -s * flex))):
        p.set_global(name, d @ p.tgt.world_rot[name])
    return p


def leg(p, side, down, forward, out=0.10, toe=0.0):
    """Leva o tornozelo a um ponto relativo ao quadril (m) e aponta o pé."""
    s = -1.0 if side == 'L' else 1.0
    p.foot(side, p.hips + np.array([s * out, -down, forward]), pole=np.array([s * 0.12, 0.1, 1.0]))
    if toe:
        p.spin(f'B_{side}_Foot', RIGHT, toe)
    return p


def track(keys):
    """keys: [(fase, pose)] -> FRAMES quadros, com passagem suave entre as poses."""
    out = []
    for f in range(FRAMES):
        u = f / (FRAMES - 1)
        i = max(0, min(len(keys) - 2, sum(u >= k[0] for k in keys) - 1))
        a, b = keys[i], keys[i + 1]
        out.append(blend(a[1], b[1], smooth(a[0], b[0], u)))
    # as passagens param em cada pose: uma média curta tira os degraus
    for _ in range(3):
        out = [out[0]] + [blend(blend(out[i - 1], out[i + 1], 0.5), out[i], 0.5) for i in range(1, FRAMES - 1)] + [out[-1]]
    return out


def build(lib):
    ninja, start = lib.clip(UAL2, 'NinjaJump_Start'), lib.clip(UAL1, 'Jump_Start')
    land, tuck = lib.clip(UAL1, 'Jump_Land')[0], lib.clip(UAL2, 'NinjaJump_Idle_Loop')[0]
    leap = lib.clip('jump-running')
    stand = 1.31

    # ---- parado: estica, recolhe os joelhos, abre os braços e procura o chão
    push = centered(ninja[3], stand + 0.05)
    arm(arm(push, 'L', 1.0, 0.45, 0.25), 'R', 1.0, 0.30, 0.30)
    leg(leg(push, 'L', 1.14, 0.02, toe=38), 'R', 1.12, -0.12, toe=42)
    knee = centered(start[10], stand)
    arm(arm(knee, 'L', 0.35, 0.75, 0.55), 'R', 0.25, -0.35, 0.90)
    top = centered(tuck, stand - 0.02)
    arm(arm(top, 'L', 0.10, 0.65, 0.75), 'R', 0.30, -0.45, 0.85)
    opened = centered(start[30], stand - 0.02)
    opened.spin('B_Spine', RIGHT, 8)
    arm(arm(opened, 'L', 0.62, 0.25, 0.80), 'R', 0.70, -0.05, 0.75)
    leg(leg(opened, 'L', 0.78, 0.26), 'R', 0.98, -0.10, toe=18)
    reach = centered(land, stand - 0.04)
    reach.spin('B_Spine', RIGHT, 12)
    arm(arm(reach, 'L', 0.85, 0.10, 0.62), 'R', 0.92, 0.02, 0.58)
    leg(leg(reach, 'L', 1.13, 0.16, toe=6), 'R', 1.10, -0.06, toe=20)
    jump = track([(0.0, push), (0.22, knee), (0.48, top), (0.76, opened), (1.0, reach)])

    # ---- correndo: passada de salto, joelhos recolhidos no alto e a perna da frente busca o chão
    stride = centered(leap[18], stand + 0.03)
    stride.spin('B_Spine', RIGHT, -6)
    arm(arm(stride, 'L', -0.10, -0.80, 0.55), 'R', 0.55, 0.85, 0.25)
    leg(leg(stride, 'L', 0.62, 0.55, toe=10), 'R', 0.82, -0.78, toe=48)
    flight = centered(leap[24], stand + 0.02)
    arm(arm(flight, 'L', 0.18, -0.55, 0.85), 'R', 0.42, 0.45, 0.85)
    leg(leg(flight, 'L', 0.58, 0.62), 'R', 0.62, -0.72, toe=40)
    gather = blend(centered(leap[24], stand), centered(tuck, stand), 0.6)
    gather.spin('B_Spine', RIGHT, 10)
    arm(arm(gather, 'L', 0.35, -0.10, 0.95), 'R', 0.30, 0.10, 0.95)
    leg(leg(gather, 'L', 0.66, 0.44), 'R', 0.60, -0.14, toe=25)
    seek = centered(leap[24], stand - 0.02)
    seek.spin('B_Spine', RIGHT, 4)
    arm(arm(seek, 'L', 0.55, -0.35, 0.80), 'R', 0.50, 0.45, 0.70)
    leg(leg(seek, 'L', 0.98, 0.52, toe=-12), 'R', 0.74, -0.42, toe=30)
    touch = centered(leap[24], stand - 0.05)
    arm(arm(touch, 'L', 0.10, -0.65, 0.60), 'R', 0.15, 0.75, 0.40)
    leg(leg(touch, 'L', 1.12, 0.42, toe=-14), 'R', 0.80, -0.55, toe=32)
    run = track([(0.0, stride), (0.24, flight), (0.52, gather), (0.80, seek), (1.0, touch)])

    # ---- queda longa: laço de 1,2 s
    fall, n = [], 36
    for f in range(n + 1):
        t = 2 * np.pi * f / n
        p = centered(land, stand)
        p.spin('B_Pelvis', FORWARD, 4 * np.sin(t))
        p.spin('B_Spine', RIGHT, 14 + 4 * np.sin(2 * t))
        p.spin('B_Spine1', UP, 7 * np.sin(t + 0.6))
        for side, k in (('L', 0.0), ('R', np.pi)):
            arm(p, side, 0.62 + 0.30 * np.sin(t + k), 0.10 + 0.42 * np.cos(t + k), 0.85, 0.90)
            leg(p, side, 0.86 + 0.13 * np.sin(t + k + 0.5), 0.08 + 0.34 * np.cos(t + k + 0.5), 0.15, toe=22)
        p.spin('B_Head', RIGHT, 14)                      # olha para onde vai cair
        fall.append(p)
    fall[-1] = fall[0].copy()
    return {'A-Jump': (jump, False), 'A-RunJump': (run, False), 'A-Fall': (fall, True)}


def main():
    lib = pk.Library()
    pk.OUT = os.path.join(pk.iq.PROJECT, 'Assets', 'Animations', 'Ar')
    for name, (frames, loop) in build(lib).items():
        pk.write(name, lib.tgt, frames, loop)
        print(f'{name:10s} {len(frames)} quadros')
    pk.iq.folder_meta(pk.OUT, 'ar-folder')


if __name__ == '__main__':
    main()
