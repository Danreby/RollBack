using MotionMatching;
using UnityEngine;

// Como a arma é levada na corrida
public enum CarryStyle
{
    None,       // a pose armada do banco
    Free,       // uma lâmina leve em cada mão: os dois braços correm soltos
    OneHand,    // em uma mão, com o punho à frente do peito e a lâmina recostada para trás, por cima do ombro
    Shoulder,   // apoiada no ombro direito, com a lâmina para trás
    Pair        // uma arma longa em cada mão: os braços balançam menos e as pontas vão à frente, longe do rosto
}

// Corrida com a arma na mão. As pernas vêm do Motion Matching; daqui saem os braços: o esquerdo e o tronco correm como na
// corrida desarmada, no mesmo ponto da passada, e o direito leva a arma como o peso dela pede, balançando pouco.
public sealed class WeaponCarry
{
    // Direções no espaço do personagem (x para fora do corpo, à direita), com o tronco em pé
    private struct Hold
    {
        public Vector3 upper, fore, blade;
        public float armSwing, bladeSwing;      // quanto do balanço do braço livre passa para o braço e para a lâmina
        public float bladeLean;                 // quanto da inclinação do tronco a lâmina acompanha
    }

    // Médias da corrida e da disparada gravadas com espada (1Hand_Up_Run e 1Hand_Up_Sprint, da DoubleL)
    private static readonly Hold OneHandRun = new Hold
    {
        upper = new Vector3(0.563f, -0.613f, 0.553f), fore = new Vector3(-0.203f, 0.729f, 0.654f), blade = new Vector3(-0.071f, 0.046f, -0.996f),
        armSwing = 0.26f, bladeSwing = 0.2f, bladeLean = 1f
    };
    private static readonly Hold OneHandSprint = new Hold
    {
        upper = new Vector3(0.563f, -0.584f, 0.585f), fore = new Vector3(-0.260f, 0.724f, 0.639f), blade = new Vector3(-0.033f, 0.042f, -0.999f),
        armSwing = 0.18f, bladeSwing = 0.14f, bladeLean = 1f
    };
    private static readonly Hold ShoulderRun = new Hold
    {
        upper = new Vector3(0.36f, -0.86f, 0.34f), fore = new Vector3(-0.10f, 0.72f, 0.62f), blade = new Vector3(0.16f, 0.42f, -0.90f),
        armSwing = 0.13f, bladeSwing = 0.05f, bladeLean = 0.22f
    };
    private static readonly Hold ShoulderSprint = new Hold
    {
        upper = new Vector3(0.38f, -0.84f, 0.36f), fore = new Vector3(-0.08f, 0.76f, 0.60f), blade = new Vector3(0.18f, 0.30f, -0.94f),
        armSwing = 0.10f, bladeSwing = 0.05f, bladeLean = 0.22f
    };

    private readonly MotionDatabase db;
    private readonly bool[] torso, leftArm, rightArm;
    private readonly int chest, clavicle, upper, fore, hand, leftHand;
    private readonly Quaternion chestRest, upperRest, handRest;     // parado, desarmado
    private readonly Vector3 foreAxis, handAxis;
    private readonly float[] meanSwing;                             // por trecho, em graus (NaN = ainda não calculado)
    private readonly Quaternion[][] meanPose;                       // por trecho: a pose média dos braços (armas em par)

    private const float MaxSwingSpeed = 700f;   // graus por segundo
    private const float PairSwing = 0.55f;      // quanto do balanço solto os braços fazem com uma arma longa em cada mão
    private const float PairTilt  = 24f;        // graus que a ponta vai para a frente
    private float armSwing = float.NaN;
    private readonly SidedBlend blend;

    public bool IsValid { get; }

    public WeaponCarry(MotionDatabase db, bool[] upperBody, bool[] leftArm, bool[] rightArm)
    {
        this.db       = db;
        this.leftArm  = leftArm;
        this.rightArm = rightArm;
        blend    = new SidedBlend(db.BoneCount);
        clavicle = db.FindBone("B_R_Clavicle");
        upper    = db.FindBone("B_R_UpperArm");
        fore     = db.FindBone("B_R_Forearm");
        hand     = db.FindBone("B_R_Hand");
        leftHand = db.FindBone("B_L_Hand");
        IsValid  = clavicle > 0 && upper > 0 && fore > 0 && hand > 0 && leftHand > 0;
        if (!IsValid)
            return;
        chest = db.BoneParents[clavicle];
        torso = new bool[db.BoneCount];
        for (int i = 1; i < db.BoneCount; i++)
            torso[i] = upperBody[i] && !leftArm[i] && !rightArm[i];
        foreAxis  = ToVector(db.BindLocalPositions[fore]).normalized;
        handAxis  = ToVector(db.BindLocalPositions[hand]).normalized;
        chestRest = Global(db.Rotations, 0, chest);
        upperRest = Global(db.Rotations, 0, upper);
        handRest  = ToQuaternion(db.Rotations[hand]);
        meanSwing = new float[db.RangeCount];
        for (int r = 0; r < meanSwing.Length; r++)
            meanSwing[r] = float.NaN;
        meanPose = new Quaternion[db.RangeCount][];
    }

    // A arma vai num lugar certo do corpo, em vez de correr solta com os braços
    public static bool IsHeld(CarryStyle style) => style == CarryStyle.OneHand || style == CarryStyle.Shoulder;

    // weight: braço da arma; free: braço esquerdo e tronco. bladeInHand: rumo da lâmina no espaço do osso da mão (e o da segunda, na esquerda)
    public void Apply(MotionPose pose, CarryStyle style, Vector3 bladeInHand, Vector3 offhandInHand, float speed, float sprint, float weight, float free, float dt)
    {
        if (!IsValid || style == CarryStyle.None || (weight <= 0f && free <= 0f))
            return;
        if (!blend.Begin())
            armSwing = float.NaN;
        int range = UnarmedRange(speed);
        if (range < 0)
            return;
        FindFrame(pose, range, out int rowA, out int rowB, out float t);

        for (int i = 1; i < db.BoneCount; i++)
        {
            bool loose = leftArm[i] || (!IsHeld(style) && rightArm[i] && !IsFinger(i));
            float w    = loose ? free : torso[i] ? free * 0.9f : 0f;
            if (w <= 0f)
                continue;
            Quaternion arms = Quaternion.Slerp(ToQuaternion(db.Rotations[rowA + i]), ToQuaternion(db.Rotations[rowB + i]), t);
            if (loose && style == CarryStyle.Pair)
            {
                arms = Quaternion.Slerp(MeanPose(range)[i], arms, PairSwing);
                if (i == hand || i == leftHand)
                    arms = TiltBlade(arms, i == hand ? bladeInHand : offhandInHand, ToVector(db.BindLocalPositions[i]).normalized);
            }
            pose.Rotations[i] = Blend(i, pose.Rotations[i], arms, w);
        }
        if (!IsHeld(style) || weight <= 0f)
        {
            armSwing = float.NaN;
            return;
        }

        Hold run  = style == CarryStyle.Shoulder ? ShoulderRun : OneHandRun;
        Hold fast = style == CarryStyle.Shoulder ? ShoulderSprint : OneHandSprint;
        // O braço acompanha a passada pelo balanço que o braço direito teria solto
        float swing = Mathf.Lerp(Swing(rowA), Swing(rowB), t) - MeanSwing(range);
        // No ar não há passada e o quadro mais parecido troca de repente: o braço não acompanha esse salto
        if (!float.IsNaN(armSwing))
            swing = Mathf.MoveTowards(armSwing, swing, MaxSwingSpeed * dt);
        armSwing = swing;
        Quaternion body = Global(pose.Rotations, 0, chest);
        Quaternion lean = body * Quaternion.Inverse(chestRest);
        // A arma pesada segue só um pouco da inclinação do tronco
        Quaternion bladeLean = Quaternion.Slerp(Quaternion.identity, lean, run.bladeLean);
        Quaternion armTurn   = lean * Quaternion.AngleAxis(-swing * Mathf.Lerp(run.armSwing, fast.armSwing, sprint), Vector3.right);
        Quaternion bladeTurn = bladeLean * Quaternion.AngleAxis(-swing * Mathf.Lerp(run.bladeSwing, fast.bladeSwing, sprint), Vector3.right);
        Vector3 upperWay = armTurn * Vector3.Slerp(run.upper.normalized, fast.upper.normalized, sprint);
        Vector3 foreWay  = armTurn * Vector3.Slerp(run.fore.normalized, fast.fore.normalized, sprint);
        Vector3 bladeWay = bladeTurn * Vector3.Slerp(run.blade.normalized, fast.blade.normalized, sprint);

        Quaternion shoulder = body * Quaternion.Slerp(ToQuaternion(db.Rotations[rowA + clavicle]), ToQuaternion(db.Rotations[clavicle]), 0.6f);
        Quaternion arm      = lean * upperRest;
        arm = Quaternion.FromToRotation(arm * foreAxis, upperWay) * arm;
        // Punho o mais reto possível: a mão se orienta pela lâmina, e o antebraço gira com ela
        Vector3 armInHand = Quaternion.Inverse(handRest) * handAxis;
        Quaternion grip   = Quaternion.LookRotation(bladeWay, foreWay) * Quaternion.Inverse(Quaternion.LookRotation(bladeInHand, armInHand));
        Quaternion lower  = grip * Quaternion.Inverse(handRest);
        lower = Quaternion.FromToRotation(lower * handAxis, foreWay) * lower;

        pose.Rotations[clavicle] = Blend(clavicle, pose.Rotations[clavicle], Quaternion.Inverse(body) * shoulder, weight);
        pose.Rotations[upper]    = Blend(upper, pose.Rotations[upper], Quaternion.Inverse(shoulder) * arm, weight);
        pose.Rotations[fore]     = Blend(fore, pose.Rotations[fore], Quaternion.Inverse(arm) * lower, weight);
        pose.Rotations[hand]     = Blend(hand, pose.Rotations[hand], Quaternion.Inverse(lower) * grip, weight);
    }

    // Vira o punho até a ponta ir mais para o lado para onde o antebraço aponta
    private static Quaternion TiltBlade(Quaternion wrist, Vector3 blade, Vector3 forearm)
    {
        Vector3 axis = Vector3.Cross(blade, Quaternion.Inverse(wrist) * forearm);
        return axis.sqrMagnitude > 1e-4f ? wrist * Quaternion.AngleAxis(PairTilt, axis.normalized) : wrist;
    }

    private Quaternion[] MeanPose(int range)
    {
        if (meanPose[range] != null)
            return meanPose[range];
        var mean = new Quaternion[db.BoneCount];
        for (int i = 1; i < db.BoneCount; i++)
        {
            if (!leftArm[i] && !rightArm[i])
                continue;
            Quaternion first = ToQuaternion(db.Rotations[db.RangeStart[range] * db.BoneCount + i]);
            Vector4 sum = Vector4.zero;
            for (int f = db.RangeStart[range]; f < db.RangeStop[range]; f++)
            {
                Quaternion q = ToQuaternion(db.Rotations[f * db.BoneCount + i]);
                sum += new Vector4(q.x, q.y, q.z, q.w) * (Quaternion.Dot(first, q) < 0f ? -1f : 1f);
            }
            sum.Normalize();
            mean[i] = new Quaternion(sum.x, sum.y, sum.z, sum.w);
        }
        return meanPose[range] = mean;
    }

    private bool IsFinger(int bone) => bone != clavicle && bone != upper && bone != fore && bone != hand;

    private int UnarmedRange(float speed)
    {
        int range  = -1;
        float best = float.MaxValue;
        for (int r = 0; r < db.RangeCount; r++)
        {
            float off = Mathf.Abs(db.RangeSpeed[r] - speed);
            if (db.RangeStance[r] != 0 || db.RangeKind[r] == MotionDatabase.StrafeKind || off >= best)
                continue;
            best  = off;
            range = r;
        }
        return range;
    }

    // Ponto da passada desarmada em que as pernas estão como agora, com a fração entre dois quadros
    private void FindFrame(MotionPose pose, int range, out int rowA, out int rowB, out float t)
    {
        int start = db.RangeStart[range], length = db.RangeStop[range] - start, found = 0;
        float best = float.MaxValue;
        for (int f = 0; f < length; f++)
        {
            float cost = LegCost(pose, start + f);
            if (cost < best)
            {
                best  = cost;
                found = f;
            }
        }
        float before = LegCost(pose, start + (found + length - 1) % length), after = LegCost(pose, start + (found + 1) % length);
        float curve  = before + after - 2f * best;
        float shift  = curve > 1e-6f ? Mathf.Clamp(0.5f * (before - after) / curve, -0.5f, 0.5f) : 0f;
        int first    = shift < 0f ? (found + length - 1) % length : found;
        t    = shift < 0f ? 1f + shift : shift;
        rowA = (start + first) * db.BoneCount;
        rowB = (start + (first + 1) % length) * db.BoneCount;
    }

    private float LegCost(MotionPose pose, int frame)
    {
        int row = frame * db.BoneCount;
        return Off(pose, row, db.LeftUpperLeg) + Off(pose, row, db.RightUpperLeg) + 0.5f * (Off(pose, row, db.LeftLowerLeg) + Off(pose, row, db.RightLowerLeg));
    }

    private float Off(MotionPose pose, int row, int bone)
    {
        float dot = Quaternion.Dot(ToQuaternion(pose.Rotations[bone]), ToQuaternion(db.Rotations[row + bone]));
        return 1f - dot * dot;
    }

    // Ângulo (graus) do braço direito para a frente da vertical, na corrida desarmada
    private float Swing(int row)
    {
        Vector3 way = Global(db.Rotations, row, upper) * foreAxis;
        return Mathf.Atan2(way.z, Mathf.Max(0.05f, -way.y)) * Mathf.Rad2Deg;
    }

    private float MeanSwing(int range)
    {
        if (!float.IsNaN(meanSwing[range]))
            return meanSwing[range];
        float sum = 0f;
        for (int f = db.RangeStart[range]; f < db.RangeStop[range]; f++)
            sum += Swing(f * db.BoneCount);
        return meanSwing[range] = sum / Mathf.Max(1, db.RangeStop[range] - db.RangeStart[range]);
    }

    // Rotação no espaço do personagem (o osso 0 é a raiz de simulação)
    private Quaternion Global(Quat[] rotations, int row, int bone)
    {
        Quaternion q = Quaternion.identity;
        for (int i = bone; i > 0; i = db.BoneParents[i])
            q = ToQuaternion(rotations[row + i]) * q;
        return q;
    }

    private Quat Blend(int bone, Quat from, Quaternion to, float weight)
    {
        Quaternion q = blend.Mix(bone, ToQuaternion(from), to, weight);
        return new Quat(q.x, q.y, q.z, q.w);
    }

    private static Vector3 ToVector(Vec3 v) => new Vector3(v.x, v.y, v.z);
    private static Quaternion ToQuaternion(Quat q) => new Quaternion(q.x, q.y, q.z, q.w);
}
