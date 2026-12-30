"""Define os conjuntos de golpes das armas e dos inimigos e grava golpes.json, que o montador da Unity
(menu Tools > RollBack > Montar golpes, Assets/Editor/MontarGolpes.cs) transforma em assets e estados do Animator.

Os números vêm de medidas.json (menu Tools > RollBack > Medir golpes): cada clipe de combate, de qualquer
pacote, tocado no esqueleto do jogo. A partir dali:
  - janelas de acerto: trechos em que a ponta da arma (ou o punho/pé que mais corre) passa de metade da
    velocidade máxima do golpe, com pelo menos MIN_WINDOW segundos de jogo;
  - emenda das sequências: para cada par de golpes seguidos procura o quadro de saída do primeiro
    (comboTime) e o de entrada do segundo (chainStart) em que as poses e a lâmina mais combinam. O quadro
    de entrada pula a volta à guarda que muitos clipes têm no começo;
  - fim, cancelamento e deslocamento da raiz (rootTravel).
O que é escolha de jogo (ordem, dano, velocidade, ritmo) está nas tabelas MOVESETS e ENEMIES. Um valor dado
na tabela ganha do medido.

Uso:  python3 movesets.py        (e depois Montar golpes, na Unity)
"""
import base64
import json
import os
import re
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
MEASURES = os.path.join(HERE, 'medidas.json')
OUT = os.path.join(HERE, 'golpes.json')

MIN_WINDOW = 0.075          # s: menos que isso a janela cai entre dois frames
DELAY_COST = 0.9            # quanto vale, em metros de diferença de pose, um segundo a mais de espera
# corte de verdade nos clipes em que a arma também corre na preparação ou na volta (visto nas folhas de imagem)
MA = 'Assets/Martial Art Animations Sample/Animations/'
CUTS = {'HumanM@Attack1H01_R': [(0.19, 0.33)], 'HumanM@Attack1H01_L': [(0.2, 0.33)], '2H-Attack7': [(0.17, 0.31)],
        'HumanM@AttackShield01': [(0.22, 0.4)], 'Q-Sword-Light-A': [(0.39, 0.83)], 'Q-Sword-Heavy-A': [(0.59, 0.75)],
        # chutes: da perna passando pela frente até começar a baixar
        # Brawler e Martial Art: do membro na metade do caminho até ele começar a voltar
        'BR-Atk_P_1': [(0.24, 0.42)], 'BR-Atk_P_2': [(0.22, 0.37)], 'MA-Atk_P_1': [(0.23, 0.45)], 'MA-Atk_P_2': [(0.21, 0.42)],
        'MA-Atk_P_3': [(0.29, 0.46)], 'BR-Atk_K_1': [(0.22, 0.42)], 'BR-Atk_K_2': [(0.23, 0.5)], 'MA-Atk_K_1': [(0.24, 0.45)],
        'MA-Atk_K_2': [(0.3, 0.58)], 'MA-Atk_K_3': [(0.28, 0.48)],
        'C-Chute-Alto': [(0.16, 0.34)], 'C-Chute-Costas': [(0.5, 0.72)], 'C-Chute-Giratorio': [(0.54, 0.73)],
        # MontarChutes: uma janela por passagem da perna na frente
        'PU-Furacao': [(0.13, 0.24), (0.35, 0.46), (0.58, 0.71)], 'PU-Rasteira': [(0.2, 0.36)], 'PU-Voadora': [(0.15, 0.42)],
        'PU-Parafuso': [(0.21, 0.34), (0.53, 0.66)], 'MA-Dodge_B': [(0.2, 0.37)]}
MAX_SWEEP = 110             # graus que a ponta pode varrer num quadro de 1/60 s: acima disso o corte some da tela
BONES = {'LeftLowerLeg': 3, 'RightLowerLeg': 4, 'LeftFoot': 5, 'RightFoot': 6, 'LeftLowerArm': 15,
         'RightLowerArm': 16, 'LeftHand': 17, 'RightHand': 18}
STRIKE = {None: 0, 'Right': 1, 'Left': 2}
REACTION = {'Normal': 0, 'Heavy': 1, 'Launch': 2, 'Knockback': 3, 'Slam': 4}
WEIGHTS = {'Hips': 1.2, 'Chest': 1.0, 'Head': 0.8, 'LeftHand': 0.8, 'RightHand': 1.3, 'LeftLowerArm': 0.6,
           'RightLowerArm': 0.8, 'LeftLowerLeg': 0.9, 'RightLowerLeg': 0.9, 'LeftFoot': 1.4, 'RightFoot': 1.4}

# preparação, corte e assentamento (AttackRhythm)
RHYTHM = {'light': (0.8, 1.25, 0.8), 'heavy': (0.55, 1.4, 0.6), 'air': (0.85, 1.2, 0.8),
          'launcher': (0.75, 1.25, 0.9), 'dash': (0.9, 1.2, 0.8), 'slam': (1.0, 1.0, 1.0)}

# estados que já existiam no Animator com outro nome
STATE = {f'E-slash{i}': f'Attack{i}' for i in range(1, 10)}
STATE.update({f'Unarmed-Attack-{s}{i}': f'Unarmed{s}{i}' for s in 'LR' for i in (1, 2, 3)})
STATE.update({'HumanM@Attack1H01_R': 'HM_Slash', 'HumanM@Attack1H01_L': 'HM_SlashLeft', 'HumanM@AttackPolearm01': 'HM_Thrust',
              'HumanM@Attack2H01': 'HM_Sweep', 'HumanM@AttackShield01': 'HM_Bash',
              'Unarmed-Run-Forward-Attack1-Right': 'SprintAttackUnarmed',
              'Unarmed-Run-Forward-Attack1-Left': 'SprintAttackUnarmedLeft', '2H-Run-Forward-Attack1': 'SprintAttackArmed',
              'E-slash2-ar': 'Attack2Air'})
# o mesmo clipe com outra versão gravada (ver FLAT)
ALIAS = {'E-slash2-ar': 'E-slash2'}
# slash5 e slash9 (e o slash2, quando sai no ar) sobem metros dentro da própria pose: no jogo quem sobe e cai é o
# personagem, então o montador grava uma cópia deles sem essa subida
FLAT = {'E-slash2-ar': 'Assets/Animations/Golpes/slash2-aereo.anim',
        'E-slash5': 'Assets/Animations/Golpes/slash5-queda.anim', 'E-slash9': 'Assets/Animations/Golpes/slash9-aereo.anim'}
RECOVERY = {f'Q-Sword-{k}' for k in ('Light-A', 'Light-B', 'Light-C', 'Regular-A', 'Regular-B', 'Heavy-A', 'Heavy-B', 'Heavy-C')} | {'Q-Melee-Hook', 'Q-Melee-Knee'}


def matrices(q):
    q = q / np.linalg.norm(q, axis=-1, keepdims=True)
    x, y, z, w = np.moveaxis(q, -1, 0)
    return np.stack([np.stack([1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)], -1),
                     np.stack([2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)], -1),
                     np.stack([2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)], -1)], -2)


class Clip:
    def __init__(self, data, name):
        raw = data['clips'][ALIAS.get(name, name)]
        self.name, self.path, self.length, self.n = name, raw['path'], raw['length'], raw['frames']
        a = np.frombuffer(base64.b64decode(raw['data']), '<f4').reshape(self.n, -1).astype(float)
        self.t = np.linspace(0, self.length, self.n)
        self.root = a[:, :3]
        o, self.pos, self.rot = 7, {}, {}
        for b in data['positions']:
            self.pos[b] = a[:, o:o + 3]
            o += 3
        for b in data['rotations']:
            self.rot[b] = matrices(a[:, o:o + 4])
            o += 4
        if name in FLAT:
            lift = np.maximum(0, self.pos['Hips'][:, 1] - 1.25)
            for b in self.pos:
                self.pos[b] = self.pos[b] - np.stack([0 * lift, lift, 0 * lift], 1)

    def hand_point(self, local, side='Right'):
        return self.pos[side + 'Hand'] + self.rot[side + 'Hand'] @ np.asarray(local, float)

    def speed(self, points):
        return np.linalg.norm(np.gradient(points, self.t, axis=0), axis=1)


class Measures:
    def __init__(self):
        with open(MEASURES, encoding='utf8') as f:
            self.data = json.load(f)
        self.cache = {}

    def __getitem__(self, name):
        if name not in self.cache:
            self.cache[name] = Clip(self.data, name)
        return self.cache[name]

    def effectors(self, clip, weapon, strike=None):
        """Pontos que acertam: a ponta da arma (e a da segunda lâmina) ou punhos, joelhos e pés."""
        if weapon == 'Punhos':
            return {b: clip.pos[b] for b in ('RightHand', 'LeftHand', 'RightFoot', 'LeftFoot', 'RightLowerLeg', 'LeftLowerLeg')}
        tip = self.data['weapons'][weapon]['tip']
        points = {'RightHand': clip.hand_point(tip)}
        left = self.data['weapons'][weapon].get('leftTip')
        if left is not None:
            points['LeftHand'] = clip.hand_point(left, 'Left')
        if strike:
            points = {strike + 'Hand': points[strike + 'Hand']}
        return points

    def windows(self, clip, weapon, speed, strike=None):
        """(janelas normalizadas, osso do golpe mais rápido)"""
        speeds = {b: clip.speed(p) for b, p in self.effectors(clip, weapon, strike).items()}
        best = max(speeds, key=lambda b: speeds[b].max())
        s = speeds[best]
        peak, out, i = s.max(), [], 0
        while i < clip.n:
            if s[i] < 0.5 * peak:
                i += 1
                continue
            j = i
            while j + 1 < clip.n and s[j + 1] >= 0.5 * peak:
                j += 1
            top = s[i:j + 1].max()
            if out and (i - out[-1][1]) / clip.n < 0.05:
                out[-1][1:] = [j, max(out[-1][2], top)]
            else:
                out.append([i, j, top])
            i = j + 1
        least = MIN_WINDOW * speed / clip.length
        result = []
        for a, b, top in out:
            if top < 0.6 * peak:
                continue
            a, b = max(0.0, a / (clip.n - 1) - 0.015), min(1.0, b / (clip.n - 1) + 0.015)
            result.append((a, min(1.0, max(b, a + least))))
        return result, best

    def sweep(self, clip, weapon, windows):
        """Maior giro da ponta em volta do corpo durante o corte, em graus por segundo de clipe"""
        w = self.data['weapons'].get(weapon)
        if w is None:
            return 0.0
        tip = clip.hand_point(w['tip'])
        turn = np.abs(np.gradient(np.unwrap(np.arctan2(tip[:, 0], tip[:, 2])), clip.t)) * (np.hypot(tip[:, 0], tip[:, 2]) > 0.6)
        return float(np.degrees(max(turn[int(a * (clip.n - 1)):int(b * (clip.n - 1)) + 1].max() for a, b in windows)))

    def left_hand_on_grip(self, clip, weapon, windows):
        """A mão esquerda está na linha do cabo durante o corte?"""
        w = self.data['weapons'].get(weapon)
        if w is None or not w['twoHands']:
            return False
        main, off = np.array(w['main']), np.array(w['off'])
        axis = (off - main) / np.linalg.norm(off - main)
        # punho esquerdo em relação ao cabo, no espaço da mão direita
        fist = clip.hand_point([main[0], main[1], -main[2]], 'Left')
        local = np.einsum('nji,nj->ni', clip.rot['RightHand'], fist - clip.pos['RightHand']) - main
        radial = np.linalg.norm(local - (local @ axis)[:, None] * axis, axis=1)
        a, b = int(windows[0][0] * (clip.n - 1)), int(windows[-1][1] * (clip.n - 1)) + 1
        return bool(np.median(radial[a:b]) < 0.16)

    def features(self, clip, weapon):
        p = [clip.pos[b] * np.sqrt(w) for b, w in WEIGHTS.items()]
        if weapon != 'Punhos':
            w = self.data['weapons'][weapon]
            p += [clip.hand_point(w['tip']) * 0.5, clip.hand_point(w['base']) * 0.77]
        p = np.stack(p, 1)
        return p, np.gradient(p, clip.t, axis=0)

    def entry(self, a, b, weapon, out, start):
        """Melhor entrada em b para uma saída já marcada em a: (custo, entrada)"""
        ca, cb = self[a], self[b]
        (pa, va), (pb, vb) = self.features(ca, weapon), self.features(cb, weapon)
        i = int(round(out * (ca.n - 1)))
        costs = [(np.sqrt(((pa[i] - pb[j]) ** 2).sum() / pa.shape[1]) + 0.018 * np.sqrt(((va[i] - vb[j]) ** 2).sum() / pa.shape[1]), j / (cb.n - 1))
                 for j in range(0, max(1, int(start * 0.6 * (cb.n - 1)) + 1))]
        return min(costs)

    def junction(self, a, b, weapon, end, start, speed):
        """Melhor emenda de a (depois do corte, "end") para b (antes do corte, "start"): (custo, saída, entrada)"""
        ca, cb = self[a], self[b]
        (pa, va), (pb, vb) = self.features(ca, weapon), self.features(cb, weapon)
        best, cost_of_best, count = (9.0, end, 0.0), 9.0, pa.shape[1]
        follow = end + 0.05 * speed / ca.length      # o corte sempre acaba o arco antes de virar outro golpe
        for i in range(min(int(np.ceil(follow * (ca.n - 1))), int(0.95 * (ca.n - 1))), min(int(0.95 * (ca.n - 1)) + 1, int((end + 0.24) * (ca.n - 1)) + 2)):
            wait = (i / (ca.n - 1) - end) * ca.length / speed
            for j in range(0, max(1, int(start * 0.6 * (cb.n - 1)) + 1)):
                cost = np.sqrt(((pa[i] - pb[j]) ** 2).sum() / count) + 0.018 * np.sqrt(((va[i] - vb[j]) ** 2).sum() / count)
                total = cost + DELAY_COST * wait - 0.25 * j / (cb.n - 1) * cb.length
                if total < best[0]:
                    best, cost_of_best = (total, i / (ca.n - 1), j / (cb.n - 1)), cost
        return (cost_of_best,) + best[1:]


# ---------------------------------------------------------------- golpes do player

def G(clip, name, damage, kind='light', **more):
    return dict(clip=clip, name=name, damage=damage, kind=kind, **more)


def H(clip, name, damage, **more):
    return G(clip, name, damage, 'heavy', **{'heavy': True, 'reaction': 'Heavy', **more})


def air(*items, speed=1.0):
    return [dict(i, kind='air', speed=i.get('speed', speed)) for i in items]


def launcher(damage):
    return G('Q-Sword-UpperCut', 'Lançador', damage, 'launcher', reaction='Launch', launchHeight=3.4, knockback=0.2)


def ground_pound(damage, radius):
    return G('Q-Sword-GroundPound', 'Golpe de queda', damage, 'slam', reaction='Slam', knockback=1.2, slamRadius=radius,
             slamHoldTime=0.18, slamImpactTime=0.29, windows=[(0.12, 0.32)], comboTime=0.5, recoveryTime=0.55, endTime=0.85)


AIR_A = G('Q-Sword-Aerial-A', 'Corte aéreo', 8, launchHeight=0.55)
AIR_B = G('Q-Sword-Aerial-B', 'Corte aéreo 2', 9, launchHeight=0.6)
AIR_SPIN = G('Q-Sword-Aerial-Spin', 'Redemoinho aéreo', 7, launchHeight=0.7, heavy=True)
SPRINT = G('2H-Run-Forward-Attack1', 'Investida', 16, 'dash', speed=1.15, carrySpeed=10.0, twoHanded=True, knockback=1.0,
           reaction='Heavy', transition=0.12, windows=[(0.24, 0.42)], comboTime=0.5, recoveryTime=0.55, endTime=0.8)


def dash(damage, **more):
    return G('Q-Sword-Dash', 'Investida', damage, 'dash', **more)


def wall(item, **more):
    return {**item, 'kind': 'air', 'carrySpeed': 8.0, 'heavy': True, 'reaction': 'Heavy', 'knockback': 1.0, 'launchHeight': 0.4, **more}


L = 'L-1Hand_Up_Attack_'

MOVESETS = {
    # Espada: a arma do herói, inteira na Free Sword Animations (EEJANAI). A ordem segue a pose em que cada corte para:
    # slash1 > slash4 > slash8 > slash3 emendam quase sem mistura
    'Espada': dict(
        stances=('E-battle stance', 'E-deffensive stance', 'E-damaged (tired) stance'),
        displayName='Espada', stance=1, pose=1.0, attackRange=2.2, idealDistance=1.4, hitArcRange=2.1,
        light=[G('E-slash1', 'Corte alto', 13, speed=1.3, knockback=0.35, transition=0.08, freeStart=0.2),
               G('E-slash4', 'Volta baixa', 14, speed=1.45, knockback=0.4),
               G('E-slash8', 'Corte ascendente', 13, speed=1.0, knockback=0.3),
               H('E-slash3', 'Meia-lua', 22, speed=1.15, reaction='Knockback', knockback=2.0)],
        heavy=[H('E-slash2', 'Giro saltado', 11, speed=1.05, knockback=0.5),
               H('E-slash7', 'Estocada longa', 24, speed=1.2, knockback=1.0),
               H('E-slash6', 'Ciclone', 17, speed=1.05, windows=[(0.2, 0.32), (0.38, 0.5)], reaction='Knockback', knockback=3.0)],
        delayed=[H('E-slash6', 'Ciclone baixo', 13, speed=1.15, windows=[(0.2, 0.32), (0.38, 0.5)], knockback=0.6),
                 H('E-slash4', 'Volta do carrasco', 24, speed=1.3, reaction='Knockback', knockback=3.0)],
        launcher=G('E-slash8', 'Lua crescente', 10, 'launcher', speed=0.7, reaction='Launch', launchHeight=3.4, knockback=0.2,
                   verticalRootMotion=False, comboTime=0.8, recoveryTime=0.88, endTime=0.97),
        air=air(G('E-slash9', 'Roda de lâmina', 9, rootMotionScale=0.4, windows=[(0.1, 0.3)], endTime=0.42, comboTime=0.34, recoveryTime=0.37, launchHeight=0.55),
                G('E-slash2-ar', 'Pião', 6, speed=1.3, rootMotionScale=0.3, launchHeight=0.6),
                G('E-slash9', 'Roda descendente', 16, heavy=True, reaction='Slam', rootMotionScale=0.4, chainStart=0.32,
                  windows=[(0.4, 0.66)], endTime=0.74, comboTime=0.68, recoveryTime=0.7)),
        slam=G('E-slash5', 'Queda da lua', 18, 'slam', reaction='Slam', knockback=1.2, slamRadius=3.2, rootMotionScale=0.0,
               slamHoldTime=0.21, slamImpactTime=0.3, windows=[(0.2, 0.38)], comboTime=0.5, recoveryTime=0.55, endTime=0.85),
        # slash5 inteiro: na origem ele despenca 4 m e avança 9 m com o corte saindo na chegada
        dive=G('E-slash5', 'Mergulho da lua', 22, 'slam', heavy=True, reaction='Slam', knockback=1.6, slamRadius=2.4, rootMotionScale=0.0,
               slamHoldTime=0.21, slamImpactTime=0.3, windows=[(0.2, 0.38)], comboTime=0.5, recoveryTime=0.55, endTime=0.85),
        # trocar de botão segue a pose em que o corte parou
        branches=dict(light={2: 1, 3: 1}, heavy={0: 0, 2: 1}),
        dash=G('E-slash4', 'Investida', 16, 'dash', speed=1.4, freeStart=0.25, carrySpeed=10.0, knockback=1.0, reaction='Heavy', transition=0.12),
        stinger=H('E-slash7', 'Estocada relâmpago', 22, speed=1.6, carrySpeed=13.0, knockback=1.6, transition=0.07),
        charged=H('E-slash3', 'Corte carregado', 38, speed=1.1, reaction='Knockback', knockback=3.5),
        counter=H('E-slash7', 'Resposta', 24, speed=1.75, knockback=1.2),
        finisher=H('E-slash2', 'Três luas', 24, speed=1.0, reaction='Knockback', knockback=3.0),
        slide=G('E-slash8', 'Corte rasante', 16, speed=0.9, reaction='Launch', launchHeight=2.2, knockback=0.3),
        wall=wall(G('E-slash9', 'Salto da parede', 18, rootMotionScale=0.4, windows=[(0.1, 0.3), (0.4, 0.66)],
                    endTime=0.74, comboTime=0.68, recoveryTime=0.7))),
    # Espada longa: alcance e giro do corpo inteiro, sempre com as duas mãos
    'EspadaLonga': dict(
        stances=('HumanM@CombatIdlePolearm01', 'E-deffensive stance', 'E-damaged (tired) stance'),
        displayName='Espada Longa', stance=1, pose=1.0, attackRange=2.6, idealDistance=1.8, hitArcRange=2.6,
        light=[G('2H-Attack7', 'Corte da garça', 14, speed=1.25),
               G('2H-Attack8', 'Passo e giro', 14, speed=1.35),
               G('2H-Attack9', 'Saque baixo', 15, speed=1.3),
               G('2H-Attack4', 'Corte ascendente', 16, speed=1.35, knockback=0.5),
               H('2H-Attack5', 'Corte descendente', 24, speed=1.3, knockback=1.2)],
        heavy=[H('2H-Attack3', 'Varredura baixa', 20, speed=1.2, knockback=0.9),
               H('2H-Attack2', 'Giro do vento', 22, speed=1.2, knockback=0.9),
               H('2H-Attack1', 'Corte do carrasco', 32, speed=1.15, reaction='Knockback', knockback=4.0)],
        delayed=[G('2H-Attack6', 'Arco largo', 18, speed=1.25, knockback=0.7),
                 H('2H-Attack10', 'Ponta ascendente', 28, speed=1.2, knockback=1.6)],
        launcher=launcher(12), air=air(AIR_B, AIR_A, AIR_SPIN, speed=0.95), slam=ground_pound(18, 3.6), dash=SPRINT,
        stinger=H('HumanM@AttackPolearm01', 'Lança', 24, speed=1.45, carrySpeed=11.0, knockback=1.8, transition=0.08),
        charged=H('2H-Attack11', 'Montanha', 44, speed=1.2, reaction='Knockback', knockback=4.0),
        counter=H('2H-Attack8', 'Troca de lado', 26, speed=1.35, knockback=1.2),
        finisher=H('2H-Attack11', 'Sentença', 60, speed=1.0, reaction='Knockback', knockback=3.0),
        slide=G('2H-Attack3', 'Ceifada', 18, speed=1.4, reaction='Launch', launchHeight=2.0, knockback=0.4),
        wall=wall(AIR_SPIN, damage=11)),
    # Espadão: poucos golpes, cada um com o peso da lâmina levando o corpo
    'Espadao': dict(
        stances=('HumanM@CombatIdle2H01', 'HumanM@CombatIdlePolearm01', 'E-damaged (tired) stance'),
        displayName='Espadão', stance=2, pose=0.0, attackRange=2.6, idealDistance=1.9, hitArcRange=2.7,
        light=[H('Q-Sword-Heavy-A', 'Golpe pesado', 20, knockback=0.8),
               H('Q-Sword-Heavy-B', 'Retorno pesado', 20, knockback=0.8),
               H('Q-Sword-Heavy-C', 'Giro pesado', 26, knockback=1.2)],
        heavy=[H('HumanM@Attack2H01', 'Machadada', 28, speed=1.1, knockback=1.2),
               H('Q-Sword-Heavy-D', 'Golpe devastador', 38, reaction='Knockback', knockback=4.5)],
        delayed=[H('Q-Sword-Regular-B', 'Corte rasteiro', 22, speed=1.1, knockback=0.8),
                 H('Q-Sword-Regular-C', 'Volta do carrasco', 36, reaction='Knockback', knockback=4.0)],
        launcher=launcher(14), air=air(AIR_A, AIR_B, AIR_SPIN, speed=0.9), slam=ground_pound(26, 4.5),
        dash=dash(22, heavy=True, knockback=1.5, reaction='Heavy'),
        stinger=H('HumanM@AttackPolearm01', 'Aríete', 30, speed=1.2, carrySpeed=10.0, reaction='Knockback', knockback=3.0),
        charged=H('Q-Sword-Heavy-D', 'Terremoto', 62, speed=0.95, reaction='Knockback', knockback=5.0),
        counter=H('Q-Sword-Heavy-B', 'Contragolpe', 34, speed=1.15, knockback=1.6),
        finisher=H('Q-Sword-Heavy-Combo', 'Demolição', 26, speed=1.4, reaction='Knockback', knockback=4.0),
        slide=H('Q-Sword-Heavy-A', 'Arrasto', 22, speed=1.1, reaction='Launch', launchHeight=1.8, knockback=0.5),
        wall=wall(AIR_SPIN, damage=14, speed=0.9)),
    # Adagas: muitas entradas curtas, sempre dentro da guarda do outro
    'Adagas': dict(
        stances=('HumanM@CombatIdle1H01', 'Q-Sword-Idle', 'E-damaged (tired) stance'),
        displayName='Adagas', stance=2, pose=0.0, attackRange=1.6, idealDistance=1.15, hitArcRange=1.8,
        light=[G('Q-Sword-Light-A', 'Talho', 6, speed=1.15, knockback=0.15),
               G('Q-Sword-Light-B', 'Talho de volta', 6, speed=1.15, knockback=0.15),
               G('Q-Sword-Light-C', 'Avanço cruzado', 8, speed=1.2, knockback=0.25),
               H('Q-Sword-Light-D', 'Lâminas cruzadas', 12, speed=1.15, knockback=1.2)],
        heavy=[H('Q-Melee-Hook', 'Gancho com adaga', 11, reaction='Normal', knockback=0.7),
               H('Q-Melee-Knee', 'Joelhada voadora', 15, reaction='Knockback', knockback=3.0)],
        delayed=[G('HumanM@Attack1H01_R', 'Garra direita', 9, speed=1.5, knockback=0.2),
                 G('HumanM@Attack1H01_L', 'Garra esquerda', 9, speed=1.5, knockback=0.2),
                 H('Q-Sword-Dash', 'Rasgo', 16, speed=1.2, knockback=1.5)],
        launcher=launcher(8), air=air(AIR_A, AIR_B, AIR_SPIN, speed=1.2), slam=ground_pound(12, 2.8),
        dash=dash(12, speed=1.15, knockback=0.8),
        stinger=H('Q-Sword-Light-D', 'Bote', 16, speed=1.35, carrySpeed=14.0, knockback=1.2, transition=0.07),
        charged=H('E-slash2', 'Dança das lâminas', 13, speed=1.15, knockback=0.8),
        counter=H('Q-Sword-Light-C', 'Pelas costas', 20, speed=1.4, knockback=0.8),
        finisher=H('Q-Sword-Light-Combo', 'Mil cortes', 18, speed=1.25, reaction='Knockback', knockback=2.5),
        slide=G('Q-Sword-Regular-A', 'Rasteira cortante', 12, speed=1.2, reaction='Launch', launchHeight=2.0, knockback=0.2),
        wall=wall(AIR_SPIN, damage=8, speed=1.2)),
    # Espada e escudo: o escudo abre a guarda do outro e a espada entra. A pancada é só do escudo (strike Left)
    'EspadaEscudo': dict(
        stances=('HumanM@CombatIdle1H01', 'Q-Shield-Idle', 'E-damaged (tired) stance'), strike='Right',
        guardState='D-Guard-Shield', blockState='D-Block-Shield', parryState='D-Parry-Shield', guardDamage=0.0, guardEnergy=0.55, guardExtraAngle=30.0,
        displayName='Espada e Escudo', stance=2, pose=0.0, attackRange=2.1, idealDistance=1.4, hitArcRange=2.1,
        light=[G(L + 'A_1', 'Corte de entrada', 12, speed=1.65, knockback=0.35, transition=0.08),
               G(L + 'A_2', 'Corte de volta', 13, speed=1.55, knockback=0.4),
               G('HumanM@AttackShield01', 'Pancada de escudo', 10, speed=1.4, strike='Left', heavy=True, knockback=0.6),
               G('HumanM@Attack1H01_R', 'Corte de guarda', 13, speed=1.35, knockback=0.35),
               H(L + 'A_3', 'Giro baixo', 22, speed=1.35, reaction='Knockback', knockback=2.0)],
        heavy=[H(L + 'B_1', 'Passo cruzado', 18, speed=1.4, knockback=0.7),
               H(L + 'B_2', 'Corte de revés', 20, speed=1.3, knockback=0.8),
               H(L + 'B_3', 'Volta inteira', 30, speed=1.3, reaction='Knockback', knockback=3.5)],
        delayed=[H('Q-Shield-Bash', 'Quebra-guarda', 16, speed=1.3, strike='Left', windows=[(0.07, 0.2)], knockback=0.8),
                 H('Q-Sword-Regular-C', 'Corte aberto', 26, speed=1.1, reaction='Knockback', knockback=3.0)],
        launcher=launcher(10), air=air(AIR_A, AIR_B, AIR_SPIN), slam=ground_pound(16, 3.2),
        dash=G('Q-Shield-Dash', 'Carga de escudo', 16, 'dash', strike='Left', speed=1.15, carrySpeed=10.0, rootMotionScale=0.0, heavy=True, windows=[(0.1, 0.3)],
               knockback=1.8, reaction='Knockback', transition=0.12),
        stinger=H('Q-Shield-Dash', 'Aríete', 22, strike='Left', speed=1.3, carrySpeed=13.0, rootMotionScale=0.0, windows=[(0.12, 0.32)], reaction='Knockback', knockback=2.6, transition=0.08),
        charged=H(L + 'B_3', 'Sentinela', 38, speed=1.1, reaction='Knockback', knockback=4.0),
        counter=H('HumanM@AttackShield01', 'Escudo na cara', 24, strike='Left', speed=1.6, knockback=1.4),
        finisher=H('Q-Sword-Regular-Combo', 'Execução', 24, speed=1.15, rootMotionScale=0.5, reaction='Knockback', knockback=3.0),
        slide=G('Q-Sword-Regular-A', 'Corte rasante', 15, speed=1.2, reaction='Launch', launchHeight=2.0, knockback=0.3),
        wall=wall(AIR_SPIN, damage=10)),
    # Espadas duplas: direita, esquerda e o corpo girando com as duas
    'EspadasDuplas': dict(
        stances=('HumanM@CombatIdle1H01', 'Q-Sword-Idle', 'E-damaged (tired) stance'),
        guardState='D-Guard-Dual', blockState='D-Block-Dual', parryState='D-Parry-Dual', guardDamage=1.1, guardEnergy=0.9,
        displayName='Espadas Duplas', stance=2, pose=0.0, attackRange=2.1, idealDistance=1.4, hitArcRange=2.1,
        light=[G('HumanM@Attack1H01_R', 'Direita', 9, strike='Right', speed=1.55, knockback=0.2, transition=0.08),
               G('HumanM@Attack1H01_L', 'Esquerda', 9, strike='Left', speed=1.55, knockback=0.2, transition=0.08),
               G(L + 'A_2', 'Tesoura', 11, speed=1.6, knockback=0.3),
               H(L + 'A_3', 'Giro das duas', 18, speed=1.45, reaction='Knockback', knockback=1.8)],
        heavy=[H(L + 'B_1', 'Passo cruzado', 15, speed=1.6, knockback=0.6),
               H('E-slash2', 'Moinho', 9, speed=1.15, knockback=0.5),
               H(L + 'B_3', 'Tempestade', 26, speed=1.45, reaction='Knockback', knockback=3.0)],
        delayed=[G('Q-Sword-Light-C', 'Avanço duplo', 12, speed=1.15, knockback=0.3),
                 H('Q-Sword-Light-D', 'Cruz', 24, speed=1.1, reaction='Knockback', knockback=2.0)],
        launcher=launcher(9), air=air(AIR_A, AIR_B, AIR_SPIN, speed=1.1), slam=ground_pound(15, 3.0),
        dash=dash(14, speed=1.1, knockback=0.9),
        stinger=H('Q-Sword-Light-D', 'Investida cruzada', 20, speed=1.3, carrySpeed=13.0, knockback=1.4, transition=0.07),
        charged=H('E-slash6', 'Redemoinho de aço', 21, speed=1.05, windows=[(0.2, 0.32), (0.38, 0.5)], reaction='Knockback', knockback=3.0),
        counter=H('HumanM@Attack1H01_L', 'Troca de lâmina', 22, strike='Left', speed=1.8, knockback=0.9),
        finisher=H('Q-Sword-Light-Combo', 'Mil luas', 20, speed=1.15, rootMotionScale=0.4, reaction='Knockback', knockback=2.5),
        slide=G('Q-Sword-Regular-A', 'Rasteira dupla', 13, speed=1.2, reaction='Launch', launchHeight=2.0, knockback=0.2),
        wall=wall(AIR_SPIN, damage=10, speed=1.1)),
    # Alabarda: a mão esquerda corre na haste. Estoca de longe e varre quem chega perto
    'Alabarda': dict(
        stances=('HumanM@CombatIdlePolearm01', 'E-deffensive stance', 'E-damaged (tired) stance'),
        guardState='D-Guard-Pole', blockState='D-Block-Pole', parryState='D-Parry-Pole', guardDamage=1.0, guardEnergy=0.9,
        displayName='Alabarda', stance=1, pose=1.0, attackRange=3.0, idealDistance=2.3, hitArcRange=3.0,
        light=[G('HumanM@AttackPolearm01', 'Estocada', 13, speed=1.5, knockback=0.4, transition=0.08),
               G('LN-Varredura', 'Varredura', 14, speed=1.3, knockback=0.4),
               G('LN-Reves', 'Volta da haste', 15, speed=1.3, knockback=0.4),
               H('LN-Alta', 'Estocada alta', 24, windows=[(0.25, 0.35)], speed=1.15, reaction='Knockback', knockback=2.4)],
        heavy=[H('LN-Ceifa', 'Ceifa', 20, windows=[(0.28, 0.44)], speed=1.2, knockback=0.9),
               H('LN-Giro', 'Giro da haste', 22, windows=[(0.19, 0.49)], speed=1.2, knockback=0.9),
               H('LN-Queda', 'Queda da haste', 30, speed=1.15, reaction='Knockback', knockback=3.5)],
        delayed=[G('LN-Rajada', 'Rajada de estocadas', 9, speed=1.2, windows=[(0.145, 0.225), (0.31, 0.375), (0.475, 0.56)], knockback=0.25),
                 H('LN-Gancho', 'Ponta ascendente', 28, windows=[(0.27, 0.44)], speed=1.2, knockback=1.6)],
        launcher=G('LN-Gancho', 'Gancho da haste', 11, 'launcher', windows=[(0.27, 0.44)], speed=1.35, reaction='Launch', launchHeight=3.2, verticalRootMotion=False,
                   knockback=0.2, comboTime=0.62, recoveryTime=0.7, endTime=0.8),
        air=air(G('LN-Ar-Estocada', 'Estocada aérea', 8, windows=[(0.23, 0.38)], launchHeight=0.55), G('LN-Ar-Volta', 'Volta aérea', 9, windows=[(0.23, 0.57)], launchHeight=0.6),
                G('LN-Ar-Giro', 'Giro aéreo', 7, windows=[(0.21, 0.66)], launchHeight=0.7, heavy=True), speed=1.0),
        slam=G('LN-Ar-Queda', 'Golpe de queda', 18, 'slam', reaction='Slam', knockback=1.2, slamRadius=3.4,
               slamHoldTime=0.15, slamImpactTime=0.25, windows=[(0.12, 0.3)], comboTime=0.55, recoveryTime=0.6, endTime=0.88),
        dash=G('LN-Investida', 'Investida de lança', 16, 'dash', speed=1.1, carrySpeed=10.0, twoHanded=True, knockback=1.0,
               reaction='Heavy', transition=0.12, windows=[(0.24, 0.42)], comboTime=0.55, recoveryTime=0.6, endTime=0.85),
        stinger=H('HumanM@AttackPolearm01', 'Carga de lança', 26, speed=1.45, carrySpeed=14.0, knockback=2.0, transition=0.08),
        charged=H('HumanM@AttackPolearm01', 'Trespassar', 42, speed=1.1, carrySpeed=6.0, reaction='Knockback', knockback=4.5),
        counter=H('LN-Alta', 'Ponta certeira', 26, windows=[(0.25, 0.35)], speed=1.6, knockback=1.2),
        finisher=H('LN-Empalar', 'Empalar', 60, speed=1.0, reaction='Knockback', knockback=3.0),
        slide=G('LN-Ceifa', 'Rasteira de haste', 16, windows=[(0.28, 0.44)], speed=1.5, reaction='Launch', launchHeight=2.0, knockback=0.4),
        wall=wall(G('LN-Ar-Giro', 'Giro aéreo', 7, windows=[(0.21, 0.66)], launchHeight=0.7, heavy=True), damage=12)),
    # Machados: curtos e pesados, cada golpe desequilibra
    'Machados': dict(
        stances=('HumanM@CombatIdle1H01', 'Q-Sword-Idle', 'E-damaged (tired) stance'),
        guardState='D-Guard-Dual', blockState='D-Block-Dual', parryState='D-Parry-Dual', guardDamage=0.9, guardEnergy=0.9,
        displayName='Machados', stance=2, pose=0.0, attackRange=1.9, idealDistance=1.3, hitArcRange=2.0,
        light=[H('HumanM@Attack1H01_R', 'Machado direito', 14, strike='Right', speed=1.2, knockback=0.6),
               H('HumanM@Attack1H01_L', 'Machado esquerdo', 14, strike='Left', speed=1.2, knockback=0.6),
               H('Q-Sword-Heavy-C', 'Giro dos dois', 24, speed=1.05, reaction='Knockback', knockback=2.5)],
        heavy=[H('Q-Sword-Heavy-A', 'Machadada', 22, speed=1.05, knockback=0.9),
               H('Q-Sword-Heavy-B', 'Contragolpe', 22, speed=1.05, knockback=0.9),
               H('Q-Sword-Heavy-D', 'Quebra-chão', 38, reaction='Knockback', knockback=4.5)],
        delayed=[H('Q-Melee-Hook', 'Gancho de ferro', 20, knockback=1.0),
                 H('Q-Sword-Regular-C', 'Volta do lenhador', 30, reaction='Knockback', knockback=3.5)],
        launcher=launcher(13), air=air(AIR_A, AIR_B, AIR_SPIN, speed=0.95), slam=ground_pound(24, 4.2),
        dash=dash(20, heavy=True, knockback=1.5, reaction='Heavy'),
        stinger=H('Q-Sword-Light-D', 'Cravada', 24, speed=1.15, carrySpeed=11.0, reaction='Knockback', knockback=2.5, transition=0.08),
        charged=H('Q-Sword-Heavy-D', 'Rachador', 50, speed=0.95, reaction='Knockback', knockback=5.0),
        counter=H('HumanM@Attack1H01_R', 'Troco', 28, strike='Right', speed=1.6, knockback=1.4),
        finisher=H('Q-Sword-Heavy-Combo', 'Derrubada', 26, speed=1.4, rootMotionScale=0.35, freeStart=0.2, reaction='Knockback', knockback=4.0,
                   windows=[(0.247, 0.292), (0.393, 0.45), (0.573, 0.619)]),
        slide=H('Q-Sword-Heavy-A', 'Arrasto', 20, speed=1.15, reaction='Launch', launchHeight=1.8, knockback=0.5),
        wall=wall(AIR_SPIN, damage=12, speed=0.95)),
    # Machado de guerra: os golpes de duas mãos do pacote Human Melee, largos e pesados
    'MachadoGuerra': dict(
        stances=('HumanM@CombatIdle2H01', 'E-deffensive stance', 'E-damaged (tired) stance'),
        displayName='Machado de Guerra', stance=1, pose=1.0, attackRange=2.6, idealDistance=1.9, hitArcRange=2.7,
        light=[H('2H-Attack7', 'Meia-volta', 18, speed=1.15, knockback=0.7),
               H('2H-Attack9', 'Corte baixo', 20, speed=1.15, knockback=0.8),
               H('HumanM@Attack2H01', 'Machadada', 28, speed=1.2, reaction='Knockback', knockback=2.5)],
        heavy=[H('2H-Attack1', 'Corte do carrasco', 28, speed=1.1, knockback=1.2),
               H('2H-Attack2', 'Giro do vento', 26, speed=1.1, knockback=1.0),
               H('HumanM@Attack2H01', 'Decepar', 40, speed=1.05, reaction='Knockback', knockback=4.5)],
        delayed=[H('2H-Attack6', 'Arco largo', 24, speed=1.1, knockback=0.9),
                 H('2H-Attack10', 'Ponta ascendente', 34, speed=1.1, reaction='Knockback', knockback=3.0)],
        launcher=G('2H-Attack4', 'Corte ascendente', 14, 'launcher', speed=1.2, reaction='Launch', launchHeight=3.0, knockback=0.2, verticalRootMotion=False,
                   comboTime=0.6, recoveryTime=0.66, endTime=0.74),
        air=air(AIR_A, AIR_B, AIR_SPIN, speed=0.92), slam=ground_pound(24, 4.2), dash=SPRINT,
        stinger=H('HumanM@Attack2H01', 'Machadada longa', 30, speed=1.35, carrySpeed=10.0, reaction='Knockback', knockback=3.0),
        charged=H('2H-Attack11', 'Montanha', 58, speed=1.1, reaction='Knockback', knockback=5.0),
        counter=H('2H-Attack8', 'Troca de lado', 32, speed=1.25, knockback=1.6),
        finisher=H('2H-Attack5', 'Sentença', 60, speed=0.9, reaction='Knockback', knockback=3.5),
        slide=G('2H-Attack3', 'Ceifada', 20, speed=1.25, reaction='Launch', launchHeight=1.9, knockback=0.4),
        wall=wall(AIR_SPIN, damage=13, speed=0.92)),
    # Punhos: mãos rápidas entrando em chutes que giram. Chutes do Martial Art, do acervo ACCAD (C-*) e os de MontarChutes (PU-*)
    'Punhos': dict(
        stances=('BR-Fight_Idle', 'MA-Fight_Idle', 'E-damaged (tired) stance'),
        guardState='D-Guard-Boxe', blockState='D-Block-Boxe', parryState='D-Parry-Boxe',
        dodge=dict(state='MA-Quickstep', clip=MA + 'Quickstep_F.fbx', speed=0.9, rootMotionScale=2.0, invulnerability=dict(x=0.0, y=0.85)),
        dodgeBack=dict(state='MA-Backflip', clip=MA + 'Dodge_B.fbx', speed=2.0, rootMotionScale=1.0, invulnerability=dict(x=0.03, y=0.6)),
        knockdown=dict(state='MA-Knock', clip=MA + 'Knock_A.fbx', speed=1.25, rootMotionScale=0.35, invulnerability=dict(x=0.0, y=0.0)),
        getUp=dict(state='MA-GetUp', clip=MA + 'GetUp_A.fbx', speed=1.5, rootMotionScale=0.0, invulnerability=dict(x=0.0, y=0.0)),
        displayName='Punhos', stance=0, pose=0.0, attackRange=1.35, idealDistance=1.1, hitArcRange=1.6,
        light=[G('BR-Atk_P_1', 'Jab', 6, speed=1.45, knockback=0.15, transition=0.07),
               G('BR-Atk_P_2', 'Direto', 7, speed=1.75, knockback=0.2),
               G('C-Chute-Alto', 'Chute alto', 9, speed=1.7, knockback=0.25),
               G('MA-Atk_P_3', 'Punho girado', 8, speed=1.65, knockback=0.2),
               G('PU-Rasteira', 'Rasteira', 9, speed=1.5, knockback=0.2, bone='RightFoot'),
               G('MA-Atk_K_1', 'Chute lateral', 10, speed=1.6, knockback=0.25),
               H('PU-Furacao', 'Furacão', 8, speed=1.45, reaction='Knockback', knockback=2.5, bone='LeftFoot')],
        # Os giros se emendam: cada chute sai com a perna descendo e o seguinte já entra de costas
        heavy=[H('C-Chute-Giratorio', 'Chute giratório', 15, speed=1.6, knockback=0.6, freeStart=0.2, chainOut=0.77),
               H('C-Chute-Costas', 'Chute de costas', 16, speed=1.6, knockback=0.6, chainStart=0.27, chainOut=0.79),
               H('PU-Parafuso', 'Parafuso', 10, speed=1.25, knockback=0.6, bone='LeftFoot'),
               H('PU-Voadora', 'Voadora', 24, speed=1.2, reaction='Knockback', knockback=3.5, bone='RightFoot')],
        delayed=[G('MA-Atk_P_2', 'Golpe de base', 9, speed=1.5, knockback=0.3),
                 H('MA-Atk_K_3', 'Coice', 14, speed=1.45, knockback=0.5),
                 H('PU-Furacao', 'Furacão', 9, speed=1.4, reaction='Knockback', knockback=3.0, bone='LeftFoot')],
        # Mortal para trás com os dois pés subindo no queixo do alvo
        launcher=G('MA-Dodge_B', 'Mortal', 10, speed=1.8, reaction='Launch', launchHeight=2.6, knockback=0.2, rootMotionScale=0.2,
                   verticalRootMotion=False, comboTime=0.52, recoveryTime=0.6, endTime=0.8, bone='RightFoot'),
        air=air(G('MA-Atk_K_1', 'Chute voador', 8, speed=1.7, launchHeight=0.55, rootMotionScale=0.15),
                G('C-Chute-Costas', 'Chute de costas aéreo', 9, speed=1.8, launchHeight=0.6, rootMotionScale=0.15, freeStart=0.2, chainStart=0.25, chainOut=0.78),
                G('C-Chute-Giratorio', 'Tornado', 13, speed=1.7, launchHeight=0.7, heavy=True, rootMotionScale=0.15, freeStart=0.2, chainStart=0.25)),
        slam=ground_pound(12, 2.8),
        dash=G('Unarmed-Run-Forward-Attack1-Right', 'Investida', 9, 'dash', speed=1.15, carrySpeed=10.0, rootMotionScale=0.0,
               knockback=1.0, reaction='Heavy', transition=0.12, comboTime=0.5, recoveryTime=0.55, endTime=0.8),
        dashAlternate=G('Unarmed-Run-Forward-Attack1-Left', 'Investida de esquerda', 9, 'dash', speed=1.15, carrySpeed=10.0,
                        rootMotionScale=0.0, knockback=1.0, reaction='Heavy', transition=0.12, comboTime=0.5, recoveryTime=0.55, endTime=0.8),
        stinger=H('PU-Voadora', 'Voadora', 16, speed=1.2, carrySpeed=8.0, reaction='Knockback', knockback=2.5, transition=0.08, bone='RightFoot'),
        charged=H('PU-Furacao', 'Furacão carregado', 14, speed=1.3, reaction='Knockback', knockback=4.0, bone='LeftFoot'),
        counter=H('PU-Parafuso', 'Contrachute', 12, speed=1.45, knockback=1.2, bone='LeftFoot'),
        finisher=H('Q-Melee-Combo', 'Surra', 18, speed=1.25, reaction='Knockback', knockback=2.5, allLimbs=True),
        slide=G('PU-Rasteira', 'Rasteira baixa', 10, speed=1.6, reaction='Launch', launchHeight=1.8, knockback=0.2, freeStart=0.1, bone='RightFoot'),
        wall=wall(G('PU-Parafuso', 'Parafuso da parede', 9, speed=1.3, rootMotionScale=0.0, bone='LeftFoot'))),
}


def every_limb(m, clip, weapon):
    """Sequência corporal: cada pancada é de um membro; junta as janelas de todos os que correm de verdade."""
    speeds = [clip.speed(p) for b, p in m.effectors(clip, weapon).items() if 'Foot' not in b]
    on, windows, i = np.max([v / v.max() for v in speeds], axis=0) > 0.75, [], 0
    while i < clip.n:
        j = i
        while j < clip.n and on[j]:
            j += 1
        if j > i:
            a, b = i / (clip.n - 1) - 0.01, j / (clip.n - 1) + 0.01
            if windows and a - windows[-1][1] < 0.1:
                windows[-1] = (windows[-1][0], b)
            else:
                windows.append((max(0, a), b))
        i = j + 1
    return windows


def finish_attack(m, spec, weapon):
    clip, kind = m[spec['clip']], spec['kind']
    speed = spec.get('speed', 1.0)
    strike = spec.get('strike', MOVESETS[weapon].get('strike'))      # qual das duas mãos corta (None = as duas)
    windows, bone = m.windows(clip, weapon, speed, strike)
    if spec.get('allLimbs'):
        windows = every_limb(m, clip, weapon)
    windows = spec.get('windows', CUTS.get(clip.name, windows))
    first, last = windows[0][0], windows[-1][1]
    recovery = clip.name in RECOVERY and kind in ('light', 'heavy')
    combo = float(np.clip(last + 0.12 * speed / clip.length, 0.3, 0.92))      # 0,12 s depois do corte já dá para seguir
    travel = clip.root[-1] - clip.root[0]
    rhythm = list(spec.get('rhythm', RHYTHM[kind]))
    sweep = m.sweep(clip, weapon, windows) * speed / 60
    if sweep * rhythm[1] > MAX_SWEEP:
        rhythm[1] = max(0.65, MAX_SWEEP / sweep)
    a = dict(name=spec['name'], state=STATE.get(clip.name, clip.name), clip=FLAT.get(clip.name, clip.path), length=clip.length,
             speed=speed, damage=spec['damage'], windows=[dict(x=x, y=y) for x, y in windows], hitBone=BONES[spec.get('bone', bone)],
             comboTime=combo, chainStart=0.0, freeStart=spec.get('freeStart', 0.0), branchTo=0, branchStart=0.0, recoveryState='', recoveryClip='',
             rootMotionScale=spec.get('rootMotionScale', 1.0),
             rootTravel=float(np.hypot(travel[0], travel[2])) / m.data['humanScale'],
             carrySpeed=spec.get('carrySpeed', 0.0),
             twoHanded=spec.get('twoHanded', m.left_hand_on_grip(clip, weapon, windows)), knockback=spec.get('knockback', 0.4),
             heavy=spec.get('heavy', False), reaction=REACTION[spec.get('reaction', 'Normal')],
             launchHeight=spec.get('launchHeight', 0.0), transition=spec.get('transition', 0.1),
             rhythm=dict(zip('xyz', rhythm)), verticalRootMotion=False, airGravityScale=1.0, strikeHand=STRIKE[strike],
             slamHoldTime=spec.get('slamHoldTime', 0.0), slamImpactTime=spec.get('slamImpactTime', 0.0),
             slamRadius=spec.get('slamRadius', 0.0), _clip=clip.name, _last=last, _first=first, _entry=spec.get('chainStart'), _out=spec.get('chainOut'))
    a['recoveryTime'] = min(max(combo, last + 0.18 * speed / clip.length), 0.92)
    a['endTime'] = min(a['recoveryTime'] + 0.28 * speed / clip.length + 0.05, 0.95)
    if recovery:
        a.update(recoveryState=clip.name + '-Rec', recoveryClip=m[clip.name + '-Rec'].path, recoveryTime=max(combo, 0.85), endTime=0.98)
    elif kind == 'air':
        a.update(airGravityScale=0.12, transition=0.08, recoveryTime=min(combo + 0.05, 0.92), endTime=0.95)
    elif kind == 'launcher':
        a.update(comboTime=0.72, recoveryTime=0.9, endTime=0.98, verticalRootMotion=True)
    elif kind == 'slam':
        a.update(airGravityScale=0.5)
    a.update({k: spec[k] for k in ('comboTime', 'recoveryTime', 'endTime', 'verticalRootMotion') if k in spec})
    a['recoveryTime'] = min(a['recoveryTime'], a['endTime'] - 0.02)
    a['comboTime'] = min(a['comboTime'], a['recoveryTime'])
    return a


def link(m, chain, weapon, report, previous=None):
    """Escolhe saída e entrada de cada par de golpes seguidos (previous: golpe que vem antes do primeiro)."""
    pairs = list(zip(chain, chain[1:]))
    if previous is not None:
        pairs.insert(0, (previous, chain[0]))
    for a, b in pairs:
        cost, out, entry = m.junction(a['_clip'], b['_clip'], weapon, a['_last'], b['_first'], a['speed'])
        if b['_entry'] is not None:
            entry = b['_entry']
        if a['_out'] is not None:
            out = a['_out']
        if a is not previous:
            a['comboTime'] = out
            a['recoveryTime'] = max(a['recoveryTime'], out)
            a['endTime'] = max(a['endTime'], min(0.98, out + 0.05))
        b['chainStart'] = entry
        # poses distantes pedem uma mistura mais longa; vizinhas, quase nenhuma. Acaba sempre antes do corte
        room = 0.8 * (b['_first'] - entry) * b['length'] / b['speed']
        b['transition'] = min(max(b['transition'], float(np.clip(0.06 + 0.14 * cost, 0.07, 0.2))), max(0.07, room))
        report.append(f"      {a['name']} > {b['name']}: custo {cost:.2f}, sai {out:.2f}, entra {entry:.2f}")


def branch(m, out, spec, weapon, report):
    """Troca de botão no meio da sequência: qual golpe da outra segue a pose deste, e por onde entra."""
    for here, there in (('light', 'heavy'), ('heavy', 'light')):
        for i, k in spec.get('branches', {}).get(here, {}).items():
            a, b = out[here][i], out[there][k]
            cost, entry = m.entry(a['_clip'], b['_clip'], weapon, a['comboTime'], b['_first'])
            a.update(branchTo=k + 1, branchStart=entry)
            report.append(f"      {a['name']} > troca > {b['name']}: custo {cost:.2f}, entra {entry:.2f}")


# ---------------------------------------------------------------- inimigos

COMMON, BLUE, RED = 0, 1, 2        # comum; azul: bloqueável, caro, melhor aparar; vermelho: só a esquiva


# weight: chance relativa de escolha; chained: só sai emendado em outro golpe; glint: osso que brilha no aviso (vazio = a arma)
def E(state, clip, kind, name, speed=1.0, damage=1.0, limb=None, weight=1, chained=False, glint=None, approach=0.0):
    return dict(state=state, clip=clip, kind=kind, speed=speed, damage=damage, limb=limb, name=name, weight=weight, chained=chained, approach=approach,
                glint=glint if glint is not None else 'LeftHand' if limb == 'Body' else limb or '')


U = 'Unarmed-GetHit-'
T = '2H-GetHit-'
ENEMIES = {
    'Comum': dict(
        guards=[('GuardShield', 'Q-Shield-Idle'), ('Idle', 'HumanM@CombatIdle1H01'), ('F-GuardOpen', 'HumanF@CombatIdle01')],
        attacks=[E('Attack', L + 'A_1', COMMON, 'Corte', 1.1, weight=3),
                 E('Q-Chop', 'Q-Sword-Attack', COMMON, 'Corte de cima', 0.95, 1.1),
                 E('M-ShieldPush', 'HumanM@AttackShield01', COMMON, 'Pancada de escudo', 1.0, 0.8, 'LeftHand'),
                 E('ShieldBash', 'Q-Shield-Bash', COMMON, 'Empurrão de escudo', 0.8, 0.7, 'LeftHand'),
                 E('AttackLeft', 'HumanM@Attack1H01_L', COMMON, 'Soco de escudo', limb='LeftHand', weight=2),
                 E('F-Thrust', 'HumanF@AttackPolearm01', COMMON, 'Estocada', 1.1, chained=True),
                 E('ShieldDash', 'Q-Shield-Dash', BLUE, 'Investida com escudo', 0.9, 1.1, 'Body'),
                 E('L-RunChop', 'L-Enemy_Attack_1_Run', BLUE, 'Corrida e corte', 1.0, 1.2, weight=1.2, approach=3.2),
                 E('Overhead', 'L-Enemy_Attack_1', RED, 'Machadada', 0.9, 1.6)],
        front=[('HitFront', U + 'F1'), ('L-Flinch', 'L-Hit_B_5'), ('HitFront2', U + 'F2'), ('HitDamage', 'HumanM@CombatDamage01')],
        back=('HitBack', U + 'B1'), left=('HitLeft', U + 'L1'), right=('HitRight', U + 'R1'),
        heavy=[('ShieldBreak', 'Q-Shield-Break'), ('L-Stagger', 'L-Hit_B_4'), ('HitHeavy', 'Unarmed-Knockback-Back2')],
        deaths=[('M-Death', 'HumanM@Death01'), ('Knockdown', 'Unarmed-Knockdown1')], move='MoveShield'),
    'Ágil': dict(
        guards=[('F-Guard', 'HumanF@CombatIdle1H01'), ('M-GuardOpen', 'HumanM@CombatIdle01')],
        attacks=[E('F-SlashR', 'HumanF@Attack1H01_R', COMMON, 'Talho', 1.1, weight=2.2),
                 E('F-SlashL', 'HumanF@Attack1H01_L', COMMON, 'Talho de esquerda', 1.1, limb='LeftHand', chained=True, glint=''),
                 E('Leap', 'E-slash2', BLUE, 'Giro saltado', 0.85, 1.3, chained=True),
                 E('L-Slash1', L + 'B_2', COMMON, 'Retalho', 1.15, weight=1.6),
                 E('L-Slash2', L + 'B_3', COMMON, 'Volta', 1.15, 1.1, chained=True),
                 E('AttackHook', 'Q-Melee-Hook', COMMON, 'Gancho', 0.75, 0.9, 'RightHand', weight=1.3),
                 E('Rush', 'Q-Sword-Dash', RED, 'Rasgo', 0.8, 1.5)],
        front=[('HitChest', 'Q-Hit-Chest'), ('F-Damage', 'HumanF@CombatDamage01'), ('HitHead', 'Q-Hit-Head')],
        back=('HitBack', U + 'B1'), left=('HitLeft', U + 'L1'), right=('HitRight', U + 'R1'), heavy=[('HitHeavy2', 'Unarmed-Knockback-Back1'), ('L-Stagger', 'L-Hit_B_4')],
        deaths=[('F-Death', 'HumanF@Death01')], retreat=('L-HopBack', 'L-1Hand_Up_Jump_B'), shield=False),
    'Bruto': dict(
        guards=[('F-Guard2H', 'HumanF@CombatIdle2H01'), ('F-GuardPole', 'HumanF@CombatIdlePolearm01')],
        attacks=[E('F-Shield', 'HumanF@AttackShield01', COMMON, 'Empurrão', 0.95, 0.8, 'LeftHand', weight=1.4),
                 E('Sweep', '2H-Attack3', COMMON, 'Varredura', 0.85, chained=True),
                 E('F-Chop', 'HumanF@Attack2H01', BLUE, 'Machadada', 1.15, 1.1),
                 E('Smash', 'Q-Sword-Heavy-D', RED, 'Esmagar', 1.2, 1.5)],
        front=[('2H-HitF1', T + 'F1'), ('2H-HitF2', T + 'F2')], back=('2H-HitB', T + 'B1'), left=('2H-HitL', T + 'L1'), right=('2H-HitR', T + 'R1'),
        heavy=[('2H-Knock1', '2H-Knockback-Back1'), ('2H-Knock2', '2H-Knockback-Back2')], shrug=('ArmorBlock', 'Q-Sword-Block'),
        deaths=[('Q-Death', 'Q-Death'), ('2H-Knockdown', '2H-Knockdown1')], getUp=('2H-GetUp', '2H-Getup1'), shield=False, weapon=1.45),
}


def enemy_attack(m, spec):
    clip, limb = m[spec['clip']], spec['limb']
    if limb == 'Body':
        points = clip.root + clip.pos['Chest']       # investida: acerta com o corpo atrás do escudo
    elif limb:
        points = clip.pos[limb]
    else:
        points = clip.hand_point([-0.17, -0.06, 1.0])
    s = clip.speed(points)
    front = points[:, 2] - (clip.root[:, 2] if limb == 'Body' else 0)
    s = np.where(front > 0.25, s, 0)                  # só vale o trecho em que passa pela frente
    a = b = k = int(np.argmax(s))
    while a > 0 and s[a - 1] >= 0.45 * s[k]:
        a -= 1
    while b < clip.n - 1 and s[b + 1] >= 0.45 * s[k]:
        b += 1
    a, b = a / (clip.n - 1), b / (clip.n - 1)
    b = min(1.0, max(b, a + 0.1 * spec['speed'] / clip.length))
    return dict(name=spec['name'], state=spec['state'], clip=clip.path, window=dict(x=a, y=b), speed=spec['speed'],
                damage=spec['damage'], kind=spec['kind'], rhythm=dict(x=0.7 if spec['kind'] else 0.85, y=1.25, z=0.8),
                chained=spec['chained'], approach=spec['approach'], weight=spec['weight'], glint=spec['glint'])


# ----------------------------------------------------------------

def move(state='', clip='', speed=1.0, step=1.0, safe=(0.0, 0.0)):
    """Movimento sem golpe: esquiva, queda, levantada"""
    return dict(state=state, clip=clip, speed=speed, rootMotionScale=step, invulnerability=dict(x=safe[0], y=safe[1]))


GUARD = dict(guardState='', blockState='', parryState='', guardDamage=1.0, guardEnergy=1.0, guardExtraAngle=0.0,
             dodge=move(), dodgeBack=move(), knockdown=move(), getUp=move())


def clean(value):
    if isinstance(value, dict):
        return {k: clean(v) for k, v in value.items() if not k.startswith('_')}
    if isinstance(value, list):
        return [clean(v) for v in value]
    return round(float(value), 3) if isinstance(value, (float, np.floating)) else value


def main():
    m, report, movesets, enemies = Measures(), [], [], []
    for key, spec in MOVESETS.items():
        report.append(f"== {spec['displayName']}")
        out = dict(asset=key, **{k: spec[k] for k in ('displayName', 'stance', 'pose', 'attackRange', 'idealDistance', 'hitArcRange')},
                   **{k: spec.get(k, d) for k, d in GUARD.items()},
                   stances=[dict(state='Stance-' + ''.join(p.capitalize() for p in re.findall(r'[A-Za-z0-9]+', c.split('@')[-1] if c[:3] in ('BR-', 'MA-') else c.split('@')[-1].split('-', 1)[-1])), clip=m[c].path) for c in spec['stances']])
        for field in ('light', 'heavy', 'delayed', 'air'):
            out[field] = [finish_attack(m, s, key) for s in spec[field]]
        for field in ('launcher', 'slam', 'dive', 'dash', 'dashAlternate', 'stinger', 'charged', 'counter', 'finisher', 'slide', 'wall'):
            if field in spec:
                out[field] = finish_attack(m, spec[field], key)
        for field in ('light', 'heavy', 'air'):
            link(m, out[field], key, report)
        link(m, out['delayed'], key, report, previous=out['light'][1])      # entra depois do segundo leve
        branch(m, out, spec, key, report)
        for field, value in out.items():
            for a in value if isinstance(value, list) else [value]:
                if isinstance(a, dict) and 'windows' in a:
                    hits = ' '.join(f"{w['x']:.2f}-{w['y']:.2f}" for w in a['windows'])
                    sec = a['length'] / a['speed']
                    report.append(f"   {field:9s} {a['name'][:18]:18s} {a['state'][:23]:23s} {hits:24s} acerta {a['windows'][0]['x'] * sec:.2f}s "
                                  f"emenda {a['comboTime']:.2f} ({a['comboTime'] * sec:.2f}s) entra {a['chainStart']:.2f} solta {a['recoveryTime']:.2f} "
                                  f"fim {a['endTime']:.2f} osso {a['hitBone']}{' 2 mãos' if a['twoHanded'] else ''}")
        movesets.append(out)
    for key, spec in ENEMIES.items():
        def states(items):
            return [dict(state=s, clip=m[c].path) for s, c in items]
        one = lambda k: states([spec[k]])[0] if k in spec else dict(state='', clip='')
        e = dict(asset=key, guards=states(spec['guards']), attacks=[enemy_attack(m, a) for a in spec['attacks']], deaths=states(spec['deaths']),
                 hitFront=states(spec['front']), hitHeavy=states(spec['heavy']), hitBack=one('back'), hitLeft=one('left'), hitRight=one('right'),
                 shrug=one('shrug'), getUp=one('getUp'), retreat=one('retreat'), stunned=dict(state='Stunned', clip=m['Unarmed-Stunned'].path),
                 moveState=spec.get('move', 'Move'), showShield=spec.get('shield', True), weaponScale=spec.get('weapon', 1.0))
        report.append(f"== inimigo {key}")
        report += [f"   {a['name']:22s} {a['state']:12s} {a['window']['x']:.2f}-{a['window']['y']:.2f} {('comum', 'azul', 'vermelho')[a['kind']]}"
                   for a in e['attacks']]
        enemies.append(e)
    with open(OUT, 'w', encoding='utf8', newline='\n') as f:
        json.dump(clean(dict(movesets=movesets, enemies=enemies)), f, ensure_ascii=False, indent=1)
    print('\n'.join(report))


if __name__ == '__main__':
    main()
