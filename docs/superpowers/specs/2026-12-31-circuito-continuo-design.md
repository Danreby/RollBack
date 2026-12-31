# Circuito contínuo

Pedido: um percurso maior e melhor, que use todo o parkour do jogo e deixe manter a corrida (e o embalo) sem parar, com
curvas ovais ou onduladas no lugar das de 90 graus.

**Estado:** percorrido inteiro pelo jogador simulado de `CoursePlayTests` em 102 s, sem quedas, com o embalo em 100% do
segundo trecho até a chegada. Cada trecho também passa sozinho, saindo parado e saindo com o embalo cheio.
Parado diante de qualquer viga ou mureta, também se passa.

## Por que curvas

Virar 90 graus de uma vez manda a velocidade para outro lado: a mola da locomoção (meia-vida de 0,15 s) freia o corpo antes
de acelerar de novo, e abaixo de 5 m/s o embalo cai 0,8 por segundo. Numa curva larga ela quase não perde nada.

| Raio a 16 m/s | Câmera precisa virar | Velocidade perdida |
|---|---|---|
| 10 m | 92 graus/s | 3% |
| 13 m | 70 graus/s | 1,8% |
| 20 m | 46 graus/s | 0,7% |
| 30 m | 31 graus/s | 0,3% |

A câmera da disparada acompanha até 75 graus/s sem o mouse. Por isso o raio mínimo é 18 m, no caracol, e de 21 m para
cima no resto.

A curvatura cresce no primeiro terço da curva e some no último (como nas estradas): não há um ponto em que seja preciso
virar de repente. O piso deita até 9 graus para dentro.

## Regras do traçado

1. **Um movimento a cada 20 a 30 m, sem repetir o anterior.** O embalo se segura 2,2 s depois de cada movimento, uns 33 m, e o
   mesmo movimento duas vezes seguidas rende 40%.
2. **Vãos onde a linha está reta**, na troca de uma curva para a outra. No ar quase não se vira.
3. **Vãos de 6,5 m**, bem abaixo do alcance: sem embalo o pulo vai a uns 9,5 m; com tudo, a uns 15 m. Depois de cada vão
   a pista fica livre até onde o salto mais longo cai.
4. **Paredes por fora da curva.** Seguindo reto, o corpo já vai para ela. A corrida na parede acompanha a curva sozinha.
   Para saltar de uma para outra, as faces ficam a 2,3 m da linha: caindo a mais de 9 m/s a mão não pega mais a parede.
5. **Descer sempre que der.** Ladeira é o que mais enche o embalo. O percurso desce uns 118 m ao todo.
6. **Errar custa tempo, não a tentativa.** Embaixo dos vãos, dos paredões e das barras há um caminho de volta mais lento. É lá
   que ficam os movimentos que param o corpo: pulo carregado, chaminé e mural de apoios.
7. **O próximo alvo à vista**, com setas verdes no chão e nas paredes das curvas.

## Trechos (1.538 m; o antigo tinha 630 m)

| # | Trecho | O que tem |
|---|---|---|
| 1 | Largada | ladeira que enche o embalo, viga, curva de 80 graus com muretas |
| 2 | Ondas | quatro ondas de 75 graus, mureta e viga alternadas, um vão em cada troca de lado; fossos com pulo carregado |
| 3 | Paredões | três paredes curvas alternadas; por baixo, a chaminé |
| 4 | Muros | dois muros de 4,4 m para subir correndo, parede por fora da curva, queda de 6,5 m com rolamento |
| 5 | Barras | quatro barras numa curva, três na outra; por baixo, o mural |
| 6 | Grande curva | meia-volta de 150 m; mureta por dentro ou parede por fora |
| 7 | Cipós | quatro cipós em arco |
| 8 | Ladeira | três curvas em descida forte, para escorregar, e um salto de 8 m |
| 9 | Caracol | volta de 270 graus, correndo pela parede de fora |
| 10 | Tudo junto | paredes, barras, cipó, viga e dois muros até a chegada |

## O que o jogador simulado achou (e foi corrigido)

| Defeito | Causa | Correção |
|---|---|---|
| Preso ou engatinhando nas vigas | um toque no C acabava a escorregada logo antes da viga, e o corpo levantava contra ela; parado ali, o C só carregava o pulo | em `ParkourController`: não levanta com uma passagem baixa à frente, e o C mergulha nela a qualquer velocidade |
| Parado contra uma mureta com o Shift apertado | o pulo automático exigia mais de 7 m/s | parado contra o obstáculo, o Shift também sobe |
| Segunda parede do caracol não pegava | a parede ficava por dentro da curva, e no ar o corpo se afasta dela | parede por fora |
| Queda depois da plataforma do caracol | embalado, o pouso rolava para fora dela | plataforma de 32 m no lugar de 24 |
| Segundo paredão não pegava sem embalo | paredes longe demais uma da outra | faces a 2,3 m da linha, com 8 m de trecho em comum |
| Embalo de só 26% nas Ondas | quatro muretas seguidas: repetir rende 40% | mureta e viga alternadas e descida de 10%: 53% |

## Onde fica

- `Assets/Scripts/Editor/LinhaDoCircuito.cs`: a linha central (comprimento, ângulo e queda de cada parte).
- `Assets/Scripts/Editor/MontarCircuito.cs`: as peças, em (s, x, y): metros pela linha, para a direita e acima do chão.
- `MontarCircuito.Montar` refaz a cena; `MontarCircuito.Fotos` fotografa a cada 24 m em `Logs/Capturas/circuito`.

Cada peça é uma malha só, dobrada em passos de até 2,5 graus: emendas entre blocos fariam o pé tropeçar.
A saída do caracol passa por baixo da entrada, uns 14,6 m abaixo. Tem de ser mais que os 14 m de `fallDepth`, senão
daria para cortar a volta caindo.

## Referências

- [Mirror's Edge: dicas de fluxo](https://www.worldofleveldesign.com/categories/level_design_tutorials/flow-tips-mirrors-edge.php): continuar virando para o mesmo lado, não interromper sequências rápidas.
- [DICE, desafios de level design](https://www.slideshare.net/slideshow/e-silli-taome/5039380): saltos no limite ficam confusos; travar as medidas cedo.
- [Mirror's Edge Catalyst](https://www.gamedeveloper.com/design/how-i-battlefield-i-devs-learned-to-build-an-open-world-for-i-mirror-s-edge-catalyst-i-): várias rotas, nenhum ponto morto, réguas para os vãos.
- [Yacht Club Games](https://www.yachtclubgames.com/blog/specter-of-torment-level-design-deep-dive-5-of-5): vão pretendido bem menor que o salto máximo.
- [Momentum Mod, rampas curvas](https://docs.momentum-mod.org/guide/mapping/create_surf_ramps/): segmentos de 2 a 5 graus, colisão sem emendas.
- [Curva de transição](https://www.wikipedia.org/wiki/Transition_curve): por que a curvatura entra aos poucos.
- Pacotes vistos, todos pagos e nenhum comprado: [Obstacle Course Modular](https://assetstore.unity.com/packages/3d/environments/obstacle-course-modular-platformer-kit-293703), [Parkour Obby Tower](https://assetstore.unity.com/packages/3d/environments/modular-3d-parkour-obby-tower-environment-platformer-level-build-365116). As páginas não listam as peças.
