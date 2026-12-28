"""Boneco de testes: o manequim da Universal Animation Library (Quaternius, CC0) ajustado ao
esqueleto do RPG-Character, que é o esqueleto para o qual todas as animações do jogo são convertidas.

Os dois esqueletos têm quase as mesmas proporções. Cada vértice é levado da T-pose da Quaternius para
a T-pose do RPG-Character pelos ossos que o movem (posição da junta, direção e comprimento do osso) e
fica preso aos ossos do RPG-Character com os mesmos pesos. Assim o boneco usa direto o esqueleto
animado: não há cópia de pose em jogo, e mãos, pés e armas ficam exatamente onde a animação os põe.

Uso:  python3 mannequin.py      -> Assets/Characters/Manequim/Manequim.bytes
Depois, na Unity: menu RollBack > Montar manequim (cria a malha .asset; ver Editor/MannequinBuilder.cs).
"""
import os
import struct
import numpy as np
import import_quaternius as iq
import gltf

OUT = os.path.join(iq.PROJECT, 'Assets', 'Characters', 'Manequim', 'Manequim.bytes')

# osso -> filho que define a direção e o comprimento dele
AIM = {}
for _s in 'lr':
    AIM.update({f'upperarm_{_s}': f'lowerarm_{_s}', f'lowerarm_{_s}': f'hand_{_s}',
                f'thigh_{_s}': f'calf_{_s}', f'calf_{_s}': f'foot_{_s}'})
# Tronco: em vez de encaixar cada vértebra (o RPG-Character tem as juntas em outras alturas), a malha é
# esticada em altura entre estes pontos (osso da Quaternius, altura de destino)
CHEST_DROP = 0.05          # os ombros do RPG-Character são mais baixos que os do manequim


def fit():
    """(vértices, normais, ossos[n,4], pesos[n,4], triângulos por material, nomes dos ossos, alvo)"""
    src = iq.Source(os.path.join(iq.SOURCE, 'UAL2_Source_RM.glb'))
    tgt = iq.Target()
    g = src.g
    rot, pos = src.world('A_TPose', np.array([0.0]))
    pos = pos[0]
    k = tgt.world_pos['B_Pelvis'][1] / pos[src.index['pelvis']][1]
    pos = pos * k

    # malha na T-pose, em espaço Unity
    skin = g.json['skins'][0]
    T, R, Sc = g.sample('A_TPose', np.array([0.0]))
    import quat
    W = np.zeros((len(g.nodes), 4, 4))
    for i in src.order:
        m = np.eye(4)
        m[:3, :3] = quat.to_matrix(quat.normalize(R[0, i])) * Sc[0, i]
        m[:3, 3] = T[0, i]
        W[i] = m if g.parent[i] < 0 else W[g.parent[i]] @ m
    ibm = g.accessor(skin['inverseBindMatrices']).reshape(-1, 4, 4).transpose(0, 2, 1)
    A = W[skin['joints']] @ ibm
    V, N, J, P, tris, off = [], [], [], [], {}, 0
    for p in g.json['meshes'][0]['primitives']:
        a = p['attributes']
        v = g.accessor(a['POSITION']); n = g.accessor(a['NORMAL'])
        j = g.accessor(a['JOINTS_0']).astype(int); w = g.accessor(a['WEIGHTS_0'])
        w = w / np.maximum(w.sum(1, keepdims=True), 1e-9)
        B = np.einsum('nk,nkij->nij', w, A[j])
        V.append((np.einsum('nij,nj->ni', B[:, :3, :3], v) + B[:, :3, 3]) @ iq.F.T * k)
        N.append(np.einsum('nij,nj->ni', B[:, :3, :3], n) @ iq.F.T)
        J.append(j); P.append(w)
        t = g.accessor(p['indices']).astype(int).reshape(-1, 3)[:, ::-1] + off      # espelhar inverte as faces
        tris.setdefault(p.get('material', 0), []).append(t)
        off += len(v)
    V, N, J, P = map(np.concatenate, (V, N, J, P))

    # nome do osso do RPG-Character de cada junta (folhas dos dedos vão para o pai)
    def bone_of(i):
        while g.names[i] not in iq.BONE_MAP:
            i = g.parent[i]
            if i < 0:
                return 'pelvis'
        return g.names[i]
    owner = [bone_of(i) for i in skin['joints']]
    bones = sorted(set(owner))

    # transformação de cada osso: junta -> junta, girando e esticando ao longo do osso
    def place(b):
        s, t = pos[src.index[b]], tgt.world_pos[iq.BONE_MAP[b]].copy()
        M = np.eye(4)
        if b in AIM:
            ds = pos[src.index[AIM[b]]] - s
            dt = tgt.world_pos[iq.BONE_MAP[AIM[b]]] - t
            ls, lt = np.linalg.norm(ds), np.linalg.norm(dt)
            us, ut = ds / ls, dt / lt
            v, c = np.cross(us, ut), us @ ut
            K = np.array([[0, -v[2], v[1]], [v[2], 0, -v[0]], [-v[1], v[0], 0]])
            M[:3, :3] = (np.eye(3) + K + K @ K / (1 + c)) @ (np.eye(3) + (lt / ls - 1) * np.outer(us, us))
        elif b == 'pelvis':
            t = s + [0, 0, t[2] - s[2] - 0.02]
        elif b in ('spine_01', 'spine_02', 'spine_03') or b.startswith('clavicle'):
            low, high = pos[src.index['pelvis']][1], pos[src.index['clavicle_l']][1]
            M[1, 1] = (high - CHEST_DROP - low) / (high - low)
            t = np.array([s[0], low + (s[1] - low) * M[1, 1], s[2] + 0.02])
            if b.startswith('clavicle'):
                t[0] = s[0] * 1.1
        elif b in ('neck_01', 'Head'):
            t = s + [0, tgt.world_pos['B_Head'][1] - pos[src.index['Head']][1] - 0.07, 0.0]
        M[:3, 3] = t - M[:3, :3] @ s
        return M
    X = np.stack([place(b) for b in owner])
    B = np.einsum('nk,nkij->nij', P, X[J])
    V2 = np.einsum('nij,nj->ni', B[:, :3, :3], V) + B[:, :3, 3]
    N2 = np.einsum('nij,nj->ni', np.linalg.inv(B[:, :3, :3]).transpose(0, 2, 1), N)
    N2 /= np.linalg.norm(N2, axis=1, keepdims=True)
    V2[:, 1] -= V2[:, 1].min()                                                      # sola no chão
    order = {b: i for i, b in enumerate(bones)}
    J2 = np.array([order[o] for o in owner])[J]
    faces = [np.concatenate(tris[m]) for m in sorted(tris)]
    return V2, N2, J2, P, faces, [iq.BONE_MAP[b] for b in bones], tgt


def main():
    import quat
    V, N, J, W, faces, bones, tgt = fit()
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, 'wb') as f:
        f.write(b'SKIN' + struct.pack('<iiii', 1, len(V), len(bones), len(faces)))
        for a in (V, N):
            f.write(a.astype('<f4').tobytes())
        f.write(J.astype('<i4').tobytes())
        f.write(W.astype('<f4').tobytes())
        for b in bones:
            name = b.encode()
            f.write(struct.pack('<i', len(name)) + name)
            f.write(tgt.world_pos[b].astype('<f4').tobytes())
            f.write(quat.from_matrix(tgt.world_rot[b][None])[0].astype('<f4').tobytes())
        for t in faces:
            f.write(struct.pack('<i', t.size) + t.astype('<i4').tobytes())
    print(f'{OUT}: {len(V)} vértices, {sum(map(len, faces))} triângulos, {len(bones)} ossos')


if __name__ == '__main__':
    main()
