# Balanço em cipós

Pedido: balançar em cipós com a mesma regra e a mesma lógica das barras.

## Regras

O cipó usa os estados `BarSwing` e `BarLeap`. Tudo o que já vale na barra continua valendo:

- quem pula perto agarra, e a velocidade da chegada vira balanço;
- W empurra na ida e S na volta; cada aperto rende um impulso; segurar uma tecla não mantém o balanço;
- Espaço solta. Cedo demais fica guardado até a hora boa; na hora exata rende mais velocidade, altura e embalo;
- com outro cipó ou outra barra no rumo e ao alcance, o voo é medido até lá;
- C cai, clique golpeia a partir do cipó, a arma vai para as costas.

O que muda por ser cipó:

| | Barra | Cipó |
|---|---|---|
| Pivô | a própria barra | o galho, metros acima |
| Comprimento do pêndulo | 1,57 m | da mão ao galho, mais o corpo: balanço mais longo e mais lento |
| A e D | andam pela barra | nada |
| Câmera | não muda o rumo | o balanço vira para onde ela olha |
| Shift + W ou S | não tem | sobe ou desce; mais perto do galho o balanço é mais curto e rápido |
| Corpo | gira em volta da barra | acompanha o cipó, com um atraso de chicote ao agarrar |
| Obstáculos | não confere | bate na parede e volta |

O Shift só vale para subir depois de ser solto uma vez, porque quem chega correndo ainda está com ele apertado.

## Referências

- Uncharted 4: o direcional embala a corda, um botão segurado com o direcional sobe ou desce, e o pulo segue o direcional. Daí o Shift + W/S.
- Artigo da DiGRA sobre cordas em jogos: em Pitfall! o cipó tem ritmo fixo e o jogador só escolhe a hora; nas cordas dinâmicas ele controla embalo, ritmo e comprimento. Este é do segundo tipo.
- Corda simulada por Verlet com restrições de distância (Jakobsen; tutorial da Habrador): 15 a 20 nós, ponta de cima presa.

## Animações

Fonte: Mesh2Motion (CC0), a mesma das corridas. Baixados `rope-swing`, `rope-hang` e `climb-pipe`.

| Clipe | Fonte | Ajuste |
|---|---|---|
| `P-VineSwing` | `rope-swing` | fase igual à do pêndulo; o balanço que já vinha no clipe sai, porque quem gira o corpo é o jogo; mãos presas ao cipó |
| `P-VineHang` | `rope-hang` | mãos uma acima da outra, pés prendendo o cipó |
| `P-VineSwing-Loose` | mistura dos dois | quem só se deixa levar |
| `P-VineClimb` | `climb-pipe` | mãos alternadas sem escorregar; o quadro vem da distância subida |
| `P-VineLeap` | começa e termina nas poses acima | voo até o próximo cipó |

## Código

- `SwingPoint`: base comum de `SwingBar` e do novo `SwingVine`. Guarda a lista ativa, `Find` e `FindAhead`.
- `SwingVine`: a corda. Presa, segue as mãos; solta, balança sozinha até parar. Desenha a própria malha, com folhas.
- `ParkourController`: o comprimento do pêndulo, o arrasto e os limites passam a depender do que está nas mãos.

## Cenário

Três cipós em galhos, no pátio das barras, a 7 m um do outro, com plataforma de saída e placa. O paredão do mapa fica logo depois do último: quem sai embalado sobe correndo nele e cai na plataforma de chegada.

## Testes

Mãos no cipó o tempo todo; joelhos para o lado certo; sem impulso o balanço morre e com uma tecla só também; W e S embalam; Espaço sempre solta; voo de cipó a cipó; subir e descer dentro dos limites; virar com a câmera, sem A nem D; parede devolve o balanço; todos os testes das barras continuam passando.
