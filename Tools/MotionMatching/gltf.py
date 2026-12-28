"""Leitor mínimo de glTF binário (.glb): nós, esqueleto e animações (TRS por canal)."""
import json
import struct
import numpy as np

_COMP = {5120: np.int8, 5121: np.uint8, 5122: np.int16, 5123: np.uint16, 5125: np.uint32, 5126: np.float32}
_SIZE = {'SCALAR': 1, 'VEC2': 2, 'VEC3': 3, 'VEC4': 4, 'MAT4': 16}


def _meshopt_attributes(src, count, stride):
    """Descomprime um bufferView EXT_meshopt_compression no modo ATTRIBUTES (versão 0 do formato)."""
    assert src[0] == 0xA0, 'versão do meshopt não suportada'
    out = np.zeros((count, stride), np.uint8)
    last = np.frombuffer(src, np.uint8)[len(src) - stride:].copy()
    per_block = min((8192 // stride) & ~15, 256)
    o = 1
    for start in range(0, count, per_block):
        size = min(per_block, count - start)
        groups = (size + 15) // 16
        for k in range(stride):
            header = src[o:o + (groups + 3) // 4]
            o += len(header)
            delta = np.zeros(groups * 16, np.uint8)
            for g in range(groups):
                bits = (0, 2, 4, 8)[(header[g // 4] >> (2 * (g % 4))) & 3]
                if bits == 0:
                    continue
                if bits == 8:
                    delta[g * 16:g * 16 + 16] = np.frombuffer(src, np.uint8, 16, o)
                    o += 16
                    continue
                packed = src[o:o + 2 * bits]
                o += 2 * bits
                per_byte, full = 8 // bits, (1 << bits) - 1
                for i in range(16):
                    v = (packed[i // per_byte] >> (8 - bits - bits * (i % per_byte))) & full
                    if v == full:                      # não coube: o valor vem inteiro logo depois
                        v = src[o]
                        o += 1
                    delta[g * 16 + i] = v
            d = delta[:size].astype(np.int64)
            d = np.where(d & 1, ~(d >> 1), d >> 1)     # zigue-zague
            column = (last[k] + np.cumsum(d)) & 0xFF
            out[start:start + size, k] = column
            last[k] = column[-1]
    return out.tobytes()


def _meshopt_filter(data, kind, stride):
    if kind == 'EXPONENTIAL':
        v = np.frombuffer(data, np.int32)
        return (((v << 8) >> 8).astype(np.float64) * 2.0 ** (v >> 24)).astype(np.float32).tobytes()
    if kind == 'QUATERNION':
        assert stride == 8
        v = np.frombuffer(data, np.int16).reshape(-1, 4).astype(np.int64)
        q = v[:, :3] / (v[:, 3] | 3)[:, None] * np.sqrt(0.5)
        w = np.sqrt(np.maximum(0.0, 1.0 - (q ** 2).sum(1)))
        out = np.zeros((len(v), 4))
        rows, biggest = np.arange(len(v)), v[:, 3] & 3
        for i, c in enumerate((q[:, 0], q[:, 1], q[:, 2], w)):
            out[rows, (biggest + 1 + i) % 4] = c
        return np.round(out * 32767).astype(np.int16).tobytes()
    assert kind in (None, 'NONE'), kind
    return data


class Glb:
    def __init__(self, path):
        data = open(path, 'rb').read()
        assert data[:4] == b'glTF'
        jlen = struct.unpack_from('<I', data, 12)[0]
        self.json = json.loads(data[20:20 + jlen])
        o = 20 + jlen
        blen = struct.unpack_from('<I', data, o)[0]
        self.bin = data[o + 8:o + 8 + blen]
        self._decompress()
        self.nodes = self.json['nodes']
        self.names = [n.get('name', f'node{i}') for i, n in enumerate(self.nodes)]
        self.parent = [-1] * len(self.nodes)
        for i, n in enumerate(self.nodes):
            for c in n.get('children', []):
                self.parent[c] = i
        self.animations = {a['name']: a for a in self.json.get('animations', [])}
        self.closing = 0.0      # segundos entre a última key e a primeira, em loops que não repetem a primeira

    def _decompress(self):
        """Mesh2Motion: os dados vêm comprimidos (EXT_meshopt_compression); refaz o buffer normal."""
        views = self.json.get('bufferViews', [])
        if not any('EXT_meshopt_compression' in v.get('extensions', {}) for v in views):
            return
        plain = b''
        for v in views:
            x = v.get('extensions', {}).get('EXT_meshopt_compression')
            if x is None:
                o = v.get('byteOffset', 0)
                data = self.bin[o:o + v['byteLength']]
            else:
                assert x['mode'] == 'ATTRIBUTES', x['mode']
                o = x.get('byteOffset', 0)
                data = _meshopt_attributes(self.bin[o:o + x['byteLength']], x['count'], x['byteStride'])
                data = _meshopt_filter(data, x.get('filter'), x['byteStride'])
            v['byteOffset'], v['buffer'] = len(plain), 0
            plain += data + b'\0' * (-len(data) % 4)
        self.bin = plain

    def accessor(self, idx):
        acc = self.json['accessors'][idx]
        view = self.json['bufferViews'][acc['bufferView']]
        dtype = _COMP[acc['componentType']]
        n = _SIZE[acc['type']]
        off = view.get('byteOffset', 0) + acc.get('byteOffset', 0)
        stride = view.get('byteStride', 0)
        count = acc['count']
        if stride and stride != n * np.dtype(dtype).itemsize:
            raw = np.frombuffer(self.bin, dtype=np.uint8, count=stride * count, offset=off).reshape(count, stride)
            arr = raw[:, :n * np.dtype(dtype).itemsize].copy().view(dtype).reshape(count, n)
        else:
            arr = np.frombuffer(self.bin, dtype=dtype, count=count * n, offset=off).reshape(count, n)
        if acc.get('normalized'):
            return np.maximum(arr.astype(np.float64) / np.iinfo(dtype).max, -1.0)
        return arr.astype(np.float64)

    def rest(self):
        """TRS de repouso de cada nó (x, y, z, w para rotações)."""
        T = np.zeros((len(self.nodes), 3)); R = np.zeros((len(self.nodes), 4)); S = np.ones((len(self.nodes), 3))
        R[:, 3] = 1
        for i, n in enumerate(self.nodes):
            if 'translation' in n: T[i] = n['translation']
            if 'rotation' in n: R[i] = n['rotation']
            if 'scale' in n: S[i] = n['scale']
        return T, R, S

    def sample(self, name, times):
        """TRS locais de todos os nós nos instantes dados (interpolação linear / slerp)."""
        import quat
        T, R, S = self.rest()
        n = len(times)
        T = np.repeat(T[None], n, 0); R = np.repeat(R[None], n, 0); S = np.repeat(S[None], n, 0)
        a = self.animations[name]
        for ch in a['channels']:
            node = ch['target'].get('node')
            path = ch['target']['path']
            smp = a['samplers'][ch['sampler']]
            t = self.accessor(smp['input'])[:, 0]
            v = self.accessor(smp['output'])
            if smp.get('interpolation', 'LINEAR') == 'CUBICSPLINE':
                v = v.reshape(len(t), 3, -1)[:, 1]
            if self.closing:
                t, v = np.append(t, self.duration(name)), np.concatenate([v, v[:1]])
            k = np.clip(np.searchsorted(t, times, side='right') - 1, 0, len(t) - 1)
            k1 = np.clip(k + 1, 0, len(t) - 1)
            span = np.maximum(t[k1] - t[k], 1e-9)
            u = np.clip((times - t[k]) / span, 0, 1)[:, None]
            if smp.get('interpolation', 'LINEAR') == 'STEP':
                u = u * 0
            if path == 'rotation':
                R[:, node] = quat.slerp(v[k], v[k1], u)
            elif path == 'translation':
                T[:, node] = v[k] * (1 - u) + v[k1] * u
            elif path == 'scale':
                S[:, node] = v[k] * (1 - u) + v[k1] * u
        return T, R, S

    def duration(self, name):
        a = self.animations[name]
        return max(self.json['accessors'][s['input']]['max'][0] for s in a['samplers']) + self.closing
