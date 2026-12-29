using System.Numerics;
using Aibou.Animation.IK;
using Aibou.Shaders;
using static System.MathF;

namespace MarshallDemo;

// Joint positions are in head space. The SDF and the debug overlay consume the same solved pose.
internal static class Puppet
{
    internal const int HeadFrames = 197;
    internal const int Frames = HeadFrames + 225;
    readonly record struct ArmRig(float ShoulderX, float BoneLength)
    {
        public Vector3 Root => new(ShoulderX, -.92f, 0);
    }

    static readonly ArmRig Left = new(-.36f, .435f);
    static readonly ArmRig Right = new(.36f, .435f);

    static float Ramp(float x)
    {
        x = Math.Clamp(x, 0, 1);
        return x * x * (3 - 2 * x);
    }

    static void Arm(ArmRig rig, Vector3 goal, out Float4 elbow, out Float4 hand)
    {
        Vector3 root = rig.Root;
        Vector3 bone = new(CopySign(rig.BoneLength, root.X), 0f, 0f);
        Vector3 pole = root + new Vector3(Sign(root.X), -.62f, -.35f);
        TwoBoneIKSolver.Solve(root, root + bone, root + 2 * bone, goal, pole, 1f, out var shoulderRotation, out var elbowRotation);
        Vector3 upper = Vector3.Transform(bone, shoulderRotation);
        Vector3 middle = root + upper;
        Vector3 end = middle + Vector3.Transform(upper, elbowRotation);
        elbow = new(middle.X, middle.Y, middle.Z, 0);
        hand = new(end.X, end.Y, end.Z, 0);
    }

    public static void Animate(float time, bool capture, bool body, bool show, bool drag, float mouseX, float mouseY)
    {
        float t = time - HeadFrames / 30f;
        if (t < 0 || !body)
        {
            Marshall.C.Rig = new(0f);
            return;
        }

        ref var pose = ref Marshall.C;
        float grow = Ramp(t / 1.05f);
        float controls = capture ? Ramp((t - 1.05f) * 2.8f) * Ramp((5.6f - t) * 2.8f) : show ? 1 : 0;
        float wave = Ramp((t - 2.1f) * 1.34f) * Ramp((5.9f - t) * 1.8f);
        float rest = Ramp((t - 1.8f) * 1.25f);
        float cheer = Ramp((t - 5.74f) * 3.1f) * Ramp((7.25f - t) * 2.2f);
        float hop = Math.Clamp((t - 5.98f) / .66f, 0, 1);
        float air = 4 * hop * (1 - hop);
        float squash = Exp(-Pow((t - 5.9f) * 14, 2)) + Exp(-Pow((t - 6.68f) * 16, 2));
        float twist = capture ? .12f * Sin(t * 2.8f) + .55f * Sin(PI * Ramp((t - 4.7f) / 1.3f)) : pose.Motion.z;
        pose.Motion.z = pose.Motion.z * (1 - grow) + twist * grow;
        pose.Motion.y = 1 + (pose.Motion.y - 1) * (1 - .60f * grow) + .042f * air - .09f * squash;
        pose.Motion.x = pose.Motion.x * (1 - .56f * grow) + .39f * air + 2.52f * (pose.Motion.y - 1) * grow;
        pose.Build.x += .098f * grow;
        pose.Build.y -= .098f * grow;
        pose.Lens = new(1 + .39f * grow, 0, -.99f * grow, 0);
        pose.Rig = new(grow, controls, cheer, air);
        Vector3 left = Vector3.Lerp(new(-1.23f, -.92f, 0), new(-.65f, -1.70f, .16f), rest);
        Vector3 right = Vector3.Lerp(new(1.23f, -.92f, 0), new(.65f, -1.70f, .16f), rest);
        float phase = 10.4f * (t - 2.8f);
        Vector3 greeting = new(.965f + .145f * Sin(phase), -.43f - .09f * Sin(phase), .19f);
        right = Vector3.Lerp(right, greeting, wave);
        left = Vector3.Lerp(left, new(-1.065f, -.44f, .08f), cheer);
        right = Vector3.Lerp(right, new(1.065f, -.44f, .08f), cheer);
        if (show && drag && grow >= 1f)
        {
            float y = (mouseY * pose.Lens.x + pose.Lens.z - pose.Motion.x + .26f) / pose.Motion.y;
            float x = mouseX * pose.Lens.x * Sqrt(pose.Motion.y) / Cos(pose.Motion.z);
            Vector3 offset = new Vector3(Math.Clamp(x, .48f, 1.45f), Math.Clamp(y, -1.85f, .18f), 0) - Right.Root;
            // Respect the tube thickness when folding the arm back on itself.
            right = Right.Root + Vector3.Normalize(offset) * Max(.69f, offset.Length());
        }
        pose.LeftRoot = new(Left.Root.X, Left.Root.Y, Left.Root.Z, 0);
        pose.RightRoot = new(Right.Root.X, Right.Root.Y, Right.Root.Z, 0);
        Arm(Left, left, out pose.LeftElbow, out pose.LeftHand);
        Arm(Right, right, out pose.RightElbow, out pose.RightHand);
    }

    // Check both mode changes and the inverse projection used to drag the hand.
    public static void Verify()
    {
        var saved = Marshall.C;
        const float x = .66f, y = .23f;
        try
        {
            Marshall.C.Motion = new(0, 1, .22f, 1);
            Marshall.C.Build = new(.594f, .186f, 1, 1);
            Animate(16, capture: false, body: true, show: true, drag: true, x, y);
            var p = Marshall.C;
            float projectedX = (p.RightHand.x * Cos(p.Motion.z) + p.RightHand.z * Sin(p.Motion.z)) / Sqrt(p.Motion.y);
            float projectedY = p.RightHand.y * p.Motion.y + p.Motion.x - .26f;
            if (!(Abs(projectedX - x * p.Lens.x) < .001f && Abs(projectedY - y * p.Lens.x - p.Lens.z) < .001f)
                || p.Rig.y != 1f || Marshall.Trace(new Float3(projectedX, projectedY, 3f)) < 0)
            {
                throw new InvalidOperationException($"Wrist ({projectedX}, {projectedY}) missed target ({x * p.Lens.x}, {y * p.Lens.x + p.Lens.z}).");
            }
            Animate(16, capture: false, body: false, show: false, drag: false, 0, 0);
            if (Marshall.C.Rig.x != 0f || Marshall.C.Rig.y != 0f || Marshall.Trace(new Float3(0f, -1.64f, 3f)) >= 0)
            {
                throw new InvalidOperationException("Head mode left the body active.");
            }
        }
        finally
        {
            Marshall.C = saved;
        }
    }
}
