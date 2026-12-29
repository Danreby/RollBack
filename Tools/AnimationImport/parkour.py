"""Animações de parkour no esqueleto do RPG-Character -> Assets/Animations/Parkour/*.fbx

Partem de clipes CC0 da Universal Animation Library 2 (Quaternius) e do Mesh2Motion. O que não existe
pronto nessas bibliotecas (deslizar na parede, subir correndo, chute da parede com giro, tudo que é
pendurado, a barra, carregar o pulo e o voo) é animado aqui por chaves, com a classe Figure: poucos
controles (quadril, tronco, cabeça, mãos e pés) com IK, atraso e molas.

Quem move o personagem no parkour é o código (ParkourController.cs), então nenhum clipe tem root motion:
a pose é gravada em relação ao personagem. Nos movimentos com trajeto (subir, passar por cima) o trajeto
é uma curva simples, igual aqui e no C#: mudou uma, mude a outra.

Medidas (m, no espaço do personagem):
  WALL        distância do personagem à parede da frente (deslizar, pendurar, chutar)
  WALL_SIDE   distância à parede do lado (corrida lateral)
  HANG        altura da beirada acima dos pés de quem está pendurado

Uso:  python3 parkour.py
"""
import os
import sys
import numpy as np
import import_quaternius as iq

OUT = os.path.join(iq.PROJECT, 'Assets', 'Animations', 'Parkour')
FPS = iq.FPS
WALL, WALL_SIDE, HANG = 0.48, 0.80, 2.80
CLIMB_FORWARD, CLIMB_FRAMES = 1.45, (14, 37)
MANTLE_HEIGHT = 1.53
SHIMMY_STEP, SHIMMY_FRAMES = 0.80, 20
UP, RIGHT, FORWARD = np.eye(3)[1], np.eye(3)[0], np.eye(3)[2]


def smooth(a, b, t):
    x = np.clip((np.asarray(t, float) - a) / (b - a), 0, 1)
    return x * x * (3 - 2 * x)


def turn(axis, degrees):
    a = np.asarray(axis, float) / np.linalg.norm(axis)
    r = np.radians(degrees)
    K = np.array([[0, -a[2], a[1]], [a[2], 0, -a[0]], [-a[1], a[0], 0]])
    return np.eye(3) + np.sin(r) * K + (1 - np.cos(r)) * K @ K


def between(a, b):
    a, b = a / np.linalg.norm(a), b / np.linalg.norm(b)
    v, c = np.cross(a, b), a @ b
    K = np.array([[0, -v[2], v[1]], [v[2], 0, -v[0]], [-v[1], v[0], 0]])
    return np.eye(3) + K + K @ K / (1 + c + 1e-9)


def mix(A, B, w):
    """Mistura de rotações pelo menor caminho."""
    R = A.T @ B
    ang = np.degrees(np.arccos(np.clip((np.trace(R) - 1) / 2, -1, 1)))
    if ang < 1e-4:
        return A.copy()
    axis = np.array([R[2, 1] - R[1, 2], R[0, 2] - R[2, 0], R[1, 0] - R[0, 1]])
    if np.linalg.norm(axis) < 1e-6:
        axis = UP
    return A @ turn(axis, ang * w)


class Pose:
    """Um quadro: rotações locais (matrizes) e a posição do quadril no espaço do personagem."""

    def __init__(self, tgt, rot, hips):
        self.tgt, self.rot, self.hips = tgt, rot, np.asarray(hips, float)

    def copy(self):
        return Pose(self.tgt, {k: v.copy() for k, v in self.rot.items()}, self.hips.copy())

    def fk(self):
        R, P = {}, {}
        for n in self.tgt.order:
            p = self.tgt.parent[n]
            if p is None:
                R[n], P[n] = np.eye(3), np.zeros(3)
            else:
                R[n] = R[p] @ self.rot[n]
                P[n] = P[p] + R[p] @ (self.hips if n == 'B_Pelvis' else self.tgt.local_pos[n])
        return R, P

    def set_global(self, bone, rotation, R=None):
        R = R or self.fk()[0]
        self.rot[bone] = R[self.tgt.parent[bone]].T @ rotation
        return self

    def spin(self, bone, axis, degrees):
        """Gira o osso (e o que vem depois dele) em torno de um eixo do personagem."""
        R = self.fk()[0]
        return self.set_global(bone, turn(axis, degrees) @ R[bone], R)

    def move(self, x=0.0, y=0.0, z=0.0):
        self.hips += [x, y, z]
        return self

    def yaw(self, degrees):
        self.hips = turn(UP, degrees) @ self.hips
        return self.spin('B_Pelvis', UP, degrees)

    def reach(self, chain, target, pole=None, end_rotation=None):
        """IK de dois ossos: leva a ponta (mão ou pé) ao alvo; pole = direção do cotovelo/joelho."""
        a, b, c = chain
        R, P = self.fk()
        keep = R[c] if end_rotation is None else end_rotation
        l1, l2 = np.linalg.norm(P[b] - P[a]), np.linalg.norm(P[c] - P[b])
        to = np.asarray(target, float) - P[a]
        d = np.clip(np.linalg.norm(to), abs(l1 - l2) + 0.02, (l1 + l2) * 0.995)
        to /= np.linalg.norm(to)
        side = (P[b] - P[a]) if pole is None else np.asarray(pole, float)
        side = side - (side @ to) * to
        side /= np.linalg.norm(side) + 1e-9
        along = (l1 ** 2 + d ** 2 - l2 ** 2) / (2 * d)
        joint = P[a] + to * along + side * np.sqrt(max(0.0, l1 ** 2 - along ** 2))
        self.set_global(a, between(P[b] - P[a], joint - P[a]) @ R[a], R)
        R, P = self.fk()
        self.set_global(b, between(P[c] - P[b], (P[a] + to * d) - P[b]) @ R[b], R)
        return self.set_global(c, keep)

    def hand(self, side, target, pole=None, rotation=None):
        return self.reach([f'B_{side}_{b}' for b in ('UpperArm', 'Forearm', 'Hand')], target, pole, rotation)

    def foot(self, side, target, pole=None, rotation=None):
        return self.reach([f'B_{side}_{b}' for b in ('Thigh', 'Calf', 'Foot')], target, pole, rotation)


def blend(a, b, w):
    return Pose(a.tgt, {k: mix(a.rot[k], b.rot[k], w) for k in a.rot}, a.hips * (1 - w) + b.hips * w)


class Library:
    def __init__(self):
        self.tgt = iq.Target()
        self.files = {}

    def clip(self, source, name=None):
        """Quadros a 30 fps com o quadril no espaço do mundo do clipe (o deslocamento fica no quadril)."""
        if source not in self.files:
            self.files[source] = iq.Source(os.path.join(iq.SOURCE, source)) if source.endswith('.glb') else iq.Mesh2Motion(source)
        src = self.files[source]
        t, lr, lp, _ = iq.retarget(src, self.tgt, name or src.clip, True)
        out = []
        for f in range(len(t)):
            root = lr['Motion'][f]
            rot = {n: lr[n][f].copy() for n in self.tgt.names}
            rot['B_Pelvis'] = root @ rot['B_Pelvis']
            rot['Motion'] = np.eye(3)
            out.append(Pose(self.tgt, rot, lp['Motion'][f] + root @ lp['B_Pelvis'][f]))
        return out


VAULTS = 'kinematica-vaults.npz'                    # captura da Kinematica Demo, da Unity (só para projetos Unity)
VAULT_TOP = 1.26                                    # altura do obstáculo em que as capturas foram feitas


def captured_vault(tgt, name, first, last):
    """Salto capturado, sem o trajeto: o avanço vira velocidade constante e o arco sai pela mesma curva do C#, em que o
    personagem sobe (altura do obstáculo - 0,45)."""
    data = np.load(os.path.join(iq.SOURCE, VAULTS))
    bones, rot, hips, root = data['bones'], data[name + '/rot'], data[name + '/hips'], data[name + '/root']
    out = []
    for f in range(first, last + 1):
        t = (f - first) / (last - first)
        local = {'Motion': np.eye(3), **{b: rot[f, i].astype(float) for i, b in enumerate(bones)}}
        way = root[first] * (1 - t) + root[last] * t
        p = Pose(tgt, local, hips[f] - [root[f, 0], 0, way[2]])
        out.append(p.move(y=-(VAULT_TOP - 0.45) * np.sin(np.pi * t) ** 1.5))
    return out


def in_place(frames, clean_y=False):
    """Tira o avanço constante de um loop com root motion."""
    travel = frames[-1].hips - frames[0].hips
    for i, p in enumerate(frames):
        p.hips -= np.array([travel[0], 0, travel[2]]) * i / (len(frames) - 1)
    return frames


def closed(frames):
    """A última pose passa a ser igual à primeira."""
    return frames[:-1] + [frames[0].copy()]


def at(frames, u):
    """Pose no quadro fracionário u."""
    k = int(np.clip(np.floor(u), 0, len(frames) - 1))
    return blend(frames[k], frames[min(k + 1, len(frames) - 1)], u - k) if u > k else frames[k].copy()


UAL1, UAL2 = 'UAL1_Standard.glb', 'UAL2_Source_RM.glb'


# ---------------------------------------------------------------- boneco com controles

def basis(a, b):
    """Base ortonormal: primeira coluna = a, segunda = b tirada a parte que segue a."""
    a = np.asarray(a, float) / np.linalg.norm(a)
    b = np.asarray(b, float) - (np.asarray(b, float) @ a) * a
    b = b / (np.linalg.norm(b) + 1e-9)
    return np.stack([a, b, np.cross(a, b)], 1)


def facing(pitch=0.0, yaw=0.0, lean=0.0):
    """Orientação de uma parte do corpo: + inclina para a frente, vira para a direita, tomba para a direita."""
    return turn(UP, yaw) @ turn(RIGHT, pitch) @ turn(FORWARD, -lean)


class Track:
    """Um controle ao longo do clipe: chaves (quadro, valor) ligadas por curvas suaves que não passam do valor das chaves."""

    def __init__(self, keys, loop=0):
        if not isinstance(keys, list):
            keys = [(0, keys)]
        self.t = np.array([k[0] for k in keys], float)
        self.v = np.array([np.atleast_1d(np.asarray(k[1], float)) for k in keys])
        self.loop = loop
        if loop and len(keys) > 1:                  # repete as chaves dos dois lados para fechar o ciclo
            self.t = np.concatenate([self.t - loop, self.t, self.t + loop])
            self.v = np.concatenate([self.v] * 3)
        n = len(self.t)
        self.m = np.zeros_like(self.v)
        if n > 1:
            h = np.diff(self.t)[:, None]
            d = np.diff(self.v, axis=0) / h
            for i in range(1, n - 1):               # tangentes de Fritsch-Carlson
                same = d[i - 1] * d[i] > 0
                w1, w2 = 2 * h[i] + h[i - 1], h[i] + 2 * h[i - 1]
                with np.errstate(divide='ignore', invalid='ignore'):
                    self.m[i] = np.where(same, (w1 + w2) / (w1 / d[i - 1] + w2 / d[i]), 0.0)

    def __call__(self, f):
        if len(self.t) == 1:
            return self.v[0].copy()
        if self.loop:
            f = f % self.loop
        i = int(np.clip(np.searchsorted(self.t, f, 'right') - 1, 0, len(self.t) - 2))
        h = self.t[i + 1] - self.t[i]
        x = float(np.clip((f - self.t[i]) / h, 0, 1))
        return ((1 + 2 * x) * (1 - x) ** 2 * self.v[i] + x * (1 - x) ** 2 * h * self.m[i]
                + x * x * (3 - 2 * x) * self.v[i + 1] + x * x * (x - 1) * h * self.m[i + 1])


def follow(values, frequency, damping, loop=False, fps=FPS):
    """O mesmo sinal passado por uma mola: chega atrasado, passa um pouco e assenta."""
    v = np.asarray(values, float)
    w, sub = 2 * np.pi * frequency, 8
    h = 1.0 / (fps * sub)
    x, dx = v[0].copy(), np.zeros_like(v[0])
    n = len(v) - 1 if loop else len(v)
    out = v.copy()
    for turn_ in range(4 if loop else 1):           # num loop, a mola dá voltas até repetir o próprio movimento
        for i in range(n):
            a, b = v[i], v[(i + 1) % n if loop else min(i + 1, n - 1)]
            out[i] = x
            for k in range(sub):
                target = a + (b - a) * (k + 1) / sub
                dx = dx + (w * w * (target - x) - 2 * damping * w * dx) * h
                x = x + dx * h
    if loop:
        out[-1] = out[0]
    return out


class Figure:
    """Monta a pose a partir de poucos controles, como um boneco articulado.

    hips               posição do quadril
    pelvis chest head  (inclinar, virar, tombar) em graus, no espaço do personagem; a coluna e o pescoço dividem a diferença
    Mãos (L e R):
      hand   ponto da superfície onde a palma encosta      grip   (dedos xyz, para onde a palma olha xyz)
      free   posição do pulso em relação ao peito          plant  1 = mão no apoio, 0 = mão solta
      elbow  para onde aponta o cotovelo                   curl   dedos: 0 esticados, 1 punho     wrist  (dobrar, torcer)
    Pés (L e R):
      foot   ponto onde a base dos dedos encosta           sole   (ponta do pé xyz, para onde a sola olha xyz)
      air    posição do tornozelo em relação ao quadril    step   1 = pé no apoio, 0 = pé solto
      knee   para onde aponta o joelho                     point  graus que o pé solto estica     toe  dobra dos dedos
    """
    PALM, THICK = 0.115, 0.045                      # do pulso ao meio da palma, e do osso à pele

    DEFAULT = dict(hips=(0, 1.33, 0), pelvis=(0, 0, 0), chest=(0, 0, 0), head=(0, 0, 0))
    for _s, _k in (('L', -1.0), ('R', 1.0)):
        DEFAULT.update({f'hand_{_s}': (_k * 0.4, 1.0, 0.1), f'grip_{_s}': (0, 1, 0, 0, 0, 1), f'free_{_s}': (_k * 0.40, -0.72, 0.10),
                        f'plant_{_s}': 0.0, f'elbow_{_s}': (_k * 0.5, -0.3, -1), f'curl_{_s}': 0.28, f'wrist_{_s}': (0, 0),
                        f'foot_{_s}': (_k * 0.19, 0, 0.17), f'sole_{_s}': (_k * 0.12, 0, 1, 0, -1, 0), f'air_{_s}': (_k * 0.16, -1.18, 0.0),
                        f'step_{_s}': 0.0, f'knee_{_s}': (_k * 0.2, 0, 1), f'point_{_s}': 20.0, f'toe_{_s}': 0.0})

    def __init__(self, tgt):
        self.tgt = tgt
        self.W, self.P = tgt.world_rot, tgt.world_pos
        self.wall = None                            # parede em z = wall: mãos soltas e pés no ar não entram nela
        size = lambda a, b: np.linalg.norm(self.P[b] - self.P[a])
        self.arm = {s: (size(f'B_{s}_UpperArm', f'B_{s}_Forearm'), size(f'B_{s}_Forearm', f'B_{s}_Hand')) for s in 'LR'}
        self.leg = {s: (size(f'B_{s}_Thigh', f'B_{s}_Calf'), size(f'B_{s}_Calf', f'B_{s}_Foot')) for s in 'LR'}

    @staticmethod
    def bend(origin, target, pole, l1, l2):
        """Dobradiça de dois ossos: junta do meio e ponta. Perto do alcance máximo a ponta amacia, para não estalar."""
        to = target - origin
        d = np.linalg.norm(to)
        to = to / (d + 1e-9)
        full, soft = (l1 + l2) * 0.998, (l1 + l2) * 0.05
        if d > full - soft:
            d = full - soft * np.exp(-(d - full + soft) / soft)
        d = max(d, abs(l1 - l2) + 0.05)
        side = np.asarray(pole, float) - (np.asarray(pole, float) @ to) * to
        side = side / (np.linalg.norm(side) + 1e-9)
        along = (l1 ** 2 + d ** 2 - l2 ** 2) / (2 * d)
        return origin + to * along + side * np.sqrt(max(0.0, l1 ** 2 - along ** 2)), origin + to * d, side

    def pose(self, c):
        c = {**self.DEFAULT, **c}
        tgt, P0, D, P = self.tgt, self.P, {}, {}
        one = lambda k: float(np.atleast_1d(c[k])[0])

        def put(bone, delta):                       # delta: giro em relação à T-pose, nos eixos do personagem
            p = tgt.parent[bone]
            D[bone] = delta
            P[bone] = np.asarray(c['hips'], float) if bone == 'B_Pelvis' else P[p] + D[p] @ (P0[bone] - P0[p])
        pelvis, chest, head = (facing(*c[k]) for k in ('pelvis', 'chest', 'head'))
        put('B_Pelvis', pelvis)
        for bone, w in (('B_Spine', 0.30), ('B_Spine1', 0.65), ('B_Spine2', 1.0)):
            put(bone, mix(pelvis, chest, w))
        put('B_Neck', mix(chest, head, 0.45))
        put('B_Head', head)

        middle = P['B_Spine2'] + chest @ (0.5 * (P0['B_L_UpperArm'] + P0['B_R_UpperArm']) - P0['B_Spine2'])
        for s, k in (('L', -1.0), ('R', 1.0)):
            out = np.array([k, 0.0, 0.0])
            clav, up, low, hand = (f'B_{s}_{b}' for b in ('Clavicle', 'UpperArm', 'Forearm', 'Hand'))
            plant = float(np.clip(one(f'plant_{s}'), 0, 1))
            grip = np.asarray(c[f'grip_{s}'], float)
            fingers, palm = grip[:3] / np.linalg.norm(grip[:3]), grip[3:]
            held = basis(fingers, palm) @ basis(out, -UP).T
            palm = held @ -UP
            on = np.asarray(c[f'hand_{s}'], float) - fingers * self.PALM - palm * self.THICK
            loose = middle + chest @ np.asarray(c[f'free_{s}'], float)
            near = 0.0
            if self.wall is not None:               # perto da parede a mão solta se espalma, em vez de furá-la com os dedos
                loose[2] = min(loose[2], self.wall - 0.09)
                near = float(smooth(0.24, 0.11, self.wall - loose[2]))
            wrist = loose * (1 - plant) + on * plant
            # O ombro acompanha o braço: sobe quando a mão vai para cima, avança quando ela vai para a frente
            put(clav, chest)
            to = chest.T @ (wrist - (P[clav] + chest @ (P0[up] - P0[clav])))
            to = to / (np.linalg.norm(to) + 1e-9)
            lift = np.degrees(np.arcsin(np.clip(to[1], -1, 1)))
            put(clav, chest @ turn(UP, -k * (16 * to[2] - 4)) @ turn(FORWARD, k * (0.30 * max(lift + 25, 0) - 6)))
            put(up, D[clav])
            l1, l2 = self.arm[s]
            elbow, wrist, tip = self.bend(P[up], wrist, c[f'elbow_{s}'], l1, l2)
            upper = basis(elbow - P[up], -tip) @ basis(out, FORWARD).T
            fore = basis(wrist - elbow, -tip) @ basis(out, FORWARD).T
            flex, twist = np.asarray(c[f'wrist_{s}'], float)
            natural = fore @ turn(out, k * twist) @ turn(FORWARD, -k * flex)
            final = mix(natural, held, max(plant, near))
            # A torção da mão é dividida com o antebraço: sozinha no pulso ela estrangularia a malha
            rel = fore.T @ final
            angle = np.degrees(np.arctan2(rel[2, 1] - rel[1, 2], rel[1, 1] + rel[2, 2]))
            D[up], D[low], D[hand] = upper, fore @ turn(RIGHT, 0.6 * angle), final
            P[low], P[hand] = elbow, wrist
            self.fingers(D, hand, k, one(f'curl_{s}'), plant)

            thigh, calf, foot, toe = (f'B_{s}_{b}' for b in ('Thigh', 'Calf', 'Foot', 'Toe0'))
            put(thigh, pelvis)
            step = float(np.clip(one(f'step_{s}'), 0, 1))
            sole = np.asarray(c[f'sole_{s}'], float)
            stand = basis(sole[:3], sole[3:]) @ basis(FORWARD, -UP).T
            ball = np.asarray(c[f'foot_{s}'], float) - stand @ (P0[toe] - P0[foot])
            hang = P['B_Pelvis'] + pelvis @ np.asarray(c[f'air_{s}'], float)
            if self.wall is not None:
                hang[2] = min(hang[2], self.wall - 0.22)
            l1, l2 = self.leg[s]
            knee, ankle, tip = self.bend(P[thigh], hang * (1 - step) + ball * step, c[f'knee_{s}'], l1, l2)
            D[thigh] = basis(knee - P[thigh], tip) @ basis(-UP, FORWARD).T
            D[calf] = basis(ankle - knee, tip) @ basis(-UP, FORWARD).T
            D[foot] = mix(D[calf] @ turn(RIGHT, one(f'point_{s}')), stand, step)
            D[toe] = D[foot] @ turn(RIGHT, -one(f'toe_{s}'))

        rot = {'Motion': np.eye(3)}
        for b in tgt.order:
            if b != 'Motion':
                p = tgt.parent[b]
                above = np.eye(3) if p == 'Motion' else D[p] @ self.W[p]
                rot[b] = above.T @ (D[b] @ self.W[b])
        return Pose(tgt, rot, c['hips'])

    def fingers(self, D, hand, k, curl, plant):
        side = hand[2]
        for f in range(5):
            base = f'B_{side}_Finger{f}'
            if f == 0:                              # polegar: aberto do lado da mão, fecha por cima dos outros
                first = turn(UP, -k * (38 - 14 * curl)) @ turn(FORWARD, -k * (12 + 30 * curl))
                bends = (first, turn(UP, k * 40 * curl), turn(UP, k * 45 * curl))
            else:
                spread = (f - 2.4) * (3.0 + 4.0 * plant * (1 - curl))
                own = curl * (0.86 + 0.09 * f) if curl < 0.9 else curl
                bends = (turn(UP, k * spread) @ turn(FORWARD, -k * 78 * own), turn(FORWARD, -k * 96 * own), turn(FORWARD, -k * 62 * own))
            d = D[hand]
            for name, b in zip((base, base + '1', base + '2'), bends):
                d = d @ b
                D[name] = d

    def play(self, tracks, frames, loop=False, late=None, springs=None):
        """tracks: controle -> chaves. late: controle -> quadros de atraso. springs: controle -> (frequência, amortecimento)."""
        t = {k: Track(v, frames - 1 if loop else 0) for k, v in tracks.items()}
        late, springs = late or {}, springs or {}
        lane = {k: np.stack([f(i - late.get(k, 0.0)) if loop else f(max(i - late.get(k, 0.0), 0)) for i in range(frames)]) for k, f in t.items()}
        for k, (frequency, damping) in springs.items():
            lane[k] = follow(lane[k], frequency, damping, loop)
        out = [self.pose({k: v[i] for k, v in lane.items()}) for i in range(frames)]
        if loop:
            out[-1] = out[0].copy()
        contact = {}
        for s in 'LR':
            for name, key in (('Hand', 'plant'), ('Foot', 'step')):
                v = lane.get(f'{key}_{s}')
                contact[name + s] = np.zeros(frames) if v is None else smooth(0.8, 0.98, (v if len(v) == frames else np.repeat(v, frames, 0))[:, 0])
        return out, contact


# ---------------------------------------------------------------- escalar a parede

CLIMB_CYCLE, CLIMB_SURGE, CLIMB_PEAK = 41, 0.55, 0.36       # quadros do ciclo; o corpo sobe aos arrancos, dois por ciclo (ParkourController.cs)
CLIMB_RISE, CLIMB_SIDE = 1.0, 0.62                          # metros por ciclo, para cima e para o lado (idem)
CLIMB_REST = 0.46                                           # fase em que mãos e pés estão todos na parede (e meio ciclo depois)
# (começo, duração) da troca de cada apoio, em fração do ciclo: mão, pé do outro lado, outra mão, outro pé
CLIMB_MOVES = {'hand_R': (0.0, 0.30), 'foot_L': (0.10, 0.32), 'hand_L': (0.5, 0.30), 'foot_R': (0.60, 0.32)}


def climbed(t):
    """Quanto do ciclo o corpo já andou na fase t. O C# move o personagem por esta mesma conta: apoio preso não escorrega."""
    wave = lambda x: np.sin(4 * np.pi * (x - CLIMB_PEAK))
    return t + CLIMB_SURGE / (4 * np.pi) * (wave(t) - wave(0.0))


def climb_at(t, m=0):
    """Controles na fase t. m: 0 sobe, -1 vai para a esquerda, 1 para a direita."""
    c, w = {}, WALL
    for name, (start, go) in CLIMB_MOVES.items():
        part, s = name.split('_')
        k, hand = (-1.0 if s == 'L' else 1.0), part == 'hand'
        p = (t - start) % 1.0
        path = climbed(start + 1) - climbed(start + go)         # quanto o apoio fica para trás enquanto está preso
        if p < go:
            x = smooth(0, 1, p / go)
            behind, lift = path * (1 - x), np.sin(np.pi * p / go)
        else:
            behind, lift = climbed(start + p) - climbed(start + go), 0.0
        if m:
            place = [k * (0.33 if hand else 0.23) + m * CLIMB_SIDE * (0.5 * path - behind) + 0.04 * m, (2.18 if hand else 0.60) + (0.10 if hand else 0.06) * k * m + 0.05 * lift]
        else:
            place = [k * ((0.27 if hand else 0.25) + 0.05 * lift), (2.43 if hand else 0.93) - CLIMB_RISE * behind]
        c[name] = (*place, w - (0.13 if hand else 0.15) * lift)
        if hand:
            c[f'grip_{s}'] = (-0.10 * k, 1, 0.35 * lift, 0, -0.35 * lift, 1)
            c[f'curl_{s}'], c[f'plant_{s}'], c[f'elbow_{s}'] = 0.10 + 0.25 * lift, 1, (k * 0.85, -0.65, -0.40)
        else:
            c[f'sole_{s}'] = (k * 0.22, 1, 0.55 * lift, 0, -0.55 * lift, 1)
            c[f'step_{s}'], c[f'knee_{s}'] = 1, (k * 0.80, 0.62, 0.20)
    wave = lambda at, n=1: np.cos(2 * np.pi * n * (t - at))
    if m:
        c.update(hips=(0.03 * m + 0.05 * m * wave(0.40, 2), 1.15 + 0.02 * wave(0.45, 2), -0.09 + 0.02 * wave(0.1, 2)), pelvis=(-4, 8 * m + 6 * wave(0.3), -5 * m * wave(0.15, 2)),
                 chest=(-2, 10 * m - 9 * wave(0.2), -3 * m - 6 * wave(0.2)), head=(-8, 40 * m, 3 * m))
    else:
        # A mão que sobe leva o ombro dela: o peito gira e tomba para o outro lado, e o quadril vai para baixo da mão presa
        c.update(hips=(-0.055 * wave(0.22), 1.14 + 0.025 * wave(0.45, 2), -0.10 + 0.025 * wave(0.12, 2)), pelvis=(-3, 9 * wave(0.32), 6 * wave(0.32)),
                 chest=(3 + 3 * wave(0.4, 2), -13 * wave(0.20), -8 * wave(0.20)), head=(-34, 5 * wave(0.20), 0))
    return c


def wall_climb(fig, m=0):
    """Um ciclo de escalada: mão, pé do outro lado, outra mão, outro pé."""
    fig.wall = WALL
    out = [fig.pose(climb_at(i / (CLIMB_CYCLE - 1), m)) for i in range(CLIMB_CYCLE)]
    fig.wall = None
    return closed(out)


def wall_hold(fig):
    """Parado na parede, na pose em que a escalada descansa: mãos e pés não saem do lugar, o peso passa de um lado para o outro."""
    out, base = [], climb_at(CLIMB_REST)
    fig.wall = WALL
    for i in range(HOLD_FRAMES):
        a = 2 * np.pi * i / (HOLD_FRAMES - 1)
        c = dict(base)
        c['hips'] = np.array(base['hips']) + (0.022 * (1 - np.cos(a)), 0.012 * np.sin(2 * a), -0.012 * np.sin(2 * a - 0.5))
        c['pelvis'] = np.array(base['pelvis']) + (0, 2.5 * np.sin(a), 2.5 * (1 - np.cos(a)))
        c['chest'] = np.array(base['chest']) + (2.5 * np.sin(2 * a - 0.7), -4 * np.sin(a - 0.4) - 4 * np.sin(0.4), 2 * (1 - np.cos(a)))
        c['head'] = np.array(base['head']) + (5 * (1 - np.cos(a)), 13 * np.sin(a - 0.6) + 13 * np.sin(0.6), 0)
        out.append(fig.pose(c))
    fig.wall = None
    return closed(out)


HOLD_FRAMES = 91


def wall_leap(fig, m=0):
    """Impulso na parede: encolhe, estica empurrando com os pés e agarra mais adiante. Começa e acaba na pose de descanso.
    m: 0 para cima, -1 e 1 para os lados. O trajeto é do C# (LeapMove)."""
    n, w, e = 20, WALL, {k: np.array(v, float) for k, v in climb_at(CLIMB_REST).items()}
    o = lambda x, y, z: (x, y, z)
    lead = 'L' if m < 0 else 'R'
    keys = {}
    for s, k in (('L', -1.0), ('R', 1.0)):
        hand, foot, first = e[f'hand_{s}'], e[f'foot_{s}'], s == lead
        low = o(m * -0.14, -0.40 * (1 - abs(m)), 0)     # empurrando, o apoio fica para trás do corpo
        a, b = (6, 13) if first else (7, 15)
        mid = (a + b) // 2
        keys[f'hand_{s}'] = [(0, hand), (4, hand), (a, hand + low), (mid, hand + np.array(low) * 0.35 + o(k * 0.04 + m * 0.12, 0.04, -0.17)), (b - 2, hand + o(m * 0.05, 0.10, -0.08)), (b, hand)]
        keys[f'plant_{s}'], keys[f'elbow_{s}'] = 1, (k * 0.85, -0.65, -0.40)
        keys[f'grip_{s}'] = [(a, (-0.10 * k, 1, 0, 0, 0, 1)), (mid, (-0.10 * k, 1, 0.45, 0, -0.45, 1)), (b, (-0.10 * k, 1, 0, 0, 0, 1))]
        keys[f'curl_{s}'] = [(0, 0.10), (4, 0.16), (9, 0.30), (b, 0.08), (19, 0.10)]
        keys[f'foot_{s}'] = [(0, foot), (4, foot + o(0, 0.10, 0)), (9, foot + o(m * -0.45, -0.42 * (1 - abs(m)), 0)), (14, foot + o(0, 0.04, 0)), (19, foot)]
        keys[f'step_{s}'] = [(0, 1), (7, 1), (9, 0), (12, 0), (15, 1)]
        keys[f'air_{s}'] = [(0, (k * 0.24, -0.70, 0.30)), (9, (k * 0.18 - 0.30 * m, -1.08, 0.12)), (13, (k * 0.26, -0.72, 0.30))]
        keys[f'sole_{s}'], keys[f'knee_{s}'], keys[f'point_{s}'] = (k * 0.22, 1, 0, 0, 0, 1), (k * 0.80, 0.62, 0.20), [(0, 20), (10, 52), (15, 20)]
    h, p, c, d = (e[k] for k in ('hips', 'pelvis', 'chest', 'head'))
    up = 1 - abs(m)
    keys.update(hips=[(0, h), (4, h + o(-0.10 * m, -0.10, -0.05)), (8, h + o(0.06 * m, 0.13 * up + 0.04, -0.03)), (12, h + o(0, 0.06, -0.05)), (15, h + o(0.05 * m, -0.06, 0.03)), (19, h)],
                pelvis=[(0, p), (4, (-14, 6 * m, -10 * m)), (8, (4, 14 * m, 14 * m)), (15, (-6, 0, -6 * m)), (19, p)],
                chest=[(0, c), (4, (8, 8 * m, -12 * m)), (8, (-4, 18 * m, 14 * m)), (15, (8, -4 * m, -6 * m)), (19, c)],
                head=[(0, d), (3, (-40 * up - 8, 46 * m, 0)), (10, (-36 * up - 8, 34 * m, 0)), (19, d)])
    return near_play(fig, keys, n)


LOOK_FRAMES = 91


def look_tracks(ledge=False):
    """Olhando para fora, pronto para saltar: a mão esquerda segura atrás do ombro, os pés escoram e o corpo abre para a direita."""
    w, up = WALL, 0.22 if ledge else 0.0
    keys = dict(
        hips=[(0, (0.06, 1.15 + up, -0.14)), (30, (0.08, 1.13 + up, -0.16)), (62, (0.05, 1.16 + up, -0.13))],
        pelvis=[(0, (-4, 48, -7)), (34, (-6, 53, -10)), (66, (-3, 46, -6))],
        chest=[(0, (2, 98, -8)), (34, (0, 104, -11)), (66, (4, 96, -6))],
        head=[(0, (4, 146, 0)), (30, (8, 158, 2)), (60, (2, 138, 0))],
        hand_L=(-0.27, 2.06, w), grip_L=(-0.30, 1, 0, 0, 0, 1), plant_L=1, curl_L=0.12, elbow_L=(-0.75, -0.75, -0.25),
        free_R=[(0, (0.44, -0.60, 0.20)), (30, (0.48, -0.56, 0.16)), (62, (0.42, -0.62, 0.24))], elbow_R=(0.6, -0.4, -0.9), curl_R=0.3, wrist_R=(10, 0), plant_R=0,
        foot_L=(-0.20, 0.62 + up, w), sole_L=(-0.10, 1, 0, 0, 0, 1), step_L=1, knee_L=(-0.40, 0.85, 0.20),
        foot_R=(0.36, 0.34 + up, w), sole_R=(0.75, 1, 0, 0, 0, 1), step_R=1, knee_R=(0.95, 0.45, -0.10))
    if ledge:
        keys.update(hand_L=EDGE_L, grip_L=GRIP_L, curl_L=0.42, elbow_L=(-0.8, -0.5, -0.3))
    return keys


def wall_look(fig, ledge=False):
    return fig.play(look_tracks(ledge), LOOK_FRAMES, True, late=dict(chest=2, head=4, free_R=4))


# ---------------------------------------------------------------- deslizar na parede

SLIDE_FRAMES = 73


def near_wall(contact, lane_z):
    """Encosto da mão ou do pé: some quando o alvo se afasta da parede (z = WALL)."""
    return contact * (1 - smooth(0.02, 0.08, WALL - lane_z))


def slide_tracks(fast=0.0, side=0.0):
    """Um ciclo do deslize, de frente para a parede: o atrito vai deixando cada mão para trás até ela escapar e agarrar de
    novo embaixo, uma de cada vez; o corpo pende da que segura. fast: segurando Shift. side: indo para um lado."""
    f, s = fast, side
    w = WALL
    lean = 13 * s
    keys = dict(
        hips=[(0, (0.07, 1.15, -0.13)), (14, (0.09, 1.11, -0.16)), (21, (0.10, 1.12, -0.17)), (27, (0.02, 0.98, -0.03)), (31, (-0.01, 0.95, -0.01)),
              (38, (0.00, 1.04, -0.06)), (46, (0.04, 1.11, -0.14)), (54, (0.10, 1.18, -0.18)), (62, (0.07, 1.16, -0.13))],
        pelvis=[(0, (-6, 6, -5)), (18, (-8, 9, -7)), (27, (6, 2, 1)), (32, (8, -3, 3)), (44, (-3, -7, 5)), (54, (-8, -2, 2)), (64, (-6, 4, -3))],
        chest=[(0, (-6, 8, -7)), (18, (-9, 12, -10)), (27, (9, 2, 2)), (32, (12, -6, 5)), (43, (0, -10, 7)), (54, (-9, -3, 2)), (64, (-6, 5, -4))],
        head=[(0, (18, 12, 0)), (12, (22, 18, 2)), (21, (14, 10, 0)), (28, (-6, 0, 0)), (36, (-8, -10, -2)), (48, (16, -16, 0)), (60, (20, -2, 0))],
        # a esquerda: arrasta (sobe em relação ao corpo), escapa, agarra embaixo
        hand_L=[(0, (-0.36, 2.10, w)), (12, (-0.36, 2.24, w)), (22, (-0.35, 2.36, w)), (26, (-0.40, 2.16, w - 0.15)), (31, (-0.44, 1.90, w)), (40, (-0.41, 1.92, w)), (56, (-0.37, 2.00, w))],
        grip_L=[(0, (-0.12, 1, 0, 0, 0, 1)), (22, (-0.02, 1, 0, 0, 0, 1)), (26, (-0.2, 0.9, 0.45, 0, -0.4, 1)), (31, (-0.32, 1, 0, 0, 0, 1))],
        curl_L=[(0, 0.05), (20, 0.02), (26, 0.22), (31, 0.04)],
        elbow_L=[(0, (-1, -0.55, -0.35)), (22, (-1, -0.2, -0.5)), (31, (-1, -0.5, -0.3))],
        plant_L=1,
        # a direita: o mesmo, meio ciclo depois
        hand_R=[(4, (0.37, 2.02, w)), (20, (0.36, 2.10, w)), (48, (0.36, 2.24, w)), (58, (0.35, 2.36, w)), (62, (0.40, 2.16, w - 0.15)), (67, (0.43, 1.92, w))],
        grip_R=[(20, (0.12, 1, 0, 0, 0, 1)), (58, (0.02, 1, 0, 0, 0, 1)), (62, (0.2, 0.9, 0.45, 0, -0.4, 1)), (67, (0.32, 1, 0, 0, 0, 1))],
        curl_R=[(20, 0.05), (56, 0.02), (62, 0.22), (67, 0.04)],
        elbow_R=[(20, (1, -0.55, -0.35)), (58, (1, -0.2, -0.5)), (67, (1, -0.5, -0.3))],
        plant_R=1,
        # o pé esquerdo escora alto; o direito vai embaixo, comprido, e dá um salto quando o corpo abre
        foot_L=[(0, (-0.30, 0.76, w)), (24, (-0.29, 0.92, w)), (27, (-0.33, 0.82, w - 0.10)), (31, (-0.35, 0.68, w)), (54, (-0.32, 0.72, w))],
        sole_L=[(0, (-0.22, 1, 0, 0, 0, 1)), (27, (-0.25, 0.9, 0.3, 0, -0.3, 1)), (31, (-0.28, 1, 0, 0, 0, 1))],
        knee_L=[(0, (-0.62, 0.75, 0.1)), (31, (-0.85, 0.55, 0.1))],
        step_L=1, step_R=1,
        foot_R=[(0, (0.27, 0.32, w)), (30, (0.29, 0.44, w)), (47, (0.29, 0.52, w)), (51, (0.30, 0.36, w - 0.15)), (56, (0.28, 0.24, w)), (66, (0.27, 0.30, w))],
        sole_R=[(0, (0.20, 1, 0, 0, 0, 1)), (47, (0.22, 1, 0, 0, 0, 1)), (51, (0.2, 0.75, 0.5, 0, -0.5, 1)), (56, (0.18, 1, 0, 0, 0, 1))],
        knee_R=[(0, (0.7, 0.45, 0.35)), (30, (0.95, 0.35, 0.2)), (56, (0.55, 0.4, 0.5))],
    )
    if f or s:
        def shift(name, change):
            k = keys[name] if isinstance(keys[name], list) else [(0, keys[name])]
            keys[name] = [(t, tuple(np.asarray(v, float) + change(t, np.asarray(v, float)))) for t, v in k]
        # Shift: o corpo cai mais do que as mãos: braços para cima, joelhos abertos, peito para fora
        shift('hips', lambda t, v: np.array([0.05 * s, -0.10 * f, -0.05 * f]))
        shift('hand_L', lambda t, v: np.array([0.06 * f + 0.05 * s, 0.20 * f, 0]))
        shift('hand_R', lambda t, v: np.array([0.05 * s, 0.22 * f, 0]))
        shift('foot_L', lambda t, v: np.array([-0.14 * f - 0.06 * s, -0.08 * f + 0.10 * s, 0]))
        shift('foot_R', lambda t, v: np.array([0.16 * f - 0.06 * s, 0.10 * f - 0.08 * s, 0]))
        shift('pelvis', lambda t, v: np.array([-6 * f, 6 * s, 0.8 * lean]))
        shift('chest', lambda t, v: np.array([-10 * f, 8 * s, 1.25 * lean]))
        shift('head', lambda t, v: np.array([10 * f, 34 * s, 0.8 * lean]))
    return keys


def wall_slide(fig, fast=0.0, side=0.0):
    keys = slide_tracks(fast, side)
    n = SLIDE_FRAMES
    frames, contact = fig.play(keys, n, True, late=dict(chest=1.0, head=2.5),
                               springs=dict(chest=(2.6, 0.55), head=(3.0, 0.6), hips=(3.4, 0.6), pelvis=(3.2, 0.65)))
    for s in 'LR':
        for part, key in (('Hand', f'hand_{s}'), ('Foot', f'foot_{s}')):
            track = Track(keys[key], n - 1)
            contact[part + s] = near_wall(contact[part + s], np.array([track(i)[2] for i in range(n)]))
    return frames, contact


def held(pose, fig):
    """Onde estão mãos e pés de uma pose (pulso, tornozelo), para começar outra ação deles."""
    R, P = pose.fk()
    return {f'{part}{s}': P[f'B_{s}_{bone}'].copy() for s in 'LR' for part, bone in (('Hand', 'Hand'), ('Foot', 'Foot'))}


def wall_slide_in(fig):
    """Chegada: vem de pés e mãos na frente, a esquerda e o pé alto tocam primeiro, o corpo continua e amassa, volta e
    assenta na pose do ciclo. Acaba no quadro 0 dele, com o mesmo embalo."""
    n, w = 20, WALL
    loop = {k: Track(v, SLIDE_FRAMES - 1) for k, v in slide_tracks().items()}
    end = lambda k, d=0.0: tuple(loop[k](d))
    keys = dict(
        hips=[(0, (0.00, 1.24, -0.30)), (3, (0.00, 1.12, -0.10)), (6, (-0.01, 0.92, 0.04)), (10, (0.03, 1.00, -0.08)), (15, (0.10, 1.17, -0.19)), (19, end('hips'))],
        pelvis=[(0, (-20, 4, 0)), (3, (-6, 2, 0)), (6, (14, -4, 3)), (10, (4, 3, -1)), (15, (-9, 7, -6)), (19, end('pelvis'))],
        chest=[(0, (-14, 6, 0)), (3, (2, 2, 0)), (6, (24, -12, 7)), (10, (8, 0, 0)), (15, (-10, 9, -9)), (19, end('chest'))],
        head=[(0, (-8, 0, 0)), (4, (-4, 0, 0)), (7, (14, -14, 4)), (12, (4, 4, 0)), (19, end('head'))],
        hand_L=[(0, (-0.34, 2.30, w - 0.26)), (3, (-0.38, 2.26, w)), (7, (-0.40, 2.30, w)), (12, (-0.38, 2.06, w)), (19, end('hand_L'))],
        grip_L=[(0, (-0.1, 0.8, 0.6, 0, -0.6, 0.8)), (3, (-0.2, 1, 0, 0, 0, 1)), (19, end('grip_L'))],
        elbow_L=[(0, (-0.8, -0.8, -0.2)), (6, (-1, -0.35, -0.5)), (19, end('elbow_L'))], curl_L=[(0, 0.2), (3, 0.03), (19, 0.05)], plant_L=1,
        hand_R=[(0, (0.36, 2.02, w - 0.36)), (4, (0.42, 1.94, w)), (8, (0.43, 2.00, w)), (13, (0.39, 1.96, w)), (19, end('hand_R'))],
        grip_R=[(0, (0.1, 0.7, 0.7, 0, -0.7, 0.7)), (4, (0.28, 1, 0, 0, 0, 1)), (19, end('grip_R'))], plant_R=1, curl_R=[(0, 0.2), (4, 0.03), (19, 0.05)],
        elbow_R=[(0, (0.8, -0.8, -0.2)), (6, (1, -0.4, -0.5)), (19, end('elbow_R'))],
        foot_L=[(0, (-0.24, 0.92, w - 0.20)), (2, (-0.28, 0.90, w)), (7, (-0.31, 0.98, w)), (13, (-0.31, 0.74, w)), (19, end('foot_L'))],
        sole_L=[(0, (-0.2, 0.7, 0.7, 0, -0.7, 0.7)), (2, (-0.2, 1, 0, 0, 0, 1)), (19, end('sole_L'))], knee_L=[(0, (-0.4, 0.9, 0.2)), (6, (-0.9, 0.5, 0)), (19, end('knee_L'))],
        foot_R=[(0, (0.22, 0.42, w - 0.34)), (4, (0.26, 0.46, w)), (8, (0.28, 0.54, w)), (14, (0.28, 0.28, w)), (19, end('foot_R'))],
        sole_R=[(0, (0.1, 0.5, 0.9, 0, -0.9, 0.5)), (4, (0.2, 1, 0, 0, 0, 1)), (19, end('sole_R'))], knee_R=[(0, (0.4, 0.8, 0.5)), (6, (0.95, 0.4, 0.1)), (19, end('knee_R'))],
        step_L=1, step_R=1)
    frames, contact = fig.play(keys, n)
    for s in 'LR':
        for part, key in (('Hand', f'hand_{s}'), ('Foot', f'foot_{s}')):
            track = Track(keys[key])
            contact[part + s] = near_wall(contact[part + s], np.array([track(i)[2] for i in range(n)]))
    return frames, contact


KICK_AWAY, KICK_UP = 8.5, 9.6                       # m/s com que o salto da parede sai (wallJumpAway + 1, wallJumpHeight)


def wall_kick(fig):
    """Salto da parede: parte da pose de quem já olhava para fora (look_tracks). Os pés empurram enquanto o corpo já vai embora, os
    braços puxam, ele acaba de virar e abre a passada no ar. A raiz já está virada: o quadro 0 tem a parede atrás."""
    n, w = 26, WALL
    start = {k: tuple(Track(v, LOOK_FRAMES - 1)(0)) for k, v in look_tracks().items()}
    gone = lambda i: KICK_AWAY * i / FPS            # quanto o personagem já se afastou da parede
    drop = lambda i: KICK_UP * i / FPS
    back = lambda x, y, z, i: (x, y - drop(i), z + gone(i))
    keys = dict(
        hips=[(0, start['hips']), (2, (0.03, 1.08, 0.04)), (5, (0.02, 1.20, -0.05)), (9, (0.0, 1.27, 0.0)), (25, (0.0, 1.27, 0.0))],
        # vira pela direita: de frente para a parede (0) até de costas para ela (180)
        pelvis=[(0, start['pelvis']), (3, (-10, 70, -8)), (7, (-2, 116, -12)), (12, (12, 164, -8)), (17, (10, 186, 4)), (25, (6, 180, 0))],
        chest=[(0, start['chest']), (3, (-14, 118, -12)), (7, (4, 154, -14)), (12, (18, 186, -6)), (18, (12, 184, 6)), (25, (10, 176, 0))],
        head=[(0, start['head']), (2, (8, 152, 0)), (6, (4, 172, -6)), (12, (10, 184, 0)), (25, (16, 180, 0))],
        hand_L=[(0, start['hand_L']), (4, (-0.34, 1.62, w + 0.55))], grip_L=start['grip_L'], elbow_L=[(0, start['elbow_L']), (6, (-0.6, -0.6, 0.6)), (14, (0.6, -0.6, 0.8))],
        plant_L=[(0, 1), (2, 1), (5, 0)], curl_L=[(0, 0.12), (5, 0.4), (25, 0.25)],
        free_L=[(0, (-0.55, 0.10, -0.10)), (5, (-0.55, -0.10, 0.30)), (10, (-0.20, 0.10, 0.62)), (16, (-0.50, -0.30, 0.42)), (25, (-0.68, -0.12, 0.10))],
        free_R=[(0, start['free_R']), (4, (0.56, -0.40, -0.26)), (9, (0.62, -0.30, -0.42)), (16, (0.72, 0.00, -0.34)), (25, (0.70, 0.12, 0.02))],
        elbow_R=[(0, start['elbow_R']), (6, (0.2, -0.8, 0.6)), (14, (-0.7, -0.6, 0.6))], curl_R=[(0, 0.3), (8, 0.5), (25, 0.22)],
        # os pés ficam onde estavam na parede até a perna esticar
        foot_L=[(0, start['foot_L']), (4, back(*start['foot_L'], 4))], sole_L=[(0, start['sole_L']), (4, (-0.15, 0.8, -0.5, 0, 0.4, 1))],
        step_L=[(0, 1), (3, 1), (6, 0)], knee_L=[(0, start['knee_L']), (6, (0.5, 0.4, -0.6)), (12, (0.2, 0.3, -1)), (25, (0.15, 0.2, -1))],
        air_L=[(0, (-0.3, -0.7, 0.5)), (6, (-0.12, -1.12, -0.30)), (11, (-0.14, -0.84, -0.34)), (17, (-0.16, -0.98, -0.26)), (25, (-0.17, -1.08, -0.12))],
        foot_R=[(0, start['foot_R']), (4, back(*start['foot_R'], 4))], sole_R=[(0, start['sole_R']), (4, (0.1, 0.7, -0.6, 0, 0.5, 1))],
        step_R=[(0, 1), (2, 1), (5, 0)], knee_R=[(0, start['knee_R']), (5, (0.8, 0.5, 0.0)), (11, (-0.2, 0.6, -1)), (25, (-0.15, 0.4, -1))],
        air_R=[(0, (0.3, -1.0, 0.5)), (5, (0.20, -0.74, 0.24)), (10, (0.16, -0.62, 0.46)), (17, (0.18, -0.76, 0.42)), (25, (0.19, -0.96, 0.26))],
        point_L=[(0, 30), (6, 58), (14, 42), (25, 28)], point_R=[(0, 20), (6, 50), (14, 34), (25, 20)],
    )
    frames, contact = fig.play(keys, n, springs=dict(chest=(4.5, 0.75), free_L=(4.0, 0.7), free_R=(4.0, 0.7)))
    return frames, contact


# ---------------------------------------------------------------- pendurado na beirada

HANG_FRAMES = 97
EDGE_L, EDGE_R = (-0.27, HANG - 0.01, WALL + 0.005), (0.25, HANG - 0.01, WALL + 0.005)
GRIP_L, GRIP_R = (-0.16, 0.76, 0.64, 0, -0.64, 0.76), (0.10, 0.76, 0.64, 0, -0.64, 0.76)    # dedos por cima da borda
# de um passo a outro só mudam estes: braços presos, pé direito escorado, perna esquerda solta
HOLD = dict(plant_L=1, plant_R=1, curl_L=0.42, curl_R=0.46, grip_L=GRIP_L, grip_R=GRIP_R, elbow_L=(-1, -0.25, -0.35), elbow_R=(1, -0.3, -0.45))


def near_play(fig, *a, **k):
    """fig.play com a parede da frente: mãos soltas e pés no ar param nela."""
    fig.wall = WALL
    out = fig.play(*a, **k)
    fig.wall = None
    return out


def hang_tracks():
    """Parado na beirada: o peso passa de um braço para o outro, a perna solta balança com atraso, o pé escorado
    reacomoda uma vez, e a cabeça olha a borda e depois procura para onde ir."""
    return dict(
        HOLD, hand_L=EDGE_L, hand_R=EDGE_R,
        hips=[(0, (0.05, 1.37, 0.05)), (22, (0.075, 1.345, 0.03)), (46, (-0.02, 1.38, 0.07)), (70, (-0.05, 1.35, 0.04))],
        pelvis=[(0, (-6, 14, -7)), (24, (-9, 18, -10)), (48, (-3, 4, 3)), (72, (-6, 0, 6))],
        chest=[(0, (-8, -8, -4)), (22, (-10, -12, -8)), (48, (-6, 4, 4)), (72, (-9, 9, 7))],
        head=[(0, (-34, -6, 0)), (18, (-30, -14, -4)), (34, (-4, -52, -4)), (50, (-2, -46, 0)), (62, (-30, 6, 2)), (78, (-34, 12, 4))],
        foot_R=[(0, (0.27, 0.66, WALL)), (54, (0.27, 0.64, WALL)), (59, (0.29, 0.72, WALL - 0.09)), (64, (0.30, 0.71, WALL)), (90, (0.28, 0.67, WALL))],
        sole_R=[(0, (0.22, 1, 0, 0, 0, 1)), (59, (0.2, 0.85, 0.4, 0, -0.4, 1))], knee_R=(0.85, 0.45, 0.25), step_R=1,
        air_L=[(0, (-0.10, -1.08, 0.10)), (20, (-0.05, -1.10, -0.06)), (44, (-0.20, -1.06, 0.12)), (70, (-0.24, -1.09, -0.02))],
        knee_L=(-0.25, 0.1, 1), point_L=[(0, 46), (24, 54), (50, 38), (74, 50)], step_L=0)


def ledge_hang(fig):
    frames, contact = near_play(fig, hang_tracks(), HANG_FRAMES, True, late=dict(chest=2, head=3, air_L=4), springs=dict(air_L=(1.5, 0.35), chest=(2.2, 0.6)))
    return frames, contact


def hang_start(name):
    """O valor de um controle no quadro 0 da posição pendurada (já com as molas), para os clipes que acabam nela."""
    v = Track(hang_tracks()[name], HANG_FRAMES - 1 if isinstance(hang_tracks()[name], list) else 0)
    return tuple(v(0))


def ledge_grab(fig):
    """Agarrar: os braços esticam no tranco, as pernas seguem o embalo e batem na parede, o corpo amassa contra ela,
    é devolvido e assenta com o pé direito escorado."""
    n, w, e = 34, WALL, hang_start
    keys = dict(
        HOLD, hand_L=EDGE_L, hand_R=[(0, (0.27, HANG + 0.03, w - 0.05)), (2, EDGE_R)],
        hips=[(0, (0.02, 1.42, -0.16)), (3, (0.03, 1.33, -0.06)), (7, (0.04, 1.36, 0.10)), (13, (0.07, 1.33, -0.05)), (20, (0.03, 1.37, 0.07)), (27, (0.06, 1.36, 0.035)), (33, e('hips'))],
        pelvis=[(0, (8, 6, -4)), (3, (-14, 8, -6)), (6, (-30, 10, -8)), (12, (-2, 18, -12)), (20, (-12, 10, -3)), (33, e('pelvis'))],
        chest=[(0, (4, -4, -2)), (4, (-6, -8, -4)), (8, (4, -12, -6)), (14, (-14, -4, -8)), (22, (-5, -10, -2)), (33, e('chest'))],
        head=[(0, (-30, 0, 0)), (4, (-40, 0, 0)), (8, (2, -8, 0)), (14, (-22, -12, 0)), (24, (-36, -2, 0)), (33, e('head'))],
        elbow_L=[(0, (-0.8, -0.5, -0.4)), (7, (-1, -0.1, -0.2)), (33, HOLD['elbow_L'])], elbow_R=[(0, (0.8, -0.5, -0.4)), (7, (1, -0.1, -0.2)), (33, HOLD['elbow_R'])],
        curl_L=[(0, 0.15), (3, 0.42)], curl_R=[(0, 0.1), (4, 0.46)],
        air_L=[(0, (-0.14, -0.96, -0.40)), (3, (-0.16, -1.02, -0.05)), (6, (-0.22, -0.72, 0.42)), (13, (-0.12, -1.02, 0.20)), (19, (-0.06, -1.10, -0.10)), (26, (-0.12, -1.07, 0.14)), (33, e('air_L'))],
        foot_L=[(0, (-0.24, 0.60, w)), (6, (-0.24, 0.70, w)), (12, (-0.23, 0.62, w))], sole_L=(-0.15, 1, 0, 0, 0, 1),
        step_L=[(0, 0), (3, 0), (6, 1), (10, 1), (14, 0)], knee_L=[(0, (-0.3, 0.1, 1)), (6, (-0.75, 0.55, 0.3)), (14, (-0.25, 0.1, 1))], point_L=[(0, 30), (12, 24), (20, 56), (33, 46)],
        air_R=[(0, (0.15, -0.80, -0.52)), (3, (0.16, -0.92, -0.10)), (7, (0.22, -0.62, 0.40))], foot_R=[(0, (0.25, 0.74, w)), (7, (0.25, 0.80, w)), (15, (0.27, 0.70, w)), (33, e('foot_R'))],
        sole_R=(0.22, 1, 0, 0, 0, 1), step_R=[(0, 0), (4, 0), (7, 1)], knee_R=[(0, (0.3, 0.1, 1)), (7, (0.85, 0.55, 0.2)), (33, e('knee_R'))], point_R=[(0, 40), (7, 10)])
    return near_play(fig, keys, n)


def ledge_shimmy(fig, s):
    """Andar pendurado (s: -1 esquerda, 1 direita). Agarrada, a mão fica no lugar e passa para trás do corpo; solta, vai à
    frente. O corpo pende para trás da mão que puxa e as pernas cruzam a parede com meio tempo de atraso."""
    n, w, go = SHIMMY_FRAMES + 1, WALL, 0.34
    N = SHIMMY_FRAMES
    half = SHIMMY_STEP * (1 - go) / 2               # quanto a mão presa anda para cada lado do corpo
    lead, trail = ('R', 'L') if s > 0 else ('L', 'R')
    edge = {'L': np.array(EDGE_L), 'R': np.array(EDGE_R)}

    def steps(center, start, lift, off):
        """Um apoio que solta em 'start' (fração do ciclo), passa por fora e pousa à frente."""
        c, keys = np.asarray(center, float), []
        for v, x, h in ((0, -1, 0), (go * 0.3, -0.62, 0.8), (go * 0.7, 0.62, 1.0), (go, 1, 0), (go + (1 - go) * 0.33, 0.33, 0), (go + (1 - go) * 0.67, -0.33, 0)):
            keys.append((((v + start) % 1.0) * N, tuple(c + [s * half * x, lift * h, -off * h])))
        return sorted(keys, key=lambda k: k[0])
    beat = lambda start, rest, act: sorted([((start % 1) * N, rest), (((start + go * 0.5) % 1) * N, act), (((start + go) % 1) * N, rest)], key=lambda k: k[0])
    k = 1.0 if s > 0 else -1.0
    keys = dict(
        HOLD, **{f'hand_{lead}': steps(edge[lead], 0.0, 0.09, 0.07), f'hand_{trail}': steps(edge[trail], 0.5, 0.07, 0.06),
                 f'curl_{lead}': beat(0.0, 0.46, 0.12), f'curl_{trail}': beat(0.5, 0.44, 0.15),
                 f'foot_{lead}': steps((k * 0.24, 0.62, w), 0.12, 0.07, 0.10), f'foot_{trail}': steps((-k * 0.20, 0.50, w), 0.62, 0.10, 0.12),
                 f'sole_{lead}': (k * 0.30, 1, 0, 0, 0, 1), f'sole_{trail}': (-k * 0.05, 1, 0, 0, 0, 1),
                 f'knee_{lead}': (k * 0.8, 0.5, 0.3), f'knee_{trail}': (-k * 0.45, 0.55, 0.6)},
        step_L=1, step_R=1,
        hips=[(0, (-k * 0.05, 1.40, 0.02)), (4, (-k * 0.01, 1.46, 0.05)), (9, (k * 0.07, 1.37, 0.00)), (14, (k * 0.02, 1.44, 0.04)), (17, (-k * 0.03, 1.41, 0.03))],
        pelvis=[(0, (-14, k * 12, -k * 8)), (5, (-10, k * 20, -k * 3)), (10, (-16, k * 8, k * 9)), (15, (-10, -k * 2, k * 2))],
        chest=[(0, (-6, k * 4, k * 2)), (4, (-4, k * 16, k * 12)), (10, (-9, k * 4, -k * 6)), (15, (-5, -k * 8, -k * 8))],
        head=[(0, (-14, k * 48, 0)), (5, (-20, k * 40, k * 6)), (12, (-10, k * 58, 0))])
    return near_play(fig, keys, n, True, late=dict(pelvis=1.5, head=1))


def ledge_hop(fig, s):
    """Salto para a beirada do lado: puxa o corpo para o lado oposto e encolhe, os pés empurram, voa aberto em X com a mão da
    frente procurando a pegada, ela chega primeiro, o corpo passa do ponto e volta. Trajeto: HopTime no C#."""
    n, w, k = 22, WALL, s
    lead, trail = ('R', 'L') if s > 0 else ('L', 'R')
    edge = {'L': np.array(EDGE_L), 'R': np.array(EDGE_R)}
    e = lambda name: np.array(hang_start(name))
    foot0 = {'R': e('foot_R'), 'L': np.array((-0.20, 0.42, w))}
    end_step = {'R': 1, 'L': 0}
    x = lambda a, b, c: (k * a, b, c)
    keys = dict(
        hips=[(0, e('hips')), (4, x(-0.17, 1.52, 0.02)), (6, x(-0.05, 1.56, 0.00)), (10, x(0.05, 1.50, -0.06)), (14, x(-0.04, 1.44, -0.02)), (17, x(0.14, 1.32, 0.03)), (19, x(0.10, 1.35, 0.05)), (21, e('hips'))],
        pelvis=[(0, e('pelvis')), (4, (-26, k * 16, -k * 16)), (7, (-6, k * 30, k * 14)), (11, (4, k * 34, k * 26)), (15, (-10, k * 10, k * 6)), (18, (-16, -k * 4, -k * 16)), (21, e('pelvis'))],
        chest=[(0, e('chest')), (4, (-2, k * 22, -k * 20)), (7, (-8, k * 42, k * 12)), (11, (-6, k * 34, k * 26)), (15, (-10, k * 4, k * 8)), (18, (-2, -k * 6, -k * 8)), (21, e('chest'))],
        head=[(0, e('head')), (3, (-12, k * 66, 0)), (9, (-14, k * 74, k * 8)), (14, (-32, k * 34, 0)), (18, (-20, k * 4, 0)), (21, e('head'))],
        step_L=[(0, 0), (3, 1), (6, 1), (9, 0)] + ([] if lead == 'R' else [(14, 0), (16, 1), (18, 1), (21, 0)]),
        step_R=[(0, 1), (6, 1), (9, 0), (14, 0), (17, 1)],
        **{f'plant_{lead}': [(0, 1), (3, 1), (6, 0), (12, 0), (14, 1)], f'plant_{trail}': [(0, 1), (6, 1), (8, 0), (14, 0), (17, 1)],
           f'hand_{lead}': [(0, edge[lead]), (12, edge[lead] + x(0.16, 0.03, -0.02)), (15, edge[lead])],
           f'hand_{trail}': [(0, edge[trail]), (5, edge[trail]), (8, edge[trail] + x(-0.45, -0.1, -0.05)), (13, edge[trail] + x(0.05, 0.03, -0.12)), (17, edge[trail])],
           f'free_{lead}': [(0, x(0.30, 0.70, 0.20)), (6, x(0.46, 0.40, 0.30)), (9, x(0.62, 0.52, 0.16)), (13, x(0.40, 0.76, 0.24))],
           f'free_{trail}': [(0, x(-0.30, 0.70, 0.20)), (8, x(-0.52, 0.30, 0.16)), (11, x(-0.60, -0.20, 0.10)), (14, x(-0.42, 0.45, 0.34)), (17, x(-0.3, 0.75, 0.2))],
           f'curl_{lead}': [(0, 0.45), (6, 0.15), (13, 0.08), (16, 0.46)], f'curl_{trail}': [(0, 0.45), (6, 0.42), (9, 0.2), (15, 0.1), (18, 0.45)],
           f'elbow_{lead}': [(0, x(1, -0.3, -0.4)), (9, x(0.2, -0.9, -0.4)), (15, x(1, -0.3, -0.4))], f'elbow_{trail}': [(0, x(-1, -0.3, -0.4)), (10, x(-0.3, -0.6, -0.8)), (17, x(-1, -0.3, -0.4))],
           # as pernas: a de trás empurra e fica comprida; a da frente sobe o joelho e procura a parede
           f'foot_{lead}': [(0, foot0[lead]), (4, x(0.20, 0.76, w)), (8, x(-0.10, 0.70, w)), (15, x(0.34, 0.72, w)), (21, foot0[lead])],
           f'foot_{trail}': [(0, foot0[trail]), (4, x(-0.02, 0.66, w)), (8, x(-0.55, 0.55, w)), (15, x(-0.10, 0.60, w)), (21, foot0[trail])],
           f'air_{lead}': [(0, x(0.2, -0.7, 0.4)), (8, x(0.24, -0.70, 0.30)), (12, x(0.40, -0.84, 0.34)), (16, x(0.30, -0.95, 0.26)), (21, e('air_L') if lead == 'L' else x(0.2, -0.7, 0.4))],
           f'air_{trail}': [(0, e('air_L') if trail == 'L' else x(-0.2, -0.7, 0.4)), (8, x(-0.52, -0.98, 0.10)), (12, x(-0.50, -1.00, -0.18)), (17, x(0.10, -1.02, 0.12)), (21, e('air_L') if trail == 'L' else x(-0.2, -0.7, 0.4))],
           f'knee_{lead}': [(0, x(0.7, 0.5, 0.4)), (10, x(0.5, 0.6, 0.7)), (21, x(0.85, 0.45, 0.25) if lead == 'R' else (-0.25, 0.1, 1))],
           f'knee_{trail}': [(0, x(-0.5, 0.4, 0.8)), (10, x(-0.3, 0.1, 1)), (21, (-0.25, 0.1, 1) if trail == 'L' else x(-0.85, 0.45, 0.25))]},
        sole_L=(-0.18, 1, 0, 0, 0, 1), sole_R=(0.22, 1, 0, 0, 0, 1), grip_L=GRIP_L, grip_R=GRIP_R,
        point_L=[(0, 46), (4, 20), (10, 60), (21, 46)], point_R=[(0, 20), (10, 56), (17, 20)])
    return near_play(fig, keys, n)


def ledge_hop_up(fig):
    """Salto para a beirada de cima: afunda nos braços com os pés altos na parede, puxa e empurra junto, sobe esticado; a direita
    agarra primeiro, o corpo pesa nela, a esquerda chega."""
    n, w = 22, WALL
    e = lambda name: np.array(hang_start(name))
    keys = dict(
        hips=[(0, e('hips')), (4, (0.03, 1.36, -0.12)), (7, (0.00, 1.72, 0.05)), (9, (-0.03, 1.66, 0.04)), (12, (-0.04, 1.42, 0.03)), (15, (0.02, 1.38, 0.04)), (18, (0.08, 1.33, 0.07)), (21, e('hips'))],
        pelvis=[(0, e('pelvis')), (4, (-38, 10, -6)), (7, (2, 8, 4)), (11, (8, 14, 8)), (16, (-4, 20, -14)), (21, e('pelvis'))],
        chest=[(0, e('chest')), (4, (-8, -4, -4)), (7, (8, -6, 4)), (11, (-10, -14, -8)), (16, (-10, -16, -14)), (21, e('chest'))],
        head=[(0, e('head')), (3, (-46, 0, 0)), (12, (-42, 6, 0)), (17, (-14, 0, 0)), (21, e('head'))],
        plant_L=[(0, 1), (7, 1), (9, 0), (15, 0), (18, 1)], plant_R=[(0, 1), (6, 1), (8, 0), (12, 0), (14, 1)],
        hand_L=[(0, EDGE_L), (6, EDGE_L), (9, (-0.30, HANG - 0.55, w)), (14, (-0.28, HANG - 0.12, w - 0.10)), (18, EDGE_L)],
        hand_R=[(0, EDGE_R), (5, EDGE_R), (8, (0.28, HANG - 0.45, w)), (11, (0.22, HANG + 0.02, w - 0.08)), (14, EDGE_R)],
        free_L=[(0, (-0.3, 0.7, 0.2)), (9, (-0.42, 0.10, 0.44)), (12, (-0.44, 0.30, 0.42)), (16, (-0.32, 0.70, 0.26))], free_R=[(0, (0.3, 0.7, 0.2)), (8, (0.34, 0.35, 0.42)), (12, (0.24, 0.80, 0.20))],
        curl_L=[(0, 0.42), (8, 0.3), (13, 0.12), (18, 0.42)], curl_R=[(0, 0.46), (7, 0.3), (11, 0.08), (15, 0.46)], grip_L=GRIP_L, grip_R=GRIP_R,
        elbow_L=[(0, HOLD['elbow_L']), (8, (-0.6, -0.3, -0.9)), (18, HOLD['elbow_L'])], elbow_R=[(0, HOLD['elbow_R']), (8, (0.5, -0.4, -0.9)), (15, HOLD['elbow_R'])],
        foot_L=[(0, (-0.22, 0.62, w)), (4, (-0.24, 0.86, w)), (8, (-0.20, 0.62, w))], sole_L=(-0.18, 1, 0, 0, 0, 1), step_L=[(0, 0), (3, 1), (7, 1), (9, 0)],
        air_L=[(0, e('air_L')), (9, (-0.14, -1.12, 0.06)), (13, (-0.18, -1.08, -0.22)), (17, (-0.06, -1.06, 0.16)), (21, e('air_L'))], knee_L=[(0, (-0.25, 0.1, 1)), (4, (-0.8, 0.5, 0.3)), (9, (-0.25, 0.1, 1))], point_L=[(0, 46), (4, 20), (10, 64), (21, 46)],
        foot_R=[(0, e('foot_R')), (4, (0.25, 0.94, w)), (8, (0.22, 0.74, w)), (17, (0.28, 0.72, w)), (21, e('foot_R'))], sole_R=(0.22, 1, 0, 0, 0, 1), step_R=[(0, 1), (6, 1), (8, 0), (14, 0), (17, 1)],
        air_R=[(0, (0.2, -0.7, 0.4)), (9, (0.18, -0.96, 0.24)), (13, (0.20, -0.78, 0.32))], knee_R=[(0, (0.85, 0.45, 0.25)), (11, (0.4, 0.4, 0.9)), (18, (0.85, 0.45, 0.25))], point_R=[(0, 20), (9, 58), (16, 20)])
    return near_play(fig, keys, n)


def ledge_drop(fig):
    """Soltar da beirada: abre as mãos, afasta-se um pouco e cai de olho no que vem embaixo, com as mãos rentes à parede,
    prontas para agarrar de novo."""
    n, w = 20, WALL
    e = lambda name: np.array(hang_start(name))
    keys = dict(
        hips=[(0, e('hips')), (4, (0.02, 1.34, -0.06)), (10, (0.0, 1.30, -0.04)), (19, (0.0, 1.30, -0.03))],
        pelvis=[(0, e('pelvis')), (5, (-20, 14, -6)), (12, (-8, 20, -8)), (19, (-6, 18, -7))],
        chest=[(0, e('chest')), (5, (12, 10, -8)), (12, (10, 24, -12)), (19, (8, 26, -12))],
        head=[(0, e('head')), (4, (20, 20, 0)), (10, (38, 44, 0)), (19, (36, 48, 0))],
        plant_L=[(0, 1), (2, 1), (5, 0)], plant_R=[(0, 1), (1, 1), (4, 0)], hand_L=[(0, EDGE_L), (4, (-0.28, HANG + 0.12, w))], hand_R=[(0, EDGE_R), (4, (0.27, HANG + 0.12, w))], grip_L=GRIP_L, grip_R=GRIP_R,
        free_L=[(0, (-0.28, 0.72, 0.28)), (8, (-0.34, 0.52, 0.46)), (14, (-0.38, 0.40, 0.48)), (19, (-0.36, 0.46, 0.47))], free_R=[(0, (0.28, 0.72, 0.28)), (7, (0.52, 0.42, 0.30)), (13, (0.68, 0.24, 0.06)), (19, (0.66, 0.32, 0.08))],
        elbow_L=[(0, HOLD['elbow_L']), (8, (-0.9, -0.6, -0.3))], elbow_R=[(0, HOLD['elbow_R']), (8, (0.5, -0.9, -0.4))], curl_L=[(0, 0.42), (3, 0.08), (12, 0.14)], curl_R=[(0, 0.46), (3, 0.08), (12, 0.2)],
        air_L=[(0, e('air_L')), (5, (-0.18, -0.92, 0.22)), (12, (-0.22, -0.98, 0.10)), (19, (-0.21, -1.02, 0.08))], knee_L=(-0.35, 0.1, 1), point_L=[(0, 46), (12, 30)],
        foot_R=e('foot_R'), sole_R=(0.22, 1, 0, 0, 0, 1), step_R=[(0, 1), (1, 1), (4, 0)], air_R=[(0, (0.2, -0.72, 0.4)), (6, (0.24, -0.66, 0.36)), (13, (0.26, -0.74, 0.22)), (19, (0.25, -0.80, 0.20))], knee_R=[(0, (0.85, 0.45, 0.25)), (8, (0.45, 0.4, 0.9))], point_R=[(0, 20), (12, 36)])
    return near_play(fig, keys, n)


# ---------------------------------------------------------------- barra

BAR_FRAMES, BAR_SWING, BAR_ARM = 46, 52, 0.91


# Dobra do quadril (+ = coxa à frente do tronco) e do joelho (só para trás), por fase do balanço em graus:
# 0 embaixo indo para a frente, 90 no alto da frente, 180 embaixo voltando, 270 no alto de trás
BAR_HIPS = {'kick': [(0, -14), (40, 14), (80, 45), (108, 44), (145, 18), (180, 2), (225, -16), (265, -12), (315, -6)],
            'loose': [(0, -9), (60, 3), (110, 11), (180, 7), (240, -4), (300, -10)]}
BAR_KNEES = {'kick': [(0, 24), (40, 36), (75, 14), (100, 10), (150, 18), (200, 32), (245, 62), (285, 58), (330, 36)],
             'loose': [(0, 20), (90, 14), (180, 26), (270, 34)]}


def bar_swing(fig, style='kick', swing=None):
    """Um ciclo do balanço, fase 0 = embaixo indo para a frente. O corpo é um chicote: braços, tronco e pernas passam pelo
    mesmo arco, cada um com mais atraso. 'kick' é quem se impulsiona: embaixo as pernas ainda vêm atrás, na subida da frente
    elas chutam e o corpo fecha, na volta o quadril estende e os calcanhares vão para trás. 'loose' só se deixa levar."""
    n, swing = BAR_FRAMES, BAR_SWING if swing is None else swing
    pivot = np.array([0.0, HANG, 0.0])
    frames, last = [], {'HandL': np.ones(n), 'HandR': np.ones(n), 'FootL': np.zeros(n), 'FootR': np.zeros(n)}
    down = lambda deg: np.array([0.0, -np.cos(np.radians(deg)), np.sin(np.radians(deg))])
    turns = lambda keys: Track([(d / 360 * (n - 1), float(v)) for d, v in keys], n - 1)
    kick, hip, knee = float(style == 'kick'), turns(BAR_HIPS[style]), turns(BAR_KNEES[style])
    for i in range(n):
        a = 2 * np.pi * i / (n - 1)
        arm, body = swing * np.sin(a), swing * 0.94 * np.sin(a - 0.24)
        pull = kick * 0.07 * np.cos(a - 0.5) ** 2 * (np.cos(a) > 0)     # encolhe os braços no embalo da frente
        shoulder = pivot + down(arm) * (BAR_ARM - pull)
        hips = shoulder + down(body) * 0.66
        hips[0] = 0.02 * np.sin(a + 0.6)
        # a bacia acompanha um terço da dobra do quadril, como na coluna de verdade; o resto é da coxa
        c = dict(hips=hips, chest=(-body - 5 * kick * np.cos(a), 4 * np.sin(a - 0.4), 2 * np.sin(a)),
                 pelvis=(-body - 0.33 * hip(i)[0], -4 * np.sin(a - 0.7), -2 * np.sin(a - 0.3)),
                 head=(-0.55 * body - 4 + 12 * np.sin(a - 1.0), 3 * np.sin(a), 0))
        for s, k in (('L', -1.0), ('R', 1.0)):
            late = i - (1.4 if s == 'R' else 0.0)
            # a palma olha para a frente, os dedos fecham por cima da barra; o punho acompanha metade do balanço
            up, front = -down(arm * 0.8), np.cross(RIGHT, -down(arm * 0.8))
            hand = pivot + np.array([k * 0.25, 0.0, 0.0]) - front * 0.02
            # pendurado pela frente, o cotovelo dobra para fora e um pouco à frente
            c.update({f'hand_{s}': tuple(hand), f'grip_{s}': (*(up + [k * 0.05, 0, 0]), *front), f'plant_{s}': 1.0, f'curl_{s}': 1.0, f'elbow_{s}': (k, 0.0, 0.3)})
            leg = body + hip(late)[0] + (3 if s == 'L' else -3)
            bend = max(6.0, knee(late)[0] + (0 if s == 'L' else 6))
            thigh, calf = down(leg), down(leg - bend)
            socket = hips + facing(*c['pelvis']) @ (fig.P[f'B_{s}_Thigh'] - fig.P['B_Pelvis'])
            ankle = socket + thigh * fig.leg[s][0] + calf * fig.leg[s][1] + np.array([k * 0.03, 0, 0])
            # o joelho aponta para a frente da coxa: a canela só dobra para trás
            c.update({f'air_{s}': tuple(facing(*c['pelvis']).T @ (ankle - hips)), f'knee_{s}': tuple(np.cross(thigh, RIGHT) + np.array([k * 0.12, 0, 0])), f'point_{s}': 40.0 - 0.2 * bend})
        p = fig.pose(c)
        # sem a folga que a Figure guarda no fim do alcance: braço que segura o peso e perna que chuta quase esticam
        for s, k in (('L', -1.0), ('R', 1.0)):
            grip = np.array(c[f'grip_{s}'])
            fingers = grip[:3] / np.linalg.norm(grip[:3])
            p.hand(s, np.array(c[f'hand_{s}']) - fingers * fig.PALM - grip[3:] * fig.THICK, c[f'elbow_{s}'])
            p.foot(s, hips + facing(*c['pelvis']) @ np.array(c[f'air_{s}']), c[f'knee_{s}'])
        frames.append(p)
    frames[-1] = frames[0].copy()
    return frames, last


BAR_BODY, BAR_CATCH = BAR_ARM + 0.66, -38                     # da barra ao quadril e ângulo em que agarra a seguinte (ParkourController.cs)


def bar_leap(fig):
    """De uma barra para a outra. O quadro segue o voo (ParkourPhase): sai estendido com os braços ainda para trás, na barra;
    recolhe as pernas no alto, uma mais que a outra, e abre os braços para a frente até as mãos chegarem na próxima.
    As pontas são o próprio balanço, no ângulo em que se solta e no ângulo em que se agarra, então nada salta na emenda."""
    n, swing = 25, bar_swing(fig)[0]

    def hanging(degrees):
        """Pose do balanço neste ângulo, indo para a frente, com o quadril onde ele fica quando a raiz acompanha o corpo."""
        a = np.radians(degrees)
        phase = np.arcsin(np.clip(degrees / BAR_SWING, -1, 1)) / (2 * np.pi) % 1
        return at(swing, phase * (BAR_FRAMES - 1)).move(y=-BAR_BODY * (1 - np.cos(a)), z=-BAR_BODY * np.sin(a))

    return leap(hanging(40), hanging(BAR_CATCH), n), None


def leap(first, last, n=25):
    out = []
    for i in range(n):
        t = i / (n - 1)
        p = blend(first, last, smooth(0.0, 1.0, t))
        tuck = np.sin(np.pi * smooth(0.0, 0.94, t)) ** 1.3          # sobe rápido, abre um pouco antes de agarrar
        p.spin('B_Pelvis', RIGHT, 16 * tuck).spin('B_Spine1', RIGHT, 20 * tuck).spin('B_Head', RIGHT, -26 * tuck + 8 * t)
        P = p.fk()[1]
        for s, k, high in (('L', -1.0, 1.0), ('R', 1.0, 0.72)):
            lag = np.sin(np.pi * smooth(0.0 if s == 'L' else 0.06, 0.9 if s == 'L' else 1.0, t)) ** 1.2
            hip = P[f'B_{s}_Thigh']
            folded = hip + np.array([k * 0.05, -0.52, 0.30 if s == 'L' else 0.12])
            ankle = P[f'B_{s}_Foot'] * (1 - lag * high) + folded * (lag * high)
            p.foot(s, ankle, np.cross((ankle - hip) / np.linalg.norm(ankle - hip), RIGHT) + [k * 0.2, 0, 0])     # joelho sempre à frente da coxa
            # os cotovelos dobram ao passar por cima da cabeça: mãos perto do corpo, depois esticam para a barra
            arc = np.sin(np.pi * smooth(0.02 if s == 'L' else 0.0, 0.96 if s == 'L' else 0.88, t))
            shoulder = P[f'B_{s}_UpperArm']
            near = shoulder + np.array([k * 0.16, 0.30, 0.34])
            p.hand(s, P[f'B_{s}_Hand'] * (1 - 0.8 * arc) + near * (0.8 * arc), (k, -0.5, -0.1))
        out.append(p)
    return out


# ---------------------------------------------------------------- cipó

VINE_FRAMES, VINE_RADIUS, VINE_STACK = 61, 0.045, 0.24      # raio do cipó e distância entre as mãos
VINE_BODY, VINE_LAG = 1.36, -26                             # da mão de cima ao quadril; atraso do corpo ao agarrar o seguinte
VINE_RISE, VINE_PULL = 0.90, (0.30, 0.75)                   # quanto sobe por ciclo, e em que parte dele o corpo sobe (ParkourController.cs)


VINE_ELBOW = (0.75, -0.60, -0.30)       # subindo: cotovelos para fora e para baixo


def about(p, pivot, degrees):
    """Gira o corpo inteiro em volta de um ponto: + leva os pés para a frente."""
    T = turn(RIGHT, -degrees)
    p.hips = pivot + T @ (p.hips - pivot)
    return p.spin('B_Pelvis', RIGHT, -degrees)


def grasp(p, fig, s, y, off=0.0, pole=None):
    """Fecha a mão no cipó, que passa em x = z = 0, na altura y. A palma encosta de lado e o punho fica no caminho entre o
    antebraço e a horizontal, como quem segura uma corda acima da cabeça. off: quanto a mão está solta, no meio de uma pegada."""
    k = -1.0 if s == 'L' else 1.0
    P = p.fk()[1]
    shoulder, elbow, wrist = (P[f'B_{s}_{b}'] for b in ('UpperArm', 'Forearm', 'Hand'))
    pole = elbow - 0.5 * (shoulder + wrist) if pole is None else np.array([k * pole[0], pole[1], pole[2]])
    palm = np.array([-k, 0.0, 0.0])
    axis = np.array([0.0, y, 0.0])
    fingers = np.array([0.0, 0.5, 1.0])
    for _ in range(3):                              # a direção do antebraço depende de onde o punho vai parar
        base = basis(fingers, palm)
        target = axis - base[:, 1] * (VINE_RADIUS + fig.THICK + 0.10 * off) - base[:, 0] * (fig.PALM - 0.02 + 0.05 * off)
        p.hand(s, target, pole)
        P = p.fk()[1]
        arm = P[f'B_{s}_Hand'] - P[f'B_{s}_Forearm']
        arm = arm / np.linalg.norm(arm)
        level = np.array([0.0, 0.0, 1.0])
        fingers = 0.55 * arm + 0.75 * level
        fingers[0] *= 0.3
    D = {f'B_{s}_Hand': basis(fingers, palm) @ basis(np.array([k, 0.0, 0.0]), -UP).T}
    p.set_global(f'B_{s}_Hand', D[f'B_{s}_Hand'] @ fig.W[f'B_{s}_Hand'])
    fig.fingers(D, f'B_{s}_Hand', k, 0.92 - 0.6 * off, 1.0)
    for name in fig.tgt.order:                      # pais antes dos filhos
        if name in D and name != f'B_{s}_Hand':
            p.set_global(name, D[name] @ fig.W[name])
    return p


def clamp(p, s, y, w, z=0.0):
    """Leva o pé para o cipó, preso entre os dois."""
    k = -1.0 if s == 'L' else 1.0
    P = p.fk()[1]
    ankle = P[f'B_{s}_Foot']
    return p.foot(s, ankle * (1 - w) + np.array([k * 0.085, y, z]) * w, (k * 0.35, 0.1, 1.0))


def looped(frames, n):
    """n quadros com a última pose igual à primeira; o que faltava para fechar se espalha pelo ciclo."""
    out = [at(frames, i / (n - 1) * (len(frames) - 1)) for i in range(n)]
    first, last = out[0].copy(), out[-1].copy()
    for i, p in enumerate(out):
        w = i / (n - 1)
        fix = {k: mix(np.eye(3), last.rot[k].T @ first.rot[k], w) for k in p.rot}
        out[i] = Pose(p.tgt, {k: p.rot[k] @ fix[k] for k in p.rot}, p.hips + (first.hips - last.hips) * w)
    return closed(out)


def vine_grip(p):
    P = p.fk()[1]
    return 0.5 * (P['B_L_Hand'] + P['B_R_Hand'])


def vine_swing(lib, fig):
    """rope-swing é um pêndulo em volta das mãos, com o chute na subida da frente e as pernas recolhidas atrás. Quem gira o corpo
    no jogo é o cipó, então aqui quase todo esse giro sai e fica o gesto. Fase 0 = embaixo indo para a frente, como na barra."""
    source = looped(lib.clip('rope-swing'), 61)
    out = []
    for i in range(VINE_FRAMES):
        p = source[(30 + i) % 60].copy()
        grip = vine_grip(p)
        line = p.hips - grip
        lean = np.degrees(np.arctan2(line[2], -line[1]))
        about(p, grip, -9.0 + 0.25 * (lean + 9.5) - lean)
        p.move(*(np.array([0.0, HANG - 0.5 * VINE_STACK, 0.0]) - grip))
        out.append(grasp(grasp(p, fig, 'R', HANG), fig, 'L', HANG - VINE_STACK))
    return closed(out)


def vine_hang(lib, fig):
    """Pendurado parado: rope-hang, com a mão de baixo mais perto da de cima e o cipó preso entre os pés."""
    out = []
    for p in looped(lib.clip('rope-hang'), VINE_FRAMES):
        P = p.fk()[1]
        p.move(x=-0.5 * (P['B_L_Foot'][0] + P['B_R_Foot'][0]), y=HANG - 0.09 - P['B_R_Hand'][1], z=-0.19 - p.hips[2])
        grasp(grasp(p, fig, 'R', HANG), fig, 'L', HANG - VINE_STACK)
        P = p.fk()[1]
        clamp(p, 'R', P['B_R_Foot'][1] + 0.02, 1.0, 0.03)
        clamp(p, 'L', P['B_L_Foot'][1], 1.0, -0.02)
        out.append(p)
    return closed(out)


def vine_climb(lib, fig):
    """climb-pipe: sobem os pés, prendem, e as pernas empurram enquanto as mãos trocam. No clipe o corpo fica no lugar e o cipó
    desce VINE_RISE por ciclo, no trecho VINE_PULL; a mão que segura desce junto com ele, então nada escorrega."""
    n, out = 41, []
    source = looped(lib.clip('climb-pipe'), n)
    pull = lambda t: VINE_RISE * (np.floor(t) + smooth(*VINE_PULL, t % 1))
    # (começo e fim da troca de mão em fração do ciclo; altura da pegada nova)
    change = {'R': (0.76, 0.97, HANG), 'L': (0.06, 0.29, HANG - 0.07)}
    for i, p in enumerate(source):
        t = i / (n - 1)
        P = p.fk()[1]
        p.move(x=-0.5 * (P['B_L_Foot'][0] + P['B_R_Foot'][0]), y=0.38, z=-0.36)
        for s in 'RL':
            a, b, top = change[s]
            held = top - (pull(t + (1 if t < b else 0)) - pull(b))          # desce com o cipó desde que agarrou
            if a <= t < b:
                w = smooth(0, 1, (t - a) / (b - a))
                old = top - (pull(1 + a) - pull(b))
                grasp(p, fig, s, old * (1 - w) + top * w, np.sin(np.pi * (t - a) / (b - a)), VINE_ELBOW)
            else:
                grasp(p, fig, s, held, 0.0, VINE_ELBOW)
        for s in 'LR':
            clamp(p, s, p.fk()[1][f'B_{s}_Foot'][1], 0.85, 0.02)
        out.append(p)
    return closed(out)


def vine_leap(swing, loose):
    """De um cipó para outro: sai no alto da frente e chega com o corpo ainda atrás das mãos."""
    def hanging(frames, phase, degrees):
        a = np.radians(degrees)
        p = about(at(frames, phase * (VINE_FRAMES - 1)), np.array([0.0, HANG, 0.0]), degrees)
        return p.move(y=-VINE_BODY * (1 - np.cos(a)), z=-VINE_BODY * np.sin(a))
    return leap(hanging(swing, 0.13, 40), hanging(loose, 0.92, VINE_LAG))


# ---------------------------------------------------------------- pulo carregado

def charge_tracks():
    """Juntar força: desce como quem larga numa corrida, uma mão no chão, o outro braço armado atrás."""
    ground = dict(foot_L=(-0.17, 0.0, 0.40), sole_L=(-0.14, 0, 1, 0, -1, 0), step_L=1, step_R=1, foot_R=(0.21, 0.0, -0.30), sole_R=(0.30, -0.55, 0.8, 0, -0.8, -0.55),
                  toe_R=34, knee_L=(-0.45, 0.2, 1), knee_R=(0.55, 0.0, 1))
    return dict(ground,
        hips=[(0, (0.0, 1.12, -0.04)), (6, (0.02, 0.70, -0.05)), (10, (0.02, 0.73, -0.06)), (24, (0.03, 0.64, -0.10))],
        pelvis=[(0, (10, 0, 0)), (6, (38, -8, 2)), (24, (50, -12, 0))], chest=[(0, (14, 4, 0)), (6, (58, -6, -4)), (10, (60, -14, -6)), (24, (66, -26, -8))],
        head=[(0, (0, 0, 0)), (7, (30, -4, 0)), (12, (10, -4, 0)), (24, (-4, -4, 0))],
        hand_L=(-0.27, 0.0, 0.52), grip_L=(-0.25, -0.1, 1, 0, -1, -0.1), plant_L=[(0, 0), (3, 0), (8, 1)], curl_L=0.16, elbow_L=(-1, 0.1, -0.3),
        free_L=[(0, (-0.36, -0.60, 0.24)), (8, (-0.2, -0.5, 0.45))], elbow_R=(0.5, 0.5, -0.8), curl_R=[(0, 0.3), (12, 0.95)],
        free_R=[(0, (0.40, -0.62, 0.12)), (5, (0.34, -0.52, 0.34)), (14, (0.42, -0.30, -0.44)), (24, (0.40, -0.12, -0.56))])


def charge(fig):
    return fig.play(charge_tracks(), 25)


def charge_hold(fig):
    """Força no limite: o corpo afunda em dois pulsos desiguais, o peso rola para a frente e volta, o braço armado aperta."""
    n = 37
    base = {k: np.array(Track(v)(24)) for k, v in charge_tracks().items()}
    keys = {k: tuple(v) for k, v in base.items()}
    move = lambda name, *steps: [(t, tuple(base[name] + np.array(d, float))) for t, d in steps]
    keys.update(hips=move('hips', (0, (0, 0, 0)), (5, (0.01, -0.055, -0.03)), (10, (-0.01, 0.02, 0.03)), (19, (-0.02, -0.075, -0.05)), (27, (0.0, 0.025, 0.02))),
                chest=move('chest', (0, (0, 0, 0)), (7, (7, -5, 3)), (12, (-3, 1, -1)), (21, (9, -8, 4)), (29, (-2, 2, 0))),
                pelvis=move('pelvis', (0, (0, 0, 0)), (5, (4, -3, 2)), (19, (5, -4, 3)), (28, (-3, 2, -1))),
                head=move('head', (0, (0, 0, 0)), (9, (-7, 3, 0)), (15, (2, 0, 0)), (23, (-9, 5, 0)), (31, (2, -2, 0))),
                free_R=move('free_R', (0, (0, 0, 0)), (8, (0.02, 0.07, -0.05)), (13, (0, -0.05, 0.03)), (22, (0.03, 0.10, -0.06)), (30, (0, -0.04, 0.03))))
    return fig.play(keys, n, True)


def leap_air(fig):
    """Voo: não é um loop. O quadro segue a velocidade vertical (ParkourPhase): sobe esticado com um braço rasgando, fecha e
    torce no alto, abre os braços e procura o chão descendo."""
    n = 31
    keys = dict(
        hips=(0, 1.30, 0), pelvis=[(0, (-10, 14, 4)), (7, (6, 6, 0)), (14, (34, -14, -6)), (21, (16, -8, -2)), (30, (2, 8, 3))],
        chest=[(0, (-20, -22, 10)), (6, (-6, -14, 6)), (14, (44, 18, -8)), (20, (24, 6, -4)), (26, (10, -10, 4)), (30, (6, -14, 5))],
        head=[(0, (-38, -4, 0)), (8, (-14, 0, 0)), (14, (24, 0, 0)), (20, (40, 0, 0)), (30, (42, 2, 0))],
        free_R=[(0, (0.20, 0.78, 0.22)), (6, (0.36, 0.55, 0.38)), (13, (0.24, -0.40, 0.52)), (20, (0.60, -0.10, 0.18)), (26, (0.70, 0.24, -0.06)), (30, (0.64, 0.38, -0.08))],
        free_L=[(0, (-0.40, -0.50, -0.34)), (7, (-0.58, -0.30, -0.20)), (14, (-0.36, -0.42, 0.46)), (21, (-0.66, 0.00, 0.10)), (30, (-0.66, 0.20, 0.16))],
        elbow_R=[(0, (0.7, -0.4, 0.3)), (13, (1, -0.2, -0.6)), (30, (0.3, -0.9, -0.5))], elbow_L=[(0, (-0.7, 0.2, -0.8)), (14, (-1, -0.2, -0.6)), (30, (-0.3, -0.9, -0.5))],
        curl_R=[(0, 0.9), (12, 0.6), (22, 0.15)], curl_L=[(0, 0.6), (12, 0.6), (22, 0.15)], wrist_R=[(0, (0, 0)), (24, (-20, 0))], wrist_L=[(0, (0, 0)), (24, (-20, 0))],
        air_L=[(0, (-0.13, -1.17, -0.12)), (6, (-0.15, -1.04, -0.22)), (14, (-0.18, -0.52, 0.22)), (20, (-0.20, -0.78, 0.34)), (30, (-0.19, -1.05, 0.30))],
        air_R=[(0, (0.17, -0.74, 0.26)), (7, (0.18, -0.62, 0.34)), (14, (0.20, -0.44, 0.34)), (21, (0.21, -0.74, 0.10)), (30, (0.20, -1.02, -0.16))],
        knee_L=(-0.3, 0.1, 1), knee_R=(0.35, 0.1, 1), point_L=[(0, 66), (14, 34), (30, 12)], point_R=[(0, 48), (14, 40), (30, 34)])
    return fig.play(keys, n)


def hero_land(three_point, ninja):
    """Pouso de herói: joelho, pé e mão chegam juntos (land-three-point), o corpo afunda, devolve um pouco, segura e levanta
    pelo NinjaJump_Land, que tem os mesmos pés à frente e atrás."""
    out = []
    ground = lambda p: p.move(x=-p.hips[0], z=-p.hips[2])
    hit = [ground(p.copy()) for p in three_point[16:27]]
    rise = [ground(p.copy()) for p in ninja]
    for i in range(38):
        t = i / FPS
        a = at(hit, min(1 + i * 1.5, len(hit) - 1))
        thud = np.exp(-9 * max(t - 0.1, 0)) * np.sin(20 * max(t - 0.1, 0))
        a.spin('B_Spine', RIGHT, 10 * thud).spin('B_Spine1', RIGHT, 7 * thud).spin('B_Head', RIGHT, 14 * thud - 26 * smooth(0.18, 0.42, t))
        a.spin('B_L_UpperArm', FORWARD, 16 * np.exp(-6 * max(t - 0.13, 0)) * np.sin(13 * max(t - 0.13, 0)))
        a.move(y=-0.05 * thud)
        b = at(rise, min(9 + max(i - 11, 0) * 1.12, len(rise) - 1))
        p = blend(a, b, smooth(10, 20, i))
        low = min(v[1] for k, v in p.fk()[1].items() if 'Toe' in k or 'Finger' in k or 'Calf' in k)
        out.append(p.move(y=max(0.0, 0.02 - low)))
    return out


# ---------------------------------------------------------------- corrida na parede e escorregada

def wall_run(run, s):
    """O clipe da biblioteca corre com os braços parados. Aqui o de fora bombeia com a perna oposta, o da parede roça nela
    (alcança à frente, arrasta para trás), o tronco torce contra o quadril e o corpo sobe e cede a cada passada."""
    out, n = [], len(run) - 1
    near, far = ('L', 'R') if s < 0 else ('R', 'L')
    for i, q in enumerate(run):
        p, a = q.copy(), 2 * np.pi * i / n
        x = p.fk()[1]
        # a perna de fora vai mais à frente em que fase? o braço de fora faz o contrário
        p.spin('B_Pelvis', UP, -s * 7 * np.sin(a)).spin('B_Spine1', UP, s * 15 * np.sin(a - 0.3)).spin('B_Spine', RIGHT, 7 + 3 * np.sin(2 * a))
        p.spin('B_Head', UP, -s * 8 * np.sin(a - 0.3)).spin('B_Head', FORWARD, s * 5)
        p.spin(f'B_{far}_UpperArm', RIGHT, 6 - 44 * np.sin(a - 0.35)).spin(f'B_{far}_Forearm', RIGHT, -34 - 22 * np.sin(a - 0.9))
        p.move(y=0.035 * np.cos(2 * a - 0.6))
        reach = np.sin(a + 0.5)                     # 1 = mão à frente
        hand = p.fk()[1][f'B_{near}_UpperArm'] + np.array([0, 0.10 + 0.10 * reach, 0.10 + 0.34 * reach])
        hand[0] = s * (WALL_SIDE - 0.075 - 0.05 * max(np.cos(a + 0.5), 0))
        fingers = np.array([0, 0.75 - 0.2 * reach, 0.45 + 0.3 * reach]); fingers /= np.linalg.norm(fingers)
        palm = np.array([s, 0.0, 0.0])
        flat = basis(fingers, palm) @ basis([s, 0, 0], -UP).T @ p.tgt.world_rot[f'B_{near}_Hand']
        p.hand(near, hand, [0, -0.7, -0.7], flat)
        out.append(p)
    out[-1] = out[0].copy()
    return out


def wall_run_up(fig):
    """Subir correndo: passadas longas na parede, joelho no peito, e a mão oposta bate acima da cabeça e puxa."""
    n, w = 21, WALL
    N = n - 1

    def cycle(start, *keys):
        return sorted([(((t + start * N) % N), v) for t, v in keys], key=lambda k: k[0])
    keys = {}
    for s, k, u in (('R', 1.0, 0.0), ('L', -1.0, 0.5)):
        x = lambda a, *rest: (k * a, *rest)
        keys[f'foot_{s}'] = cycle(u, (0, x(0.17, 1.10, w)), (3.5, x(0.16, 0.72, w)), (7, x(0.14, 0.30, w)), (10, x(0.14, 0.34, w - 0.42)), (15, x(0.17, 0.92, w - 0.34)))
        keys[f'step_{s}'] = 1
        keys[f'sole_{s}'] = cycle(u, (0, x(0.12, 1, 0.12, 0, -0.12, 1)), (5, x(0.1, 1, 0, 0, 0, 1)), (7.5, x(0.1, 0.95, 0.35, 0, -0.35, 0.95)), (11, x(0.05, -0.1, 1, 0, -1, -0.1)), (16, x(0.1, 0.75, 0.65, 0, -0.65, 0.75)))
        keys[f'knee_{s}'] = cycle(u, (0, x(0.35, 0.9, 0.5)), (7, x(0.3, 0.5, 0.6)), (14, x(0.25, 0.9, 0.7)))
        h = (u + 0.5) % 1.0                         # a mão bate junto com o pé do outro lado
        keys[f'hand_{s}'] = cycle(h, (0, x(0.26, 2.40, w)), (3, x(0.27, 2.08, w)), (6, x(0.30, 1.74, w)), (9, x(0.34, 1.56, w - 0.20)), (15, x(0.30, 2.24, w - 0.26)))
        keys[f'grip_{s}'] = cycle(h, (0, x(-0.05, 1, 0, 0, 0, 1)), (6, x(0.15, 1, 0, 0, 0, 1)), (10, x(0.1, 0.6, 0.7, 0, -0.7, 0.6)), (16, x(0, 0.95, 0.3, 0, -0.3, 0.95)))
        keys[f'curl_{s}'] = cycle(h, (0, 0.04), (6, 0.10), (11, 0.5), (17, 0.1))
        keys[f'plant_{s}'], keys[f'elbow_{s}'] = 1, x(0.75, -0.6, -0.55)
    keys.update(hips=[(0, (0.03, 1.15, -0.20)), (3, (0.05, 1.21, -0.16)), (7, (0.02, 1.28, -0.19)), (10, (-0.03, 1.15, -0.20)), (13, (-0.05, 1.21, -0.16)), (17, (-0.02, 1.28, -0.19))],
                pelvis=[(0, (4, -14, -6)), (5, (-2, 0, 0)), (10, (4, 14, 6)), (15, (-2, 0, 0))], chest=[(1, (14, 16, 7)), (6, (8, 0, 0)), (11, (14, -16, -7)), (16, (8, 0, 0))],
                head=[(0, (-34, 4, 0)), (5, (-28, 0, 0)), (10, (-34, -4, 0)), (15, (-28, 0, 0))])
    fig.wall = w
    frames, contact = fig.play(keys, n, True)
    fig.wall = None
    for s in 'LR':
        for part, key in (('Hand', f'hand_{s}'), ('Foot', f'foot_{s}')):
            t = Track(keys[key], N)
            contact[part + s] = near_wall(contact[part + s], np.array([t(i)[2] for i in range(n)]))
    return frames, contact


def slide_life(frames, loop, first=0.0):
    """Tremor da escorregada: o chão chega ao corpo pelo quadril e sobe, cada parte com seu atraso; o braço livre equilibra."""
    out, n = [], len(frames) - 1
    for i, q in enumerate(frames):
        p = q.copy()
        t = i / FPS
        w = 1.0 if loop else float(smooth(first, 1.0, i / n))
        a = 2 * np.pi * (i / n if loop else t / 2.0)
        bump = lambda late: np.sin(5 * a - late) * 0.6 + np.sin(8 * a - 1.7 * late + 1.0) * 0.4
        p.move(y=0.012 * w * max(bump(0), 0), x=0.02 * w * np.sin(2 * a))
        p.spin('B_Pelvis', FORWARD, w * 2.5 * np.sin(2 * a)).spin('B_Spine', RIGHT, w * 4 * bump(0.8)).spin('B_Spine1', UP, w * 6 * np.sin(2 * a - 0.6))
        p.spin('B_Head', RIGHT, w * 5 * bump(1.8))
        p.spin('B_R_UpperArm', FORWARD, w * (14 + 12 * np.sin(2 * a - 1.0))).spin('B_R_UpperArm', RIGHT, w * 9 * bump(1.4)).spin('B_R_Forearm', RIGHT, w * 10 * bump(2.2))
        p.spin('B_R_Thigh', RIGHT, w * 4 * np.sin(3 * a)).spin('B_R_Calf', RIGHT, w * 5 * bump(0.5))
        out.append(p)
    if loop:
        out[-1] = out[0].copy()
    return out


def mirrored(frames):
    """O mesmo movimento do outro lado do corpo."""
    M, out = np.diag([-1.0, 1.0, 1.0]), []
    other = lambda b: b.replace('B_L_', 'B_#_').replace('B_R_', 'B_L_').replace('B_#_', 'B_R_')
    for p in frames:
        tgt, R = p.tgt, p.fk()[0]
        D = {b: M @ (R[other(b)] @ tgt.world_rot[other(b)].T) @ M for b in tgt.order if b != 'Motion'}
        q = p.copy()
        for b in D:
            up = tgt.parent[b]
            above = np.eye(3) if up == 'Motion' else D[up] @ tgt.world_rot[up]
            q.rot[b] = above.T @ (D[b] @ tgt.world_rot[b])
        q.hips = p.hips * [-1, 1, 1]
        out.append(q)
    return out


def build(lib):
    clips = {}                                      # nome -> (quadros, loop)
    fig = Figure(lib.tgt)

    # ---- corrida na parede: movimento da biblioteca, com braços e tronco vivos
    for side, s in (('L', -1.0), ('R', 1.0)):
        run = in_place(lib.clip(UAL2, f'WallRun_{side}_Loop'))
        # a parede do clipe fica a 1,2 m da raiz; aqui, a WALL_SIDE
        clips[f'P-WallRun-{side}'] = (wall_run([p.move(x=-s * (1.2 - WALL_SIDE)) for p in run], s), True)
        jump = lib.clip(UAL2, f'WallRun_Jump_{side}')[2:]
        clips[f'P-WallJump-{side}'] = ([p.move(x=-s * (1.2 - WALL_SIDE) * (1 - smooth(0.1, 0.8, i / (len(jump) - 1))))
                                        for i, p in enumerate(jump)], False)
    clips['P-WallRun-Up'] = (wall_run_up(fig)[0], True)

    # ---- pendurado
    hang = ledge_hang(fig)[0]
    base = hang[0]
    clips['P-LedgeHang'] = (hang, True)
    clips['P-LedgeGrab'] = (ledge_grab(fig)[0], False)
    for name, s in (('Left', -1), ('Right', 1)):
        clips[f'P-Ledge{name}'] = (ledge_shimmy(fig, s)[0], True)
        clips[f'P-LedgeHop{name}'] = (ledge_hop(fig, s)[0], False)
    clips['P-LedgeHopUp'] = (ledge_hop_up(fig)[0], False)
    clips['P-LedgeDrop'] = (ledge_drop(fig)[0], False)

    hands = {s: base.fk()[1][f'B_{s}_Hand'].copy() for s in 'LR'}
    palms = {s: base.fk()[0][f'B_{s}_Hand'].copy() for s in 'LR'}
    elbow = {'L': [-0.8, 0.1, -0.5], 'R': [0.8, 0.1, -0.5]}

    def hold(p):
        for s in 'LR':
            p.hand(s, hands[s], elbow[s], palms[s])
        return p

    # ---- subir na beirada: da posição pendurada até de pé em cima, saindo em corrida
    climb = lib.clip(UAL2, 'ClimbUp_2m')[CLIMB_FRAMES[0]:CLIMB_FRAMES[1] + 1]
    n = len(climb)
    contact = 0.5 * sum(climb[4].fk()[1][f'B_{s}_Hand'][2] for s in 'LR')
    end = climb[-1].hips[2] - contact + WALL - 0.05
    out = []
    for i, p in enumerate(climb):
        t = i / (n - 1)
        q = p.move(y=HANG - 2.93, z=WALL - 0.05 - contact + (CLIMB_FORWARD - end) * smooth(0.5, 1, t))
        q = blend(base, q, smooth(0.0, 0.16, t))
        if t < 0.42:                                # mãos presas à borda enquanto o corpo sobe
            q = blend(q.copy(), hold(q), 1 - smooth(0.22, 0.42, t))
        q.move(y=-HANG * smooth(0.0, 0.74, t), z=-CLIMB_FORWARD * smooth(0.45, 1.0, t))
        out.append(q)
    clips['P-LedgeClimb'] = (out, False)

    # ---- subir num obstáculo baixo e passar por cima dele, sem perder a corrida
    mantle = lib.clip(UAL2, 'ClimbUp_1m')
    n = len(mantle)
    total = mantle[-1].hips[2]
    clips['P-Mantle'] = ([p.move(y=-MANTLE_HEIGHT * smooth(0, 0.55, i / (n - 1)), z=-total * i / (n - 1))
                          for i, p in enumerate(mantle)], False)
    vault = captured_vault(lib.tgt, 'K-Vault', 4, 26)
    clips['P-Vault'] = (vault, False)
    clips['P-VaultMirror'] = (mirrored(vault), False)      # apoia a outra mão: muretas seguidas não repetem o gesto
    clips['P-VaultKong'] = (captured_vault(lib.tgt, 'K-Vault-Kong', 3, 28), False)
    clips['P-VaultSlide'] = (captured_vault(lib.tgt, 'K-Vault-Slide', 7, 30), False)

    # ---- escorregar no chão
    for name, clip, a, b, loop in (('P-SlideStart', 'Slide_Start', 2, 19, False), ('P-SlideLoop', 'Slide_Loop', 0, None, True),
                                   ('P-SlideExit', 'Slide_Exit', 0, None, False)):
        root = lib.clip(UAL2, clip)[a:b]
        src = lib.files[UAL2]
        way = src.world(clip, np.arange(len(root)) / FPS + a / FPS)[1][:, src.index['root']] * 1.4507861
        for i, p in enumerate(root):
            p.hips[2] -= way[i, 2]
            p.move(y=0.05)
        clips[name] = (root if name == 'P-SlideExit' else slide_life(root, loop, 0.5), loop)

    # ---- pulo carregado: junta força, treme no limite, salta, voa e pousa
    leap, land = lib.clip(UAL2, 'NinjaJump_Start'), lib.clip(UAL2, 'NinjaJump_Land')
    load = charge(fig)[0]
    clips['P-Charge'] = (load, False)
    clips['P-ChargeHold'] = (charge_hold(fig)[0], True)
    clips['P-Leap'] = ([blend(load[-1], at(leap, i), smooth(0, 3, i)) for i in range(len(leap))], False)
    clips['P-LeapAir'] = (leap_air(fig)[0], False)
    clips['P-HeroLand'] = (hero_land(lib.clip('land-three-point'), land), False)

    # ---- pousar rolando: absorve a queda e sai correndo
    roll = lib.clip(UAL1, 'Roll')
    low = land[6]
    frames = []
    for i in range(29):                             # mergulha mais devagar que o original e sai no ritmo dele
        p = blend(low, at(roll, min(9.5 + 0.75 * min(i, 9) + 1.15 * max(i - 9, 0), len(roll) - 1)), smooth(-1.0, 6.0, i))
        x = p.fk()[1]
        sink = min(x[b][1] for b in x)
        frames.append(p.move(y=max(0.0, -sink)))    # a mistura das duas poses não pode afundar no chão
    clips['P-LandRoll'] = (frames, False)

    # ---- deslizar na parede: as quatro versões têm o mesmo ritmo, para se misturarem no Animator
    for name, fast, side in (('P-WallSlide', 0, 0), ('P-WallSlide-Fast', 1, 0), ('P-WallSlide-L', 0, -1), ('P-WallSlide-R', 0, 1)):
        clips[name] = (wall_slide(fig, fast, side)[0], True)
    clips['P-WallSlideIn'] = (wall_slide_in(fig)[0], False)
    kick = wall_kick(fig)[0]
    clips['P-WallKick'] = (kick, False)
    clips['P-WallKick-L'] = (mirrored(kick), False)

    # ---- escalar; olhar para fora, com uma mão só, na parede e na beirada
    rest = wall_hold(fig)
    clips['P-WallClimb'] = (wall_climb(fig), True)
    clips['P-WallClimb-L'] = (wall_climb(fig, -1), True)
    clips['P-WallClimb-R'] = (wall_climb(fig, 1), True)
    clips['P-WallHold'] = (rest, True)
    clips['P-WallHold-M'] = (mirrored(rest), True)
    for name, m in (('Up', 0), ('L', -1), ('R', 1)):
        clips[f'P-WallLeap-{name}'] = (wall_leap(fig, m)[0], False)
    for name, ledge in (('P-WallLook', False), ('P-LedgeLook', True)):
        look = wall_look(fig, ledge)[0]
        clips[f'{name}-R'] = (look, True)
        clips[f'{name}-L'] = (mirrored(look), True)
    clips['P-BarSwing'] = (bar_swing(fig)[0], True)
    clips['P-BarSwing-Loose'] = (bar_swing(fig, 'loose')[0], True)
    clips['P-BarHang'] = (bar_swing(fig, 'loose', 0.0)[0], True)
    clips['P-BarLeap'] = (bar_leap(fig)[0], False)

    # ---- cipó: movimentos de corda da biblioteca, com as mãos presas nele
    swing, hang = vine_swing(lib, fig), vine_hang(lib, fig)
    loose = [grasp(grasp(blend(a, b, 0.45), fig, 'R', HANG), fig, 'L', HANG - VINE_STACK) for a, b in zip(hang, swing)]
    clips['P-VineSwing'] = (swing, True)
    clips['P-VineSwing-Loose'] = (loose, True)
    clips['P-VineHang'] = (hang, True)
    clips['P-VineClimb'] = (vine_climb(lib, fig), True)
    clips['P-VineLeap'] = (vine_leap(swing, loose), False)
    return clips


def arrays(tgt, frames):
    rot = {n: np.stack([p.rot[n] for p in frames]) for n in tgt.names}
    pos = {n: np.repeat(tgt.local_pos[n][None], len(frames), 0) for n in tgt.names}
    pos['Motion'] = np.zeros((len(frames), 3))
    pos['B_Pelvis'] = np.stack([p.hips for p in frames])
    return rot, pos


def write(name, tgt, frames, loop):
    os.makedirs(OUT, exist_ok=True)
    path = os.path.join(OUT, name + '.fbx')
    iq.write_fbx(path, np.arange(len(frames)) / FPS, *arrays(tgt, frames))
    iq.write_meta(path + '.meta', name, len(frames), loop)


def main():
    lib = Library()
    clips = build(lib)
    for name, (frames, loop) in clips.items():
        if len(sys.argv) > 1 and name not in sys.argv[1:]:
            continue                                # parkour.py P-Vault P-Leap: só esses
        write(name, lib.tgt, frames, loop)
        print(f'{name:16s} {len(frames):3d} quadros  {(len(frames) - 1) / FPS:.2f} s{"  loop" if loop else ""}')
    iq.folder_meta(OUT, 'parkour-folder')


if __name__ == '__main__':
    main()
