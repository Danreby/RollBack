# Retrocesso, arena e pausa: desenho

## Intenção

O combate já é bom de executar, mas o jogo não dá motivo para usá-lo: os inimigos ficam plantados no lugar, nada começa nem termina, e o nome RollBack não corresponde a nenhuma mecânica. Esta etapa dá ao jogo uma identidade (voltar no tempo) e uma partida completa (entrar na arena, sobreviver, perder, tentar bater o recorde).

## O que existe hoje

- 14 golpes por arma, lançador, combo aéreo, esquiva perfeita com câmera lenta, medidor de estilo.
- Dois "Sparring Dummy" que atacam parados, com um golpe só, e bonecos de treino.
- Morrer derruba o player, que levanta sozinho com a vida cheia: não há perda.
- Esc só solta o mouse. Não há pausa, volume, sensibilidade nem saída.

## Abordagens consideradas para o retrocesso

| Abordagem | A favor | Contra |
|---|---|---|
| Só o player volta, o mundo congela (escolhida) | Legível, barata, usa a pose gravada do modelo visível | O inimigo não "desfaz" o golpe |
| O mundo inteiro volta | Mais espetacular | Exige gravar IA, Animator, mortes e ondas; qualquer sistema novo teria de saber voltar |
| Voltar a um ponto salvo ao morrer | Simples | É um checkpoint comum, sem decisão no meio da luta |

## Partes

### 1. Retrocesso (tecla R)

- Grava até 4 s de posição, rotação, vida e pose do modelo visível (30 amostras por segundo de jogo).
- Segurando R o mundo congela e o player refaz o caminho de trás para frente a 2,5x, recuperando a vida que tinha em cada ponto. Soltar para onde está.
- Gasta carga: 25 por segundo gravado, máximo 100, começa em 50. Acertar enche (25% do dano causado) e a esquiva perfeita dá 20.
- Caído sem vida, com carga de pelo menos 25, R desfaz a morte. É o que separa perder de continuar.
- A vida nunca diminui ao voltar: vale o maior valor entre o atual e o gravado.
- Ao soltar, 0,6 s sem poder apanhar.

### 2. Inimigos que lutam

- Perseguem, param na distância do golpe e rodeiam o player enquanto esperam a vez.
- Vez de atacar: no máximo 2 atacam ao mesmo tempo (3 a partir da onda 6). Os outros rodeiam.
- Três tipos, distinguíveis pelo tamanho e pela cor:

| Tipo | Vida | Dano | Velocidade | O que muda na luta |
|---|---|---|---|---|
| Comum | 90 | 12 | 4,8 m/s | base |
| Ágil | 55 | 9 | 6,4 m/s | aviso curto (0,45 s), ataca mais |
| Bruto | 240 | 28 | 3,6 m/s | aviso longo (0,95 s); golpe leve não interrompe, só pesado, lançador ou queda |

- Os dois bonecos de sparring da cena continuam parados, para treino.

### 3. Arena

- Um marco luminoso perto do ponto inicial: F começa.
- Ondas sem fim, com orçamento que cresce (`2 + onda`, Comum 1, Ágil 2, Bruto 3; Ágil entra na onda 2, Bruto na 3), até 6 vivos por vez.
- Entre ondas: 4 s e 30% de vida.
- Morrer sem usar o retrocesso encerra: tela com onda, inimigos, maior combo e recorde (guardado).
- Fora da arena, morrer continua levantando o player como hoje.

### 4. Pausa e opções

- Esc pausa. Continuar, recomeçar, opções (sensibilidade, volume, tremor da câmera, efeito de velocidade, tela cheia) e sair.
- "Efeito de velocidade" reduz campo de visão, rastros e vibração da disparada, para quem enjoa.
- A lista de controles sai da tela do jogo e vai para a pausa.

### 5. Leitura da luta

- Seta na borda da tela para inimigo que vai atacar fora da visão.

## Fora desta etapa

Controle (gamepad), aparar golpes, inimigo à distância, chefe, progressão de personagem e áudio gravado.

## O que seria um fracasso

- O retrocesso deixar o player preso, invencível ou com o jogo congelado.
- Inimigos atacando todos juntos, sem espaço para responder.
- Qualquer mudança no treino livre que já existe.
