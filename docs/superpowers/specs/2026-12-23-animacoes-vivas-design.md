# Animações vivas, corrida veloz e combate completo

## Pedido
Melhorar ao máximo todas as animações (parkour, combate e principalmente a corrida no Shift, em que a velocidade tem de aparecer no corpo do boneco), a câmera da corrida, usar todos os golpes já baixados, procurar assets gratuitos e deixar as mecânicas de parkour e combate completas, dinâmicas e naturais. Referências: Devil May Cry e Phantom Blade Zero. Sem commit. O usuário deu permissão total e não quer perguntas.

## O que já se sabe da reclamação
- "Meio duras": o deslize na parede era uma pose parada, os golpes tocam em velocidade constante, o corpo não reage a peso nem pancada.
- Ajustar números em cima de um clipe fraco não convenceu ("ainda não achei bom"). Movimento de fonte real e diferença visível à distância da câmera do jogo contam mais que métricas.

## Referências, em regras do jogo
- Devil May Cry: um botão + direção em relação ao alvo muda o golpe (frente = estocada, trás = lançador); pausa no meio da sequência abre outra sequência; pular em cima do inimigo devolve os golpes aéreos; trocar de arma não quebra a sequência; nota de estilo que premia variedade e cai com o tempo e com dano.
- Phantom Blade Zero: luta em ritmo de filme de kung fu. Atacar, aparar e esquivar se misturam sem ficar preso na animação. Uma energia só paga a guarda e os golpes fortes e volta com golpes leves, aparos e troca de arma. Golpe azul do inimigo: aparar. Golpe vermelho: esquivar. Acertar o tempo leva o personagem para as costas do inimigo. A postura do inimigo quebra e abre a finalização.

## Partes e donos
### Parkour (agente parkour)
Quinas, saltos entre beiradas, barras, deslize controlado e pouso suave já estão escritos; falta corrigir, conferir por imagem e polir todos os clipes `P-*`.

### Golpes (agente golpes)
Todo clipe de combate baixado com papel no jogo, janelas de acerto medidas, ritmo (`AttackRhythm`), posturas de luta, sacar e guardar a arma, conjuntos próprios para os inimigos.

| Clipes | Papel |
|---|---|
| EEJANAI slash1, 8, 3 | sequência leve da Espada, depois de corte e estocada |
| EEJANAI slash4, 7, 2, 6 | sequência pesada da Espada |
| EEJANAI slash5 / slash9 | golpe de queda / final do combo aéreo da Espada |
| EEJANAI battle, deffensive, tired | parado em luta, guarda, vida baixa |
| 2Hand Attack 1 a 11 | sequências da Espada Longa (leve, pesada, com pausa, carregado, contra-ataque) |
| 2Hand GetHit e Knockback, Unarmed idem | reação do player pelo lado do golpe |
| 2Hand Sheath e Unsheath | trocar de arma |
| 2Hand e Unarmed Jump-Flip, 2Hand Land | já ligados: pulo duplo, saída da barra, pouso médio |
| Unarmed L3, R2, Run-Attack-Left | sequência dos punhos completa e investida alternada |
| Unarmed Stunned | inimigo aparado ou com a postura quebrada |
| Kevin Male: 1H L e R, 2H, Polearm, Shield, Damage, Death, Idles | adagas, Espadão, contra-ataque, dano leve, morte na arena, parado em luta |
| Kevin Female | inimigos da arena: Comum, Ágil e Bruto com conjuntos próprios |
| Quaternius UAL2 (`Sword_Block`, `Idle_Shield_*`, `Shield_*`, `Sword_*_Combo`, `Melee_Combo`) | guarda, quebra de guarda, contra-ataques, finalizações |

### Defesa (agente defesa)
- Guarda (V ou botão lateral do mouse): segura golpes pela frente (até 75° para cada lado), dano a 15%, gasta energia. Anda devagar com o tronco em guarda (`MotionMatchingLocomotion.PlayUpperBody`).
- Aparo: guarda apertada até 0,18 s antes do golpe. Sem dano, energia volta, o inimigo perde muita postura e fica aberto por cerca de 1 s.
- Energia do player (0 a 100). Vazia ao bloquear: a guarda quebra.
- Contra-ataque: até 0,9 s depois de um aparo ou esquiva perfeita, o clique leve leva o personagem para as costas do inimigo (passo fantasma, 0,12 s, com rastro) e golpeia com `counter`, 1,5 vez o dano.
- Inimigos: golpe comum (branco discreto), azul (bloqueável, caro, melhor aparar) e vermelho (só esquiva). O clarão sai sempre 0,45 s antes do acerto, com som próprio, para dar para aprender.
- Postura dos inimigos: barra fina sob a vida; volta depois de 3 s sem apanhar. Vazia: atordoado 3,2 s, sem armadura, e aparece "[F] Finalizar".
- Finalização: par de animações alinhado, câmera `ThirdPersonCamera.Frame`, câmera lenta no impacto, invencível durante; mata comuns e Ágeis, tira 60% da vida máxima do Bruto, cura 10% do player.
- Reação do player pelo lado e pelo peso do golpe.
- HUD próprio (`DefenseHUD`): energia sob a vida, postura dos inimigos.

### Ataque (agente ataque)
- Golpes direcionais em relação ao alvo: frente + pesado = `stinger`; trás + pesado = lançador (Q continua).
- Pesado segurado = `charged`, com clarão quando enche. Pausa depois do 2º leve = `delayedCombo`.
- Pular no inimigo: no ar, Espaço perto de um inimigo pisa nele, sobe de novo e devolve golpes aéreos e pulo duplo; também cancela golpe aéreo que acertou.
- Esquiva no ar: Ctrl no ar, uma por pulo, para o lado do direcional.
- Trocar de arma no meio da sequência continua do mesmo ponto na outra arma.
- Estilo (`StyleMeter`, `StyleHUD`): D, C, B, A, S, SS, SSS. Variedade soma, repetição rende cada vez menos, cai com o tempo, dano derruba duas notas. Multiplica os pontos da arena.
- Golpes que saem do parkour: `slideAttack`, `wallAttack`, queda da beirada com `slam` (`ParkourController.YieldedFrom`).
- Sensação de impacto: pausa por peso do golpe, tremida do alvo durante a pausa, corte de luz na direção da lâmina, câmera lenta no último inimigo da onda.

### Corrida e câmera (sessão principal)
Disparada, arrancada, freada e virada, tecido ao vento, câmera, efeitos de velocidade, e as demais animações da locomoção.

### Pulo e queda (sessão principal)
- O quadro do pulo vem da velocidade vertical (`AirPhase`): o corpo estica na saída, recolhe no ponto mais alto e abre para pousar, em qualquer altura.
- `AirRun` mistura o pulo parado com o pulo correndo. Acima de 13 m/s de queda entra `AirFall`, um laço em que braços e pernas procuram equilíbrio.
- Sair de uma beirada no meio de um movimento da corrida cai na hora, sem continuar correndo no vazio.
- Com arma na mão, os braços vêm da corrida armada do banco.
- Clipes em `Assets/Animations/Ar`, gerados por `Tools/AnimationImport/air.py`.

## Limites entre as partes
- `WeaponMoveset` e `AttackData` já têm os campos novos (`stinger`, `charged`, `delayedCombo`, `counter`, `finisher`, `slideAttack`, `wallAttack`, `rhythm`). Golpes preenche os assets; defesa e ataque leem com `IsValid(...)` e caem no golpe comum quando o campo está vazio.
- Estados no Animator: cada parte cria os seus num montador próprio (`Assets/Editor/Montar<Parte>.cs`, com a classe `Montagem`), que pode rodar de novo sem duplicar. Na junção todos rodam em sequência.
- `PlayerCombat.cs` é editado por defesa e ataque em trechos diferentes: mudanças pequenas no arquivo comum, o grosso em arquivos novos.
