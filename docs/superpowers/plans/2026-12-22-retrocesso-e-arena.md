# Retrocesso e arena: plano de implementação

**Goal:** dar ao RollBack a mecânica de voltar no tempo e uma partida completa em ondas.

**Architecture:** cada parte é um componente próprio ligado por eventos já existentes (`HitLanded`, `PerfectDodged`, `Died`). O tempo do jogo continua com um dono só, o `HitStop`, que ganha travas nomeadas (pausa, retrocesso, fim de partida). Os inimigos nascem de um prefab gerado a partir do Sparring Dummy da cena.

**Tech Stack:** Unity 6000.0.77f1, URP 17, uGUI, Input Manager clássico.

**Spec:** `docs/superpowers/specs/2026-12-22-retrocesso-e-arena-design.md`

## Global Constraints

- Sem commits. Comentários e textos em português do Brasil.
- Nenhum script altera `Time.timeScale` fora do `HitStop`.
- Os testes existentes continuam passando.

## Review Focus

- R apertado sem carga ou sem histórico: nada acontece, o tempo não trava.
- Pausar durante o retrocesso e voltar: o tempo não fica preso em zero.
- Retroceder depois de um teleporte (queda do mapa): não volta para o buraco.
- Inimigo destruído enquanto tinha a vez de atacar: a vez é devolvida.
- Recomeçar pela pausa: tempo normal e nenhuma trava antiga.

## Tarefas

- [x] **1. Travas de tempo e opções.** `HitStop.SetFrozen(object owner, bool on)` e `HitStop.IsFrozen`; `GameSettings` (sensibilidade, volume, tremor, efeito de velocidade; `PlayerPrefs`). Teste: `FrozenTimeReleasesWithLastOwner`.
- [x] **2. Retrocesso.** `TimeRewind` no player: `Charge`, `IsRewinding`, `CanRewind`, `AddCharge(float)`; `Health.Restore(float)`; `PlayerCombat.ResetAction()`. Testes: `RewindReturnsToPastPositionAndHealth`, `RewindUndoesDeath`, `RewindWithoutChargeDoesNothing`, `TeleportClearsRewindHistory`.
- [x] **3. Inimigos.** Estados de andar no `SparringDummy.controller`; `AttackTokens.TryTake/Release`; `SparringAI.chase`; `TrainingDummy.armored` e `respawns`; `EnemyProfile`. Testes: `ChasingEnemyReachesPlayer`, `OnlyAllowedAttackersAtOnce`, `BruteIgnoresLightHits`, `DestroyedEnemyReturnsToken`.
- [x] **4. Arena.** `ArenaDirector`: `StartArena()`, `Wave`, `Alive`, `State`, `Finished`; prefab `Assets/Prefabs/Inimigo.prefab`. Testes: `ArenaSpawnsAndAdvancesWaves`, `DeathInArenaEndsRun`.
- [x] **5. Pausa e HUD.** `GameMenu` e `MatchHUD`; carga do retrocesso, onda, aviso fora da tela e resultado no HUD. Teste: `PauseStopsAndRestoresTime`.
- [x] **6. Verificação.** Suíte inteira, capturas da arena e das telas, documentação.
