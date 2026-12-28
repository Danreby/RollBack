# Polimento de combate, animações e visual: plano de implementação

> **For agentic workers:** execução na própria sessão (superpowers:executing-plans). Passos com `- [ ]`.

**Goal:** corrigir os defeitos achados na auditoria do RollBack e deixar combate, animações e imagem estáveis em qualquer taxa de quadros.

**Architecture:** correções pontuais nos componentes existentes, sem reescrever sistemas. A lógica é coberta por testes de Editor que abrem a cena `prototype` em Play Mode; o que é visual é conferido por capturas de tela.

**Tech Stack:** Unity 6000.0.77f1, URP 17.0.4, Test Framework 1.6.0, C#.

**Spec:** o pedido do usuário (analisar, documentar no Obsidian, corrigir tudo, polir, animações corretas) e a auditoria resumida em cada tarefa.

## Global Constraints

- Nenhum commit e nenhum push. Trabalho na branch `polimento/combate-e-animacoes`.
- Código e comentários em português, no estilo dos arquivos atuais; finais de linha CRLF.
- Não trocar a versão da Unity nem adicionar pacotes.
- O combo de chão simplificado da espada (commit 14c5f27) é decisão do usuário e fica como está.

## Review Focus

1. Apanhar no meio do combo aéreo: o player deve cair, não flutuar.
2. FPS baixo (abaixo de 15) ou engasgo: câmera e cabelo não podem explodir.
3. `Time.timeScale` igual a 0: nenhuma posição ou rotação pode virar NaN.
4. Cair do mapa, inclusive no golpe de queda: o player volta ao último chão seguro.
5. Matar um boneco já deitado: ele continua deitado, sem repetir a queda.

## Tarefas

### Task 1: estado do combate
**Files:** `Assets/Scripts/PlayerCombat.cs`, teste `Assets/Tests/Editor/CombatPlayTests.cs`
- [x] Testes: `InvulnerabilityEndsAfterGetUp`, `HitDuringAirComboRestoresGravity` (`GravityScale == 1`), `SlamHitsEachTargetOnce`.
- [x] `Health.Invulnerable` do player calculado num só lugar, todo frame: janela da esquiva, janela pós-dano ou caído.
- [x] `InterruptAction()` devolve `GravityScale` a 1.
- [x] `SlamImpact()` ignora quem está em `hitThisWindow`.
- [x] Aviso "[F] Pegar" montado só quando a arma mais próxima muda.

### Task 2: movimento
**Files:** `Assets/Scripts/ThirdPersonController.cs`
- [x] Testes: `JumpAnimationStartsImmediatelyFromAttackExit`, `CeilingStopsAscent`, `FallingOffMapReturnsToSafeGround`.
- [x] `Jump()` usa `CrossFadeInFixedTime("JumpBegin", 0.08f, 0, 0f)`.
- [x] `CollisionFlags.Above` zera a velocidade de subida.
- [x] `PredictTrajectory` usa a mesma meia-vida que `UpdatePlanarVelocity`.
- [x] `fallRecoveryDistance = 25f`: abaixo do último chão seguro por essa distância, teleporta para ele. `Teleport` limpa pulo, flutuação e queda.

### Task 3: bonecos
**Files:** `Assets/Scripts/TrainingDummy.cs`
- [x] Teste: `KillingDownedDummyKeepsPose`.
- [x] `OnDied` com `Pose.Down` só reinicia o tempo de volta.

### Task 4: independência de FPS
**Files:** `Assets/Scripts/ThirdPersonCamera.cs`, `Assets/unity-chan!/Unity-chan! Model/Scripts/SpringBone.cs`
- [x] Testes: `CameraStaysNearPlayerOnHitches`, `SpringBoneSurvivesZeroDeltaTime`, `SpringBoneMatchesAcrossFrameRates` (30, 60 e 144 FPS).
- [x] Mola do tranco em subpassos de no máximo 1/120 s, com dt limitado a 0,1 s.
- [x] Molas do cabelo em Verlet com correção de tempo, calibrado para 60 FPS; dt zero mantém a pose.

### Task 5: conteúdo da espada
**Files:** `Assets/Weapons/Movesets/Espada.asset`
- [x] Teste: `EveryWeaponHasLauncherAirAndSlam`, `EveryAttackStateExistsWithItsClip`.
- [x] Restaurar `launcher`, `airCombo` e `slam` de `abc1cab`.

### Task 6: HUD, áudio, efeitos e imagem
**Files:** `CombatHUD.cs`, `CombatAudio.cs`, `HitEffects.cs`, `SpeedEffects.cs`, `TargetLock.cs`, `MotionMatchingLocomotion.cs`, `Assets/Main Camera.prefab`, `ProjectSettings/QualitySettings.asset`
- [x] Sem alocação por frame nas barras de vida; barras de bonecos destruídos são removidas.
- [x] Fontes de áudio separadas para golpe, impacto e interface; som quando o player apanha.
- [x] Materiais e texturas criados em runtime são destruídos.
- [x] Puxão do mouse para a esquerda não zera em frame sem movimento.
- [x] Anti-aliasing e oclusão de ambiente escolhidos por medição; VSync continua desligado (na Intel UHD travaria em 30 FPS).

### Task 7: conferência no jogo
- [x] Cada golpe das 5 armas, esquiva, pulo, pulo duplo, dano, queda e levantar, com capturas de tela.
- [x] Ajustar o que as capturas mostrarem e medir tempo de quadro e GC por frame.

### Task 8: documentação
- [x] Notas no Obsidian e índice; README das ferramentas corrigido (a espada não tem mais 7 cortes).
