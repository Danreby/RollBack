"""Clipes da defesa (guarda, quebra de guarda, sequências das finalizações), da Universal Animation Library
(Quaternius, CC0). Mesmo retarget e mesmo .meta do import_quaternius.py, numa lista à parte.

Uso:  python3 defesa.py            (gera tudo; as fontes já precisam estar em source/)
      python3 defesa.py Q-Sword    (só os clipes com esse texto no nome)
"""
import os
import sys
import numpy as np
import import_quaternius as base

# (clipe da Quaternius, nome na Unity, loop, root motion no chão)
CLIPS = [
    ('Sword_Block', 'Q-Sword-Block', False, True),
    ('Idle_Shield_Loop', 'Q-Shield-Idle', True, True),
    ('Idle_Shield_Break', 'Q-Shield-Break', False, True),
    ('Shield_OneShot', 'Q-Shield-Bash', False, True),
    ('Sword_Light_Combo', 'Q-Sword-Light-Combo', False, True),
    ('Sword_Regular_Combo', 'Q-Sword-Regular-Combo', False, True),
    ('Sword_Heavy_Combo', 'Q-Sword-Heavy-Combo', False, True),
    ('Melee_Combo', 'Q-Melee-Combo', False, True),
]


def main():
    only = sys.argv[1] if len(sys.argv) > 1 else ''
    path = os.path.join(base.SOURCE, 'UAL2_Source_RM.glb')
    if not os.path.exists(path):
        sys.exit('falta source/UAL2_Source_RM.glb: rode import_quaternius.py, que baixa as fontes')
    source, target = base.Source(path), base.Target()
    for clip, name, loop, root_motion in CLIPS:
        if only not in name:
            continue
        times, rotations, positions, _ = base.retarget(source, target, clip, root_motion)
        out = os.path.join(base.OUT, name + '.fbx')
        base.write_fbx(out, times, rotations, positions)
        base.write_meta(out + '.meta', name, len(times), loop)
        travel = np.linalg.norm(positions['Motion'][-1] - positions['Motion'][0])
        print(f'{name:28s} {len(times):4d} quadros  deslocamento {travel:5.2f} m')


if __name__ == '__main__':
    main()
