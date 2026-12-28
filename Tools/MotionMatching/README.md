# Learned Motion Matching da locomoção do player

Pipeline que gera `Assets/MotionMatching/PlayerLocomotion.bytes`, o banco de movimento + as redes
neurais usados por `MotionMatchingLocomotion` (Assets/Scripts/MotionMatching).

Baseado em *Learned Motion Matching* (Holden, Kanoun, Perepichka e Popa — SIGGRAPH 2020,
Ubisoft La Forge) e no código de referência de Daniel Holden (Motion-Matching, theorangeduck.com).

## Como funciona

1. **Banco de movimento** (`build_database.py`): ciclos fechados a 60 fps, de 0,8 m/s a 13,8 m/s.
   - **Andar, correr e disparar para a frente** são montados por `gaits.py`, um ciclo para cada
     velocidade (ver a seção seguinte).
   - **Parado, em guarda e andar de lado ou para trás** são clipes da ExplosiveLLC, da Quaternius
     (Universal Animation Library, CC0, convertida por `Tools/AnimationImport`) e do Kevin Iglesias,
     reamostrados em várias escalas de tempo.
   - Quatro posturas: 0 desarmado à vontade, 1 espada de duas mãos, 2 arma de uma mão (adagas e
     espadão) e 3 desarmado em guarda. A guarda entra com a mira travada e por 5 s depois de um
     golpe dado ou recebido (`PlayerCombat.combatStanceTime`).

   Para cada frame ficam a pose, as velocidades, o contato dos pés e as *features* do Motion
   Matching:
   - posição e velocidade dos pés, velocidade do quadril (espaço do personagem);
   - trajetória futura: posições e direções em +1/3, +2/3 e +1 s (com a mira travada a direção
     fica no alvo e a velocidade vai para o lado: o banco responde com os passos de lado);
   - postura, velocidade atual da raiz e parado/em movimento.

   Cada grupo é normalizado pelo desvio padrão e multiplicado por um peso (`FEATURE_GROUPS`).
2. **Redes** (`train_lmm.py`, PyTorch):
   - *Compressor* (só no treino) resume a pose completa em 32 latentes;
   - *Decompressor*: features + latentes → pose (rotações locais em 6 números, quadril,
     velocidade da raiz, contatos);
   - *Stepper*: avança features e latentes um passo de tempo (substitui "ir para o próximo frame");
   - *Projector*: consulta → features/latentes do frame mais parecido (substitui a busca).
3. **Exportação** (`export_unity.py`) grava tudo num arquivo binário lido por
   `MotionDatabase.cs`.

## Passadas naturais (`gaits.py`)

Acelerar um clipe só até a velocidade do jogo dá cara de boneco: ou as pernas giram rápido demais ou a
corrida flutua em câmera lenta. Para cada velocidade o script:

1. mistura clipes com a fase alinhada. Até 7 m/s: `M-Run-Female` (75%) com `Q-Jog` (25%). Daí até a
   disparada entram aos poucos `M-Run-Anime` (60%), de joelho alto e passada larga, e `R-Sprint`
   (40%, e 85% nos braços), captura de estúdio de alguém correndo a 9 m/s, com o tronco tombado.
   As corridas `M-*` vêm da Mesh2Motion (CC0) e a `R-Sprint`, da Microsoft Rocketbox (MIT);
2. ajusta o corpo (`stylize`): sobe e desce do quadril, balanço para o pé de apoio, giro do quadril
   contra os ombros e inclinação do tronco. Os pés voltam ao lugar por IK;
3. mede a velocidade do pé apoiado e usa esse valor como deslocamento do ciclo.

| Movimento | Velocidade | Passos por minuto | Passada (2 passos) |
|---|---|---|---|
| Andar | 2 m/s | 116 | 2,07 m |
| Correr | 7 m/s | 157 | 5,38 m |
| Disparar | 12,5 a 13,8 m/s | 205 a 212 | 7,38 a 7,74 m |

O personagem tem cerca de 1,2 vez o tamanho de uma pessoa, por isso o ritmo fica um pouco abaixo do
humano. Os números de estilo ficam em `natural_gaits` (`build_database.py`).

Na disparada:

- `quicken` alonga a passada encurtando o tempo do pé no chão, para o ritmo não disparar;
- `swept_arms` recolhe só a mão armada (as duas, com adagas). Desarmado, os braços bombeiam livres.

O clipe `run-anime` é um ciclo aberto: a última chave não repete a primeira. `Mesh2Motion` em
`import_quaternius.py` fecha o ciclo com um quadro a mais; sem isso o corpo dava um tranco por volta.

Os clipes do Kevin Iglesias usam outro esqueleto. O menu **Tools > RollBack > Exportar clipes
humanoides** da Unity (`Assets/Scripts/Editor/HumanoidClipExporter.cs`) os amostra no esqueleto do
RPG-Character e grava `clips/*.json`. Só precisa rodar de novo ao trocar esses clipes.

## Em jogo

Em jogo (andar 2 m/s, correr 7 m/s, disparar 12,5 m/s, andar de lado com a mira travada
4,8 m/s), a cada quadro a simulação (molas criticamente amortecidas no `ThirdPersonController`)
prevê a trajetória do próximo segundo; a cada 0,1 s (ou quando o input muda de repente) o
Projector escolhe o melhor ponto do banco, o Stepper avança e o Decompressor gera a pose. Trocas
de trecho e a passagem para o Animator (golpes, esquiva, pulo) usam inertialização; os pés
travam no chão durante o contato (IK) e, quando precisam mudar de lugar sem a animação levantá-los
(arrancadas, paradas), dão um passo procedural em arco. Se a perna não alcança o pé travado, o quadril
baixa o que falta (`LowerHips`). Os passos de lado só entram na busca com a mira travada.

Por cima da pose, `BodyBalance` inclina o corpo nas curvas, nas arrancadas e nas freadas, com molas, e
vira a cabeça primeiro para onde o personagem vai.

## Resultados (medidos com o Harness, mesmos inputs)

Deslize do pé apoiado (velocidade da ponta do pé no chão; os passos procedurais de arrancar/parar
ficam de fora), média por cenário:

| Cenário | Motion Matching (banco) | Learned Motion Matching |
|---|---|---|
| andar → correr 7 m/s → disparar 12,5 m/s → parar | 0,2 cm/s | 0,3 cm/s |
| arrancar/parar e mudar de direção | 0,6 cm/s | 0,8 cm/s |
| curvas | 0,4 cm/s | 0,8 cm/s |
| mira travada (de lado, para trás, nas 3 posturas) | 0,2 cm/s | 1,3 cm/s |
| troca de postura / arma de uma mão | 0,3 / 0,2 cm/s | 0,3 / 0,2 cm/s |

(Com o blend tree antigo, antes do Motion Matching, o pé deslizava 39–152 cm/s em testes equivalentes,
ainda com as velocidades antigas de 5,5/8,5 m/s.)

Redes: Decompressor reconstrói as juntas com erro médio de 0,62 cm (p99 2,2 cm); o Stepper
sozinho deriva 1,0 cm em 20 frames (a busca roda a cada 6); a inferência em C# bate com a
do treino (diferença < 4e-5). Custo em .NET 8: ~0,05 ms/frame (banco) e ~0,2–0,3 ms/frame (LMM).
O jogo usa o banco por padrão; F2 alterna para o LMM.

## Regerar

Requisitos: Python 3 com `numpy`, `torch` (e `matplotlib` para desenhar no `analyze.py`).
O treino roda em CPU (~1 h no total; cada etapa pode rodar sozinha: `python3 train_lmm.py stepper`).

```bash
cd Tools/MotionMatching
python3 build_database.py          # build/database.npz
python3 train_lmm.py all           # build/lmm_*.npz, build/latent.npy
python3 export_unity.py            # Assets/MotionMatching/PlayerLocomotion.bytes
```

Para usar só o Motion Matching com banco (sem redes): `python3 export_unity.py --no-networks`.

## Testar fora da Unity (opcional, .NET 8)

O núcleo em `Assets/Scripts/MotionMatching/Core` não depende da Unity; o `Harness` roda cenários
de input (andar, correr, parar, curvas, trocar de arma, passar para o Animator e voltar) e grava as
poses:

```bash
python3 evaluate_lmm.py                     # precisão das redes contra o banco
python3 verify_networks.py
dotnet run --project Harness -c Release -- ../../Assets/MotionMatching/PlayerLocomotion.bytes --verify build/verify.bin
dotnet run --project Harness -c Release -- ../../Assets/MotionMatching/PlayerLocomotion.bytes build/harness
python3 analyze.py build/harness/*.bin     # deslize dos pés, estalos, distância da raiz
```

## Adicionar animações

Acrescente o clipe em `CLIPS` (`build_database.py`) com a postura, o tipo (`idle` ou `strafe`) e as escalas de tempo, e rode os três passos de novo. O
clipe precisa ser do esqueleto do RPG-Character (mesmos nomes de ossos); animações de outros
esqueletos humanoides podem ser exportadas pela Unity (lista `Clips` do `HumanoidClipExporter`) ou
convertidas como em `Tools/AnimationImport/import_quaternius.py`. Para mudar o andar ou a corrida, mexa
em `natural_gaits`.
