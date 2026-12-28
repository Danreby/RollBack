"""Andar, correr e disparar em qualquer velocidade, com ritmo de passo humano.

Acelerar um único clipe até a velocidade do jogo é o que dá cara de boneco: as pernas giram rápido
demais ou a corrida flutua em câmera lenta. Aqui cada velocidade tem a sua passada:

  * dois clipes são misturados com a fase alinhada (pé esquerdo com pé esquerdo). Um tem passada longa
    e o outro curta; o peso da mistura escolhe o comprimento da passada e, com ele, o ritmo;
  * o quadril sobe e desce menos, balança para o lado do pé de apoio e gira contra os ombros;
  * os pés são refeitos por IK, então nada disso os tira do lugar;
  * a velocidade do ciclo sai do pé apoiado, e por isso ele não desliza.
"""
import json
import numpy as np
import quat

SAMPLES = 64                                       # poses por ciclo, com a fase normalizada
LEGS = (('B_L_Thigh', 'B_L_Calf', 'B_L_Foot', 'B_L_Toe0'), ('B_R_Thigh', 'B_R_Calf', 'B_R_Foot', 'B_R_Toe0'))
# Braços da disparada (lado direito; x espelha no esquerdo): direção do braço e do antebraço
SWEPT_UPPER, SWEPT_FORE = (0.42, -0.42, -0.80), (0.24, -0.20, -0.95)
ARMED_UPPER, ARMED_FORE = (0.36, -0.72, -0.60), (0.30, -0.66, -0.69)
BLADE_AIM = (0.22, 0.10, -0.97)                    # a lâmina corre atrás do corpo, sem encostar no chão
BLADE_IN_HAND = (-0.0039, -0.0803, 0.9968)         # lâmina no osso da mão direita (encaixe do WeaponPickup)
UP, RIGHT, FORWARD = np.eye(3)[1], np.eye(3)[0], np.eye(3)[2]


class Cycle:
    """Ciclo fechado e no lugar: rot [P, ossos, 4] locais (a do quadril é global) e hips [P, 3]."""

    def __init__(self, rot, hips):
        self.rot, self.hips = rot, hips

    def copy(self):
        return Cycle(self.rot.copy(), self.hips.copy())


def load_json_keys(path, names, parents, bind):
    """Clipe exportado pela Unity (HumanoidClipExporter) no formato de build_database.sample_keys."""
    with open(path, encoding='utf-8') as f:
        data = json.load(f)
    rows = np.array(data['frames'], dtype=np.float64)
    n = len(rows)
    lrot = np.tile(np.array([0.0, 0, 0, 1]), (n, len(names), 1))
    lpos = np.repeat(bind[None], n, axis=0)
    for b, bone in enumerate(data['bones']):
        if bone in names:
            lrot[:, names.index(bone)] = rows[:, 3 + 4 * b:7 + 4 * b]
    lrot = quat.normalize(lrot)
    lpos[:, 0] = 0
    lpos[:, 1] = rows[:, :3]
    return lrot, lpos, quat.fk(lrot, lpos, parents)[1]


class GaitBuilder:
    def __init__(self, names, parents, bind):
        self.names, self.parents, self.bind = names, parents, bind
        self.hips = names.index('B_Pelvis')
        self.legs = [[names.index(b) for b in leg] for leg in LEGS]

    # ---------------------------------------------------------------- leitura

    def cycle(self, lrot, hips):
        """Ciclo de P+1 keys (a última repete a primeira) -> SAMPLES poses, começando na mesma fase."""
        P = len(lrot) - 1
        c = Cycle(*self._at(lrot, hips, np.arange(SAMPLES) * P / SAMPLES))
        g = self.fk(c)[1]
        # fase: primeiro harmônico da distância entre os pés; o pé esquerdo mais à frente fica em 0
        gap = g[:, self.legs[0][2], 2] - g[:, self.legs[1][2], 2]
        phase = -np.angle(np.fft.fft(gap)[1]) / (2 * np.pi)
        return Cycle(*self._at(lrot, hips, ((np.arange(SAMPLES) / SAMPLES + phase) % 1.0) * P))

    @staticmethod
    def _at(lrot, hips, u):
        P = len(lrot) - 1
        k = np.floor(u).astype(int) % P
        a = (u - np.floor(u))[:, None, None]
        return quat.slerp(lrot[k], lrot[k + 1], a), hips[k] * (1 - a[:, 0]) + hips[k + 1] * a[:, 0]

    def fk(self, c):
        pos = np.repeat(self.bind[None], len(c.rot), axis=0)
        pos[:, 0] = 0
        pos[:, self.hips] = c.hips
        return quat.fk(c.rot, pos, self.parents)

    # ---------------------------------------------------------------- operações

    def blend(self, a, b, w):
        return Cycle(quat.slerp(a.rot, b.rot, np.full((1, 1, 1), w)), a.hips * (1 - w) + b.hips * w)

    def set_global(self, c, grot, bone, rotation):
        """Troca a rotação global de um osso; os filhos vão junto."""
        c.rot[:, bone] = quat.normalize(quat.inv_mul(grot[:, self.parents[bone]], rotation))

    def rotate_global(self, c, bone, axis, degrees):
        """Gira um osso (e os filhos) em torno de um eixo do personagem."""
        grot = self.fk(c)[0]
        turn = quat.from_scaled_angle_axis(axis[None] * np.radians(degrees)[:, None])
        self.set_global(c, grot, bone, quat.mul(turn, grot[:, bone]))

    def solve_legs(self, c, ankles, foot_rotations):
        """Leva cada tornozelo ao alvo dobrando o joelho no plano em que ele já dobra."""
        for (thigh, calf, foot, _), target, foot_rotation in zip(self.legs, ankles, foot_rotations):
            grot, g = self.fk(c)
            hip, knee, ankle = g[:, thigh], g[:, calf], g[:, foot]
            l1 = np.linalg.norm(knee - hip, axis=1)
            l2 = np.linalg.norm(ankle - knee, axis=1)
            to = target - hip
            d = np.clip(np.linalg.norm(to, axis=1), 0.2, (l1 + l2) * 0.998)
            to /= np.linalg.norm(to, axis=1, keepdims=True)
            line = ankle - hip
            line /= np.linalg.norm(line, axis=1, keepdims=True)
            pole = (knee - hip) - np.sum((knee - hip) * line, axis=1, keepdims=True) * line
            pole += 0.02 * FORWARD                                    # perna quase reta: joelho para a frente
            pole -= np.sum(pole * to, axis=1, keepdims=True) * to
            pole /= np.linalg.norm(pole, axis=1, keepdims=True)
            along = (l1 ** 2 + d ** 2 - l2 ** 2) / (2 * d)
            new_knee = hip + to * along[:, None] + pole * np.sqrt(np.maximum(0, l1 ** 2 - along ** 2))[:, None]
            self.set_global(c, grot, thigh, quat.mul(between(knee - hip, new_knee - hip), grot[:, thigh]))
            grot, g = self.fk(c)
            self.set_global(c, grot, calf, quat.mul(between(g[:, foot] - g[:, calf], hip + to * d[:, None] - g[:, calf]), grot[:, calf]))
            grot, _ = self.fk(c)
            self.set_global(c, grot, foot, foot_rotation)

    def stylize(self, c, bob=1.0, stride=1.0, sway=0.0, roll=0.0, yaw=0.0, lean=0.0, raise_hips=0.0, tilt=0.0, lift=1.0):
        """bob: escala do sobe e desce do quadril; stride: escala da passada; sway (m), roll e yaw (graus):
        balanço do quadril para o pé de apoio; lean: graus somados à inclinação do tronco; tilt: graus que o
        quadril tomba para a frente; lift: escala da altura do pé que está no ar."""
        out = c.copy()
        grot, g = self.fk(c)
        ankles = [g[:, leg[2]].copy() for leg in self.legs]
        feet = [grot[:, leg[2]].copy() for leg in self.legs]
        height = c.hips[:, 1]
        out.hips[:, 1] = height.mean() + (height - height.mean()) * bob + raise_hips
        for a in ankles:
            a[:, 2] = c.hips[:, 2].mean() + (a[:, 2] - c.hips[:, 2].mean()) * stride
            a[:, 1] = a[:, 1].min() + (a[:, 1] - a[:, 1].min()) * lift
        # fase 0 = pé esquerdo à frente (tocando o chão); o apoio nele vai até perto de 0,5
        n = len(c.rot)
        t = np.arange(n) / n * 2 * np.pi
        support = np.sin(t)                                          # +1 no meio do apoio esquerdo
        out.hips[:, 0] -= sway * support
        spine = [i for i, p in enumerate(self.parents) if p == self.hips and self.names[i].startswith('B_Spine')][0]
        chest_rot = grot[:, spine].copy()
        # o lado do pé que está no ar cai; o quadril gira levando à frente a perna da frente
        self.rotate_global(out, self.hips, FORWARD, -roll * support)
        self.rotate_global(out, self.hips, UP, yaw * np.cos(t))
        self.rotate_global(out, self.hips, RIGHT, np.full(n, tilt))
        grot_out = self.fk(out)[0]
        turn = quat.from_scaled_angle_axis(np.repeat((RIGHT * np.radians(lean))[None], n, axis=0))
        self.set_global(out, grot_out, spine, quat.mul(turn, chest_rot))   # o tronco não herda o giro do quadril
        self.solve_legs(out, ankles, feet)
        return out

    def calm_torso(self, c, amount):
        """Reduz o vaivém dos ombros (para segurar uma arma com as duas mãos)."""
        spine = [i for i, p in enumerate(self.parents) if p == self.hips and self.names[i].startswith('B_Spine')][0]
        chain = [spine]
        while True:
            kids = [i for i, p in enumerate(self.parents) if p == chain[-1] and self.names[i].startswith('B_Spine')]
            if not kids:
                break
            chain.append(kids[0])
        out = c.copy()
        for b in chain:
            q = c.rot[:, b]
            q = np.where(np.sum(q * q[:1], axis=1, keepdims=True) < 0, -q, q)
            mean = quat.normalize(q.mean(axis=0, keepdims=True))
            out.rot[:, b] = quat.slerp(q, np.repeat(mean, len(q), axis=0), np.full((len(q), 1), amount))
        return out

    def drive_arms(self, c, gain):
        """Aumenta o vaivém dos braços e o giro dos ombros em torno da média do ciclo (gain 1 = igual)."""
        out = c.copy()
        for name, g in [(n, gain) for n in self.names if n.endswith(('_Clavicle', '_UpperArm'))] + \
                       [(n, 1 + (gain - 1) * 0.6) for n in self.names if n.startswith('B_Spine')]:
            b = self.names.index(name)
            q = c.rot[:, b]
            q = np.where(np.sum(q * q[:1], axis=1, keepdims=True) < 0, -q, q)
            mean = np.repeat(quat.normalize(q.mean(axis=0, keepdims=True)), len(q), axis=0)
            out.rot[:, b] = quat.mul(mean, quat.from_scaled_angle_axis(g * quat.to_scaled_angle_axis(quat.inv_mul(mean, q))))
        return out

    def with_arms(self, c, arms):
        """Braços (das clavículas para baixo) de outro ciclo, na mesma fase."""
        out = c.copy()
        for i in range(len(self.names)):
            p = i
            while p >= 0 and self.names[p] not in ('B_L_Clavicle', 'B_R_Clavicle'):
                p = self.parents[p]
            if p >= 0:
                out.rot[:, i] = arms.rot[:, i]
        return out

    def swept_arms(self, c, rest, weight, blades=(), sides='LR', swing_degrees=None):
        """Braços jogados para trás, cortando o vento, com um balanço curto contra as pernas.

        rest: pose [ossos, 4] com os braços soltos ao lado do corpo; weight: 0 mantém os braços de c.
        blades: lados ('L', 'R') com lâmina na mão. Nesses o braço desce mais e a lâmina aponta para trás.
        sides: braços alterados (o outro continua com o balanço de c); swing_degrees: balanço, em graus."""
        out = c.copy()
        n = len(c.rot)
        t = np.arange(n) / n * 2 * np.pi
        swept = c.copy()
        for side, s in (('L', -1.0), ('R', 1.0)):
            clavicle, upper, fore, hand = (self.names.index(f'B_{side}_{b}') for b in ('Clavicle', 'UpperArm', 'Forearm', 'Hand'))
            if side not in sides:
                continue
            armed = side in blades
            for i in range(len(self.names)):
                p = i
                while p >= 0 and p != clavicle:
                    p = self.parents[p]
                if p >= 0 and not (armed and i > hand):          # os dedos da mão armada ficam no cabo
                    swept.rot[:, i] = rest[i]
            swing = -s * np.cos(t) * (swing_degrees or (5.0 if armed else 8.0))     # braço direito à frente com o pé esquerdo
            for bone, child, aim in ((upper, fore, ARMED_UPPER if armed else SWEPT_UPPER),
                                     (fore, hand, ARMED_FORE if armed else SWEPT_FORE)):
                grot, g = self.fk(swept)
                a = np.repeat((np.array(aim) * [s, 1, 1])[None], n, axis=0)
                a = quat.mul_vec(quat.from_scaled_angle_axis(RIGHT[None] * np.radians(swing)[:, None]), a)
                self.set_global(swept, grot, bone, quat.mul(between(g[:, child] - g[:, bone], a), grot[:, bone]))
            if armed:
                self._trail_blade(swept, s, fore, hand, rest[hand])
        w = np.full((1, 1, 1), weight)
        for i in range(len(self.names)):
            p = i
            while p >= 0 and self.names[p] not in ('B_L_Clavicle', 'B_R_Clavicle'):
                p = self.parents[p]
            if p >= 0:
                out.rot[:, i] = quat.slerp(c.rot[:, i:i + 1], swept.rot[:, i:i + 1], w)[:, 0]
        return out

    def _trail_blade(self, c, side, fore, hand, rest_hand):
        """Gira punho e antebraço para a lâmina apontar para trás, com o punho o mais reto possível."""
        n = len(c.rot)
        grot, g = self.fk(c)
        arm = g[:, hand] - g[:, fore]
        arm /= np.linalg.norm(arm, axis=1, keepdims=True)
        blade = np.repeat((np.array(BLADE_AIM) * [side, 1, 1])[None], n, axis=0)
        blade /= np.linalg.norm(blade, axis=1, keepdims=True)
        local_blade = np.array([BLADE_IN_HAND[0], BLADE_IN_HAND[1], BLADE_IN_HAND[2] * side])
        local_arm = quat.inv_mul_vec(rest_hand[None], quat.inv_mul_vec(grot[:1, fore], arm[:1]))[0]
        rotation = matrices_to_quat(frame(blade, arm) @ np.transpose(frame(local_blade[None], local_arm[None]), (0, 2, 1)))
        forearm = quat.mul_inv(rotation, np.repeat(rest_hand[None], n, axis=0))
        axis_now = quat.mul_vec(forearm, np.repeat(self.bind[hand][None], n, axis=0))
        self.set_global(c, grot, fore, quat.mul(between(axis_now, arm), forearm))
        self.set_global(c, self.fk(c)[0], hand, rotation)

    def quicken(self, c, length):
        """Alonga (ou encurta) a passada até 'length' mudando o tempo de apoio, como faz quem corre: o pé
        fica menos tempo no chão e o corpo mais tempo no ar, sem abrir mais as pernas. O tempo anda em
        ritmo constante durante o apoio, então o pé continua parado no chão."""
        base = self.stride_length(c)
        n = len(c.rot)
        fine = np.arange(n * 16) / (n * 16)
        g = self.fk(c)[1]
        low = np.zeros(n)
        for leg in self.legs:
            toe = g[:, leg[3], 1]
            low = np.maximum(low, np.clip(1 - (toe - toe.min() - 0.03) / 0.05, 0, 1))
        low = (low + np.roll(low, n // 2)) / 2                          # igual para os dois pés
        kernel = np.hanning(9)
        low = np.real(np.fft.ifft(np.fft.fft(low) * np.fft.fft(np.roll(np.pad(kernel / kernel.sum(), (0, n - 9)), -4))))
        support = np.interp(fine, np.arange(n + 1) / n, np.append(low, low[0]))

        def warped(rate):
            # tempo gasto em cada trecho da animação: 1 no ar, 1/rate no apoio
            spent = 1 + (1 / rate - 1) * support
            clock = np.concatenate([[0], np.cumsum(spent)])
            u = np.interp(np.arange(n) / n, clock / clock[-1], np.arange(len(clock)) / len(fine))
            keys = np.concatenate([c.rot, c.rot[:1]])
            for k in range(1, len(keys)):
                keys[k][np.sum(keys[k] * keys[k - 1], axis=-1) < 0] *= -1
            return Cycle(*self._at(keys, np.concatenate([c.hips, c.hips[:1]]), u * n))
        lo, hi = 0.4, 4.0
        for _ in range(18):
            mid = np.sqrt(lo * hi)
            lo, hi = (mid, hi) if self.stride_length(warped(mid)) < length else (lo, mid)
        return warped(np.sqrt(lo * hi)) if abs(base - length) > 1e-3 else c.copy()

    def ground(self, c, height):
        """Assenta o ciclo: o ponto mais baixo dos dedos fica na altura pedida."""
        g = self.fk(c)[1]
        c.hips[:, 1] += height - min(g[:, leg[3], 1].min() for leg in self.legs)
        return c

    def stride_length(self, c):
        """Metros por ciclo para o pé apoiado ficar parado no chão."""
        g = self.fk(c)[1]
        speeds = []
        for leg in self.legs:
            toe = g[:, leg[3]]
            back = -(np.roll(toe[:, 2], -1) - np.roll(toe[:, 2], 1)) / 2 * SAMPLES
            speeds.append(back[(toe[:, 1] < toe[:, 1].min() + 0.025) & (back > 0)])
        return float(np.median(np.concatenate(speeds)))

    def keys(self, c, length):
        """Formato que build_database.resample espera: P+1 keys com a raiz andando 'length' metros."""
        rot = np.concatenate([c.rot, c.rot[:1]])
        for k in range(1, len(rot)):
            flip = np.sum(rot[k] * rot[k - 1], axis=-1) < 0
            rot[k][flip] *= -1
        pos = np.repeat(self.bind[None], len(rot), axis=0)
        pos[:, 0] = 0
        pos[:, self.hips] = np.concatenate([c.hips, c.hips[:1]])
        return rot, pos, np.array([0.0, 0.0, length])


def frame(first, second):
    """Base ortonormal [N, 3, 3] em colunas: 'first' exato e 'second' o mais perto possível."""
    x = first / np.linalg.norm(first, axis=1, keepdims=True)
    z = np.cross(x, second)
    z /= np.linalg.norm(z, axis=1, keepdims=True)
    return np.stack([x, np.cross(z, x), z], axis=-1)


def matrices_to_quat(m):
    q = np.array([quat.from_matrix(x) for x in m])
    for k in range(1, len(q)):
        if np.dot(q[k], q[k - 1]) < 0:
            q[k] *= -1
    return q


def between(a, b):
    """Menor rotação que leva a direção a até b."""
    a = a / np.linalg.norm(a, axis=1, keepdims=True)
    b = b / np.linalg.norm(b, axis=1, keepdims=True)
    return quat.normalize(np.concatenate([np.cross(a, b), 1 + np.sum(a * b, axis=1, keepdims=True)], axis=1))
