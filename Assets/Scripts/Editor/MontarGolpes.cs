using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

// Transforma Tools/AnimationImport/golpes.json (gerado por movesets.py) em assets: conjuntos das armas e dos
// inimigos, estados dos Animators, camada do tronco, componentes do player e do inimigo. Pode rodar de novo:
// o que já existe é atualizado no lugar, sem trocar de GUID.
public static class MontarGolpes
{
    private const string Data      = "Tools/AnimationImport/golpes.json";
    private const string Movesets  = "Assets/Weapons/Movesets";
    private const string Enemies   = "Assets/Weapons/Inimigos";
    private const string Baked     = "Assets/Animations/Golpes";
    private const string Eejanai   = "Assets/EEJANAI_Team/FreeSwordAnimations/Animations/";
    private const string Q         = "Assets/Animations/Quaternius/";
    private const string DoubleL   = "Assets/DoubleL/FBX Unity/One Hand Up/Movement/";
    private const string BackStep  = "Assets/DoubleL/FBX Unity/One Hand Up/Jump/1Hand_Up_Jump_B.fbx";
    private const string Sparring  = "Assets/Animations/SparringDummy.controller";
    private const string Training  = "Assets/Animations/TrainingDummy.controller";
    private const string EnemyPrefab = "Assets/Prefabs/Inimigo.prefab";
    private const string Scene     = "Assets/Scenes/prototype.unity";
    private const float DrawSpeed  = 1.7f;

    // ---- golpes.json ----

    [Serializable] private class Book { public Set[] movesets; public Enemy[] enemies; }

    [Serializable] private class Set
    {
        public string asset, displayName;
        public int stance;
        public float pose, attackRange, idealDistance, hitArcRange, guardDamage, guardEnergy, guardExtraAngle;
        public string guardState, blockState, parryState;
        public Plain dodge, dodgeBack, knockdown, getUp;
        public Named[] stances;
        public Blow[] light, heavy, delayed, air;
        public Blow launcher, slam, dive, dash, dashAlternate, stinger, charged, counter, finisher, slide, wall;
    }

    [Serializable] private class Blow
    {
        public string name, state, clip, recoveryState, recoveryClip;
        public float speed, damage, comboTime, chainStart, freeStart, branchStart, recoveryTime, endTime, rootMotionScale, rootTravel, carrySpeed;
        public float knockback, launchHeight, transition, airGravityScale, slamHoldTime, slamImpactTime, slamRadius;
        public Vector2[] windows;
        public int hitBone, reaction, branchTo, strikeHand;
        public bool twoHanded, heavy, verticalRootMotion;
        public Vector3 rhythm;
    }

    [Serializable] private class Named { public string state, clip; }
    [Serializable] private class Plain { public string state, clip; public float speed, rootMotionScale; public Vector2 invulnerability; }

    [Serializable] private class Strike
    {
        public string name, state, clip;
        public Vector2 window;
        public float speed, damage, approach;
        public int kind;
        public bool chained;
        public float weight;
        public string glint;
        public Vector3 rhythm;
    }

    [Serializable] private class Enemy
    {
        public string asset, moveState;
        public Strike[] attacks;
        public Named[] guards, hitFront, hitHeavy, deaths;
        public Named hitBack, hitLeft, hitRight, shrug, stunned, getUp, retreat;
        public bool showShield;
        public float weaponScale;
    }

    // ---- Montagem ----

    [MenuItem("Tools/RollBack/Montar golpes")]
    public static void Montar()
    {
        var book = JsonUtility.FromJson<Book>(File.ReadAllText(Data));
        BakeFlatClips();

        var player = Montagem.Controle();
        Montagem.CamadaDoTronco(player);
        foreach (Set set in book.movesets)
            BuildMoveset(set, player);
        BuildUpperBody(book, player);
        Montagem.Estado(player, "DodgeBack", Load(BackStep));
        Montagem.Estado(player, "P-Crawl", Load(DoubleL + "Crouch/Base/1Hand_Up_Crouch_F.fbx"), "ParkourSpeed");
        Montagem.Estado(player, "P-CrawlIdle", Load(DoubleL + "Crouch/Idle/Idle/1Hand_Up_Crouch_Idle_1.fbx"), "ParkourSpeed");
        Montagem.Salvar(player);

        BuildEnemies(book);
        BuildScene(book);
        AssetDatabase.SaveAssets();
        Debug.Log($"MEDIR golpes: {book.movesets.Length} armas, {book.enemies.Length} inimigos, "
                  + $"{player.layers[0].stateMachine.states.Length} estados no player, "
                  + $"{Montagem.Controle(Sparring).layers[0].stateMachine.states.Length} no sparring");
    }

    private static AnimationClip Load(string path)
    {
        AnimationClip clip = string.IsNullOrEmpty(path) ? null : Montagem.Clipe(path);
        if (clip == null && !string.IsNullOrEmpty(path))
            Debug.LogError("MEDIR clipe não encontrado: " + path);
        return clip;
    }

    private static T Asset<T>(string folder, string name) where T : ScriptableObject
    {
        Folder(folder);
        string path = $"{folder}/{name}.asset";
        var asset = AssetDatabase.LoadAssetAtPath<T>(path);
        if (asset != null)
            return asset;
        asset = ScriptableObject.CreateInstance<T>();
        AssetDatabase.CreateAsset(asset, path);
        return asset;
    }

    private static void Folder(string folder)
    {
        if (!AssetDatabase.IsValidFolder(folder))
            AssetDatabase.CreateFolder(Path.GetDirectoryName(folder).Replace('\\', '/'), Path.GetFileName(folder));
    }

    // ---- Clipes derivados ----

    // slash5 e slash9 sobem até 5 m dentro da própria pose. No jogo quem sobe e cai é o personagem (o golpe
    // de queda mergulha, o combo aéreo flutua): a cópia fica com o quadril na altura de quem está em pé.
    private static void BakeFlatClips()
    {
        Folder(Baked);
        Flatten(Eejanai + "slash2.anim", Baked + "/slash2-aereo.anim");
        Flatten(Eejanai + "slash5.anim", Baked + "/slash5-queda.anim");
        Flatten(Eejanai + "slash9.anim", Baked + "/slash9-aereo.anim");
    }

    private static void Flatten(string source, string target)
    {
        AnimationClip original = Load(source);
        if (original == null)
            return;
        var clip = Object.Instantiate(original);
        clip.name = Path.GetFileNameWithoutExtension(target);
        var root = EditorCurveBinding.FloatCurve("", typeof(Animator), "RootT.y");
        AnimationCurve height = AnimationUtility.GetEditorCurve(original, root);
        if (height == null)
        {
            Debug.LogError("MEDIR sem RootT.y em " + source);
            return;
        }
        // Em unidades humanoides o quadril de pé fica perto de 1; agachar (menos que isso) continua valendo
        const float standing = 0.95f;
        int frames = Mathf.CeilToInt(original.length * 60f);
        float Lift(float t) => Mathf.Max(0f, height.Evaluate(t) - standing);
        // Só a altura do corpo: as metas de pé e mão são relativas a ele
        var keys = new Keyframe[frames + 1];
        for (int i = 0; i <= frames; i++)
        {
            float t = original.length * i / frames;
            keys[i] = new Keyframe(t, height.Evaluate(t) - Lift(t));
        }
        var flat = new AnimationCurve(keys);
        for (int i = 0; i <= frames; i++)
            flat.SmoothTangents(i, 0f);
        AnimationUtility.SetEditorCurve(clip, root, flat);
        AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(original);
        settings.loopTime = false;
        AnimationUtility.SetAnimationClipSettings(clip, settings);

        var existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(target);
        if (existing == null)
            AssetDatabase.CreateAsset(clip, target);
        else
        {
            EditorUtility.CopySerialized(clip, existing);
            EditorUtility.SetDirty(existing);
            Object.DestroyImmediate(clip);
        }
    }

    // ---- Armas ----

    private static void BuildMoveset(Set set, AnimatorController player)
    {
        var asset = Asset<WeaponMoveset>(Movesets, set.asset);
        asset.displayName     = set.displayName;
        asset.locomotionStance = set.stance;
        asset.animatorPose    = set.pose;
        asset.attackRange     = set.attackRange;
        asset.idealDistance   = set.idealDistance;
        asset.hitArcRange     = set.hitArcRange;
        asset.guardState      = set.guardState;
        asset.blockState      = set.blockState;
        asset.parryState      = set.parryState;
        asset.guardDamage     = set.guardDamage;
        asset.guardEnergy     = set.guardEnergy;
        asset.guardExtraAngle = set.guardExtraAngle;
        asset.dodge           = Move(set.dodge, player);
        asset.dodgeBack       = Move(set.dodgeBack, player);
        asset.knockdown       = Move(set.knockdown, player);
        asset.getUp           = Move(set.getUp, player);
        asset.combatIdleState = set.stances[0].state;
        asset.alertState      = set.stances[1].state;
        asset.tiredState      = set.stances[2].state;
        asset.lightCombo      = Attacks(set.light, player);
        asset.heavyCombo      = Attacks(set.heavy, player);
        asset.delayedCombo    = Attacks(set.delayed, player);
        asset.airCombo        = Attacks(set.air, player);
        asset.launcher        = Attack(set.launcher, player);
        asset.slam            = Attack(set.slam, player);
        asset.dive            = Attack(set.dive, player);
        asset.dashAttack      = Attack(set.dash, player);
        asset.dashAttackAlternate = Attack(set.dashAlternate, player);
        asset.stinger         = Attack(set.stinger, player);
        asset.charged         = Attack(set.charged, player);
        asset.counter         = Attack(set.counter, player);
        asset.finisher        = Attack(set.finisher, player);
        asset.slideAttack     = Attack(set.slide, player);
        asset.wallAttack      = Attack(set.wall, player);
        EditorUtility.SetDirty(asset);
    }

    private static MoveClip Move(Plain p, AnimatorController player)
    {
        var move = new MoveClip { state = "" };
        if (p == null || string.IsNullOrEmpty(p.state))
            return move;
        move = new MoveClip { state = p.state, clip = Load(p.clip), speed = p.speed, rootMotionScale = p.rootMotionScale, invulnerability = p.invulnerability };
        Montagem.Estado(player, p.state, move.clip);
        return move;
    }

    private static AttackData[] Attacks(Blow[] blows, AnimatorController player) => blows.Select(b => Attack(b, player)).ToArray();

    private static AttackData Attack(Blow b, AnimatorController player)
    {
        if (b == null || string.IsNullOrEmpty(b.state))
            return new AttackData { name = "", stateName = "" };
        AnimationClip clip = Load(b.clip);
        Montagem.Estado(player, b.state, clip);
        AnimationClip recovery = Load(b.recoveryClip);
        if (recovery != null)
            Montagem.Estado(player, b.recoveryState, recovery);
        return new AttackData
        {
            name = b.name, stateName = b.state, clip = clip, speed = b.speed, damage = b.damage, hitWindows = b.windows,
            hitBone = (HumanBodyBones)b.hitBone, strikeHand = (StrikeHand)b.strikeHand, comboTime = b.comboTime, chainStart = b.chainStart, freeStart = b.freeStart, branchTo = b.branchTo, branchStart = b.branchStart, recoveryTime = b.recoveryTime,
            endTime = b.endTime, recoveryState = b.recoveryState, recoveryClip = recovery, rootMotionScale = b.rootMotionScale,
            rootTravel = b.rootTravel, carrySpeed = b.carrySpeed, twoHanded = b.twoHanded, knockback = b.knockback, heavy = b.heavy,
            reaction = (HitReaction)b.reaction, launchHeight = b.launchHeight, transitionDuration = b.transition, rhythm = b.rhythm,
            verticalRootMotion = b.verticalRootMotion, airGravityScale = b.airGravityScale, slamHoldTime = b.slamHoldTime,
            slamImpactTime = b.slamImpactTime, slamRadius = b.slamRadius,
        };
    }

    // Posturas paradas e o sacar/guardar, do tronco para cima
    private static void BuildUpperBody(Book book, AnimatorController player)
    {
        foreach (Named stance in book.movesets.SelectMany(m => m.stances))
            Montagem.Estado(player, stance.state, Load(stance.clip), null, Montagem.Tronco);
        Montagem.Estado(player, "Stance-AerialRec", Load(AerialRecover), null, Montagem.Tronco);
        Montagem.Estado(player, "Stance-Aerial", Load(AerialIdle), null, Montagem.Tronco);
        foreach (string name in new[] { "Sheath", "Unsheath" })
        {
            AnimatorState state = Montagem.Estado(player, "Weapon" + name, Load(SheathPath(name)), null, Montagem.Tronco);
            state.speed = DrawSpeed;
        }
    }

    private const string AerialRecover = "Assets/Animations/Quaternius/Q-Sword-Aerial-A-Rec.fbx";
    private const string AerialIdle = "Assets/Animations/Quaternius/Q-Sword-Aerial-Idle.fbx";
    private static string SheathPath(string name) => $"{Montagem.Rpg}2Hand-Sword/RPG-Character@2Hand-Sword-{name}-Back-Unarmed.FBX";

    // ---- Inimigos ----

    // Os Animators dos bonecos não têm o estado de referência que a classe Montagem usa
    private static AnimatorState EnemyState(AnimatorController ctrl, string name, Motion motion)
    {
        AnimatorStateMachine sm = ctrl.layers[0].stateMachine;
        AnimatorState state = sm.states.Select(x => x.state).FirstOrDefault(x => x.name == name);
        if (state == null)
        {
            int k = sm.states.Length;
            state = sm.AddState(name, new Vector3(900 + 260 * (k % 5), 60 * (k / 5), 0));
        }
        state.motion = motion;
        state.writeDefaultValues = sm.states.First(x => x.state.name == "Idle").state.writeDefaultValues;
        return state;
    }

    private static EnemyMoveset.Pose Pose(Named named, params AnimatorController[] controllers)
    {
        if (named == null || string.IsNullOrEmpty(named.state))
            return default;
        AnimationClip clip = Load(named.clip);
        foreach (AnimatorController ctrl in controllers)
            EnemyState(ctrl, named.state, clip);
        return new EnemyMoveset.Pose { state = named.state, clip = clip };
    }

    private static void BuildEnemies(Book book)
    {
        var sparring = Montagem.Controle(Sparring);
        var training = Montagem.Controle(Training);
        foreach (Enemy e in book.enemies)
        {
            EnemyMoveset.Pose One(Named n) => Pose(n, sparring);
            EnemyMoveset.Pose[] Many(Named[] n) => n.Select(One).ToArray();
            var asset = Asset<EnemyMoveset>(Enemies, e.asset);
            asset.profile  = e.asset;
            asset.attacks  = e.attacks.Select(a =>
            {
                AnimationClip clip = Load(a.clip);
                AnimatorState strike = EnemyState(sparring, a.state, clip);
                // O SparringAI arma o golpe devagar e solta em velocidade cheia por este parâmetro
                strike.speedParameterActive = true;
                strike.speedParameter       = "AttackSpeed";
                return new EnemyMoveset.Strike
                {
                    name = a.name, state = a.state, clip = clip, hitWindow = a.window, speed = a.speed, damage = a.damage,
                    kind = (EnemyMoveset.Kind)a.kind, chained = a.chained, rhythm = a.rhythm, weight = a.weight, approach = a.approach,
                    glintBone = string.IsNullOrEmpty(a.glint) ? HumanBodyBones.Hips : (HumanBodyBones)Enum.Parse(typeof(HumanBodyBones), a.glint),
                };
            }).ToArray();
            asset.guards     = Many(e.guards);
            asset.moveState  = e.moveState;
            asset.hitFront   = Many(e.hitFront);
            asset.hitHeavy   = Many(e.hitHeavy);
            asset.deaths     = Many(e.deaths);
            asset.hitBack    = One(e.hitBack);
            asset.hitLeft    = One(e.hitLeft);
            asset.hitRight   = One(e.hitRight);
            asset.shrug      = One(e.shrug);
            asset.retreat    = One(e.retreat);
            asset.stunned    = Pose(e.stunned, sparring, training);
            asset.getUpState = One(e.getUp).state ?? "";
            asset.showShield = e.showShield;
            asset.weaponScale = e.weaponScale;
            string arma = e.asset == "Bruto" ? "Cutelo" : e.asset == "Ágil" ? "Sabre" : null;
            asset.weaponMesh     = arma != null ? MontarMedievais.Malha(arma) : null;
            asset.weaponMaterial = arma != null ? MontarMedievais.Tintas(arma)[0] : null;
            EditorUtility.SetDirty(asset);
        }
        AnimatorState getUp = sparring.layers[0].stateMachine.states.Select(x => x.state).FirstOrDefault(x => x.name == "2H-GetUp");
        if (getUp != null)
            getUp.speed = 1.8f; // 4 s de clipe: um inimigo não pode ficar tanto tempo levantando
        AnimatorState death = sparring.layers[0].stateMachine.states.Select(x => x.state).FirstOrDefault(x => x.name == "Q-Death");
        if (death != null)
            death.speed = 1.4f; // 2,4 s de clipe: o corpo some antes de acabar de cair
        // Rodear e recuar com a espada em guarda
        EnemyState(sparring, "WalkBack", Load(DoubleL + "Walk/Base/1Hand_Up_Walk_A_B.fbx"));
        EnemyState(sparring, "WalkLeft", Load(DoubleL + "Walk/Base/1Hand_Up_Walk_A_F_L90_A.fbx"));
        EnemyState(sparring, "WalkRight", Load(DoubleL + "Walk/Base/1Hand_Up_Walk_A_F_R90_A.fbx"));
        ShieldRun(sparring);
        AirFall(sparring);
        AirFall(training);
        Montagem.Salvar(sparring);
        Montagem.Salvar(training);
    }

    // Começar a cair tem um clipe próprio, que emenda no ciclo da queda
    private static void AirFall(AnimatorController ctrl)
    {
        AnimatorState fall = EnemyState(ctrl, "AirFall", Load(Q + "Q-React-Air-Fall.fbx"));
        AnimatorState loop = EnemyState(ctrl, "AirFallLoop", Load(Q + "Q-React-Air-Fall-Loop.fbx"));
        AnimatorStateTransition next = fall.transitions.FirstOrDefault(t => t.destinationState == loop);
        if (next == null)
            next = fall.AddTransition(loop);
        next.hasExitTime      = true;
        next.exitTime         = 0.85f;
        next.hasFixedDuration = true;
        next.duration         = 0.1f;
    }

    // Correr com o escudo à frente. O SparringAI conta com a passada do trote (6,1 m/s): o clipe do escudo é
    // acelerado ou freado para render o mesmo, e os pés não patinam.
    private static void ShieldRun(AnimatorController ctrl)
    {
        const float walkSpeed = 1.05f, jogSpeed = 6.1f, humanScale = 1f;
        AnimationClip walk = Load(Q + "Q-Walk.fbx"), run = Load(Q + "Q-Shield-Sprint.fbx");
        AnimatorState state = ctrl.layers[0].stateMachine.states.Select(x => x.state).FirstOrDefault(x => x.name == "MoveShield");
        var tree = state != null ? state.motion as BlendTree : null;
        if (tree == null)
        {
            tree = new BlendTree { name = "MoveShield", hideFlags = HideFlags.HideInHierarchy };
            AssetDatabase.AddObjectToAsset(tree, ctrl);
        }
        tree.blendType              = BlendTreeType.Simple1D;
        tree.blendParameter         = "MoveSpeed";
        tree.useAutomaticThresholds = false;
        AnimationClip jog = Load(Q + "Q-Jog.fbx");
        float runSpeed = Mathf.Abs(run.averageSpeed.z) * humanScale, jogClip = Mathf.Abs(jog.averageSpeed.z) * humanScale;
        float pace = runSpeed > 0.1f ? jogClip / runSpeed : 1f;
        tree.children = new[]
        {
            new ChildMotion { motion = walk, threshold = walkSpeed, timeScale = 1f },
            new ChildMotion { motion = run, threshold = jogSpeed, timeScale = pace },
        };
        EnemyState(ctrl, "MoveShield", tree);
        Debug.Log($"MEDIR corrida com escudo {runSpeed:F2} trote {jogClip:F2} ritmo {pace:F2}");
    }

    // ---- Cena e prefab ----

    private static void BuildScene(Book book)
    {
        var scene = EditorSceneManager.OpenScene(Scene);
        // Carregados só agora: abrir uma cena descarrega os assets que ninguém nela usa
        EnemyMoveset[] enemies = book.enemies.Select(e => AssetDatabase.LoadAssetAtPath<EnemyMoveset>($"{Enemies}/{e.asset}.asset")).ToArray();
        var player = Object.FindFirstObjectByType<PlayerCombat>();
        if (!player.TryGetComponent(out WeaponDraw draw))
            draw = player.gameObject.AddComponent<WeaponDraw>();
        draw.sheathClip   = Load(SheathPath("Sheath"));
        draw.unsheathClip = Load(SheathPath("Unsheath"));
        draw.speed        = DrawSpeed;
        draw.airRecoverClip = Load(AerialRecover);
        EditorUtility.SetDirty(draw);
        player.dodgeBackClip = Load(BackStep);
        if (!player.TryGetComponent(out FootGround _))
            player.gameObject.AddComponent<FootGround>();
        if (!player.TryGetComponent(out BodyRoom _))
            player.gameObject.AddComponent<BodyRoom>();
        EditorUtility.SetDirty(player);

        // Bonecos de sparring da cena usam o conjunto comum
        foreach (SparringAI ai in Object.FindObjectsByType<SparringAI>(FindObjectsSortMode.None))
            Dress(ai.gameObject, enemies);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);

        GameObject root = PrefabUtility.LoadPrefabContents(EnemyPrefab);
        Dress(root, enemies);
        PrefabUtility.SaveAsPrefabAsset(root, EnemyPrefab);
        PrefabUtility.UnloadPrefabContents(root);
    }

    // Espada e escudo do prefab: as malhas medievais têm o tamanho do jogo e o esqueleto do inimigo tem escala humana
    private static void Arm(GameObject enemy)
    {
        foreach (MeshRenderer piece in enemy.GetComponentsInChildren<MeshRenderer>(true))
        {
            string mesh = piece.name == "Human_Sword" ? "Espada" : piece.name == "Human_Shield" ? "Broquel" : null;
            if (mesh == null)
                continue;
            piece.GetComponent<MeshFilter>().sharedMesh = MontarMedievais.Malha(mesh);
            piece.sharedMaterial = MontarMedievais.Tintas(mesh)[0];
            piece.transform.localScale = Vector3.one / 1.4f;
            EditorUtility.SetDirty(piece.gameObject);
        }
    }

    private static void Dress(GameObject enemy, EnemyMoveset[] enemies)
    {
        Arm(enemy);
        if (!enemy.TryGetComponent(out EnemyStyle style))
            style = enemy.AddComponent<EnemyStyle>();
        style.movesets = enemies;
        style.fallback = enemies.First(e => e.profile == "Comum");
        if (!enemy.TryGetComponent(out FootGround _))
            enemy.AddComponent<FootGround>();
        if (!enemy.TryGetComponent(out BodyRoom _))
            enemy.AddComponent<BodyRoom>();
        EditorUtility.SetDirty(style);
    }
}
