using UnityEngine;

// Tipos compartilhados pelo sistema de combate.

// Tudo que pode levar dano (player, bonecos de treino, futuros inimigos).
public interface IDamageable
{
    bool CanBeHit { get; }
    bool TakeDamage(DamageInfo info);
}

// Alvos que o passo de um golpe pode empurrar: encostado no alvo, o atacante continua o
// movimento da animação e "leva" o alvo junto, em vez de travar com os pés deslizando no lugar.
public interface IPushable
{
    // Desloca o alvo respeitando colisões e devolve o deslocamento que realmente aconteceu.
    Vector3 Push(Vector3 delta);
}

// Alvos que podem ser jogados para o ar e mantidos lá pelos golpes (malabarismo).
public interface IAirborneTarget
{
    bool IsAirborne { get; }
}

// Como o alvo reage ao golpe.
public enum HitReaction
{
    Normal,     // tranco e reação pelo lado do impacto
    Heavy,      // reação forte (finalizadores)
    Launch,     // lançado para o alto (lançador)
    Knockback,  // arremessado para trás e cai
    Slam,       // jogado contra o chão (golpe de queda / finalizador aéreo)
}

// Arma em cada mão: qual das duas acerta
public enum StrikeHand { Both, Right, Left }

public struct DamageInfo
{
    public float amount;
    public Vector3 point;      // ponto de contato, em coordenadas de mundo
    public Vector3 direction;  // direção horizontal do golpe (do atacante para o alvo)
    public float knockback;    // distância do empurrão, em metros
    public bool heavy;         // golpe forte (finalizador): reação e feedback maiores
    public HitReaction reaction;
    public float launchHeight; // Launch: altura (m) que o alvo sobe; no ar: quanto o golpe o mantém subindo
    public bool airborneHit;   // golpe dado no ar: mantém o alvo flutuando
    public bool unblockable;   // golpe vermelho: guarda e aparo não seguram, só a esquiva
    public float postureDamage; // quanto tira da postura do alvo (0 = calculado pelo dano)
    public float guardCost;    // quanto pesa na guarda de quem bloqueia (0 = normal; golpe azul custa mais)
    public bool blocked;       // passou pela guarda: dano já reduzido e sem reação de corpo (PlayerDefense)
    public GameObject source;
}

// Um golpe. Os tempos são normalizados (0 = início do clipe, 1 = fim), então continuam
// corretos mesmo se a velocidade do golpe mudar.
// Movimento sem golpe (esquiva, queda, levantada) que uma arma pode ter só dela
[System.Serializable]
public class MoveClip
{
    public string state;
    public AnimationClip clip;
    public float speed = 1f;
    public float rootMotionScale = 1f;
    [Tooltip("Trecho (0 a 1) invencível")]
    public Vector2 invulnerability;

    public bool IsUsable => clip != null && !string.IsNullOrEmpty(state);
    public float Duration => clip != null ? clip.length / Mathf.Max(0.05f, speed) : 0f;
}

[System.Serializable]
public class AttackData
{
    public string name = "Golpe";

    [Tooltip("Nome do estado no Animator Controller")]
    public string stateName;
    [Tooltip("Clipe do estado (usado para saber a duração)")]
    public AnimationClip clip;
    [Tooltip("Multiplicador de velocidade da animação")]
    public float speed = 1f;

    public float damage = 10f;
    [Tooltip("Janelas de acerto (x = início, y = fim). Cada janela pode acertar o mesmo alvo uma vez")]
    public Vector2[] hitWindows = { new Vector2(0.3f, 0.5f) };
    [Tooltip("Sem arma: osso que acerta (mão/pé)")]
    public HumanBodyBones hitBone = HumanBodyBones.RightHand;
    [Tooltip("Uma arma em cada mão: qual delas acerta e solta rastro")]
    public StrikeHand strikeHand;

    [Tooltip("A partir daqui o próximo golpe pode começar, se houver clique no buffer")]
    [Range(0f, 1f)] public float comboTime = 0.6f;
    [Tooltip("Encadeado em outro golpe, a animação entra por aqui: pula o começo do clipe, que volta à guarda")]
    [Range(0f, 1f)] public float chainStart;
    [Tooltip("Solto (sem vir de outro golpe), a animação entra por aqui: pula o instante parado do começo de alguns clipes")]
    [Range(0f, 1f)] public float freeStart;
    [Tooltip("Trocando de botão depois deste golpe: qual golpe da outra sequência continua a pose dele (1 = primeiro, 0 = o do mesmo ponto)")]
    public int branchTo;
    [Tooltip("Ponto em que o golpe de branchTo entra")]
    [Range(0f, 1f)] public float branchStart;
    [Tooltip("A partir daqui andar, pular ou esquivar cancela o golpe")]
    [Range(0f, 1f)] public float recoveryTime = 0.8f;
    [Tooltip("Aqui o golpe termina e o personagem volta para a locomoção")]
    [Range(0f, 1f)] public float endTime = 0.95f;

    [Tooltip("Animação de recuperação tocada quando a sequência para neste golpe (estado do Animator; vazio = volta direto para a locomoção)")]
    public string recoveryState;
    public AnimationClip recoveryClip;

    [Tooltip("Escala do deslocamento da animação (root motion). 0 = golpe parado")]
    public float rootMotionScale = 1f;
    [Tooltip("Quanto a animação anda para frente do início ao fim, em unidades humanoides (curva RootT; a Unity multiplica pela escala do avatar). Com alvo, o passo é encurtado para o golpe terminar na distância ideal em vez de atropelar o alvo. 0 = não ajusta")]
    public float rootTravel;
    [Tooltip("Velocidade (m/s) com que o personagem segue avançando durante o golpe, para animações que não se deslocam sozinhas (ex.: ataque em corrida)")]
    public float carrySpeed;
    [Tooltip("Golpe com as duas mãos na arma: a mão esquerda é encaixada no cabo")]
    public bool twoHanded;
    [Tooltip("Empurrão aplicado no alvo, em metros")]
    public float knockback = 0.4f;
    [Tooltip("Finalizador: mais hit stop, tremor de câmera e reação forte no alvo")]
    public bool heavy;
    public HitReaction reaction = HitReaction.Normal;
    [Tooltip("Lançador: altura (m) que o alvo sobe. Golpes aéreos: impulso para cima que mantém o alvo no ar")]
    public float launchHeight;
    public float transitionDuration = 0.1f;
    [Tooltip("Golpe carregado: ponto da animação em que a preparação espera o botão soltar (0 = 60% do caminho até o corte)")]
    [Range(0f, 1f)] public float chargeHoldTime;
    [Tooltip("Ritmo: velocidade relativa na preparação (x), no corte (y) e depois dele (z). (1, 1, 1) = como no clipe. " +
             "A duração total muda pouco: ver AttackRhythm")]
    public Vector3 rhythm = Vector3.one;

    [Header("Ar")]
    [Tooltip("Sobe junto com a animação (deslocamento vertical do root motion), ex.: lançador")]
    public bool verticalRootMotion;
    [Tooltip("Golpe aéreo: a gravidade fica fraca enquanto ele dura (o personagem 'flutua' no combo)")]
    [Range(0f, 1f)] public float airGravityScale = 1f;
    [Tooltip("Golpe de queda: a animação congela aqui enquanto o personagem despenca (0 = não é golpe de queda)")]
    [Range(0f, 1f)] public float slamHoldTime;
    [Tooltip("Golpe de queda: ponto da animação em que ela continua ao tocar o chão (impacto)")]
    [Range(0f, 1f)] public float slamImpactTime;
    [Tooltip("Golpe de queda: raio da onda de choque ao tocar o chão")]
    public float slamRadius;

    public float Duration => clip != null ? clip.length / Mathf.Max(0.05f, speed) : 0.8f;
    public bool IsSlam => slamHoldTime > 0f;

    public float LastHitWindowEnd
    {
        get
        {
            float end = 0f;
            if (hitWindows != null)
                foreach (Vector2 w in hitWindows) end = Mathf.Max(end, w.y);
            return end;
        }
    }

    public float FirstHitWindowStart
    {
        get
        {
            if (hitWindows == null || hitWindows.Length == 0)
                return 0.25f;
            float start = 1f;
            foreach (Vector2 w in hitWindows) start = Mathf.Min(start, w.x);
            return start;
        }
    }
}
