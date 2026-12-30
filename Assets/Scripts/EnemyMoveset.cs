using System;
using UnityEngine;

// Conjunto de golpes, guardas, reações e quedas de um tipo de inimigo. Os assets ficam em
// Assets/Weapons/Inimigos e são gerados junto com os das armas (Tools/AnimationImport/movesets.py e o menu
// Tools > RollBack > Montar golpes); as janelas são medidas nos clipes. Quem aplica no inimigo é o EnemyStyle.
[CreateAssetMenu(menuName = "RollBack/Enemy Moveset", fileName = "EnemyMoveset")]
public class EnemyMoveset : ScriptableObject
{
    public enum Kind
    {
        Common, // bloqueia, apara ou esquiva
        Blue,   // bloquear custa caro: melhor aparar
        Red,    // atravessa a guarda: só esquiva
    }

    [Serializable]
    public struct Strike
    {
        public string name;
        [Tooltip("Estado no SparringDummy.controller")]
        public string state;
        public AnimationClip clip;
        [Tooltip("Janela do acerto, em tempo normalizado")]
        public Vector2 hitWindow;
        public float speed;
        [Tooltip("Multiplica o dano do inimigo")]
        public float damage;
        public Kind kind;
        [Tooltip("Emenda no golpe anterior da lista (sequência)")]
        public bool chained;
        [Tooltip("Peso no sorteio (0 = 1)")]
        public float weight;
        [Tooltip("De que osso sai o clarão. Hips = a arma da mão direita")]
        public HumanBodyBones glintBone;
        [Tooltip("Ritmo do golpe (AttackRhythm): preparação, corte e fim")]
        public Vector3 rhythm;
        [Tooltip("Clipe que chega correndo: velocidade (m/s) da passada, para o inimigo avançar enquanto arma o golpe")]
        public float approach;
    }

    [Serializable]
    public struct Pose
    {
        public string state;
        public AnimationClip clip;
    }

    [Tooltip("Nome do perfil da arena (EnemyProfile.name)")]
    public string profile = "Comum";
    [Tooltip("O primeiro é o golpe principal; os outros entram no sorteio")]
    public Strike[] attacks;
    [Tooltip("Guardas: cada inimigo sorteia uma")]
    public Pose[] guards;
    [Tooltip("Correr atrás do player (mistura pelo parâmetro MoveSpeed)")]
    public string moveState = "Move";
    [Tooltip("Salto para trás depois de bater de perto (vazio = fica onde está)")]
    public Pose retreat;

    [Header("Reações")]
    [Tooltip("De frente: revezam a cada golpe")]
    public Pose[] hitFront;
    public Pose hitBack;
    public Pose hitLeft;
    public Pose hitRight;
    [Tooltip("Golpe forte: revezam")]
    public Pose[] hitHeavy;
    [Tooltip("Com armadura, golpe leve: segura com a arma em vez de só piscar (vazio = só pisca)")]
    public Pose shrug;
    [Tooltip("Postura quebrada")]
    public Pose stunned;
    [Tooltip("Quedas ao morrer: cada inimigo sorteia uma")]
    public Pose[] deaths;
    [Tooltip("Estado com que levanta depois de derrubado (vazio = kip-up)")]
    public string getUpState;

    [Header("Aparência")]
    public bool showShield = true;
    [Tooltip("Tamanho da arma em relação à do prefab")]
    public float weaponScale = 1f;
    [Tooltip("Troca a arma do prefab por esta (vazio = a do prefab)")]
    public Mesh weaponMesh;
    public Material weaponMaterial;
}
