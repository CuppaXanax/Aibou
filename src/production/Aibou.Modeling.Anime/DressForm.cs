// Rest landmarks and layered fitting adapted from Anime Pilot models/rig.ts and wrap.ts (MIT).
using System.Numerics;
using static Aibou.Modeling.Forms;

namespace Aibou.Modeling.Anime;

/// <summary>Rest landmarks in metres. Limbs describe the left (+X) side. Finger curves are wrist-local.</summary>
public sealed record DressForm(Vector3 Hips, Vector3 Waist, Vector3 Chest, Vector3 Bust, Vector3 Neck,
    Vector3 Shoulder, Vector3 Elbow, Vector3 Wrist, Vector3 Hip, Vector3 Knee, Vector3 Ankle, Vector3 Toe,
    double[][] Torso, double[][] Leg, double[][] Arm, Vector3[][] Fingers, float[] FingerRadii)
{
    /// <summary>Construct the canonical humanoid, phalanges and secondary chains in palette order.</summary>
    public Rig Skeleton(Vector3 head)
    {
        Rig r = new();
        int hips = r.Add("Hips", Hips);
        int spine = r.Add("Spine", Waist, hips);
        int chest = r.Add("Chest", Chest, spine);
        int bust = r.Add("UpperChest", Bust, chest);
        int neck = r.Add("Neck", Neck, bust);
        int skull = r.Add("Head", head, neck);
        foreach (int s in new[] { -1, 1 })
        {
            string name = s > 0 ? "Left" : "Right";
            int Add(string bone, Vector3 p, int parent) => r.Add(name + bone, new(s * p.X, p.Y, p.Z), parent);
            int clavicle = Add("Shoulder", Vector3.Lerp(Neck, Shoulder, .18f), bust);
            int upper = Add("UpperArm", Shoulder, clavicle);
            int lower = Add("LowerArm", Elbow, upper);
            int hand = Add("Hand", Wrist, lower);
            int thigh = Add("UpperLeg", Hip, hips);
            int shin = Add("LowerLeg", Knee, thigh);
            int foot = Add("Foot", Ankle, shin);
            Add("Toes", Toe, foot);
            for (int i = 0; i < Fingers.Length; i++)
            {
                int parent = hand;
                for (int j = 0; j < Fingers[i].Length - 1; j++)
                {
                    parent = Add($"Finger{i}_{j}", Wrist + Fingers[i][j], parent);
                }
            }
        }
        int hair = r.Add("HairSwing", head with { Z = head.Z - (Neck.Y - Bust.Y) * .65f }, skull);
        r.Add("HairEnd", new(0, Bust.Y, -Shoulder.X), hair);
        int coat = r.Add("CoatSwing", Hips with { Z = -Shoulder.X }, hips);
        r.Add("CoatEnd", new(0, Knee.Y, -Shoulder.X * 1.6f), coat);
        return r;
    }

    /// <summary>Torso table rows: height, half-width, half-depth, centre Z. Angle zero faces +Z.</summary>
    public Vector3 Trunk(double a, double y, double ease = 0) =>
        new((float)((Table(Torso, y) + ease) * Math.Sin(a)), (float)y,
            (float)(Table(Torso, y, 3) + (Table(Torso, y, 2) + ease) * Math.Cos(a)));

    /// <summary>Paired sections: height, centre X, half-width, front Z, back Z. Positive angle turns outward.</summary>
    public static Vector3 Limb(double[][] rows, int side, double a, double y, double ease = 0)
    {
        double front = Table(rows, y, 3), back = Table(rows, y, 4);
        return new((float)(side * (Table(rows, y) + (Table(rows, y, 2) + ease) * Math.Sin(a))), (float)y,
            (float)((front + back) / 2 + ((front - back) / 2 + ease) * Math.Cos(a)));
    }
}
