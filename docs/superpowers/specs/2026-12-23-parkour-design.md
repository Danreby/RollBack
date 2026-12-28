# Parkour, corrida nova e manequim

Data: 2026-12-23. Decisões tomadas sem rodada de aprovação, a pedido do dono do projeto.

## Objetivo

O jogador atravessa o cenário sem perder o embalo: corre pelas paredes, salta delas, se pendura em
beiradas, passa por cima de obstáculos, escorrega e dá um pulo carregado. Cada movimento tem animação
própria. O corpo visível passa a ser um boneco de testes que usa o mesmo esqueleto das animações.

## O que a pesquisa mostrou

| Referência | O que entrou no jogo |
|---|---|
| [Celeste and forgiveness](https://www.maddymakesgames.com/articles/celeste_and_forgiveness/index.html) | tolerância de tempo no salto, Espaço guardado, gravidade menor no alto do pulo, parede "ao alcance" em vez de encostada |
| [Project Haste](https://www.gamedeveloper.com/programming/how-wall-running-and-high-speed-movement-works-in-project-haste) | gravidade própria na parede, câmera que tomba para fora, uma animação por lado |
| [Fluid parkour mechanics](https://www.wayline.io/blog/fluid-parkour-mechanics/) | raios em várias direções, salto entortado pelo direcional, subida que segue a animação |
| [Dynamic Parkour System](https://github.com/knela96/Dynamic-Parkour-System) | lista de ações: passar por cima, subir, pendurar, andar pendurado, soltar |
| [Animating a run cycle](https://www.gamedeveloper.com/art/animating-the-run-cycle), [dynamic run cycles](https://www.animationmentor.com/blog/animating-dynamic-run-cycles/) | contato, descida, impulso e voo bem marcados; braços contra as pernas; tronco à frente |

## Abordagens

1. **Pacote pronto da Asset Store.** Os dedicados a parkour são pagos (US$ 15 a 40) e trazem controlador
   próprio, que brigaria com o Motion Matching e com o combate. Descartado.
2. **Root motion.** A animação moveria o corpo, mas paredes e beiradas têm medidas diferentes e o clipe
   erraria a mão. Descartado.
3. **Código move, animação acompanha (escolhida).** Os clipes são feitos no lugar para distâncias fixas
   da parede e da beirada, e `ParkourController` leva a cápsula por esses mesmos trajetos.

## Peças

- `ParkourSensor`: acha paredes, beiradas e obstáculos com raios. Vale para qualquer colisor fixo;
  personagens, gatilhos e objetos com física ficam de fora.
- `ParkourController`: os estados e as regras. Enquanto está ativo, o `ThirdPersonController` só lê o
  direcional (`BeginExternalMotion`) e recebe a velocidade de volta na saída.
- `WeaponSheath`: põe a arma nas costas quando as mãos vão para a parede.
- `MannequinBuilder`: monta o manequim sobre os ossos do RPG-Character.
- `Tools/AnimationImport/parkour.py`: gera os 23 clipes `P-*.fbx`.

## Regras

| Movimento | Como entra | Como sai |
|---|---|---|
| Correr na parede | no ar, a 5,5 m/s ou mais, com o direcional ao longo da parede | 1,7 s, fim da parede, soltar o direcional ou Espaço |
| Subir correndo | no ar, de frente para uma parede alta | acaba na beirada ou no deslize; Espaço salta |
| Deslizar pela parede | caindo, com o direcional contra a parede | Espaço salta, C solta, chão |
| Saltar da parede | Espaço com uma parede a até 1 m, ou até 0,18 s depois de perdê-la | direção entortada pelo direcional |
| Pendurar | perto de uma beirada, com o direcional para ela | Espaço ou para a frente sobe, para trás + Espaço salta, C solta |
| Passar por cima | disparando (sozinho) ou Espaço, obstáculo de até 1,5 m | continua na mesma velocidade |
| Subir num bloco | Espaço, de até 2,05 m | em pé, em cima |
| Escorregar | C a partir de 8,5 m/s | soltar C, perder velocidade ou Espaço; não levanta onde não cabe |
| Pulo carregado | segurar C parado ou devagar | soltar C ou Espaço: de 2,2 a 5,5 m de altura |
| Pouso forte | impacto de 13 m/s ou mais | rolamento andando, agachada parado |

Duas travas contra abuso: a mesma parede não serve para duas corridas seguidas sem tocar o chão, e
repetir o salto na mesma parede sobe só um terço e não devolve o pulo duplo.

Com o resto do jogo: atacar ou esquivar larga a parede e a escorregada; durante uma subida o golpe
espera acabar e o personagem não apanha. Dano, retrocesso e teleporte encerram qualquer movimento.

## Fora do escopo

Virar cantos pendurado, escalar superfícies livres, balançar em barras e parkour dos inimigos.
