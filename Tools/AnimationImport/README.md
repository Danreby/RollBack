# Animações e armas novas (Quaternius, CC0)

Ferramentas que trazem para o projeto as animações e armas gratuitas usadas pela disparada, pelo
combate hack'n slash e pelas reações dos bonecos de treino.

## Fontes e licenças

| Asset | Origem | Licença |
|---|---|---|
| Universal Animation Library 1 e 2 (`UAL1_Standard.glb`, `UAL2_Source_RM.glb`): disparada, andar/correr com arma, sequências de espada leve/normal/pesada, lançador, golpe de queda, combo aéreo, investida, socos, pulo duplo e reações (lançado, golpes no ar, queda, arremesso, kip-up) | Quaternius ([quaternius.com](https://quaternius.com)), cópia pública em [Arod231/monomachia](https://github.com/Arod231/monomachia) | CC0 1.0 |
| Mesh2Motion (`run-anime`, `run-female`, `ledge-hang`, `climb-wall`, `rope-swing`, `rope-hang`, `climb-pipe`): corrida, disparada e parte do parkour, incluindo o cipó | [Mesh2Motion/mesh2motion-app](https://github.com/Mesh2Motion/mesh2motion-app) | CC0 1.0 |
| Mannequin (malha do `UAL1_Standard.glb`): corpo do jogador | Quaternius, mesma cópia pública | CC0 1.0 |
| LowPoly Medieval Weapons (`Dagger.fbx`, `Sword_Big.fbx`): adagas e espadão | Quaternius ([quaternius.itch.io](https://quaternius.itch.io)), mesma cópia pública | CC0 1.0 |
| Chutes `C-Chute-Alto`, `C-Chute-Costas` e `C-Chute-Giratorio` (`Assets/Animations/Combate`): captura de movimento | ACCAD, The Ohio State University, Open Motion Project ([accad.osu.edu](https://accad.osu.edu/research/motion-lab/system-data)) | CC BY 3.0 (exige crédito) |
| Golpes de espada de uma mão (`slash1` a `slash9`) e posturas | Free Sword Animations (EEJANAI_Team), já no projeto | licença do pacote |
| Golpes, posturas, dano e morte (`HumanM@...`, `HumanF@...`) | Human Animations (Kevin Iglesias), já no projeto | licença do pacote |
| Golpes `L-1Hand_Up_Attack_*`, ataques e reações de inimigo, salto para trás e agachado (`Assets/DoubleL/FBX Unity`) | RPG_Animations_Pack_FREE (DoubleL), Asset Store | licença do pacote |
| Luta desarmada e agarrão (`BR-*`, `MA-*`) | Brawler Animations Sample e Martial Art Animations Sample, Asset Store | licença do pacote |
| Arremesso de armas (`HumanM@ThrowWeapon01_R`, `ThrowSpear01_R`, `ThrowBoomerang01_R`) | Human Throwing Animations FREE (Kevin Iglesias), Asset Store | licença do pacote |
| Modelos das armas (`Assets/Weapons/Meshes/Medieval-*`) | Low Poly Stylized Medieval Weapon Pack e Free pack of medieval weapons, Asset Store | licença do pacote |
| Espada longa (`2Hand-Sword.FBX`) e golpes de duas mãos (`2Hand-Sword-Attack*.FBX`) | RPG Character Mecanim Animation Pack FREE (ExplosiveLLC), já no projeto | licença do pacote |

Os arquivos baixados ficam em `source/` (fora do git); os scripts baixam o que faltar.

## Scripts

```bash
cd Tools/AnimationImport
python3 import_quaternius.py   # animações -> Assets/Animations/Quaternius/*.fbx (+ .meta)
python3 parkour.py             # parkour -> Assets/Animations/Parkour/P-*.fbx (+ .meta)
python3 mannequin.py           # corpo do jogador -> Assets/Characters/Manequim/Manequim.bytes
python3 weapons.py             # malhas e materiais das armas -> Assets/Weapons/Meshes, Materials
python3 movesets.py            # medidas.json -> golpes.json (depois, na Unity: Montar golpes)
```

- **import_quaternius.py** — retarget da Quaternius para o esqueleto do RPG-Character: para cada
  osso, a rotação global relativa à T-pose da Quaternius é aplicada sobre a T-pose do RPG-Character;
  o deslocamento da raiz e a altura do quadril são escalados pela razão das alturas do quadril
  (1,451). O FBX gerado clona um clipe da ExplosiveLLC (mesmos nós e unidades) e o `.meta` usa o
  avatar do RPG-Character, então a Unity importa igual aos clipes que já estavam no projeto.
  Nos golpes que sobem ou descem (lançador, golpe de queda, reações no ar) a altura vai para o nó
  Motion: quem controla a altura em jogo é o personagem (gravidade, lançamento), não a pose.
- **parkour.py**: monta os clipes do parkour a partir das bibliotecas acima, com as mãos e os pés
  levados por IK até a parede ou a beirada. Os clipes ficam no lugar: quem move o personagem é o
  `ParkourController`, pelos mesmos trajetos. As distâncias (`WALL`, `WALL_SIDE`, `HANG`) e as curvas de
  subida estão nos dois arquivos: mudou em um, mude no outro.
- **mannequin.py**: ajusta a malha do Mannequin às proporções do RPG-Character e troca os pesos para os
  ossos `B_*`. Na Unity, o menu **RollBack > Montar manequim** cria a malha e veste o jogador da cena.
- **weapons.py** (modelos antigos, sem uso na cena desde 30/12/2026) — converte as armas para um `.bytes` simples lido por `WeaponMesh.cs`, no "espaço
  da pegada": origem no centro do punho fechado, +Y do pomo para a ponta e X ao longo do fio. O fio
  fica para onde os nós dos dedos apontam, que é para onde a ponta corre nos golpes da Quaternius
  (medido nas animações). Assim todas as armas usam o mesmo encaixe na mão (o da espada da
  ExplosiveLLC, cujo punho fechado o Animator aplica na mão direita).
- **movesets.py**: guarda a tabela dos golpes de cada arma e de cada inimigo (ordem, dano, velocidade,
  ritmo) e calcula o resto a partir de `medidas.json`. A janela de acerto é o trecho em que a ponta da
  arma passa de metade da velocidade máxima; nos clipes em que ela também corre na preparação, vale a
  janela anotada em `CUTS`. Para emendar dois golpes, compara as poses e escolhe onde sair do primeiro
  (`comboTime`) e onde entrar no segundo (`chainStart`). O campo `branches` diz qual golpe da outra
  sequência continua a pose quando o jogador troca de botão no meio; sem ele, a troca segue do mesmo
  ponto. O resultado vai para `golpes.json`.

## Mudar ou acrescentar um golpe

1. Clipe novo: ponha o arquivo numa das pastas que `MedirGolpes.Clips()` lê e rode na Unity
   **Tools > RollBack > Medir golpes novos**. A medição toca o clipe no esqueleto do jogo, por isso
   serve para `.anim` e FBX de qualquer pacote humanoide.
2. Edite `MOVESETS` ou `ENEMIES` em `movesets.py` e rode o script. Ele imprime janelas, tempos e o
   custo de cada emenda; acima de 1, as poses são muito diferentes e vale olhar a imagem.
3. Rode **Tools > RollBack > Montar golpes** na Unity. O montador preenche `Assets/Weapons/Movesets`,
   `Assets/Weapons/Inimigos`, os estados dos Animators, a cena e o prefab do inimigo. Pode rodar de
   novo sem duplicar nada.

Se mexeu nas armas ou na luta desarmada, rode também, nesta ordem:

- **Tools > RollBack > Gerar modelos medievais**: só quando mudar o tamanho ou a pegada de um modelo.
- **Tools > RollBack > Montar armas**: veste as armas da cena com os modelos. A espada simples fica como está.
- **Tools > RollBack > Montar punhos**: liga o agarrão, os estados em par e as reações de quem luta sem arma.

Os golpes de lança (`LN-*`) nascem em `Assets/Scripts/Editor/MontarLanca.cs`. Depois de editar, rode
**Tools > RollBack > Gerar golpes de lança**, apague de `medidas.json` os que mudaram, meça e monte.

Os giros da luta desarmada (`PU-*`: furacão, rasteira, voadora e parafuso) nascem do mesmo jeito em
`MontarChutes.cs`, no menu **Tools > RollBack > Gerar chutes**.

**Tools > RollBack > Montar arremesso** liga os clipes de arremesso ao Animator, monta o `WeaponThrow` na
cena e grava nela o mapa de teclas. Mudou um padrão em `PlayerInputReader.cs`? Mude também em
`MontarArremesso.Teclas`: vale o que está na cena.

O método `MontarCircuito.Montar` apaga o circuito da cena e monta outro. O traçado (curvas e descidas) está em
`LinhaDoCircuito.cs` e as peças em `MontarCircuito.cs`; as regras, em
`docs/superpowers/specs/2026-12-31-circuito-continuo-design.md`. Depois de mexer em qualquer medida, rode
`CoursePlayTests`: ele percorre cada viga, mureta, trecho e caminho de volta com um jogador simulado.

`slash5` e `slash9` sobem alguns metros dentro da própria pose. Como quem controla a altura é o
personagem, o montador grava cópias sem essa subida em `Assets/Animations/Golpes`.

## Cuidados

- **Montar golpes** reescreve os movesets inteiros. Ajuste feito à mão no asset se perde: mude na
  tabela de `movesets.py`.
- O FBX binário termina com uma assinatura de 16 bytes calculada a partir do `FileId` e da data de
  criação. Se ela não bater, a Unity recusa o arquivo ("File is corrupted"). O nó `AnimationLayer`
  também precisa do marcador de fim de lista, senão o arquivo abre sem nenhuma animação.
  `Tools/MotionMatching/fbx.py` cuida dos dois; o teste `EveryQuaterniusFbxHasItsClip` confere.

## Armas

| Arma (tecla) | Sequência leve (clique) | Pesada (botão direito) | Locomoção |
|---|---|---|---|
| Punhos (1) | jab, direto, chute alto, punho girado, rasteira, chute lateral, furacão | chute giratório, chute de costas, parafuso, voadora | guarda de lutador |
| Espada (2) | 2 cortes da DoubleL e 3 golpes da EEJANAI; com pausa, 4 golpes da DoubleL | 4 golpes da EEJANAI | espada de duas mãos |
| Espada Longa (3) | 5 cortes de duas mãos (ExplosiveLLC) | varredura, giro, corte do carrasco | espada de duas mãos |
| Espadão (4) | 3 golpes pesados | machadada, golpe devastador | arma de uma mão |
| Adagas (5) | 4 talhos com as duas lâminas | gancho, joelhada | arma de uma mão |

Todas têm lançador (V), combo aéreo (clique no ar), golpe de queda (botão direito no ar) e
investida (clique disparando). Cada uma tem também sequência com pausa depois do segundo leve,
estocada, golpe carregado, contra-golpe, finalização, golpe ao escorregar e golpe saindo da parede.
A Espada tem ainda o mergulho (no ar, para a frente + botão direito, com um alvo a 3 a 10 m): é o
`slash5` inteiro, que na origem já desce avançando.
